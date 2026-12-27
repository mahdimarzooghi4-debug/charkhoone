using Charkhoone.Application.IdentityMessaging;
using Charkhoone.Infrastructure.IdentityMessaging;
using Npgsql;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public sealed class PostgresVerifiedMobileRegistryTests
{
    [Fact]
    public async Task ExpiredUnclaimedStaffReservationAllowsOnlyFreshExactProof()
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
        var first = new OtpBinding("test-realm", "staff-web", "initial-old", OtpPurpose.InitialPassword,
            Guid.NewGuid().ToString("D"), "09120000000");
        var fresh = first with { AuthenticationSessionId = "initial-new" };

        async Task<Guid> Consume(OtpBinding binding)
        {
            var issue = (await store.IssueAsync(binding, new(6, TimeSpan.FromMinutes(2), 5)))!;
            Assert.Equal(OtpStoreResult.SendRecorded, await store.RecordSendAsync(issue.Challenge.Id, binding, 0,
                new(OtpSmsStatus.Accepted, 1)));
            Assert.Equal(OtpStoreResult.ConsumptionCommitted, await store.VerifyAsync(issue.Challenge.Id, binding, 1, issue.Code));
            return issue.Challenge.Id;
        }
        async Task Expire(Guid id)
        {
            await using var age = new NpgsqlCommand("""
                UPDATE identity_otp.challenges SET issued_utc_ticks = issued_utc_ticks - 1800000000,
                    expires_utc_ticks = expires_utc_ticks - 1800000000 WHERE id = @id
                """, setup);
            age.Parameters.AddWithValue("id", id);
            Assert.Equal(1, await age.ExecuteNonQueryAsync());
        }
        Task<bool> Available(OtpBinding binding) => registry.IsInitialPasswordIdentityAvailableAsync(
            binding.Realm, binding.Mobile, binding.Subject!, binding.ClientId, binding.AuthenticationSessionId);

        var firstId = await Consume(first);
        Assert.True(await registry.ReserveStaffInitialPasswordAsync(firstId, first));
        Assert.False(await Available(fresh));
        await Expire(firstId);
        Assert.False(await registry.ClaimStaffPasswordWriteAsync(firstId, first));
        Assert.False(await Available(first));
        Assert.True(await Available(fresh));
        Assert.False(await Available(fresh with { ClientId = "other" }));
        Assert.False(await Available(fresh with { Subject = Guid.NewGuid().ToString("D") }));
        Assert.False(await Available(fresh with { Mobile = "09120000001" }));

        var freshId = await Consume(fresh);
        var otherRegistry = new PostgresVerifiedMobileRegistry(source);
        Assert.Single((await Task.WhenAll(registry.ReserveStaffInitialPasswordAsync(freshId, fresh),
            otherRegistry.ReserveStaffInitialPasswordAsync(freshId, fresh))).Where(x => x));
        Assert.False(await registry.ReserveStaffInitialPasswordAsync(firstId, first));
        Assert.False(await registry.ClaimStaffPasswordWriteAsync(firstId, first));
        Assert.False(await registry.ConfirmStaffPasswordAsync(firstId, first));
        Assert.True(await registry.ClaimStaffPasswordWriteAsync(freshId, fresh));
        await Expire(freshId);
        var third = fresh with { AuthenticationSessionId = "initial-third" };
        Assert.False(await Available(third)); // Uncertain credential writes never become retryable.
        Assert.False(await registry.ReserveStaffInitialPasswordAsync(await Consume(third), third));
        Assert.True(await registry.ConfirmStaffPasswordAsync(freshId, fresh)); // Original confirmation remains possible.
        Assert.False(await Available(third));
        Assert.Null(await registry.FindBoundSubjectAsync(first.Realm, first.Mobile));
        Assert.True(await registry.HasConfirmedStaffPasswordAsync(fresh.Realm, fresh.Mobile, fresh.Subject!));
        await using var history = new NpgsqlCommand("SELECT count(*) FROM identity_otp.challenges WHERE id = @id AND state = 'Consumed'", setup);
        history.Parameters.AddWithValue("id", firstId);
        Assert.Equal(1L, (long)(await history.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task StaffInitialPasswordReservationSharesCustomerUniquenessAndNeverGrantsLogin()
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
        var otherRegistry = new PostgresVerifiedMobileRegistry(source);
        var policy = new OtpChallengePolicy(6, TimeSpan.FromMinutes(2), 5);
        var subject = Guid.NewGuid().ToString("D");
        var staff = new OtpBinding("test-realm", "staff-web", "initial-a", OtpPurpose.InitialPassword, subject, "09120000000");
        async Task<Guid> Consume(OtpBinding binding)
        {
            var issue = (await store.IssueAsync(binding, policy))!;
            Assert.Equal(OtpStoreResult.SendRecorded, await store.RecordSendAsync(issue.Challenge.Id, binding, 0, new(OtpSmsStatus.Accepted, 1)));
            Assert.Equal(OtpStoreResult.ConsumptionCommitted, await store.VerifyAsync(issue.Challenge.Id, binding, 1, issue.Code));
            return issue.Challenge.Id;
        }
        async Task AgeAdmission()
        {
            await using var age = new NpgsqlCommand("UPDATE identity_otp.challenges SET issued_utc_ticks = issued_utc_ticks - 610000000", setup);
            await age.ExecuteNonQueryAsync();
        }
        var pending = (await store.IssueAsync(staff, policy))!;
        var id = pending.Challenge.Id;
        Assert.False(await registry.ReserveStaffInitialPasswordAsync(id, staff));
        Assert.Equal(OtpStoreResult.SendRecorded, await store.RecordSendAsync(id, staff, 0, new(OtpSmsStatus.Accepted, 1)));
        Assert.False(await registry.ReserveStaffInitialPasswordAsync(id, staff));
        Assert.Equal(OtpStoreResult.ConsumptionCommitted, await store.VerifyAsync(id, staff, 1, pending.Code));
        Assert.False(await registry.ReserveStaffInitialPasswordAsync(id, staff with { Subject = Guid.NewGuid().ToString("D") }));
        Assert.False(await registry.ReserveStaffInitialPasswordAsync(id, staff with { AuthenticationSessionId = "foreign" }));
        Assert.False(await registry.ReserveStaffInitialPasswordAsync(id, staff with { ClientId = "customer" }));
        Assert.False(await registry.ReserveStaffInitialPasswordAsync(id, staff with { Mobile = "09120000001" }));
        Assert.False(await registry.ReserveStaffInitialPasswordAsync(id, staff with { Purpose = OtpPurpose.Login }));
        Assert.Single((await Task.WhenAll(registry.ReserveStaffInitialPasswordAsync(id, staff),
            otherRegistry.ReserveStaffInitialPasswordAsync(id, staff))).Where(x => x));
        Assert.False(await registry.ReserveStaffInitialPasswordAsync(id, staff));
        Assert.Null(await registry.FindBoundSubjectAsync(staff.Realm, staff.Mobile));
        Assert.Null(await registry.FindBoundMobileAsync(staff.Realm, subject));
        Assert.Null(await registry.FindRegisteredCustomerMobileAsync(staff.Realm, subject));
        Assert.False(await registry.IsProvisionedSubjectAsync(staff.Realm, subject));
        var customer = new OtpBinding(staff.Realm, "web", "registration-a", OtpPurpose.Registration, null, staff.Mobile);
        await AgeAdmission();
        var registration = await Consume(customer);
        Assert.Null(await registry.ReserveProvisioningAsync(registration, customer));
        Assert.False(await registry.CompleteProvisioningAsync(id, customer, subject));

        var another = staff with { Mobile = "09120000001", AuthenticationSessionId = "initial-b" };
        Assert.False(await registry.ReserveStaffInitialPasswordAsync(await Consume(another), another));

        var customerFirst = customer with { Mobile = "09120000002", AuthenticationSessionId = "registration-b" };
        var customerId = await Consume(customerFirst);
        var customerSubject = await registry.ReserveProvisioningAsync(customerId, customerFirst);
        Assert.NotNull(customerSubject);
        Assert.True(await registry.CompleteProvisioningAsync(customerId, customerFirst, customerSubject!));
        await AgeAdmission();
        var collision = staff with { Mobile = customerFirst.Mobile, Subject = Guid.NewGuid().ToString("D"), AuthenticationSessionId = "initial-c" };
        Assert.False(await registry.ReserveStaffInitialPasswordAsync(await Consume(collision), collision));
        Assert.Equal(customerSubject, await registry.FindBoundSubjectAsync(customerFirst.Realm, customerFirst.Mobile));
        Assert.Equal(customerFirst.Mobile, await registry.FindRegisteredCustomerMobileAsync(customerFirst.Realm, customerSubject!));
        Assert.Null(await registry.FindRegisteredCustomerMobileAsync("foreign-realm", customerSubject!));

        var legacy = customer with { Mobile = "09120000004", AuthenticationSessionId = "legacy-registration" };
        var legacyId = await Consume(legacy);
        var legacySubject = Guid.NewGuid().ToString("D");
        Assert.True(await registry.ReserveNewRegistrationAsync(legacyId, legacy));
        Assert.True(await registry.CompleteNewRegistrationAsync(legacyId, legacy, legacySubject));
        Assert.Null(await registry.FindRegisteredCustomerMobileAsync(legacy.Realm, legacySubject)); // legacy binding is not completed provisioning evidence
        var dashboardWindow = DateTimeOffset.UtcNow;
        var dashboard = await registry.ReadDashboardSummaryAsync(staff.Realm, dashboardWindow.AddDays(-1), dashboardWindow.AddDays(1));
        Assert.Equal(1L, dashboard.RegisteredCustomers); // excludes staff reservation and legacy bindings
        Assert.Equal(0L, dashboard.UnconfirmedOtpSends);
        var otherRealm = await registry.ReadDashboardSummaryAsync("not-the-realm", dashboardWindow.AddDays(-1), dashboardWindow.AddDays(1));
        Assert.Equal(0L, otherRealm.RegisteredCustomers);
        Assert.Equal(0L, otherRealm.UnconfirmedOtpSends);
        var existingIdentity = staff with { Subject = legacySubject, Mobile = "09120000005", AuthenticationSessionId = "legacy-collision" };
        Assert.False(await registry.ReserveStaffInitialPasswordAsync(await Consume(existingIdentity), existingIdentity));
        var legacyAgainstStaff = customer with { Mobile = "09120000006", AuthenticationSessionId = "legacy-against-staff" };
        var legacyAgainstStaffId = await Consume(legacyAgainstStaff);
        Assert.True(await registry.ReserveNewRegistrationAsync(legacyAgainstStaffId, legacyAgainstStaff));
        Assert.False(await registry.CompleteNewRegistrationAsync(legacyAgainstStaffId, legacyAgainstStaff, subject));

        var expired = staff with { Mobile = "09120000003", Subject = Guid.NewGuid().ToString("D"), AuthenticationSessionId = "initial-d" };
        var expiredId = await Consume(expired);
        await using (var age = new NpgsqlCommand("""
            UPDATE identity_otp.challenges SET issued_utc_ticks = issued_utc_ticks - 1800000000,
                expires_utc_ticks = expires_utc_ticks - 1800000000 WHERE id = @id
            """, setup))
        {
            age.Parameters.AddWithValue("id", expiredId);
            await age.ExecuteNonQueryAsync();
        }
        Assert.False(await registry.ReserveStaffInitialPasswordAsync(expiredId, expired));
    }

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
        Assert.Null(await registry.FindRegisteredCustomerMobileAsync(binding.Realm, subject));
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
