using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Charkhoone.Domain.CreditApplications;
using Charkhoone.Domain.Finance;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public sealed class BankReadSummaryIntegrationTests(CharkhooneApiFactory factory) : IClassFixture<CharkhooneApiFactory>
{
    [Fact]
    public async Task ExactBankAndVersionSummaryRequiresSeparateRevocableAdminGrant()
    {
        await using var isolated = new IsolatedQueueDatabase(factory.ConnectionString);
        var host = isolated.Factory;
        await host.MigrateAsync();
        var adminId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var rolelessId = Guid.NewGuid();
        var applicantId = Guid.NewGuid();
        var partner = Guid.NewGuid();
        var foreignBank = Guid.NewGuid();
        var nomination = Guid.NewGuid();
        var replacement = Guid.NewGuid();
        var foreignNomination = Guid.NewGuid();
        var plan = Guid.NewGuid();
        var adminSubject = $"bank-summary-admin-{adminId:D}";
        var managerSubject = managerId.ToString("D");
        var rolelessSubject = rolelessId.ToString("D");
        var applicantSubject = $"bank-summary-private-applicant-{applicantId:D}";
        var bankId = $"fixture-{partner:D}";
        var foreignKey = bankId.ToUpperInvariant(); // case-sensitive identical vocabulary
        var now = DateTimeOffset.UtcNow;

        await using var db = new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>()
            .UseNpgsql(host.ConnectionString).Options);
        db.Users.AddRange(new[] { (adminId, adminSubject), (managerId, managerSubject),
            (rolelessId, rolelessSubject), (applicantId, applicantSubject) }
            .Select(u => new UserRow { Id = u.Item1, OidcSubject = u.Item2, CreatedAtUtc = now }));
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO central_bank_directory ("Id","BankId","Name") VALUES
                ({partner}, {bankId}, 'Authorized fixture bank'), ({foreignBank}, {foreignKey}, 'Foreign fixture bank');
            """);
        BankLoanPlanVersionRow Version(string version, string bank, string title) => new()
        {
            Id = Guid.NewGuid(), PlanId = plan, Version = version, BankId = bank, Title = title,
            InterestTerms = "Exact persisted terms", Scope = BankLoanPlanScope.Public, Status = BankLoanPlanStatus.Published,
            TermMonths = 12, CreatedAtUtc = now
        };
        db.BankLoanPlanVersions.AddRange(Version("ours-v1", bankId, "Our title"), Version("foreign-v2", foreignKey, "FOREIGN_PRIVATE_TITLE"));
        await db.SaveChangesAsync();
        CreditApplicationRow Application(string version, CreditApplicationStatus status) => new()
        {
            Id = Guid.NewGuid(), ApplicantUserId = applicantId, BankLoanPlanId = plan,
            BankLoanPlanVersion = version, Status = status, CreatedAtUtc = now, UpdatedAtUtc = now
        };
        var approval = Application("ours-v1", CreditApplicationStatus.BankApprovalPending);
        var funding = Application("ours-v1", CreditApplicationStatus.FundingPending);
        var funded = Application("ours-v1", CreditApplicationStatus.ApprovedFunded);
        var early = Application("ours-v1", CreditApplicationStatus.Rejected);
        var foreign = Application("foreign-v2", CreditApplicationStatus.BankApprovalPending);
        db.CreditApplications.AddRange(approval, funding, funded, early, foreign,
            Application("ours-v1", CreditApplicationStatus.PropertyContractPending),
            Application("ours-v1", CreditApplicationStatus.PropertyContractPending),
            Application("foreign-v2", CreditApplicationStatus.Rejected),
            Application("unknown-v3", CreditApplicationStatus.Rejected));
        await db.SaveChangesAsync();

        using var enabled = host.WithWebHostBuilder(builder =>
        {
            foreach (var flag in new[] { "BanksEnabled", "ManagerNominationsEnabled", "StaffNominationsEnabled",
                         "StaffDelegationsEnabled", "DelegatedStaffRuntimeEnabled" })
                builder.UseSetting($"CentralPartnerDirectory:{flag}", "true");
            builder.UseSetting("BankReadSummary:GrantAdministrationEnabled", "true");
            builder.UseSetting("BankReadSummary:RuntimeEnabled", "true");
            builder.UseSetting("BankReadSummary:RequestGrantAdministrationEnabled", "true");
            builder.UseSetting("BankReadSummary:RequestReferencesRuntimeEnabled", "true");
            builder.ConfigureServices(services => services.AddSingleton<IClaimsTransformation>(new FixtureClaims(adminSubject, managerSubject)));
        });
        using var disabled = host.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("CentralPartnerDirectory:BanksEnabled", "true");
            builder.UseSetting("CentralPartnerDirectory:ManagerNominationsEnabled", "true");
            builder.ConfigureServices(services => services.AddSingleton<IClaimsTransformation>(new FixtureClaims(adminSubject, managerSubject)));
        });
        HttpClient Client(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> fixtureHost, string subject)
        {
            var c = fixtureHost.CreateClient();
            c.DefaultRequestHeaders.Add("X-Test-Subject", subject);
            return c;
        }
        using var admin = Client(enabled, adminSubject);
        using var manager = Client(enabled, managerSubject);
        using var wrongPhone = Client(enabled, managerSubject);
        wrongPhone.DefaultRequestHeaders.Add("X-Test-Phone", "09120001122");
        wrongPhone.DefaultRequestHeaders.Add("X-Test-Phone-Verified", "true");
        using var roleless = Client(enabled, rolelessSubject);
        // Verified phone alone must not substitute for the signed bank-staff role.
        roleless.DefaultRequestHeaders.Add("X-Test-Phone", "09123334455");
        roleless.DefaultRequestHeaders.Add("X-Test-Phone-Verified", "true");
        using var off = Client(disabled, managerSubject);
        using var anonymous = enabled.CreateClient();

        string Nomination(Guid bank, Guid n) => $"/api/v1/admin/banks/{bank:D}/manager-nominations/{n:D}";
        string Summary(Guid bank) => $"/api/v1/partners/banks/{bank:D}/read-summary";
        var route = Nomination(partner, nomination);
        var grant = route + "/read-summary-grant";
        var read = Summary(partner);
        var requests = $"/api/v1/partners/banks/{partner:D}/request-references";
        var referencesGrant = route + "/request-reference-grant";
        const string Accessible = "/api/v1/partners/banks/accessible";

        async Task Provision(Guid subject, Guid bank, string mobile)
        {
            var hash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO central_account_provisioning
                    ("Id","Category","BankId","ActorId","PayloadHash","UsernameHash","ExpectedMobile","State","Subject",
                    "RequestedAtUtc","CompletedAtUtc","ActivationState","ActivationActorId","ActivationRequestedAtUtc","ActivationCompletedAtUtc")
                VALUES ({Guid.NewGuid()},'bank-manager',{bank},{adminId},{hash},{hash},{mobile},'created',{subject},
                    {now},{now},'activated',{adminId},{now},{now})
                """);
        }
        async Task AssertAccessible(int expected)
        {
            using var list = await manager.GetAsync(Accessible);
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            using var payload = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
            Assert.Equal(expected, payload.RootElement.GetArrayLength());
            if (expected == 1) Assert.Equal(partner, payload.RootElement[0].GetProperty("partnerId").GetGuid());
        }


        Assert.Equal(HttpStatusCode.Created, (await admin.PutAsJsonAsync(route, new { userId = managerId })).StatusCode);
        // Even existing legacy nominations with real signed bank role cannot
        // receive this stricter new grant without activated central provisioning.
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsync(grant, null)).StatusCode);
        await Provision(managerId, partner, "09123334456");
        await Provision(rolelessId, foreignBank, "09123334455");
        Assert.Equal(HttpStatusCode.Created, (await admin.PutAsJsonAsync(Nomination(foreignBank, foreignNomination), new { userId = rolelessId })).StatusCode);
        await AssertAccessible(0);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(read)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(read)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await roleless.GetAsync(read)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await off.GetAsync(read)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PutAsync(grant, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(route + "/staff-delegation", new { canList = true, canNominate = false, canCancel = false })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(read)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(grant, new { canApprove = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsync(grant, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsync(grant, null)).StatusCode);
        await AssertAccessible(1);
        Assert.Equal(HttpStatusCode.NotFound, (await wrongPhone.GetAsync(read)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(requests)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsync(referencesGrant, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PutAsync(referencesGrant, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsync(Nomination(foreignBank, foreignNomination) + "/read-summary-grant", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await roleless.GetAsync(Summary(foreignBank))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(Summary(foreignBank))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.GetAsync(read + "?pageSize=26")).StatusCode);
        using var response = await manager.GetAsync(read + "?pageSize=1");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
        var raw = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("FOREIGN_PRIVATE_TITLE", raw);
        Assert.DoesNotContain("foreign-v2", raw);
        Assert.DoesNotContain("unknown-v3", raw);
        Assert.DoesNotContain(applicantId.ToString("D"), raw);
        Assert.DoesNotContain(applicantSubject, raw);
        using var json = JsonDocument.Parse(raw);
        Assert.Equal(partner, json.RootElement.GetProperty("partnerId").GetGuid());
        Assert.False(json.RootElement.GetProperty("hasMore").GetBoolean());
        var item = Assert.Single(json.RootElement.GetProperty("items").EnumerateArray().ToList());
        Assert.Equal("ours-v1", item.GetProperty("version").GetString());
        var counts = item.GetProperty("applications").EnumerateArray().ToDictionary(c =>
            c.GetProperty("status").GetString()!, c => c.GetProperty("count").GetInt64());
        Assert.Equal(2L, counts["PropertyContractPending"]);
        Assert.Equal(1L, counts["Rejected"]); // foreign same-plan rejection excluded
        Assert.Equal(1L, counts["BankApprovalPending"]);
        using (var refs = await manager.GetAsync(requests))
        {
            Assert.Equal(HttpStatusCode.OK, refs.StatusCode);
            var body = await refs.Content.ReadAsStringAsync();
            Assert.DoesNotContain(applicantId.ToString("D"), body);
            Assert.DoesNotContain(early.Id.ToString("D"), body);
            Assert.DoesNotContain(foreign.Id.ToString("D"), body);
            using var doc = JsonDocument.Parse(body);
            var ids = doc.RootElement.GetProperty("items").EnumerateArray()
                .Select(r => r.GetProperty("applicationId").GetGuid()).ToHashSet();
            Assert.True(ids.SetEquals(new[] { approval.Id, funding.Id, funded.Id }));
        }
        using(var export=await manager.GetAsync(read+"/export")){
            Assert.Equal(HttpStatusCode.OK,export.StatusCode);Assert.True(export.Headers.CacheControl!.NoStore);
            var body=await export.Content.ReadAsStringAsync();Assert.DoesNotContain("FOREIGN_PRIVATE_TITLE",body);Assert.DoesNotContain(applicantId.ToString("D"),body);
            using var doc=JsonDocument.Parse(body);Assert.Equal(partner,doc.RootElement.GetProperty("scopeId").GetGuid());
            Assert.Equal("bank-plans",doc.RootElement.GetProperty("report").GetString());Assert.Single(doc.RootElement.GetProperty("rows").EnumerateArray());
        }
        using(var export=await manager.GetAsync(requests+"/export")){
            Assert.Equal(HttpStatusCode.OK,export.StatusCode);var rawExport=await export.Content.ReadAsStringAsync();
            Assert.DoesNotContain(applicantId.ToString("D"),rawExport);Assert.DoesNotContain(approval.Id.ToString("D"),rawExport);
            using var doc=JsonDocument.Parse(rawExport);Assert.Equal(3,doc.RootElement.GetProperty("rows").GetArrayLength());
        }
        Assert.Equal(HttpStatusCode.NotFound,(await manager.GetAsync(Summary(foreignBank)+"/export")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,(await anonymous.GetAsync(read+"/export")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync(referencesGrant + "/revoke", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await manager.GetAsync(requests+"/export")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(requests)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync(read)).StatusCode);
        // A grant is not stale authority when activation evidence becomes unknown.
        await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE central_account_provisioning SET "ActivationState" = 'unknown' WHERE "Subject" = {managerId}""");
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(read)).StatusCode);
        await AssertAccessible(0);
        await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE central_account_provisioning SET "ActivationState" = 'activated' WHERE "Subject" = {managerId}""");

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync(grant + "/revoke", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync(grant + "/revoke", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(read)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsync(grant, null)).StatusCode);
        await AssertAccessible(0);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync(route + "/cancel", null)).StatusCode);
        var next = Nomination(partner, replacement);
        Assert.Equal(HttpStatusCode.Created, (await admin.PutAsJsonAsync(next, new { userId = managerId })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(read)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsync(next + "/read-summary-grant", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync(read)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync(next + "/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(read)).StatusCode);
        await AssertAccessible(0);
        Assert.Equal(1, await db.AuditEvents.CountAsync(x => x.AggregateId == nomination && x.Action == "bank_read_summary_authorized"));
        Assert.Equal(1, await db.AuditEvents.CountAsync(x => x.AggregateId == nomination && x.Action == "bank_read_summary_revoked"));
    }

    private sealed class FixtureClaims(string admin, string manager) : IClaimsTransformation
    {
        public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
        {
            if (principal.Identity is ClaimsIdentity identity)
            {
                if (principal.FindFirstValue("sub") == admin && !principal.HasClaim(c => c.Type == "realm_access"))
                    identity.AddClaim(new Claim("realm_access", """{"roles":["platform-admin"]}"""));
                if (principal.FindFirstValue("sub") == manager && !principal.HasClaim(c => c.Type == "charkhoone_roles"))
                {
                    identity.AddClaim(new Claim("charkhoone_roles", "bank-staff"));
                    if (!principal.HasClaim(c => c.Type == "phone_number_verified"))
                        identity.AddClaim(new Claim("phone_number_verified", "true"));
                    if (!principal.HasClaim(c => c.Type == "phone_number"))
                        identity.AddClaim(new Claim("phone_number", "09123334456"));
                }
            }
            return Task.FromResult(principal);
        }
    }
}
