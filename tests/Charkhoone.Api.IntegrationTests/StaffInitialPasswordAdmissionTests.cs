using Charkhoone.Api.Identity;
using Charkhoone.Application.IdentityMessaging;
using Charkhoone.Infrastructure.IdentityMessaging;
using Charkhoone.Infrastructure.Partners;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public sealed class StaffInitialPasswordAdmissionTests
{
    [Fact]
    public async Task InitialPasswordRequiresConfirmedStaffAndExactIssuerEvidenceAndUnclaimedMobile()
    {
        var connection = Environment.GetEnvironmentVariable("CHARKHOONE_INTEGRATION_POSTGRES")
            ?? "Host=localhost;Port=5432;Database=charkhoone_integration;Username=postgres;Password=postgres";
        await using var isolated = new IsolatedQueueDatabase(connection);
        await isolated.Factory.MigrateAsync();
        await using var db = new CharkhooneDbContext(
            new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(isolated.Factory.ConnectionString).Options);
        await using var source = NpgsqlDataSource.Create(isolated.Factory.ConnectionString);
        await using var setup = await source.OpenConnectionAsync();
        var sql = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "otp-challenge-store-candidate.sql"));
        await using (var command = new NpgsqlCommand(sql, setup)) await command.ExecuteNonQueryAsync();
        await using (var command = new NpgsqlCommand("INSERT INTO identity_otp.admission_policy VALUES (true, 100)", setup))
            await command.ExecuteNonQueryAsync();
        var actor = Guid.NewGuid();
        var subject = Guid.NewGuid();
        var requestId = Guid.NewGuid();
        db.Users.Add(new UserRow { Id = actor, OidcSubject = $"staff-test-{actor:D}", CreatedAtUtc = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        var provisioning = new EfCentralAccountProvisioning(db);
        var registry = new PostgresVerifiedMobileRegistry(source);
        var settings = new OtpIssuerBridgeOptions("https://issuer.example/realms/test", "bridge", "application",
            "issuer", "service-subject", "test", new[] { "customer-web", "staff-web" });
        var admission = new StaffInitialPasswordAdmission(settings, new[] { "staff-web" }, Array.Empty<string>(), "customer");
        Assert.Throws<ArgumentException>(() => new StaffInitialPasswordAdmission(settings, new[] { "unknown" }, Array.Empty<string>(), "customer"));
        Assert.Throws<ArgumentException>(() => new StaffInitialPasswordAdmission(settings, new[] { "staff-web" }, new[] { "customer" }, "customer"));
        var flow = new OtpIssuerFlow("test", "staff-web", "root.client.tab", "InitialPassword");
        var proof = new StaffInitialPasswordEvidence(flow.Realm, flow.ClientId, flow.SessionId, flow.Purpose,
            subject.ToString("D"), "09120000000", true, Array.Empty<string>());
        Task<OtpBinding?> Resolve(OtpIssuerFlow f, StaffInitialPasswordEvidence? e) =>
            admission.ResolveAsync(f, e, provisioning, registry, default);
        Assert.Null(await Resolve(flow, proof)); // No central request.
        var admitted = await provisioning.AdmitAsync(requestId, "internal-staff", null, actor,
            new string('A', 64), "staff-fixture", proof.Mobile, DateTimeOffset.UtcNow, default);
        Assert.Equal("admitted", admitted.Outcome);
        Assert.Null(await Resolve(flow, proof)); // Pending, not provider-confirmed.
        await provisioning.CompleteAsync(requestId, actor, "created", subject, DateTimeOffset.UtcNow, default);
        Assert.Null(await Resolve(flow, null));
        Assert.Null(await Resolve(flow with { Realm = "foreign" }, proof));
        Assert.Null(await Resolve(flow with { ClientId = "customer-web" }, proof with { ClientId = "customer-web" }));
        Assert.Null(await Resolve(flow with { Purpose = "Login" }, proof with { Purpose = "Login" }));
        Assert.Null(await Resolve(flow, proof with { SessionId = "another-tab" }));
        Assert.Null(await Resolve(flow, proof with { Subject = Guid.NewGuid().ToString("D") }));
        Assert.Null(await Resolve(flow, proof with { Mobile = "09120000001" }));
        Assert.Null(await Resolve(flow, proof with { Disabled = false }));
        Assert.Null(await Resolve(flow, proof with { RoleIds = new[] { "privileged-role" } }));
        var binding = await Resolve(flow, proof);
        Assert.NotNull(binding);
        Assert.Equal(OtpPurpose.InitialPassword, binding!.Purpose);
        Assert.Equal(subject.ToString("D"), binding.Subject);
        Assert.Equal(proof.Mobile, binding.Mobile);
        // Each live portal must accept only the corresponding prepared manager,
        // even if the disabled identity still has no application role.
        var bank = Guid.NewGuid(); var org = Guid.NewGuid(); var brokerage = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""INSERT INTO central_bank_directory ("Id","BankId","Name") VALUES ({bank},{bank.ToString("D")},'Fixture bank')""");
        await db.Database.ExecuteSqlInterpolatedAsync($"""INSERT INTO central_organization_directory ("Id","Name") VALUES ({org},'Fixture organization')""");
        await db.Database.ExecuteSqlInterpolatedAsync($"""INSERT INTO brokerage_partners ("Id","Name","IsActive") VALUES ({brokerage},'Fixture brokerage',false)""");
        var partnerClients = new[] { "charkhoone-bank-web", "charkhoone-organization-web", "charkhoone-brokerage-web" };
        var portalSettings = new OtpIssuerBridgeOptions("https://issuer.example/realms/test", "bridge", "application",
            "issuer", "service-subject", "test", partnerClients);
        var portalAdmission = new StaffInitialPasswordAdmission(portalSettings, partnerClients, Array.Empty<string>(), "customer");
        var targets = new[] { ("bank-manager",bank), ("organization-manager",org), ("brokerage-manager",brokerage) };
        for (var i = 0; i < targets.Length; i++)
        {
            var (category,partner) = targets[i]; var portalSubject = Guid.NewGuid(); var portalRequest = Guid.NewGuid();
            var portalMobile = $"0912000001{i}";
            var admittedPortal = await provisioning.AdmitAsync(portalRequest, category, partner, actor,
                Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"), $"portal-{i}", portalMobile, DateTimeOffset.UtcNow, default);
            Assert.Equal("admitted", admittedPortal.Outcome);
            await provisioning.CompleteAsync(portalRequest, actor, "created", portalSubject, DateTimeOffset.UtcNow, default);
            for (var j = 0; j < partnerClients.Length; j++)
            {
                var portalFlow = flow with { ClientId = partnerClients[j] };
                var portalProof = proof with { ClientId = portalFlow.ClientId, Subject = portalSubject.ToString("D"), Mobile = portalMobile };
                var resolved = await portalAdmission.ResolveAsync(portalFlow, portalProof, provisioning, registry, default);
                Assert.Equal(i == j, resolved is not null);
                Assert.Null(await portalAdmission.ResolveAsync(portalFlow, proof with { ClientId = portalFlow.ClientId }, provisioning, registry, default));
            }
        }
        foreach(var (category,partner,client,mobile) in new[]{
            ("bank-staff",bank,partnerClients[0],"09120000020"),("organization-staff",org,partnerClients[1],"09120000021")}){
            var staffSubject=Guid.NewGuid();var staffRequest=Guid.NewGuid();
            Assert.Equal("admitted",(await provisioning.AdmitAsync(staffRequest,category,partner,actor,
                Guid.NewGuid().ToString("N")+Guid.NewGuid().ToString("N"),$"staff-{staffRequest:N}",mobile,DateTimeOffset.UtcNow,default,"مریم احمدی")).Outcome);
            await provisioning.CompleteAsync(staffRequest,actor,"created",staffSubject,DateTimeOffset.UtcNow,default);
            foreach(var portal in partnerClients){
                var scopedFlow=flow with{ClientId=portal};
                var scopedProof=proof with{ClientId=portal,Subject=staffSubject.ToString("D"),Mobile=mobile};
                Assert.Equal(portal==client,await portalAdmission.ResolveAsync(scopedFlow,scopedProof,provisioning,registry,default) is not null);
            }
            Assert.Null(await Resolve(flow,proof with{Subject=staffSubject.ToString("D"),Mobile=mobile}));
        }
        using var kernel = new OtpChallengeKernel("test-key", new byte[32]);
        var store = new PostgresOtpChallengeStore(source, kernel);
        var challenge = (await store.IssueAsync(binding, new(6, TimeSpan.FromMinutes(2), 5)))!;
        Assert.False(await registry.ReserveStaffInitialPasswordAsync(challenge.Challenge.Id, binding));
        Assert.False(await registry.ClaimStaffPasswordWriteAsync(challenge.Challenge.Id, binding));
        Assert.False(await registry.ConfirmStaffPasswordAsync(challenge.Challenge.Id, binding));
        Assert.Equal(OtpStoreResult.SendRecorded, await store.RecordSendAsync(challenge.Challenge.Id, binding, 0,
            new(OtpSmsStatus.Accepted, 1)));
        Assert.Equal(OtpStoreResult.ConsumptionCommitted, await store.VerifyAsync(challenge.Challenge.Id, binding, 1, challenge.Code));
        Assert.NotNull(await Resolve(flow, proof));
        Assert.False(await registry.ClaimStaffPasswordWriteAsync(challenge.Challenge.Id, binding));
        Assert.True(await registry.ReserveStaffInitialPasswordAsync(challenge.Challenge.Id, binding));
        Assert.Null(await Resolve(flow, proof)); // No new issue or reservation after proof is spent.
        Assert.False(await registry.ReserveStaffInitialPasswordAsync(challenge.Challenge.Id, binding));
        Assert.NotNull(await admission.ResolveAsync(flow, proof, provisioning, registry, default, reservedWrite: true));
        Assert.Null(await admission.ResolveAsync(flow, proof with { Disabled = false }, provisioning, registry, default, reservedWrite: true));
        Assert.False(await registry.ClaimStaffPasswordWriteAsync(challenge.Challenge.Id, binding with { AuthenticationSessionId = "other" }));
        Assert.False(await registry.ClaimStaffPasswordWriteAsync(challenge.Challenge.Id, binding with { Subject = Guid.NewGuid().ToString("D") }));
        Assert.False(await registry.ClaimStaffPasswordWriteAsync(challenge.Challenge.Id, binding with { Mobile = "09120000001" }));
        Assert.False(await registry.ClaimStaffPasswordWriteAsync(challenge.Challenge.Id, binding with { Purpose = OtpPurpose.Login }));
        Assert.False(await registry.ConfirmStaffPasswordAsync(challenge.Challenge.Id, binding));
        Assert.Single((await Task.WhenAll(registry.ClaimStaffPasswordWriteAsync(challenge.Challenge.Id, binding),
            new PostgresVerifiedMobileRegistry(source).ClaimStaffPasswordWriteAsync(challenge.Challenge.Id, binding))).Where(x => x));
        Assert.False(await registry.ClaimStaffPasswordWriteAsync(challenge.Challenge.Id, binding));
        Assert.False(await registry.HasConfirmedStaffPasswordAsync(flow.Realm, proof.Mobile, binding.Subject!));
        Assert.False(await registry.ConfirmStaffPasswordAsync(challenge.Challenge.Id, binding with { AuthenticationSessionId = "other" }));
        Assert.False(await registry.ConfirmStaffPasswordAsync(challenge.Challenge.Id, binding with { Subject = Guid.NewGuid().ToString("D") }));
        Assert.True(await registry.ConfirmStaffPasswordAsync(challenge.Challenge.Id, binding));
        Assert.True(await registry.ConfirmStaffPasswordAsync(challenge.Challenge.Id, binding)); // Same proof, read-equivalent replay.
        Assert.True(await registry.HasConfirmedStaffPasswordAsync(flow.Realm, proof.Mobile, binding.Subject!));
        Assert.False(await registry.HasConfirmedStaffPasswordAsync("other", proof.Mobile, binding.Subject!));
        Assert.False(await registry.HasConfirmedStaffPasswordAsync(flow.Realm, "09120000001", binding.Subject!));
        Assert.Null(await registry.FindBoundSubjectAsync(flow.Realm, proof.Mobile));
        Assert.False(await db.Users.AnyAsync(x => x.OidcSubject == subject.ToString("D")));
        Assert.Equal("created", (await provisioning.ReadAsync(requestId, default))!.State);
    }
}
