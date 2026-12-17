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
        }

        using var kernelA = new OtpChallengeKernel("test-key", new byte[32]);
        using var kernelB = new OtpChallengeKernel("test-key", new byte[32]);
        var a = new PostgresOtpChallengeStore(source, kernelA);
        var b = new PostgresOtpChallengeStore(source, kernelB);
        var binding = new OtpBinding("test-realm", "test-mobile", "session-a",
            OtpPurpose.Login, "subject-a", "09120000000");
        var policy = new OtpChallengePolicy(6, TimeSpan.FromMinutes(5), 3);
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

        var second = binding with { AuthenticationSessionId = "session-b" };
        var uncertain = (await a.IssueAsync(second, policy))!;
        Assert.Equal(OtpStoreResult.SendRecorded, await b.RecordSendAsync(uncertain.Challenge.Id,
            second, 0, new(OtpSmsStatus.Unconfirmed)));
        Assert.Equal(OtpStoreResult.Rejected, await a.VerifyAsync(uncertain.Challenge.Id, second, 1, uncertain.Code));

        var third = binding with { AuthenticationSessionId = "session-c" };
        var limited = (await a.IssueAsync(third, policy))!;
        Assert.Equal(OtpStoreResult.SendRecorded, await a.RecordSendAsync(limited.Challenge.Id, third, 0,
            new(OtpSmsStatus.Accepted, 456)));
        var wrong = await Task.WhenAll(a.VerifyAsync(limited.Challenge.Id, third, 1, "bad"),
            b.VerifyAsync(limited.Challenge.Id, third, 1, "bad"));
        Assert.Single(wrong.Where(r => r == OtpStoreResult.Incorrect));
        Assert.Single(wrong.Where(r => r == OtpStoreResult.Stale));
        Assert.Equal(OtpStoreResult.Incorrect, await a.VerifyAsync(limited.Challenge.Id, third, 2, "bad"));
        Assert.Equal(OtpStoreResult.Exhausted, await b.VerifyAsync(limited.Challenge.Id, third, 3, "bad"));
        Assert.Equal(OtpStoreResult.Rejected, await a.VerifyAsync(limited.Challenge.Id, third, 4, limited.Code));
    }
}
