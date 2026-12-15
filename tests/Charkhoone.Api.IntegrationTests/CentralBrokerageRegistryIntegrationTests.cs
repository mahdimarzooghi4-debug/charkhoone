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

public sealed class CentralBrokerageRegistryIntegrationTests(CharkhooneApiFactory factory)
    : IClassFixture<CharkhooneApiFactory>, IAsyncLifetime
{
    public Task InitializeAsync() => factory.MigrateAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task RegistryRequiresMappedPlatformAdminAndCreatesInactiveBrokerageExactlyOnce()
    {
        var actor = Guid.NewGuid();
        var ordinaryId = Guid.NewGuid();
        var subject = $"central-registry-admin-{actor:D}";
        var ordinarySubject = $"central-registry-user-{ordinaryId:D}";
        var id = Guid.NewGuid();
        var invalidId = Guid.NewGuid();
        const string listPath = "/api/v1/admin/brokerages";
        var path = $"{listPath}/{id:D}";
        await using var db = new CharkhooneDbContext(
            new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(factory.ConnectionString).Options);
        db.Users.AddRange(
            new UserRow { Id = actor, OidcSubject = subject, CreatedAtUtc = DateTimeOffset.UtcNow },
            new UserRow { Id = ordinaryId, OidcSubject = ordinarySubject, CreatedAtUtc = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        using var enabled = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("CentralBrokerageRegistry:Enabled", "true");
            builder.ConfigureServices(services => services.AddTransient<IClaimsTransformation, FixtureAdminRole>());
        });
        using var disabled = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddTransient<IClaimsTransformation, FixtureAdminRole>()));
        using var admin = enabled.CreateClient();
        using var anonymous = enabled.CreateClient();
        using var ordinary = enabled.CreateClient();
        using var unmapped = enabled.CreateClient();
        using var off = disabled.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Test-Subject", subject);
        ordinary.DefaultRequestHeaders.Add("X-Test-Subject", ordinarySubject);
        unmapped.DefaultRequestHeaders.Add("X-Test-Subject", $"central-registry-admin-{Guid.NewGuid():D}");
        off.DefaultRequestHeaders.Add("X-Test-Subject", subject);
        var payload = new { Name = "Fixture brokerage" };

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsJsonAsync(path, payload)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ordinary.PutAsJsonAsync(path, payload)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await unmapped.PutAsJsonAsync(path, payload)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await off.PutAsJsonAsync(path, payload)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync($"{listPath}/{invalidId:D}", new { Name = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync($"{listPath}/{invalidId:D}", new { Name = "Fixture", IsActive = true })).StatusCode);
        using var malformed = new StringContent("{", System.Text.Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync($"{listPath}/{invalidId:D}", malformed)).StatusCode);
        using var nullBody = new StringContent("null", System.Text.Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync($"{listPath}/{invalidId:D}", nullBody)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync($"{listPath}?pageSize=101")).StatusCode);
        Assert.Equal(0, await db.Database.SqlQuery<int>(
            $"""SELECT count(*)::int AS "Value" FROM brokerage_partners WHERE "Id" = {id} OR "Id" = {invalidId}""").SingleAsync());

        var responses = await Task.WhenAll(admin.PutAsJsonAsync(path, payload), admin.PutAsJsonAsync(path, payload));
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
        foreach (var response in responses)
        {
            using (response)
            {
                var entry = await response.Content.ReadFromJsonAsync<Entry>();
                Assert.NotNull(entry);
                Assert.Equal(id, entry.Id);
                Assert.False(entry.IsActive);
            }
        }
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(path, new { Name = "Other name" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync(path, payload)).StatusCode);

        var record = await db.Database.SqlQuery<Entry>(
            $"""SELECT "Id", "Name", "IsActive" FROM brokerage_partners WHERE "Id" = {id}""").SingleAsync();
        Assert.Equal(payload.Name, record.Name);
        Assert.False(record.IsActive);
        Assert.Equal(0, await db.Database.SqlQuery<int>(
            $"""SELECT count(*)::int AS "Value" FROM brokerage_staff WHERE "BrokerageId" = {id}""").SingleAsync());
        var audit = await db.AuditEvents.SingleAsync(x => x.AggregateType == "BrokeragePartner" && x.AggregateId == id);
        Assert.Equal($"user:{actor:D}", audit.ActorId);
        Assert.Equal("brokerage_registered", audit.Action);

        Assert.Equal(HttpStatusCode.Forbidden, (await ordinary.GetAsync(listPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await unmapped.GetAsync(listPath)).StatusCode);
        using var listed = await admin.GetAsync($"{listPath}?pageSize=1");
        Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
        Assert.True(listed.Headers.CacheControl!.NoStore);
        var page = await listed.Content.ReadFromJsonAsync<Page>();
        Assert.NotNull(page);
        Assert.Single(page.Items);
    }

    public sealed record Entry(Guid Id, string Name, bool IsActive);
    public sealed record Page(List<Entry> Items);

    private sealed class FixtureAdminRole : IClaimsTransformation
    {
        public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
        {
            if (principal.Identity is ClaimsIdentity identity &&
                principal.FindFirstValue("sub")?.StartsWith("central-registry-admin-", StringComparison.Ordinal) == true &&
                !principal.HasClaim(c => c.Type == "realm_access"))
                identity.AddClaim(new Claim("realm_access", """{"roles":["platform-admin"]}"""));
            return Task.FromResult(principal);
        }
    }
}
