using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public sealed class BrokeragePortalIntegrationTests(CharkhooneApiFactory factory)
    : IClassFixture<CharkhooneApiFactory>, IAsyncLifetime
{
    public Task InitializeAsync() => factory.MigrateAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task PortalUsesExactLiveMembershipAndSeparatelyGrantedAgreementReadOnly()
    {
        var own = Guid.NewGuid(); var anotherOwn = Guid.NewGuid(); var foreign = Guid.NewGuid(); var inactive = Guid.NewGuid();
        var adminId = Guid.NewGuid(); var actor = Guid.NewGuid(); var other = Guid.NewGuid(); var roleless = Guid.NewGuid(); var viewer = Guid.NewGuid();
        var revoked = Guid.NewGuid(); var legacy = Guid.NewGuid(); var now = DateTimeOffset.UtcNow;
        string Manager(Guid id) => $"brokerage-portal-manager-{id:D}";
        string Roleless(Guid id) => $"brokerage-portal-roleless-{id:D}";
        await using var db = new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(factory.ConnectionString).Options);
        db.Users.AddRange(new UserRow { Id = adminId, OidcSubject = $"brokerage-portal-admin-{adminId:D}", CreatedAtUtc = now }, new UserRow { Id = actor, OidcSubject = Manager(actor), CreatedAtUtc = now },
            new UserRow { Id = other, OidcSubject = Manager(other), CreatedAtUtc = now },
            new UserRow { Id = roleless, OidcSubject = Roleless(roleless), CreatedAtUtc = now },
            new UserRow { Id = viewer, OidcSubject = Manager(viewer), CreatedAtUtc = now },
            new UserRow { Id = revoked, OidcSubject = Manager(revoked), CreatedAtUtc = now },
            new UserRow { Id = legacy, OidcSubject = $"brokerage-portal-legacy-{legacy:D}", CreatedAtUtc = now });
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO brokerage_partners ("Id","Name","IsActive") VALUES
             ({own},'Own brokerage',true),({anotherOwn},'Another own brokerage',true),
             ({foreign},'FOREIGN BROKERAGE',true),({inactive},'INACTIVE BROKERAGE',false);
            INSERT INTO brokerage_staff ("BrokerageId","UserId","Role","IsActive","UpdatedAtUtc") VALUES
             ({own},{actor},'manager',true,{now}),({own},{roleless},'manager',true,{now}),
             ({own},{legacy},'manager',true,{now}),({own},{viewer},'viewer',true,{now}),
             ({own},{revoked},'manager',false,{now}),({anotherOwn},{actor},'manager',true,{now}),
             ({foreign},{other},'manager',true,{now}),({inactive},{actor},'manager',true,{now});
            INSERT INTO central_bank_directory ("Id","BankId","Name") VALUES ({own},{"bank-fixture-" + own.ToString("D")},'Not a brokerage');
            """);
        var starts = new DateOnly(2026, 1, 1);
        var ends = new DateOnly(2027, 1, 1);
        // A bank and brokerage can use the same UUID in different directories.
        // Only the explicit BrokerageId attribution belongs to this read scope.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO partner_revenue_agreements ("Id","BankDirectoryId","BrokerageId","ContractReference","RatePercent","StartsOn","EndsOn","RecordedBy","RecordedAtUtc") VALUES
             ({Guid.NewGuid()},{own},NULL,'BANK SECRET',9.9,{starts},{ends},{actor},{now}),
             ({Guid.NewGuid()},NULL,{foreign},'FOREIGN SECRET',8.8,{starts},{ends},{actor},{now}),
             ({Guid.NewGuid()},NULL,{anotherOwn},'UNGRANTED AGREEMENT',7.7,{starts},{ends},{actor},{now});
            """);
        for (int i = 0; i < 26; i++)
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO partner_revenue_agreements ("Id","BrokerageId","ContractReference","RatePercent","StartsOn","EndsOn","RecordedBy","RecordedAtUtc")
                VALUES ({Guid.NewGuid()},{own},{"Own " + i.ToString("D2")},12.3456,{starts.AddDays(i)},{ends},{actor},{now})
                """);

        WebApplicationFactory<Program> Setup(bool portal, bool agreements, params string[] grants) => factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("BrokerageStaff:Enabled", "true");
            builder.UseSetting("BrokeragePortal:Enabled", portal.ToString());
            builder.UseSetting("BrokeragePortal:GrantAdministrationEnabled", "true");
            builder.UseSetting("CentralBrokerageRegistry:Enabled", "true");
            builder.UseSetting("BrokeragePortal:AgreementReadEnabled", agreements.ToString());
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(grants.Select((grant, i) =>
                new KeyValuePair<string, string?>($"BrokeragePortal:AgreementReadGrants:{i}", grant))));
            builder.ConfigureServices(services => services.AddTransient<IClaimsTransformation, FixtureManagerRole>());
        });
        static HttpClient Signed(WebApplicationFactory<Program> host, string subject)
        {
            var client = host.CreateClient(); client.DefaultRequestHeaders.Add("X-Test-Subject", subject); return client;
        }
        var prefix = "/api/v1/brokerages";
        string Overview(Guid id) => $"{prefix}/{id:D}/overview";
        string Agreements(Guid id) => $"{prefix}/{id:D}/agreements";
        using var host = Setup(true, true, $"{own:D}:{actor:D}", $"{foreign:D}:{actor:D}", $"{own:D}:{roleless:D}");
        using var disabledHost = Setup(false, true, $"{own:D}:{actor:D}");
        using var agreementsDisabledHost = Setup(true, false, $"{own:D}:{actor:D}");
        using var configuredOnly = Setup(true, true, $"{own:D}:{actor:D}", "*");
        using var client = Signed(host, Manager(actor));
        using var anonymous = host.CreateClient();
        using var disabled = Signed(disabledHost, Manager(actor));
        using var agreementDisabled = Signed(agreementsDisabledHost, Manager(actor));
        using var admin = Signed(host, $"brokerage-portal-admin-{adminId:D}");
        using var configOnly = Signed(configuredOnly, Manager(actor));
        using var deniedRole = Signed(host, Roleless(roleless));
        using var deniedViewer = Signed(host, Manager(viewer));
        using var deniedRevoked = Signed(host, Manager(revoked));
        using var deniedLegacy = Signed(host, $"brokerage-portal-legacy-{legacy:D}");
        using var unmapped = Signed(host, Manager(Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Overview(own))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await disabled.GetAsync(prefix + "/own")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await disabled.GetAsync(Overview(own))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await disabled.GetAsync(Agreements(own))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await agreementDisabled.GetAsync(Agreements(own))).StatusCode);
        foreach (var c in new[] { deniedRole, deniedLegacy, unmapped })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync(prefix + "/own")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync(Overview(own))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync(Agreements(own))).StatusCode);
        }
        foreach (var c in new[] { deniedViewer, deniedRevoked })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync(Overview(own))).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync(Agreements(own))).StatusCode);
        }
        // Even a mistaken explicit grant cannot widen membership to a foreign brokerage.
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Overview(foreign))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Agreements(foreign))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Overview(inactive))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Agreements(anotherOwn))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await configOnly.GetAsync(Agreements(own))).StatusCode);
        var grant=$"/api/v1/admin/brokerages/{own:D}/managers/{actor:D}/agreement-read-grant";
        Assert.Equal(HttpStatusCode.Forbidden,(await client.PutAsync(grant,null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await admin.PutAsync($"/api/v1/admin/brokerages/{foreign:D}/managers/{actor:D}/agreement-read-grant",null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await admin.PutAsync(grant,null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await admin.PutAsync(grant,null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await admin.GetAsync(grant)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(prefix + "/own?page=0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Agreements(own) + "?page=10001")).StatusCode);

        using (var list = await client.GetAsync(prefix + "/own"))
        {
            Assert.Equal(HttpStatusCode.OK, list.StatusCode); Assert.True(list.Headers.CacheControl!.NoStore);
            var value = await list.Content.ReadFromJsonAsync<JsonElement>();
            var ids = value.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("brokerageId").GetGuid()).ToHashSet();
            Assert.Equal(2, ids.Count); Assert.Contains(own, ids); Assert.Contains(anotherOwn, ids);
        }
        using (var response = await client.GetAsync(Overview(own)))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode); Assert.True(response.Headers.CacheControl!.NoStore);
            var info = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(own, info.GetProperty("brokerageId").GetGuid());
            Assert.Equal(5, info.GetProperty("staffCount").GetInt64());
            Assert.Equal(4, info.GetProperty("activeStaffCount").GetInt64());
            Assert.Equal(3, info.GetProperty("activeManagerCount").GetInt64());
            Assert.True(info.GetProperty("agreementReadAvailable").GetBoolean());
            Assert.False(info.TryGetProperty("amountRial", out _));
        }
        var ownWithoutGrant = await client.GetFromJsonAsync<JsonElement>(Overview(anotherOwn));
        Assert.False(ownWithoutGrant.GetProperty("agreementReadAvailable").GetBoolean());
        using (var response = await client.GetAsync(Agreements(own)))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode); Assert.True(response.Headers.CacheControl!.NoStore);
            var page = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.True(page.GetProperty("hasMore").GetBoolean());
            var items = page.GetProperty("items").EnumerateArray().ToArray(); Assert.Equal(25, items.Length);
            Assert.Equal("Own 25", items[0].GetProperty("contractReference").GetString());
            Assert.Equal("12.3456", items[0].GetProperty("ratePercent").GetString());
            Assert.All(items, row => {
                Assert.StartsWith("Own ", row.GetProperty("contractReference").GetString()!);
                Assert.False(row.TryGetProperty("recordedBy", out _));
                Assert.False(row.TryGetProperty("amountRial", out _));
                Assert.False(row.TryGetProperty("externalReference", out _));
            });
        }
        var last = await client.GetFromJsonAsync<JsonElement>(Agreements(own) + "?page=2");
        Assert.False(last.GetProperty("hasMore").GetBoolean());
        Assert.Equal("Own 00", Assert.Single(last.GetProperty("items").EnumerateArray()).GetProperty("contractReference").GetString());
        using(var export=await client.GetAsync(Agreements(own)+"/export")){
            Assert.Equal(HttpStatusCode.OK,export.StatusCode);Assert.True(export.Headers.CacheControl!.NoStore);
            var report=await export.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(own,report.GetProperty("scopeId").GetGuid());Assert.Equal(26,report.GetProperty("rows").GetArrayLength());
            Assert.All(report.GetProperty("rows").EnumerateArray(),r=>Assert.StartsWith("••••",r[0].GetString()!));
        }
        Assert.Equal(HttpStatusCode.NotFound,(await client.GetAsync(Agreements(foreign)+"/export")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await configOnly.GetAsync(Agreements(own)+"/export")).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden,(await client.PostAsync(grant+"/revoke",null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await admin.PostAsync(grant+"/revoke",null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync(Agreements(own))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await admin.PutAsync(grant,null)).StatusCode);
        // Membership and partner deactivation are rechecked on every request;
        // the configuration grant alone cannot survive either revocation.
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE brokerage_staff SET \"IsActive\"=false WHERE \"BrokerageId\"={own} AND \"UserId\"={actor}");
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Overview(own))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Agreements(own))).StatusCode);
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE brokerage_staff SET \"IsActive\"=true WHERE \"BrokerageId\"={own} AND \"UserId\"={actor}");
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE brokerage_partners SET \"IsActive\"=false WHERE \"Id\"={own}");
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Overview(own))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Agreements(own))).StatusCode);
        var remaining = await client.GetFromJsonAsync<JsonElement>(prefix + "/own");
        Assert.Equal(anotherOwn, Assert.Single(remaining.GetProperty("items").EnumerateArray()).GetProperty("brokerageId").GetGuid());
        Assert.Equal(26, await db.Database.SqlQuery<int>($"SELECT COUNT(*)::int AS \"Value\" FROM partner_revenue_agreements WHERE \"BrokerageId\"={own}").SingleAsync());
    }

    private sealed class FixtureManagerRole : IClaimsTransformation
    {
        public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
        {
            if (principal.Identity is ClaimsIdentity identity)
            {
                var subject = principal.FindFirstValue("sub");
                if (subject?.StartsWith("brokerage-portal-admin-",StringComparison.Ordinal)==true && !principal.HasClaim(c=>c.Type=="realm_access")) identity.AddClaim(new Claim("realm_access","{\"roles\":[\"platform-admin\"]}"));
                if (subject?.StartsWith("brokerage-portal-manager-", StringComparison.Ordinal) == true && !principal.HasClaim("charkhoone_roles", "brokerage-staff-manager"))
                    identity.AddClaim(new Claim("charkhoone_roles", "brokerage-staff-manager"));
                if (subject?.StartsWith("brokerage-portal-legacy-", StringComparison.Ordinal) == true)
                    identity.AddClaim(new Claim("role", "brokerage-staff-manager"));
            }
            return Task.FromResult(principal);
        }
    }
}
