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

public sealed class BrokerageStaffIntegrationTests(CharkhooneApiFactory factory)
    : IClassFixture<CharkhooneApiFactory>, IAsyncLifetime
{
    public Task InitializeAsync() => factory.MigrateAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task StaffManagerCanOnlyManagePreauthorizedStaffOfOwnActiveBrokerage()
    {
        Guid first = Guid.NewGuid(), second = Guid.NewGuid(), actor = Guid.NewGuid(),
            own = Guid.NewGuid(), foreign = Guid.NewGuid(), otherManager = Guid.NewGuid(), unlisted = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var actorSubject = $"staff-test-manager-{actor}";
        var ordinarySubject = $"staff-test-user-{own}";
        var legacySubject = $"staff-test-legacy-{Guid.NewGuid():D}";
        var genericSubject = $"staff-test-generic-{Guid.NewGuid():D}";
        var legacy = Guid.NewGuid();
        var generic = Guid.NewGuid();
        await using var db = CreateDbContext();
        db.Users.AddRange(
            new UserRow { Id = actor, OidcSubject = actorSubject, CreatedAtUtc = now },
            new UserRow { Id = own, OidcSubject = ordinarySubject, PreferredName = "Local eligible staff", CreatedAtUtc = now },
            new UserRow { Id = foreign, OidcSubject = $"staff-test-user-{foreign}", PreferredName = "Other brokerage staff", CreatedAtUtc = now },
            new UserRow { Id = otherManager, OidcSubject = $"staff-test-manager-{otherManager}", CreatedAtUtc = now },
            new UserRow { Id = unlisted, OidcSubject = $"staff-test-user-{unlisted}", CreatedAtUtc = now },
            new UserRow { Id = legacy, OidcSubject = legacySubject, CreatedAtUtc = now },
            new UserRow { Id = generic, OidcSubject = genericSubject, CreatedAtUtc = now });
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO brokerage_partners ("Id", "Name", "IsActive") VALUES ({first}, 'First', true), ({second}, 'Second', true);
            INSERT INTO brokerage_staff ("BrokerageId", "UserId", "Role", "IsActive", "UpdatedAtUtc") VALUES
                ({first}, {actor}, 'manager', true, {now}),
                ({first}, {otherManager}, 'manager', true, {now}),
                ({first}, {legacy}, 'manager', true, {now}),
                ({first}, {generic}, 'manager', true, {now}),
                ({first}, {own}, NULL, false, {now}),
                ({second}, {foreign}, NULL, false, {now})
            """);

        using var enabled = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("BrokerageStaff:Enabled", "true");
            builder.ConfigureServices(services => services.AddTransient<IClaimsTransformation, FixtureStaffRole>());
        });
        using var anonymous = enabled.CreateClient();
        using var actorClient = enabled.CreateClient();
        actorClient.DefaultRequestHeaders.Add("X-Test-Subject", actorSubject);
        using var ordinary = enabled.CreateClient();
        ordinary.DefaultRequestHeaders.Add("X-Test-Subject", ordinarySubject);
        using var legacyClient = enabled.CreateClient();
        legacyClient.DefaultRequestHeaders.Add("X-Test-Subject", legacySubject);
        using var genericClient = enabled.CreateClient();
        genericClient.DefaultRequestHeaders.Add("X-Test-Subject", genericSubject);
        using var disabled = factory.CreateAuthenticatedClient(actorSubject);
        using var unmapped = enabled.CreateClient();
        unmapped.DefaultRequestHeaders.Add("X-Test-Subject", $"staff-test-manager-{Guid.NewGuid()}");
        string Own(Guid user) => $"/api/v1/brokerages/{first:D}/staff/{user:D}";
        string List(Guid broker) => $"/api/v1/brokerages/{broker:D}/staff";
        var grant = new { Role = "operations", Active = true };

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(List(first))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await disabled.GetAsync(List(first))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ordinary.GetAsync(List(first))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await legacyClient.GetAsync(List(first))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await genericClient.GetAsync(List(first))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await legacyClient.PutAsJsonAsync(Own(own), grant)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await genericClient.PutAsJsonAsync(Own(own), grant)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await unmapped.GetAsync(List(first))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await unmapped.PutAsJsonAsync(Own(own), grant)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await actorClient.PutAsJsonAsync(Own(unlisted), grant)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await actorClient.GetAsync(List(second))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await actorClient.PutAsJsonAsync(Own(foreign), grant)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await actorClient.PutAsJsonAsync(Own(otherManager), grant)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await actorClient.PutAsJsonAsync(Own(actor), grant)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await actorClient.PutAsJsonAsync(Own(own), new { Role = "manager", Active = true })).StatusCode);

        using var listed = await actorClient.GetAsync(List(first));
        Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
        Assert.True(listed.Headers.CacheControl!.NoStore);
        var before = await listed.Content.ReadAsStringAsync();
        Assert.Contains("Local eligible staff", before);
        Assert.DoesNotContain("Other brokerage staff", before);
        Assert.DoesNotContain(unlisted.ToString("D"), before);
        using(var export=await actorClient.GetAsync(List(first)+"/export")){
            Assert.Equal(HttpStatusCode.OK,export.StatusCode);Assert.True(export.Headers.CacheControl!.NoStore);
            var body=await export.Content.ReadAsStringAsync();Assert.Contains("Local eligible staff",body);Assert.DoesNotContain("Other brokerage staff",body);Assert.DoesNotContain(own.ToString("D"),body);
        }
        Assert.Equal(HttpStatusCode.NotFound,(await actorClient.GetAsync(List(second)+"/export")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await ordinary.GetAsync(List(first)+"/export")).StatusCode);
        Assert.Equal(0, await db.AuditEvents.CountAsync(x => x.AggregateType == "BrokerageStaff" && x.AggregateId == first));

        Assert.Equal(HttpStatusCode.OK, (await actorClient.PutAsJsonAsync(Own(own), grant)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await actorClient.PutAsJsonAsync(Own(own), grant)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await actorClient.PutAsJsonAsync(Own(own), new { Role = "viewer", Active = true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await actorClient.PutAsJsonAsync(Own(own), new { Active = false })).StatusCode);
        Assert.Equal(3, await db.AuditEvents.CountAsync(x => x.AggregateType == "BrokerageStaff" && x.AggregateId == first));

        var after = await actorClient.GetFromJsonAsync<List<StaffFixture>>(List(first));
        var entry = Assert.Single(after!, x => x.UserId == own);
        Assert.False(entry.IsActive);
        Assert.Equal("viewer", entry.Role);

        // A disabled partner invalidates even a mapped manager with a signed role.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE brokerage_partners SET \"IsActive\" = false WHERE \"Id\" = {first}");
        Assert.Equal(HttpStatusCode.NotFound, (await actorClient.GetAsync(List(first))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await actorClient.PutAsJsonAsync(Own(own), grant)).StatusCode);
        Assert.Equal(3, await db.AuditEvents.CountAsync(x => x.AggregateType == "BrokerageStaff" && x.AggregateId == first));
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE brokerage_partners SET \"IsActive\" = true WHERE \"Id\" = {first}");

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE brokerage_staff SET \"IsActive\" = false WHERE \"BrokerageId\" = {first} AND \"UserId\" = {actor}");
        Assert.Equal(HttpStatusCode.NotFound, (await actorClient.GetAsync(List(first))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await actorClient.PutAsJsonAsync(Own(own), grant)).StatusCode);
    }

    private CharkhooneDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(factory.ConnectionString).Options);

    private sealed record StaffFixture(Guid UserId, string? Role, bool IsActive);

    private sealed class FixtureStaffRole : IClaimsTransformation
    {
        public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
        {
            if (principal.Identity is ClaimsIdentity identity &&
                principal.FindFirstValue("sub")?.StartsWith("staff-test-manager-", StringComparison.Ordinal) == true &&
                !principal.HasClaim("charkhoone_roles", "brokerage-staff-manager"))
                identity.AddClaim(new Claim("charkhoone_roles", "brokerage-staff-manager"));
            if (principal.Identity is ClaimsIdentity other)
            {
                var subject = principal.FindFirstValue("sub");
                if (subject?.StartsWith("staff-test-legacy-", StringComparison.Ordinal) == true)
                    other.AddClaim(new Claim("role", "brokerage-staff-manager"));
                if (subject?.StartsWith("staff-test-generic-", StringComparison.Ordinal) == true)
                    other.AddClaim(new Claim("charkhoone_roles", "brokerage-staff"));
            }
            return Task.FromResult(principal);
        }
    }
}
