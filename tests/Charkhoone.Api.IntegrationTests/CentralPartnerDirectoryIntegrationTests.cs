using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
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
