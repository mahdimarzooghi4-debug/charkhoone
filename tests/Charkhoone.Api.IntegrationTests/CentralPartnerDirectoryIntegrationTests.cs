using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public sealed class CentralPartnerDirectoryIntegrationTests(CharkhooneApiFactory factory)
    : IClassFixture<CharkhooneApiFactory>, IAsyncLifetime
{
    public Task InitializeAsync() => factory.MigrateAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task RegistrationIsSeparateRepeatSafeAndNeverGrantsBusinessAccess()
    {
        var actor = Guid.NewGuid();
        var id = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var subject = $"partner-directory-admin-{actor:D}";
        var bankId = $"bank-fixture-{id:D}";
        await using var db = new CharkhooneDbContext(
            new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(factory.ConnectionString).Options);
        db.Users.Add(new UserRow { Id = actor, OidcSubject = subject, CreatedAtUtc = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        using var enabled = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("CentralPartnerDirectory:BanksEnabled", "true");
            builder.UseSetting("CentralPartnerDirectory:OrganizationsEnabled", "true");
            builder.ConfigureServices(services => services.AddTransient<IClaimsTransformation, FixtureRole>());
        });
        using var disabled = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddTransient<IClaimsTransformation, FixtureRole>()));
        using var admin = enabled.CreateClient();
        using var off = disabled.CreateClient();
        using var anonymous = enabled.CreateClient();
        using var ordinary = enabled.CreateClient();
        using var unmapped = enabled.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Test-Subject", subject);
        off.DefaultRequestHeaders.Add("X-Test-Subject", subject);
        ordinary.DefaultRequestHeaders.Add("X-Test-Subject", "partner-directory-ordinary");
        unmapped.DefaultRequestHeaders.Add("X-Test-Subject", $"partner-directory-admin-{Guid.NewGuid():D}");
        var banks = "/api/v1/admin/banks";
        var organizations = "/api/v1/admin/organizations";
        var bank = $"{banks}/{id:D}";
        var organization = $"{organizations}/{id:D}";
        var input = new { bankId, name = "Fixture bank" };

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsJsonAsync(bank, input)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ordinary.GetAsync(organizations)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await unmapped.PutAsJsonAsync(organization, new { name = "Fixture" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await off.GetAsync(banks)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await off.PutAsJsonAsync(organization, new { name = "Fixture" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(bank, new { bankId, name = "Fixture", active = true })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(bank, new { bankId = " " + bankId, name = "Fixture" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(organization, new { name = "Fixture", role = "manager" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync($"{banks}?pageSize=101")).StatusCode);

        var attempts = await Task.WhenAll(admin.PutAsJsonAsync(bank, input), admin.PutAsJsonAsync(bank, input));
        Assert.Single(attempts, x => x.StatusCode == HttpStatusCode.Created);
        Assert.Single(attempts, x => x.StatusCode == HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync($"{banks}/{secondId:D}", input)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(bank, new { bankId = "other", name = "Fixture bank" })).StatusCode);
        var orgInput = new { name = "Fixture organization" };
        Assert.Equal(HttpStatusCode.Created, (await admin.PutAsJsonAsync(organization, orgInput)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync(organization, orgInput)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(organization, new { name = "Other" })).StatusCode);

        var entry = await db.Database.SqlQuery<BankEntry>(
            $"""SELECT "Id", "BankId", "Name" FROM central_bank_directory WHERE "Id" = {id}""").SingleAsync();
        Assert.Equal(bankId, entry.BankId);
        Assert.Equal("Fixture organization", await db.Database.SqlQuery<string>(
            $"""SELECT "Name" AS "Value" FROM central_organization_directory WHERE "Id" = {id}""").SingleAsync());
        Assert.Equal(0, await db.Database.SqlQuery<int>(
            $"""SELECT count(*)::int AS "Value" FROM bank_loan_plan_versions WHERE "BankId" = {bankId}""").SingleAsync());
        Assert.Equal(0, await db.Database.SqlQuery<int>(
            $"""SELECT count(*)::int AS "Value" FROM bank_loan_plan_organizations WHERE "OrganizationId" = {id}""").SingleAsync());
        Assert.Equal(0, await db.Database.SqlQuery<int>(
            $"""SELECT count(*)::int AS "Value" FROM brokerage_staff WHERE "BrokerageId" = {id}""").SingleAsync());
        Assert.Equal(1, await db.AuditEvents.CountAsync(x => x.AggregateId == id && x.Action == "central_bank_registered"));
        Assert.Equal(1, await db.AuditEvents.CountAsync(x => x.AggregateId == id && x.Action == "central_organization_registered"));
        using var listed = await admin.GetAsync($"{banks}?pageSize=1");
        Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
        Assert.True(listed.Headers.CacheControl!.NoStore);
        var page = await listed.Content.ReadFromJsonAsync<BankPage>();
        Assert.NotNull(page);
        Assert.Single(page.Items);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(organizations)).StatusCode);
    }

    [Fact]
    public async Task PartnerCodes_BackfillExistingKeys_AndAllocateNameOnlyWithoutReuse()
    {
        await using var isolated = new IsolatedQueueDatabase(factory.ConnectionString);
        var before = "20261218110000_AddManualPaymentEvidence";
        var legacy = Guid.NewGuid();
        var actor = Guid.NewGuid();
        var subject = $"partner-directory-admin-{actor:D}";
        await using var db = new CharkhooneDbContext(
            new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(isolated.Factory.ConnectionString).Options);
        await db.GetService<IMigrator>().MigrateAsync(before);
        db.Users.Add(new UserRow {Id=actor,OidcSubject=subject,CreatedAtUtc=DateTimeOffset.UtcNow});
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO central_bank_directory ("Id","BankId","Name") VALUES ({legacy},'legacy-provider-bank','Legacy bank');
            INSERT INTO central_organization_directory ("Id","Name") VALUES ({legacy},'Legacy organization');
            INSERT INTO brokerage_partners ("Id","Name","IsActive") VALUES ({legacy},'Legacy brokerage',true);
            """);
        await db.GetService<IMigrator>().MigrateAsync();
        Assert.Equal("legacy-provider-bank",await db.Database.SqlQuery<string>(
            $"""SELECT "BankId" AS "Value" FROM central_bank_directory WHERE "Id" = {legacy}""").SingleAsync());
        using var enabled = isolated.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("CentralPartnerDirectory:BanksEnabled","true");
            builder.UseSetting("CentralPartnerDirectory:OrganizationsEnabled","true");
            builder.UseSetting("CentralBrokerageRegistry:Enabled","true");
            builder.ConfigureServices(services=>services.AddTransient<IClaimsTransformation,FixtureRole>());
        });
        using var admin = enabled.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Test-Subject",subject);
        foreach (var (kind,prefix) in new[] {("banks",1),("brokerages",2),("organizations",3)})
        {
            var path = $"/api/v1/admin/{kind}";
            using var list = JsonDocument.Parse(await admin.GetStringAsync(path));
            var previous = Assert.Single(list.RootElement.GetProperty("items").EnumerateArray(),x=>x.GetProperty("id").GetGuid()==legacy);
            int oldCode = previous.GetProperty("partnerCode").GetInt32();
            Assert.InRange(oldCode,prefix*1000000+1,(prefix+1)*1000000-1);
            var first = Guid.NewGuid();
            var second = Guid.NewGuid();
            var name = new {name="Name-only partner"};
            var pair = await Task.WhenAll(admin.PutAsJsonAsync($"{path}/{first:D}",name),admin.PutAsJsonAsync($"{path}/{first:D}",name));
            Assert.Single(pair,x=>x.StatusCode==HttpStatusCode.Created);
            Assert.Single(pair,x=>x.StatusCode==HttpStatusCode.OK);
            var firstCodes = new List<int>();
            foreach (var response in pair)
            {
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                firstCodes.Add(json.RootElement.GetProperty("partnerCode").GetInt32());
                if (kind=="banks") Assert.Equal($"central-directory:{first:D}",json.RootElement.GetProperty("bankId").GetString());
            }
            Assert.Equal(firstCodes[0],firstCodes[1]);
            Assert.True(firstCodes[0]>oldCode);
            using var another = await admin.PutAsJsonAsync($"{path}/{second:D}",new {name="Second name-only partner"});
            Assert.Equal(HttpStatusCode.Created,another.StatusCode);
            using var doc = JsonDocument.Parse(await another.Content.ReadAsStringAsync());
            var code = doc.RootElement.GetProperty("partnerCode").GetInt32();
            Assert.InRange(code,prefix*1000000+1,(prefix+1)*1000000-1);
            Assert.True(code>firstCodes[0]);
            Assert.Equal(HttpStatusCode.BadRequest,(await admin.PutAsJsonAsync($"{path}/{Guid.NewGuid():D}",new {name="Injected",partnerCode=code})).StatusCode);
        }
        var deletedCode = await db.Database.SqlQuery<int>($"""SELECT max("PartnerCode") AS "Value" FROM central_bank_directory""").SingleAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM central_bank_directory WHERE "PartnerCode" = {deletedCode}""");
        using var afterDelete = await admin.PutAsJsonAsync($"/api/v1/admin/banks/{Guid.NewGuid():D}",new {name="After deletion"});
        Assert.Equal(HttpStatusCode.Created, afterDelete.StatusCode);
        using var afterDeleteJson = JsonDocument.Parse(await afterDelete.Content.ReadAsStringAsync());
        Assert.True(afterDeleteJson.RootElement.GetProperty("partnerCode").GetInt32()>deletedCode);
        // PostgreSQL protects code changes; the business key and relationships survive.
        await Assert.ThrowsAsync<Npgsql.PostgresException>(async () =>
            await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE central_bank_directory SET "PartnerCode" = 1999999 WHERE "Id" = {legacy}"""));
        Assert.Equal(0,await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM bank_loan_plan_versions WHERE "BankId" LIKE 'central-directory:%'""").SingleAsync());
    }


    [Fact]
    public async Task DeleteUnusedPartnerIsAdminOnlyAuditedAndPreservesFinancialHistory()
    {
        await using var isolated = new IsolatedQueueDatabase(factory.ConnectionString);
        var actor = Guid.NewGuid();
        var subject = $"partner-directory-admin-{actor:D}";
        await using var db = new CharkhooneDbContext(
            new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(isolated.Factory.ConnectionString).Options);
        await db.GetService<IMigrator>().MigrateAsync();
        db.Users.Add(new UserRow {Id=actor,OidcSubject=subject,CreatedAtUtc=DateTimeOffset.UtcNow});
        await db.SaveChangesAsync();

        using var enabled = isolated.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("CentralPartnerDirectory:BanksEnabled","true");
            builder.UseSetting("CentralPartnerDirectory:OrganizationsEnabled","true");
            builder.UseSetting("CentralBrokerageRegistry:Enabled","true");
            builder.ConfigureServices(services=>services.AddTransient<IClaimsTransformation,FixtureRole>());
        });
        using var admin = enabled.CreateClient();
        using var anonymous = enabled.CreateClient();
        using var ordinary = enabled.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Test-Subject",subject);
        ordinary.DefaultRequestHeaders.Add("X-Test-Subject","partner-directory-ordinary");
        var payload = new {name="Delete fixture"};
        foreach (var kind in new[] {"banks","organizations","brokerages"})
        {
            var id = Guid.NewGuid();
            var path = $"/api/v1/admin/{kind}/{id:D}";
            Assert.Equal(HttpStatusCode.Created,(await admin.PutAsJsonAsync(path,payload)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized,(await anonymous.DeleteAsync(path)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,(await ordinary.DeleteAsync(path)).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent,(await admin.DeleteAsync(path)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,(await admin.DeleteAsync(path)).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict,(await admin.PutAsJsonAsync(path,payload)).StatusCode);
            Assert.Equal(1,await db.AuditEvents.CountAsync(row=>row.AggregateId==id&&row.Action=="partner_directory_deleted"));
        }

        var bank = Guid.NewGuid();
        var bankPath = $"/api/v1/admin/banks/{bank:D}";
        Assert.Equal(HttpStatusCode.Created,(await admin.PutAsJsonAsync(bankPath,payload)).StatusCode);
        var agreement = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO partner_revenue_agreements ("Id","BankDirectoryId","ContractReference","RatePercent","StartsOn","RecordedBy","RecordedAtUtc")
            VALUES ({agreement},{bank},'Protected contract',2,DATE '2026-12-01',{actor},now())
            """);
        Assert.Equal(HttpStatusCode.Conflict,(await admin.DeleteAsync(bankPath)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await admin.GetAsync(bankPath)).StatusCode);
        Assert.Equal(1,await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM partner_revenue_agreements WHERE "Id"={agreement}""").SingleAsync());
        Assert.False(await db.AuditEvents.AnyAsync(row=>row.AggregateId==bank&&row.Action=="partner_directory_deleted"));

        var legacy = Guid.NewGuid();
        var legacyPath = $"/api/v1/admin/banks/{legacy:D}";
        Assert.Equal(HttpStatusCode.Created,(await admin.PutAsJsonAsync(legacyPath,new {name="External bank",bankId="external-"+legacy})).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await admin.DeleteAsync(legacyPath)).StatusCode);

        var brokerage = Guid.NewGuid();
        var brokeragePath = $"/api/v1/admin/brokerages/{brokerage:D}";
        Assert.Equal(HttpStatusCode.Created,(await admin.PutAsJsonAsync(brokeragePath,payload)).StatusCode);
        await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE brokerage_partners SET "IsActive"=true WHERE "Id"={brokerage}""");
        Assert.Equal(HttpStatusCode.Conflict,(await admin.DeleteAsync(brokeragePath)).StatusCode);
    }

    [Fact]
    public async Task NominationsAreIsolatedCancelableAndNeverGrantAccess()
    {
        var actor = Guid.NewGuid();
        var target = Guid.NewGuid();
        var replacement = Guid.NewGuid();
        var partner = Guid.NewGuid();
        var other = Guid.NewGuid();
        var nomination = Guid.NewGuid();
        var next = Guid.NewGuid();
        var subject = $"partner-directory-admin-{actor:D}";
        await using var db = new CharkhooneDbContext(
            new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(factory.ConnectionString).Options);
        foreach (var id in new[] { actor, target, replacement })
            db.Users.Add(new UserRow { Id = id, OidcSubject = id == actor ? subject : $"nominee-{id:D}", CreatedAtUtc = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO central_bank_directory ("Id", "BankId", "Name") VALUES
                ({partner}, {$"fixture-{partner:D}"}, 'Fixture bank'), ({other}, {$"fixture-{other:D}"}, 'Other bank');
            INSERT INTO central_organization_directory ("Id", "Name") VALUES ({partner}, 'Fixture organization');
            """);
        using var enabled = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("CentralPartnerDirectory:BanksEnabled", "true");
            builder.UseSetting("CentralPartnerDirectory:OrganizationsEnabled", "true");
            builder.UseSetting("CentralPartnerDirectory:ManagerNominationsEnabled", "true");
            builder.ConfigureServices(services => services.AddTransient<IClaimsTransformation, FixtureRole>());
        });
        using var disabled = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("CentralPartnerDirectory:BanksEnabled", "true");
            builder.ConfigureServices(services => services.AddTransient<IClaimsTransformation, FixtureRole>());
        });
        using var admin = enabled.CreateClient();
        using var ordinary = enabled.CreateClient();
        using var off = disabled.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Test-Subject", subject);
        ordinary.DefaultRequestHeaders.Add("X-Test-Subject", $"nominee-{target:D}");
        off.DefaultRequestHeaders.Add("X-Test-Subject", subject);
        string Base(string type, Guid id) => $"/api/v1/admin/{type}/{id:D}/manager-nominations";
        var bank = Base("banks", partner);
        var org = Base("organizations", partner);
        var path = $"{bank}/{nomination:D}";
        var payload = new { userId = target };
        Assert.Equal(HttpStatusCode.Forbidden, (await ordinary.PutAsJsonAsync(path, payload)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await off.PutAsJsonAsync(path, payload)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(path, new { userId = actor })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(path, new { userId = target, active = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsJsonAsync(path, new { userId = Guid.NewGuid() })).StatusCode);
        var attempts = await Task.WhenAll(admin.PutAsJsonAsync(path, payload), admin.PutAsJsonAsync(path, payload));
        Assert.Single(attempts, x => x.StatusCode == HttpStatusCode.Created);
        Assert.Single(attempts, x => x.StatusCode == HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync($"{bank}/{next:D}", new { userId = replacement })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await admin.PutAsJsonAsync($"{org}/{nomination:D}", payload)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync($"{Base("banks", other)}/{nomination:D}/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ordinary.GetAsync($"{bank}/current")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"{bank}/current")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"{path}/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"{path}/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(path, payload)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"{bank}/current")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"{org}/current")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await admin.PutAsJsonAsync($"{bank}/{next:D}", new { userId = replacement })).StatusCode);
        Assert.Equal(replacement, await db.Database.SqlQuery<Guid>(
            $"""SELECT "UserId" AS "Value" FROM central_bank_manager_nominations WHERE "PartnerId" = {partner} AND "CancelledAtUtc" IS NULL""").SingleAsync());
        Assert.Equal(target, await db.Database.SqlQuery<Guid>(
            $"""SELECT "UserId" AS "Value" FROM central_organization_manager_nominations WHERE "PartnerId" = {partner} AND "CancelledAtUtc" IS NULL""").SingleAsync());
        Assert.Equal(0, await db.Database.SqlQuery<int>(
            $"""SELECT count(*)::int AS "Value" FROM brokerage_staff WHERE "UserId" = {target} OR "UserId" = {replacement}""").SingleAsync());
        Assert.Equal(1, await db.AuditEvents.CountAsync(x => x.AggregateType == "BankManagerNomination" && x.AggregateId == nomination && x.Action == "manager_nominated"));
        Assert.Equal(1, await db.AuditEvents.CountAsync(x => x.AggregateType == "BankManagerNomination" && x.AggregateId == nomination && x.Action == "manager_nomination_cancelled"));
        Assert.Equal(1, await db.AuditEvents.CountAsync(x => x.AggregateType == "OrganizationManagerNomination" && x.AggregateId == nomination && x.Action == "manager_nominated"));
    }

    [Fact]
    public async Task StaffNominationsSupportMultipleCandidatesAndNeverGrantAccess()
    {
        var actor = Guid.NewGuid();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var partner = Guid.NewGuid();
        var other = Guid.NewGuid();
        var nomination = Guid.NewGuid();
        var next = Guid.NewGuid();
        var subject = $"partner-directory-admin-{actor:D}";
        await using var db = new CharkhooneDbContext(
            new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(factory.ConnectionString).Options);
        foreach (var id in new[] { actor, first, second })
            db.Users.Add(new UserRow { Id = id, OidcSubject = id == actor ? subject : $"staff-nominee-{id:D}", CreatedAtUtc = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO central_bank_directory ("Id", "BankId", "Name") VALUES
                ({partner}, {$"fixture-{partner:D}"}, 'Fixture bank'), ({other}, {$"fixture-{other:D}"}, 'Other bank');
            INSERT INTO central_organization_directory ("Id", "Name") VALUES ({partner}, 'Fixture organization');
            """);
        using var enabled = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("CentralPartnerDirectory:BanksEnabled", "true");
            builder.UseSetting("CentralPartnerDirectory:OrganizationsEnabled", "true");
            builder.UseSetting("CentralPartnerDirectory:StaffNominationsEnabled", "true");
            builder.ConfigureServices(services => services.AddTransient<IClaimsTransformation, FixtureRole>());
        });
        using var disabled = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("CentralPartnerDirectory:BanksEnabled", "true");
            builder.ConfigureServices(services => services.AddTransient<IClaimsTransformation, FixtureRole>());
        });
        using var admin = enabled.CreateClient();
        using var ordinary = enabled.CreateClient();
        using var off = disabled.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Test-Subject", subject);
        ordinary.DefaultRequestHeaders.Add("X-Test-Subject", $"staff-nominee-{first:D}");
        off.DefaultRequestHeaders.Add("X-Test-Subject", subject);
        string Base(string type, Guid id) => $"/api/v1/admin/{type}/{id:D}/staff-nominations";
        var bank = Base("banks", partner);
        var org = Base("organizations", partner);
        var path = $"{bank}/{nomination:D}";
        var payload = new { userId = first };
        Assert.Equal(HttpStatusCode.Forbidden, (await ordinary.GetAsync(bank)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await off.PutAsJsonAsync(path, payload)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(path, new { userId = first, role = "manager" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(path, new { userId = actor })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsJsonAsync(path, new { userId = Guid.NewGuid() })).StatusCode);
        var attempts = await Task.WhenAll(admin.PutAsJsonAsync(path, payload), admin.PutAsJsonAsync(path, payload));
        Assert.Single(attempts, x => x.StatusCode == HttpStatusCode.Created);
        Assert.Single(attempts, x => x.StatusCode == HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync($"{bank}/{next:D}", payload)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await admin.PutAsJsonAsync($"{bank}/{next:D}", new { userId = second })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await admin.PutAsJsonAsync($"{org}/{nomination:D}", payload)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync($"{Base("banks", other)}/{nomination:D}/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync($"{bank}?pageSize=101")).StatusCode);
        var listed = await admin.GetFromJsonAsync<StaffPage>($"{bank}?pageSize=1");
        Assert.NotNull(listed);
        Assert.Single(listed.Items);
        Assert.True(listed.HasMore);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"{path}/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"{path}/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(path, payload)).StatusCode);
        Assert.Equal(second, Assert.Single((await admin.GetFromJsonAsync<StaffPage>(bank))!.Items).UserId);
        Assert.Equal(first, Assert.Single((await admin.GetFromJsonAsync<StaffPage>(org))!.Items).UserId);
        Assert.Equal(HttpStatusCode.Created, (await admin.PutAsJsonAsync($"{bank}/{Guid.NewGuid():D}", payload)).StatusCode);
        Assert.Equal(0, await db.Database.SqlQuery<int>(
            $"""SELECT count(*)::int AS "Value" FROM brokerage_staff WHERE "UserId" = {first} OR "UserId" = {second}""").SingleAsync());
        Assert.Equal(1, await db.AuditEvents.CountAsync(x => x.AggregateType == "BankStaffNomination" && x.AggregateId == nomination && x.Action == "staff_nominated"));
        Assert.Equal(1, await db.AuditEvents.CountAsync(x => x.AggregateType == "BankStaffNomination" && x.AggregateId == nomination && x.Action == "staff_nomination_cancelled"));
        Assert.Equal(1, await db.AuditEvents.CountAsync(x => x.AggregateType == "OrganizationStaffNomination" && x.AggregateId == nomination && x.Action == "staff_nominated"));
    }

    public sealed record StaffItem(Guid UserId);
    public sealed record StaffPage(List<StaffItem> Items, bool HasMore);

    [Fact]
    public async Task DelegatedStaffPermissionsRequireExplicitGrantAndLiveScopedNomination()
    {
        var actor = Guid.NewGuid();
        var manager = Guid.NewGuid();
        var staff = Guid.NewGuid();
        var foreignStaff = Guid.NewGuid();
        var partner = Guid.NewGuid();
        var other = Guid.NewGuid();
        var nomination = Guid.NewGuid();
        var staffNomination = Guid.NewGuid();
        var adminSubject = $"partner-directory-admin-{actor:D}";
        var managerSubject = $"delegated-manager-{manager:D}";
        await using var db = new CharkhooneDbContext(
            new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(factory.ConnectionString).Options);
        db.Users.AddRange(
            new UserRow { Id = actor, OidcSubject = adminSubject, CreatedAtUtc = DateTimeOffset.UtcNow },
            new UserRow { Id = manager, OidcSubject = managerSubject, CreatedAtUtc = DateTimeOffset.UtcNow },
            new UserRow { Id = staff, OidcSubject = $"staff-{staff:D}", PreferredName = "مریم احمدی", CreatedAtUtc = DateTimeOffset.UtcNow },
            new UserRow { Id = foreignStaff, OidcSubject = foreignStaff.ToString("D"), PreferredName = "نام خصوصی", CreatedAtUtc = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO central_bank_directory ("Id", "BankId", "Name") VALUES
                ({partner}, {$"fixture-{partner:D}"}, 'Fixture bank'), ({other}, {$"fixture-{other:D}"}, 'Other bank');
            INSERT INTO central_organization_directory ("Id", "Name") VALUES ({partner}, 'Fixture organization');
            """);

        var foreignHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
        var foreignMobile = "09" + Random.Shared.Next(100000000, 999999999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var now = DateTimeOffset.UtcNow;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO central_account_provisioning ("Id","Category","BankId","ActorId","PayloadHash","UsernameHash","ExpectedMobile","State","Subject",
                "RequestedAtUtc","CompletedAtUtc","ActivationState","ActivationActorId","ActivationRequestedAtUtc","ActivationCompletedAtUtc")
            VALUES ({Guid.NewGuid()},'bank-manager',{other},{actor},{foreignHash},{foreignHash},{foreignMobile},'created',{foreignStaff},
                {now},{now},'activated',{actor},{now},{now})
            """);

        using var enabled = factory.WithWebHostBuilder(builder =>
        {
            foreach (var flag in new[] { "BanksEnabled", "OrganizationsEnabled", "ManagerNominationsEnabled",
                         "StaffNominationsEnabled", "StaffDelegationsEnabled", "DelegatedStaffRuntimeEnabled" })
                builder.UseSetting($"CentralPartnerDirectory:{flag}", "true");
            builder.ConfigureServices(services =>
                services.AddSingleton<IClaimsTransformation>(new DelegationFixtureRole(managerSubject)));
        });
        using var admin = enabled.CreateClient();
        using var delegated = enabled.CreateClient();
        using var ordinary = enabled.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Test-Subject", adminSubject);
        delegated.DefaultRequestHeaders.Add("X-Test-Subject", managerSubject);
        ordinary.DefaultRequestHeaders.Add("X-Test-Subject", $"staff-{staff:D}");

        string ManagerPath(string kind) => $"/api/v1/admin/{kind}/{partner:D}/manager-nominations/{nomination:D}";
        string StaffPath(string kind, Guid scope) => $"/api/v1/partners/{kind}/{scope:D}/staff-nominations";
        var bank = StaffPath("banks", partner);
        var org = StaffPath("organizations", partner);
        var bankManager = ManagerPath("banks");
        var orgManager = ManagerPath("organizations");
        var grant = bankManager + "/staff-delegation";
        var orgGrant = orgManager + "/staff-delegation";
        var permissions = new { canList = true, canNominate = true, canCancel = false };

        Assert.Equal(HttpStatusCode.Created, (await admin.PutAsJsonAsync(bankManager, new { userId = manager })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await admin.PutAsJsonAsync(orgManager, new { userId = manager })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await delegated.GetAsync(bank)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await delegated.GetAsync(bank + "/workspace")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ordinary.GetAsync(bank + "/workspace")).StatusCode);
        using var disabled = factory.WithWebHostBuilder(builder =>
            builder.UseSetting("CentralPartnerDirectory:DelegatedStaffRuntimeEnabled", "false"));
        using var disabledClient = disabled.CreateClient();
        disabledClient.DefaultRequestHeaders.Add("X-Test-Subject", managerSubject);
        Assert.Equal(HttpStatusCode.NotFound, (await disabledClient.GetAsync(bank + "/workspace")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ordinary.GetAsync(bank)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await delegated.PutAsJsonAsync(grant, permissions)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(grant, new { canList = true })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(grant, new { canList = false, canNominate = false, canCancel = false })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(grant, permissions)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(grant, permissions)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(grant, new { canList = true, canNominate = true, canCancel = true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await delegated.GetAsync(bank)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await delegated.GetAsync(org)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await delegated.GetAsync(StaffPath("banks", other))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await delegated.PutAsJsonAsync($"{bank}/{staffNomination:D}", new { userId = manager })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await delegated.PutAsJsonAsync($"{bank}/{staffNomination:D}", new { userId = staff })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await delegated.PutAsJsonAsync($"{bank}/{Guid.NewGuid():D}", new { userId = foreignStaff })).StatusCode);
        Assert.Empty((await delegated.GetFromJsonAsync<StaffPage>(bank))!.Items);
        Assert.Equal(HttpStatusCode.NotFound, (await delegated.PutAsJsonAsync($"{StaffPath("banks", other)}/{staffNomination:D}", new { userId = staff })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await admin.PutAsJsonAsync($"/api/v1/admin/banks/{partner:D}/staff-nominations/{staffNomination:D}", new { userId = staff })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await delegated.PostAsync($"{bank}/{staffNomination:D}/cancel", null)).StatusCode);
        Assert.Equal(staff, Assert.Single((await delegated.GetFromJsonAsync<StaffPage>(bank))!.Items).UserId);
        using var workspace = System.Text.Json.JsonDocument.Parse(await delegated.GetStringAsync(bank + "/workspace"));
        var scoped = workspace.RootElement;
        Assert.True(scoped.GetProperty("canList").GetBoolean());
        Assert.True(scoped.GetProperty("canNominate").GetBoolean());
        Assert.False(scoped.GetProperty("canCancel").GetBoolean());
        Assert.False(scoped.GetProperty("nominationCandidatesAvailable").GetBoolean());
        var named = Assert.Single(scoped.GetProperty("items").EnumerateArray());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, named.GetProperty("displayName").ValueKind);
        Assert.False(named.TryGetProperty("userId", out _));
        Assert.False(named.TryGetProperty("subject", out _));
        using(var response=await delegated.GetAsync(bank+"/export")){
            Assert.Equal(HttpStatusCode.OK,response.StatusCode);Assert.True(response.Headers.CacheControl!.NoStore);
            var body=await response.Content.ReadAsStringAsync();Assert.DoesNotContain(staff.ToString("D"),body);
            using var report=System.Text.Json.JsonDocument.Parse(body);Assert.Single(report.RootElement.GetProperty("rows").EnumerateArray());
        }
        Assert.Equal(HttpStatusCode.NotFound,(await delegated.GetAsync(StaffPath("banks",other)+"/export")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await delegated.GetAsync(org+"/export")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await delegated.GetAsync(org + "/workspace")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await delegated.GetAsync(StaffPath("banks", other) + "/workspace")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(orgGrant, new { canList = true, canNominate = false, canCancel = false })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await delegated.GetAsync(org)).StatusCode);
        using var orgWorkspace = System.Text.Json.JsonDocument.Parse(await delegated.GetStringAsync(org + "/workspace"));
        Assert.True(orgWorkspace.RootElement.GetProperty("canList").GetBoolean());
        Assert.False(orgWorkspace.RootElement.GetProperty("canNominate").GetBoolean());
        Assert.Empty(orgWorkspace.RootElement.GetProperty("items").EnumerateArray());
        using(var response=await delegated.GetAsync(org+"/export")){Assert.Equal(HttpStatusCode.OK,response.StatusCode);using var report=System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());Assert.Empty(report.RootElement.GetProperty("rows").EnumerateArray());}
        Assert.Equal(HttpStatusCode.NotFound, (await delegated.PutAsJsonAsync($"{org}/{staffNomination:D}", new { userId = staff })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"{grant}/revoke", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"{grant}/revoke", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await delegated.GetAsync(bank)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await delegated.GetAsync(bank + "/workspace")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await delegated.GetAsync(bank+"/export")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(grant, permissions)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await delegated.GetAsync(org)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"{orgManager}/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await delegated.GetAsync(org)).StatusCode);
        Assert.Equal(1, await db.AuditEvents.CountAsync(x => x.AggregateType == "BankStaffDelegation" && x.AggregateId == nomination && x.Action == "staff_delegation_authorized"));
        Assert.Equal(1, await db.AuditEvents.CountAsync(x => x.AggregateType == "BankStaffDelegation" && x.AggregateId == nomination && x.Action == "staff_delegation_revoked"));
        Assert.Equal(0, await db.AuditEvents.CountAsync(x => x.AggregateType == "BankStaffNomination" && x.AggregateId == staffNomination && x.ActorId == $"user:{manager:D}"));
        Assert.Equal(1, await db.AuditEvents.CountAsync(x => x.AggregateType == "BankStaffNomination" && x.AggregateId == staffNomination && x.ActorId == $"user:{actor:D}"));
    }

    private sealed class DelegationFixtureRole(string subject) : IClaimsTransformation
    {
        public async Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
        {
            principal = await new FixtureRole().TransformAsync(principal);
            if (principal.Identity is ClaimsIdentity identity && principal.FindFirstValue("sub") == subject)
            {
                identity.AddClaim(new Claim("charkhoone_roles", "bank-staff"));
                identity.AddClaim(new Claim("charkhoone_roles", "organization-staff"));
                identity.AddClaim(new Claim("phone_number_verified", "true"));
                identity.AddClaim(new Claim("phone_number", "+10000000000"));
            }
            return principal;
        }
    }

    public sealed record BankEntry(Guid Id, string BankId, string Name);
    public sealed record BankPage(List<BankEntry> Items);

    private sealed class FixtureRole : IClaimsTransformation
    {
        public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
        {
            if (principal.Identity is ClaimsIdentity identity &&
                principal.FindFirstValue("sub")?.StartsWith("partner-directory-admin-", StringComparison.Ordinal) == true &&
                !principal.HasClaim(c => c.Type == "realm_access"))
                identity.AddClaim(new Claim("realm_access", """{"roles":["platform-admin"]}"""));
            return Task.FromResult(principal);
        }
    }
}
