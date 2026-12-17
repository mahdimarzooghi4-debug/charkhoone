using Charkhoone.Application.IdentityMessaging;
using Charkhoone.Infrastructure.IdentityMessaging;
using Npgsql;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public sealed class PostgresVerifiedMobileRegistryTests
{
    [Fact]
    public async Task ProvisioningRequiresExactReservedSubjectAndCannotBeReplayed()
    {
        var connection = Environment.GetEnvironmentVariable("CHARKHOONE_INTEGRATION_POSTGRES")
            ?? "Host=localhost;Port=5432;Database=charkhoone_integration;Username=postgres;Password=postgres";
        await using var isolated = new IsolatedQueueDatabase(connection);
        await isolated.Factory.MigrateAsync();
        await using var source = NpgsqlDataSource.Create(isolated.Factory.ConnectionString);
        await using var setup = await source.OpenConnectionAsync();
        var sql = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "otp-challenge-store-candidate.sql"));
        await using (var command = new NpgsqlCommand(sql, setup)) await command.ExecuteNonQueryAsync();
        await using (var command = new NpgsqlCommand("INSERT INTO identity_otp.admission_policy VALUES (true, 100)", setup))
            await command.ExecuteNonQueryAsync();
        using var kernel = new OtpChallengeKernel("test-key", new byte[32]);
        var store = new PostgresOtpChallengeStore(source, kernel);
        var registry = new PostgresVerifiedMobileRegistry(source);
        var binding = new OtpBinding("test-realm", "web", "registration", OtpPurpose.Registration, null, "09120000000");
        var challenge = (await store.IssueAsync(binding, new(6, TimeSpan.FromMinutes(2), 5)))!;
        var id = challenge.Challenge.Id;
        Assert.Null(await registry.ReserveProvisioningAsync(id, binding));
        Assert.Equal(OtpStoreResult.SendRecorded, await store.RecordSendAsync(id, binding, 0, new(OtpSmsStatus.Accepted, 1)));
        Assert.Equal(OtpStoreResult.ConsumptionCommitted, await store.VerifyAsync(id, binding, 1, challenge.Code));
        var subjects = await Task.WhenAll(registry.ReserveProvisioningAsync(id, binding),
            registry.ReserveProvisioningAsync(id, binding));
        var subject = Assert.Single(subjects, x => x is not null)!;
        Assert.True(Guid.TryParseExact(subject, "D", out _));
        Assert.Null(await registry.FindBoundSubjectAsync(binding.Realm, binding.Mobile));
        Assert.False(await registry.CompleteNewRegistrationAsync(id, binding, subject));
        Assert.False(await registry.CompleteProvisioningAsync(id, binding, Guid.NewGuid().ToString("D")));
        Assert.False(await registry.CompleteProvisioningAsync(id, binding with { AuthenticationSessionId = "other" }, subject));
        Assert.True(await registry.CompleteProvisioningAsync(id, binding, subject));
        Assert.False(await registry.CompleteProvisioningAsync(id, binding, subject));
        Assert.Equal(subject, await registry.FindBoundSubjectAsync(binding.Realm, binding.Mobile));
        Assert.True(await registry.IsProvisionedSubjectAsync(binding.Realm, subject));
        Assert.False(await registry.IsProvisionedSubjectAsync("other-realm", subject));
    }

    [Fact]
    public async Task RealPostgres_OnlyConsumedRegistrationCanReserve_AndBindingIsUnique()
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

        using var kernel = new OtpChallengeKernel("test-key", new byte[32]);
        var store = new PostgresOtpChallengeStore(source, kernel);
        var a = new PostgresVerifiedMobileRegistry(source);
        var b = new PostgresVerifiedMobileRegistry(source);
        var policy = new OtpChallengePolicy(6, TimeSpan.FromMinutes(2), 5);
        var first = new OtpBinding("test-realm", "web", "registration-a", OtpPurpose.Registration,
            null, "09120000000");
        var issued = (await store.IssueAsync(first, policy))!;
        var id = issued.Challenge.Id;
        Assert.False(await a.ReserveNewRegistrationAsync(id, first));
        Assert.False(await a.CompleteNewRegistrationAsync(id, first, "subject-a"));
        Assert.Null(await a.FindBoundSubjectAsync(first.Realm, first.Mobile));
        Assert.Equal(OtpStoreResult.SendRecorded,
            await store.RecordSendAsync(id, first, 0, new(OtpSmsStatus.Accepted, 123)));
        Assert.False(await a.ReserveNewRegistrationAsync(id, first));
        Assert.Equal(OtpStoreResult.ConsumptionCommitted, await store.VerifyAsync(id, first, 1, issued.Code));
        Assert.False(await a.ReserveNewRegistrationAsync(id, first with { AuthenticationSessionId = "foreign" }));
        Assert.False(await a.ReserveNewRegistrationAsync(id, first with { Mobile = "09120000001" }));
        Assert.False(await a.ReserveNewRegistrationAsync(id, first with { Purpose = OtpPurpose.Login, Subject = "subject-a" }));
        Assert.False(await a.CompleteNewRegistrationAsync(id, first, "subject-a"));

        var reservations = await Task.WhenAll(a.ReserveNewRegistrationAsync(id, first),
            b.ReserveNewRegistrationAsync(id, first));
        Assert.Single(reservations.Where(x => x));
        Assert.False(await a.ReserveNewRegistrationAsync(id, first));
        Assert.Null(await a.FindBoundSubjectAsync(first.Realm, first.Mobile));
        Assert.Null(await a.FindBoundMobileAsync(first.Realm, "subject-a"));

        // A second registration session has a genuinely consumed challenge but
        // cannot reserve an already-reserved number. Age only fixture admission time.
        await using (var age = new NpgsqlCommand("""
            UPDATE identity_otp.challenges SET issued_utc_ticks = issued_utc_ticks - 610000000
            """, setup)) await age.ExecuteNonQueryAsync();
        var second = first with { ClientId = "mobile", AuthenticationSessionId = "registration-b" };
        var other = (await store.IssueAsync(second, policy))!;
        Assert.Equal(OtpStoreResult.SendRecorded,
            await store.RecordSendAsync(other.Challenge.Id, second, 0, new(OtpSmsStatus.Accepted, 456)));
        Assert.Equal(OtpStoreResult.ConsumptionCommitted,
            await store.VerifyAsync(other.Challenge.Id, second, 1, other.Code));
        Assert.False(await b.ReserveNewRegistrationAsync(other.Challenge.Id, second));

        // Synthetic issuer-provisioned subject: no real Keycloak user created here.
        Assert.False(await b.CompleteNewRegistrationAsync(id, second, "subject-b"));
        var completions = await Task.WhenAll(a.CompleteNewRegistrationAsync(id, first, "subject-a"),
            b.CompleteNewRegistrationAsync(id, first, "subject-a"));
        Assert.Single(completions.Where(x => x));
        Assert.False(await b.CompleteNewRegistrationAsync(id, first, "subject-b"));
        Assert.False(await b.CompleteNewRegistrationAsync(id, first, "subject-a"));
        Assert.Equal("subject-a", await b.FindBoundSubjectAsync(first.Realm, first.Mobile));
        Assert.False(await b.IsProvisionedSubjectAsync(first.Realm, "subject-a"));
        Assert.Equal(first.Mobile, await a.FindBoundMobileAsync(first.Realm, "subject-a"));
        Assert.Null(await a.FindBoundSubjectAsync("foreign-realm", first.Mobile));
        Assert.Null(await a.FindBoundMobileAsync(first.Realm, "subject-b"));
        Assert.False(await b.ReserveNewRegistrationAsync(other.Challenge.Id, second));

        var third = first with { Mobile = "09120000001", AuthenticationSessionId = "registration-c" };
        var fresh = (await store.IssueAsync(third, policy))!;
        Assert.Equal(OtpStoreResult.SendRecorded,
            await store.RecordSendAsync(fresh.Challenge.Id, third, 0, new(OtpSmsStatus.Accepted, 789)));
        Assert.Equal(OtpStoreResult.ConsumptionCommitted,
            await store.VerifyAsync(fresh.Challenge.Id, third, 1, fresh.Code));
        Assert.True(await a.ReserveNewRegistrationAsync(fresh.Challenge.Id, third));
        Assert.False(await b.CompleteNewRegistrationAsync(fresh.Challenge.Id, third, "subject-a"));
        Assert.Null(await b.FindBoundSubjectAsync(third.Realm, third.Mobile));
        Assert.Equal(first.Mobile, await b.FindBoundMobileAsync(first.Realm, "subject-a"));

        // Expired consumed evidence cannot reserve a number. Direct fixture update
        // only; production transitions never change original expiry.
        var fourth = first with { Mobile = "09120000002", AuthenticationSessionId = "registration-d" };
        var expired = (await store.IssueAsync(fourth, policy))!;
        Assert.Equal(OtpStoreResult.SendRecorded,
            await store.RecordSendAsync(expired.Challenge.Id, fourth, 0, new(OtpSmsStatus.Accepted, 999)));
        Assert.Equal(OtpStoreResult.ConsumptionCommitted,
            await store.VerifyAsync(expired.Challenge.Id, fourth, 1, expired.Code));
        await using (var age = new NpgsqlCommand("""
            UPDATE identity_otp.challenges SET
                issued_utc_ticks = issued_utc_ticks - 1800000000,
                expires_utc_ticks = expires_utc_ticks - 1800000000
            WHERE id = @id
            """, setup))
        {
            age.Parameters.AddWithValue("id", expired.Challenge.Id);
            await age.ExecuteNonQueryAsync();
        }
        Assert.False(await a.ReserveNewRegistrationAsync(expired.Challenge.Id, fourth));
    }
}
