using Charkhoone.Application.IdentityMessaging;
using Charkhoone.Infrastructure.IdentityMessaging;
using Npgsql;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public sealed class PostgresOtpChallengeStoreTests
{
    [Fact]
    public async Task RealPostgres_ConcurrentIssueAndConsume_OnlyOneCommittedWinner()
    {
        var baseConnection = Environment.GetEnvironmentVariable("CHARKHOONE_INTEGRATION_POSTGRES")
            ?? "Host=localhost;Port=5432;Database=charkhoone_integration;Username=postgres;Password=postgres";
        await using var isolated = new IsolatedQueueDatabase(baseConnection);
        await isolated.Factory.MigrateAsync();
        await using var source = NpgsqlDataSource.Create(isolated.Factory.ConnectionString);
        await using (var setup = await source.OpenConnectionAsync())
        {
            var sql = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "otp-challenge-store-candidate.sql"));
            await using var cmd = new NpgsqlCommand(sql, setup);
            await cmd.ExecuteNonQueryAsync();
            await using var policyInsert = new NpgsqlCommand(
                "INSERT INTO identity_otp.admission_policy VALUES (true, 100)", setup);
            await policyInsert.ExecuteNonQueryAsync();
        }

        using var kernelA = new OtpChallengeKernel("test-key", new byte[32]);
        using var kernelB = new OtpChallengeKernel("test-key", new byte[32]);
        var a = new PostgresOtpChallengeStore(source, kernelA);
        var b = new PostgresOtpChallengeStore(source, kernelB);
        var binding = new OtpBinding("test-realm", "test-mobile", "session-a",
            OtpPurpose.Login, "subject-a", "09120000000");
        var policy = new OtpChallengePolicy(6, TimeSpan.FromMinutes(2), 5);
        var issues = await Task.WhenAll(a.IssueAsync(binding, policy), b.IssueAsync(binding, policy));
        var issued = Assert.Single(issues.OfType<IssuedOtpChallenge>());
        var id = issued.Challenge.Id;
        Assert.Equal(OtpStoreResult.Rejected, await a.VerifyAsync(id, binding, 0, issued.Code));
        Assert.Equal(OtpStoreResult.Rejected, await a.RecordSendAsync(id,
            binding with { AuthenticationSessionId = "foreign" }, 0, new(OtpSmsStatus.Accepted, 123)));
        Assert.Equal(OtpStoreResult.SendRecorded, await b.RecordSendAsync(id, binding, 0, new(OtpSmsStatus.Accepted, 123)));
        Assert.Equal(OtpStoreResult.Rejected, await b.VerifyAsync(id, binding with { ClientId = "test-web" }, 1, issued.Code));

        var results = await Task.WhenAll(a.VerifyAsync(id, binding, 1, issued.Code),
            b.VerifyAsync(id, binding, 1, issued.Code));
        Assert.Single(results.Where(r => r == OtpStoreResult.ConsumptionCommitted));
        Assert.Single(results.Where(r => r == OtpStoreResult.Stale));
        Assert.Equal(OtpStoreResult.Rejected, await a.VerifyAsync(id, binding, 2, issued.Code));

        await using var verification = await source.OpenConnectionAsync();
        await using (var read = new NpgsqlCommand("""
            SELECT state, attempts, revision, octet_length(digest)
              FROM identity_otp.challenges WHERE id = @id
            """, verification))
        {
            read.Parameters.AddWithValue("id", id);
            await using var reader = await read.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal("Consumed", reader.GetString(0));
            Assert.Equal(1, reader.GetInt32(1));
            Assert.Equal(2L, reader.GetInt64(2));
            Assert.Equal(32, reader.GetInt32(3));
        }
        Assert.Null(await a.IssueAsync(binding, policy));

        var second = binding with { AuthenticationSessionId = "session-b", Mobile = "09120000001" };
        var uncertain = (await a.IssueAsync(second, policy))!;
        Assert.Equal(OtpStoreResult.SendRecorded, await b.RecordSendAsync(uncertain.Challenge.Id,
            second, 0, new(OtpSmsStatus.Unconfirmed)));
        Assert.Equal(OtpStoreResult.Rejected, await a.VerifyAsync(uncertain.Challenge.Id, second, 1, uncertain.Code));

        var third = binding with { AuthenticationSessionId = "session-c", Mobile = "09120000002" };
        var limited = (await a.IssueAsync(third, policy))!;
        Assert.Equal(OtpStoreResult.SendRecorded, await a.RecordSendAsync(limited.Challenge.Id, third, 0,
            new(OtpSmsStatus.Accepted, 456)));
        var wrong = await Task.WhenAll(a.VerifyAsync(limited.Challenge.Id, third, 1, "bad"),
            b.VerifyAsync(limited.Challenge.Id, third, 1, "bad"));
        Assert.Single(wrong.Where(r => r == OtpStoreResult.Incorrect));
        Assert.Single(wrong.Where(r => r == OtpStoreResult.Stale));
        Assert.Equal(OtpStoreResult.Incorrect, await a.VerifyAsync(limited.Challenge.Id, third, 2, "bad"));
        Assert.Equal(OtpStoreResult.Incorrect, await b.VerifyAsync(limited.Challenge.Id, third, 3, "bad"));
        Assert.Equal(OtpStoreResult.Incorrect, await a.VerifyAsync(limited.Challenge.Id, third, 4, "bad"));
        Assert.Equal(OtpStoreResult.Exhausted, await b.VerifyAsync(limited.Challenge.Id, third, 5, "bad"));
        Assert.Equal(OtpStoreResult.Rejected, await a.VerifyAsync(limited.Challenge.Id, third, 6, limited.Code));
    }

    [Fact]
    public async Task RealPostgres_AdmissionBudgetIsSharedAndFailsClosed()
    {
        var baseConnection = Environment.GetEnvironmentVariable("CHARKHOONE_INTEGRATION_POSTGRES")
            ?? "Host=localhost;Port=5432;Database=charkhoone_integration;Username=postgres;Password=postgres";
        await using var isolated = new IsolatedQueueDatabase(baseConnection);
        await isolated.Factory.MigrateAsync();
        await using var source = NpgsqlDataSource.Create(isolated.Factory.ConnectionString);
        await using var setup = await source.OpenConnectionAsync();
        var sql = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "otp-challenge-store-candidate.sql"));
        await using (var cmd = new NpgsqlCommand(sql, setup)) await cmd.ExecuteNonQueryAsync();

        using var kernelA = new OtpChallengeKernel("test-key", new byte[32]);
        using var kernelB = new OtpChallengeKernel("test-key", new byte[32]);
        var a = new PostgresOtpChallengeStore(source, kernelA);
        var b = new PostgresOtpChallengeStore(source, kernelB);
        var policy = new OtpChallengePolicy(6, TimeSpan.FromMinutes(2), 5);
        var first = new OtpBinding("test-realm", "web", "session-a", OtpPurpose.Login,
            "subject-a", "09120000000");
        Assert.Null(await a.IssueAsync(first, policy)); // Missing policy row.
        await using (var cmd = new NpgsqlCommand(
            "INSERT INTO identity_otp.admission_policy VALUES (true, 100)", setup))
            await cmd.ExecuteNonQueryAsync();
        Assert.Null(await a.IssueAsync(first, new OtpChallengePolicy(6, TimeSpan.FromMinutes(3), 5)));

        var samePhone = first with { ClientId = "mobile", AuthenticationSessionId = "session-b",
            Purpose = OtpPurpose.PasswordRecovery };
        var simultaneous = await Task.WhenAll(a.IssueAsync(first, policy), b.IssueAsync(samePhone, policy));
        Assert.Single(simultaneous.OfType<IssuedOtpChallenge>());
        Assert.Null(await a.IssueAsync(first with { AuthenticationSessionId = "session-c" }, policy));

        // Age only synthetic test rows, leaving the historical admission charge in the rolling hour.
        for (var n = 1; n < 5; n++)
        {
            await using (var age = new NpgsqlCommand("""
                UPDATE identity_otp.challenges SET issued_utc_ticks = issued_utc_ticks - 610000000
                """, setup)) await age.ExecuteNonQueryAsync();
            Assert.NotNull(await a.IssueAsync(first with { AuthenticationSessionId = $"hourly-{n}" }, policy));
        }
        await using (var age = new NpgsqlCommand("""
            UPDATE identity_otp.challenges SET issued_utc_ticks = issued_utc_ticks - 610000000
            """, setup)) await age.ExecuteNonQueryAsync();
        Assert.Null(await b.IssueAsync(samePhone with { AuthenticationSessionId = "hourly-denied" }, policy));

        // Set a synthetic global budget with room for exactly one more committed admission.
        await using (var cmd = new NpgsqlCommand(
            "UPDATE identity_otp.admission_policy SET global_hourly_limit = 6", setup))
            await cmd.ExecuteNonQueryAsync();
        var differentPhoneA = first with { Mobile = "09120000001", AuthenticationSessionId = "global-a" };
        var differentPhoneB = first with { Mobile = "09120000002", AuthenticationSessionId = "global-b" };
        var global = await Task.WhenAll(a.IssueAsync(differentPhoneA, policy), b.IssueAsync(differentPhoneB, policy));
        Assert.Single(global.OfType<IssuedOtpChallenge>());
        Assert.Null(await a.IssueAsync(first with { Mobile = "09120000003", AuthenticationSessionId = "global-denied" }, policy));
    }

    [Fact]
    public async Task RealPostgres_ExplicitResendSupersedesPriorAndPreservesCharges()
    {
        var baseConnection = Environment.GetEnvironmentVariable("CHARKHOONE_INTEGRATION_POSTGRES")
            ?? "Host=localhost;Port=5432;Database=charkhoone_integration;Username=postgres;Password=postgres";
        await using var isolated = new IsolatedQueueDatabase(baseConnection);
        await isolated.Factory.MigrateAsync();
        await using var source = NpgsqlDataSource.Create(isolated.Factory.ConnectionString);
        await using var setup = await source.OpenConnectionAsync();
        var sql = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "otp-challenge-store-candidate.sql"));
        await using (var cmd = new NpgsqlCommand(sql, setup)) await cmd.ExecuteNonQueryAsync();
        await using (var cmd = new NpgsqlCommand(
            "INSERT INTO identity_otp.admission_policy VALUES (true, 100)", setup))
            await cmd.ExecuteNonQueryAsync();

        using var kernelA = new OtpChallengeKernel("test-key", new byte[32]);
        using var kernelB = new OtpChallengeKernel("test-key", new byte[32]);
        var a = new PostgresOtpChallengeStore(source, kernelA);
        var b = new PostgresOtpChallengeStore(source, kernelB);
        var policy = new OtpChallengePolicy(6, TimeSpan.FromMinutes(2), 5);
        var binding = new OtpBinding("test-realm", "mobile", "session-a", OtpPurpose.Login,
            "subject-a", "09120000000");
        var first = (await a.IssueAsync(binding, policy))!;
        var id = first.Challenge.Id;
        Assert.Null(await a.ResendAsync(id, 0, binding, policy));
        Assert.Equal(OtpStoreResult.SendRecorded, await a.RecordSendAsync(id, binding, 0, new(OtpSmsStatus.Accepted, 123)));
        Assert.Null(await a.ResendAsync(id, 1, binding, policy));
        await using (var age = new NpgsqlCommand("""
            UPDATE identity_otp.challenges SET issued_utc_ticks = issued_utc_ticks - 610000000
            """, setup)) await age.ExecuteNonQueryAsync();
        Assert.Null(await a.ResendAsync(id, 0, binding, policy));
        Assert.Null(await a.ResendAsync(id, 1, binding with { Subject = "foreign" }, policy));
        Assert.Null(await a.IssueAsync(binding, policy));

        // Retry the synthetic concurrent test only if both fresh random codes collided.
        // No real provider send or retry occurs here.
        IssuedOtpChallenge? replacement = null;
        for (var attempt = 0; attempt < 4 && replacement is null; attempt++)
        {
            var results = await Task.WhenAll(a.ResendAsync(id, 1, binding, policy),
                b.ResendAsync(id, 1, binding, policy));
            var winners = results.OfType<IssuedOtpChallenge>().ToArray();
            Assert.True(winners.Length <= 1);
            replacement = winners.SingleOrDefault();
        }
        Assert.NotNull(replacement);
        var next = replacement!;
        Assert.NotEqual(first.Code, next.Code);
        Assert.Equal(OtpStoreResult.Rejected, await a.VerifyAsync(id, binding, 2, first.Code));
        Assert.Equal(OtpStoreResult.Rejected, await b.RecordSendAsync(id, binding, 2, new(OtpSmsStatus.Accepted, 999)));
        Assert.Equal(OtpStoreResult.SendRecorded, await b.RecordSendAsync(next.Challenge.Id,
            binding, 0, new(OtpSmsStatus.Accepted, 456)));
        Assert.Equal(OtpStoreResult.Incorrect, await a.VerifyAsync(next.Challenge.Id, binding, 1, first.Code));
        Assert.Equal(OtpStoreResult.ConsumptionCommitted, await b.VerifyAsync(next.Challenge.Id, binding, 2, next.Code));

        await using (var read = new NpgsqlCommand("""
            SELECT count(*), count(*) FILTER (WHERE state = 'Superseded'),
                   count(*) FILTER (WHERE supersedes_id = @id)
            FROM identity_otp.challenges
            """, setup))
        {
            read.Parameters.AddWithValue("id", id);
            await using var reader = await read.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal(2L, reader.GetInt64(0));
            Assert.Equal(1L, reader.GetInt64(1));
            Assert.Equal(1L, reader.GetInt64(2));
        }
        await using (var age = new NpgsqlCommand("""
            UPDATE identity_otp.challenges SET issued_utc_ticks = issued_utc_ticks - 610000000
            """, setup)) await age.ExecuteNonQueryAsync();
        Assert.Null(await a.ResendAsync(next.Challenge.Id, 3, binding, policy));
        Assert.Null(await a.IssueAsync(binding, policy));
    }
}
