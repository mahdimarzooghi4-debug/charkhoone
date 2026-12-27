using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Charkhoone.Api.Identity;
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

    [Fact]
    public async Task CentralPreparationIsInactiveScopedAndCannotReplaceOrActivateMemberships()
    {
        var actor = Guid.NewGuid();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var staff = Guid.NewGuid();
        var brokerage = Guid.NewGuid();
        var other = Guid.NewGuid();
        var subject = $"central-registry-admin-{actor:D}";
        await using var db = new CharkhooneDbContext(
            new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(factory.ConnectionString).Options);
        foreach (var id in new[] { actor, first, second, staff })
            db.Users.Add(new UserRow { Id = id, OidcSubject = id == actor ? subject : $"membership-fixture-{id:D}", CreatedAtUtc = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO brokerage_partners ("Id", "Name", "IsActive") VALUES
                ({brokerage}, 'Preparation fixture', false), ({other}, 'Other fixture', true)
            """);
        using var enabled = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("CentralBrokerageRegistry:Enabled", "true");
            builder.UseSetting("BrokerageStaff:Enabled", "true");
            builder.ConfigureServices(services => services.AddTransient<IClaimsTransformation, FixtureAdminRole>());
        });
        using var admin = enabled.CreateClient();
        using var anonymous = enabled.CreateClient();
        using var ordinary = enabled.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Test-Subject", subject);
        ordinary.DefaultRequestHeaders.Add("X-Test-Subject", $"membership-fixture-{staff:D}");
        string Manager(Guid partner, Guid target) => $"/api/v1/admin/brokerages/{partner:D}/initial-manager/{target:D}";
        string Staff(Guid partner, Guid target) => $"/api/v1/admin/brokerages/{partner:D}/eligible-staff/{target:D}";

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsync(Manager(brokerage, first), null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ordinary.PutAsync(Staff(brokerage, staff), null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync(Manager(brokerage, actor), null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(Manager(brokerage, first), new { active = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsync(Staff(brokerage, Guid.NewGuid()), null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsync(Manager(other, first), null)).StatusCode);

        var requests = await Task.WhenAll(admin.PutAsync(Manager(brokerage, first), null), admin.PutAsync(Manager(brokerage, second), null));
        Assert.Single(requests, x => x.StatusCode == HttpStatusCode.Created);
        Assert.Single(requests, x => x.StatusCode == HttpStatusCode.Conflict);
        var winner = requests[0].StatusCode == HttpStatusCode.Created ? first : second;
        var loser = winner == first ? second : first;
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsync(Manager(brokerage, winner), null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsync(Manager(brokerage, loser), null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsync(Staff(brokerage, winner), null)).StatusCode);

        Assert.Equal(HttpStatusCode.Created, (await admin.PutAsync(Staff(brokerage, staff), null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsync(Staff(brokerage, staff), null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsync(Manager(brokerage, staff), null)).StatusCode);

        var entries = await db.Database.SqlQuery<MembershipEntry>(
            $"""SELECT "UserId", "Role", "IsActive" FROM brokerage_staff WHERE "BrokerageId" = {brokerage}""").ToListAsync();
        Assert.Equal(2, entries.Count);
        Assert.All(entries, x => Assert.False(x.IsActive));
        Assert.Equal("manager", Assert.Single(entries, x => x.UserId == winner).Role);
        Assert.Null(Assert.Single(entries, x => x.UserId == staff).Role);
        Assert.Equal(0, await db.Database.SqlQuery<int>(
            $"""SELECT count(*)::int AS "Value" FROM brokerage_staff WHERE "BrokerageId" = {other}""").SingleAsync());
        Assert.False(await db.Database.SqlQuery<bool>(
            $"""SELECT "IsActive" AS "Value" FROM brokerage_partners WHERE "Id" = {brokerage}""").SingleAsync());
        var audits = await db.AuditEvents.Where(x => x.AggregateType == "BrokerageStaff" && x.AggregateId == brokerage).ToListAsync();
        Assert.Equal(2, audits.Count);
        var people = $"/api/v1/admin/brokerages/{brokerage:D}/people";
        Assert.Equal(HttpStatusCode.Forbidden, (await ordinary.GetAsync(people)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(people)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync(people + "?pageSize=101")).StatusCode);
        using var response = await admin.GetAsync(people);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
        var view = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal(brokerage, view.GetProperty("partner").GetProperty("id").GetGuid());
        Assert.Equal(2, view.GetProperty("items").GetArrayLength());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, view.GetProperty("activationState").ValueKind);
        Assert.False(view.TryGetProperty("subject", out _));
        var empty = await admin.GetFromJsonAsync<System.Text.Json.JsonElement>($"/api/v1/admin/brokerages/{other:D}/people");
        Assert.Equal(0, empty.GetProperty("items").GetArrayLength());
        Assert.All(audits, x => Assert.Equal($"user:{actor:D}", x.ActorId));
        Assert.Single(audits, x => x.Action == "brokerage_initial_manager_prepared");
        Assert.Single(audits, x => x.Action == "brokerage_staff_precleared");
    }

    [Fact]
    public async Task RevocationAndSuspensionDenyExistingManagerClaimsWithoutAffectingOtherBrokerages()
    {
        var actor = Guid.NewGuid();
        var manager = Guid.NewGuid();
        var peer = Guid.NewGuid();
        var staff = Guid.NewGuid();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var subject = $"central-registry-admin-{actor:D}";
        await using var db = new CharkhooneDbContext(
            new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(factory.ConnectionString).Options);
        foreach (var id in new[] { actor, manager, peer, staff })
            db.Users.Add(new UserRow { Id = id, OidcSubject = id == actor ? subject : $"central-manager-fixture-{id:D}", CreatedAtUtc = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        var now = DateTimeOffset.UtcNow;
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO brokerage_partners ("Id", "Name", "IsActive") VALUES
                ({first}, 'First revocation fixture', true), ({second}, 'Second revocation fixture', true);
            INSERT INTO brokerage_staff ("BrokerageId", "UserId", "Role", "IsActive", "UpdatedAtUtc") VALUES
                ({first}, {manager}, 'manager', true, {now}),
                ({first}, {peer}, 'manager', true, {now}),
                ({first}, {staff}, 'viewer', true, {now}),
                ({second}, {manager}, 'manager', true, {now})
            """);
        using var enabled = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("CentralBrokerageRegistry:Enabled", "true");
            builder.UseSetting("BrokerageStaff:Enabled", "true");
            builder.ConfigureServices(services => services.AddTransient<IClaimsTransformation, FixtureAdminRole>());
        });
        using var admin = enabled.CreateClient();
        using var managerClient = enabled.CreateClient();
        using var peerClient = enabled.CreateClient();
        using var anonymous = enabled.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Test-Subject", subject);
        managerClient.DefaultRequestHeaders.Add("X-Test-Subject", $"central-manager-fixture-{manager:D}");
        peerClient.DefaultRequestHeaders.Add("X-Test-Subject", $"central-manager-fixture-{peer:D}");
        string Roster(Guid id) => $"/api/v1/brokerages/{id:D}/staff";
        string Revoke(Guid id, Guid user) => $"/api/v1/admin/brokerages/{id:D}/managers/{user:D}/revoke";
        string Suspend(Guid id) => $"/api/v1/admin/brokerages/{id:D}/suspend";

        Assert.Equal(HttpStatusCode.OK, (await managerClient.GetAsync(Roster(first))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await managerClient.GetAsync(Roster(second))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync(Suspend(first), null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await managerClient.PostAsync(Revoke(first, peer), null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync(Revoke(first, staff), null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync(Revoke(Guid.NewGuid(), manager), null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(Suspend(first), new { active = true })).StatusCode);

        var revocations = await Task.WhenAll(admin.PostAsync(Revoke(first, manager), null), admin.PostAsync(Revoke(first, manager), null));
        Assert.All(revocations, x => Assert.Equal(HttpStatusCode.NoContent, x.StatusCode));
        Assert.Equal(HttpStatusCode.NotFound, (await managerClient.GetAsync(Roster(first))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await managerClient.PutAsJsonAsync($"{Roster(first)}/{staff:D}", new { role = "operations", active = true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await managerClient.GetAsync(Roster(second))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await peerClient.GetAsync(Roster(first))).StatusCode);

        var suspensions = await Task.WhenAll(admin.PostAsync(Suspend(first), null), admin.PostAsync(Suspend(first), null));
        Assert.All(suspensions, x => Assert.Equal(HttpStatusCode.NoContent, x.StatusCode));
        Assert.Equal(HttpStatusCode.NotFound, (await peerClient.GetAsync(Roster(first))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await peerClient.PutAsJsonAsync($"{Roster(first)}/{staff:D}", new { role = "operations", active = true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await managerClient.GetAsync(Roster(second))).StatusCode);
        Assert.False(await db.Database.SqlQuery<bool>(
            $"""SELECT "IsActive" AS "Value" FROM brokerage_partners WHERE "Id" = {first}""").SingleAsync());
        var memberships = await db.Database.SqlQuery<MembershipEntry>(
            $"""SELECT "UserId", "Role", "IsActive" FROM brokerage_staff WHERE "BrokerageId" = {first}""").ToListAsync();
        Assert.False(Assert.Single(memberships, x => x.UserId == manager).IsActive);
        Assert.True(Assert.Single(memberships, x => x.UserId == peer).IsActive);
        Assert.Equal("viewer", Assert.Single(memberships, x => x.UserId == staff).Role);
        Assert.Equal(1, await db.AuditEvents.CountAsync(x => x.AggregateId == first && x.Action == "brokerage_manager_revoked"));
        Assert.Equal(1, await db.AuditEvents.CountAsync(x => x.AggregateId == first && x.Action == "brokerage_suspended"));
    }

    [Fact]
    public async Task PreparedManagerAccountStateReadsExactProviderIdentityWithoutGrantingAccess()
    {
        var actor = Guid.NewGuid();
        var target = Guid.NewGuid();
        var brokerage = Guid.NewGuid();
        var other = Guid.NewGuid();
        var subject = Guid.NewGuid().ToString("D");
        var actorSubject = $"central-registry-admin-{actor:D}";
        await using var db = new CharkhooneDbContext(
            new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(factory.ConnectionString).Options);
        db.Users.AddRange(
            new UserRow { Id = actor, OidcSubject = actorSubject, CreatedAtUtc = DateTimeOffset.UtcNow },
            new UserRow { Id = target, OidcSubject = subject, CreatedAtUtc = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        var now = DateTimeOffset.UtcNow;
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO brokerage_partners ("Id", "Name", "IsActive") VALUES
                ({brokerage}, 'Account check fixture', false), ({other}, 'Unrelated fixture', false);
            INSERT INTO brokerage_staff ("BrokerageId", "UserId", "Role", "IsActive", "UpdatedAtUtc") VALUES
                ({brokerage}, {target}, 'manager', false, {now})
            """);

        using var provider = new AccountStateFixture(subject);
        using var enabled = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("CentralBrokerageRegistry:Enabled", "true");
            builder.UseSetting("KeycloakAdmin:BaseUrl", "https://identity.invalid/");
            builder.UseSetting("KeycloakAdmin:Realm", "fixture");
            builder.UseSetting("KeycloakAdmin:ClientId", "fixture-client");
            builder.UseSetting("KeycloakAdmin:ClientSecret", "fixture-only-not-a-real-credential");
            builder.ConfigureServices(services =>
            {
                services.AddTransient<IClaimsTransformation, FixtureAdminRole>();
                services.AddHttpClient(nameof(KeycloakAdminUsersClient))
                    .ConfigurePrimaryHttpMessageHandler(() => provider);
            });
        });
        using var admin = enabled.CreateClient();
        using var ordinary = enabled.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Test-Subject", actorSubject);
        ordinary.DefaultRequestHeaders.Add("X-Test-Subject", subject);
        string Path(Guid id, Guid user) => $"/api/v1/admin/brokerages/{id:D}/initial-manager/{user:D}/account-state";
        var path = Path(brokerage, target);
        Assert.Equal(HttpStatusCode.Forbidden, (await ordinary.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(Path(other, target))).StatusCode);
        Assert.Equal(0, provider.Calls);

        foreach (var (status, body, expected) in new[]
        {
            (HttpStatusCode.OK, $"{{\"id\":\"{subject}\",\"enabled\":true}}", "enabled"),
            (HttpStatusCode.OK, $"{{\"id\":\"{subject}\",\"enabled\":false}}", "disabled"),
            (HttpStatusCode.NotFound, "{}", "missing")
        })
        {
            provider.Status = status;
            provider.Body = body;
            using var response = await admin.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var state = await response.Content.ReadFromJsonAsync<AccountStateResponse>();
            Assert.NotNull(state);
            Assert.Equal(expected, state.AccountState);
            Assert.True(response.Headers.CacheControl!.NoStore);
        }
        foreach (var (status, body) in new[]
        {
            (HttpStatusCode.OK, $"{{\"id\":\"{Guid.NewGuid():D}\",\"enabled\":true}}"),
            (HttpStatusCode.OK, $"{{\"id\":\"{subject}\"}}"),
            (HttpStatusCode.OK, "{"),
            (HttpStatusCode.ServiceUnavailable, "{}")
        })
        {
            provider.Status = status;
            provider.Body = body;
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await admin.GetAsync(path)).StatusCode);
        }
        Assert.Equal(14, provider.Calls);

        var rolePath = path.Replace("/account-state", "/role-state", StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, (await ordinary.GetAsync(rolePath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(Path(other, target).Replace("/account-state", "/role-state", StringComparison.Ordinal))).StatusCode);
        Assert.Equal(14, provider.Calls);
        provider.Status = HttpStatusCode.OK;
        provider.ClientBody = System.Text.Json.JsonSerializer.Serialize(new[] { new { id = provider.ClientId, clientId = "charkhoone-api" } });
        foreach (var (roleName, expected) in new[] { ("brokerage-staff-manager", "assigned"), ("brokerage-staff", "not_assigned") })
        {
            provider.RoleBody = System.Text.Json.JsonSerializer.Serialize(new[] { new { name = roleName, clientRole = true, containerId = provider.ClientId } });
            using var response = await admin.GetAsync(rolePath);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var roleState = await response.Content.ReadFromJsonAsync<RoleStateResponse>();
            Assert.NotNull(roleState);
            Assert.Equal(expected, roleState.RoleState);
        }
        provider.RoleBody = "[]";
        Assert.Equal("not_assigned", (await admin.GetFromJsonAsync<RoleStateResponse>(rolePath))!.RoleState);
        provider.RoleBody = System.Text.Json.JsonSerializer.Serialize(new[] { new { name = "brokerage-staff-manager", clientRole = true, containerId = Guid.NewGuid() } });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await admin.GetAsync(rolePath)).StatusCode);
        provider.RoleBody = "{";
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await admin.GetAsync(rolePath)).StatusCode);
        provider.ClientBody = "[]";
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await admin.GetAsync(rolePath)).StatusCode);
        provider.ClientBody = System.Text.Json.JsonSerializer.Serialize(new[] { new { id = provider.ClientId, clientId = "other-api" } });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await admin.GetAsync(rolePath)).StatusCode);
        Assert.Equal(33, provider.Calls);
        Assert.False(await db.Database.SqlQuery<bool>(
            $"""SELECT "IsActive" AS "Value" FROM brokerage_partners WHERE "Id" = {brokerage}""").SingleAsync());
        Assert.False(await db.Database.SqlQuery<bool>(
            $"""SELECT "IsActive" AS "Value" FROM brokerage_staff WHERE "BrokerageId" = {brokerage} AND "UserId" = {target}""").SingleAsync());
        Assert.Equal(0, await db.AuditEvents.CountAsync(x => x.AggregateId == brokerage));
    }

    [Fact]
    public async Task InitialActivationRequiresExplicitCentralAuthorizationAndVerifiedTargetAndCannotReactivate()
    {
        var actor = Guid.NewGuid();
        var target = Guid.NewGuid();
        var brokerage = Guid.NewGuid();
        var cancelled = Guid.NewGuid();
        var subject = Guid.NewGuid().ToString("D");
        var actorSubject = $"central-registry-admin-{actor:D}";
        await using var db = new CharkhooneDbContext(
            new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(factory.ConnectionString).Options);
        db.Users.AddRange(
            new UserRow { Id = actor, OidcSubject = actorSubject, CreatedAtUtc = DateTimeOffset.UtcNow },
            new UserRow { Id = target, OidcSubject = subject, CreatedAtUtc = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        using var provider = new AccountStateFixture(subject)
        {
            Status = HttpStatusCode.OK,
            Body = System.Text.Json.JsonSerializer.Serialize(new { id = subject, enabled = true })
        };
        provider.ClientBody = System.Text.Json.JsonSerializer.Serialize(new[] { new { id = provider.ClientId, clientId = "charkhoone-api" } });
        provider.RoleBody = System.Text.Json.JsonSerializer.Serialize(new[] { new { name = "brokerage-staff-manager", clientRole = true, containerId = provider.ClientId } });
        using var enabled = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("CentralBrokerageRegistry:Enabled", "true");
            builder.UseSetting("CentralBrokerageRegistry:InitialActivationEnabled", "true");
            builder.UseSetting("BrokerageStaff:Enabled", "true");
            builder.UseSetting("KeycloakAdmin:BaseUrl", "https://identity.invalid/");
            builder.UseSetting("KeycloakAdmin:Realm", "fixture");
            builder.UseSetting("KeycloakAdmin:ClientId", "fixture-client");
            builder.UseSetting("KeycloakAdmin:ClientSecret", "fixture-only-not-a-real-credential");
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<IClaimsTransformation>(new ActivationFixtureRole(subject));
                services.AddHttpClient(nameof(KeycloakAdminUsersClient)).ConfigurePrimaryHttpMessageHandler(() => provider);
            });
        });
        using var admin = enabled.CreateClient();
        using var manager = enabled.CreateClient();
        using var anonymous = enabled.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Test-Subject", actorSubject);
        manager.DefaultRequestHeaders.Add("X-Test-Subject", subject);
        string Register(Guid id) => $"/api/v1/admin/brokerages/{id:D}";
        string Prepare(Guid id) => $"{Register(id)}/initial-manager/{target:D}";
        string Authorize(Guid id) => $"{Prepare(id)}/authorize-activation";
        string Confirm(Guid id) => $"/api/v1/brokerages/{id:D}/initial-activation/confirm";
        const string pendingPath="/api/v1/brokerages/initial-activation/pending";
        string Roster(Guid id) => $"/api/v1/brokerages/{id:D}/staff";

        foreach (var id in new[] { brokerage, cancelled })
        {
            Assert.Equal(HttpStatusCode.Created, (await admin.PutAsJsonAsync(Register(id), new { name = "Initial activation fixture" })).StatusCode);
            Assert.Equal(HttpStatusCode.Created, (await admin.PutAsync(Prepare(id), null)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.NotFound, (await manager.PostAsync(Confirm(brokerage), null)).StatusCode);
        Assert.Empty((await manager.GetFromJsonAsync<System.Text.Json.JsonElement>(pendingPath)).GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.Forbidden,(await admin.GetAsync(pendingPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,(await anonymous.GetAsync(pendingPath)).StatusCode);
        Assert.Equal(0, provider.Calls);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsync(Authorize(brokerage), null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync(Authorize(brokerage), null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync(Authorize(brokerage), null)).StatusCode);
        var pending=(await manager.GetFromJsonAsync<System.Text.Json.JsonElement>(pendingPath)).GetProperty("items");
        Assert.Equal(brokerage,Assert.Single(pending.EnumerateArray()).GetGuid());
        Assert.Equal(0,provider.Calls);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(Roster(brokerage))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync(Confirm(brokerage), null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsync(Confirm(brokerage), null)).StatusCode);

        provider.Body = System.Text.Json.JsonSerializer.Serialize(new { id = subject, enabled = false });
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsync(Confirm(brokerage), null)).StatusCode);
        provider.Body = System.Text.Json.JsonSerializer.Serialize(new { id = subject, enabled = true });
        provider.RoleBody = "[]";
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsync(Confirm(brokerage), null)).StatusCode);
        provider.RoleBody = System.Text.Json.JsonSerializer.Serialize(new[] { new { name = "brokerage-staff-manager", clientRole = true, containerId = provider.ClientId } });
        provider.Status = HttpStatusCode.ServiceUnavailable;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await manager.PostAsync(Confirm(brokerage), null)).StatusCode);
        provider.Status = HttpStatusCode.OK;

        Assert.Equal(HttpStatusCode.NoContent, (await manager.PostAsync(Confirm(brokerage), null)).StatusCode);
        Assert.Empty((await manager.GetFromJsonAsync<System.Text.Json.JsonElement>(pendingPath)).GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync(Roster(brokerage))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.PostAsync(Confirm(brokerage), null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"{Register(brokerage)}/suspend", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(Roster(brokerage))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync(Authorize(brokerage), null)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync(Authorize(cancelled), null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"{Register(cancelled)}/managers/{target:D}/revoke", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.PostAsync(Confirm(cancelled), null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync(Authorize(cancelled), null)).StatusCode);
        Assert.Equal("consumed", await db.Database.SqlQuery<string>(
            $"""SELECT "State" AS "Value" FROM brokerage_initial_activations WHERE "BrokerageId" = {brokerage}""").SingleAsync());
        Assert.Equal("cancelled", await db.Database.SqlQuery<string>(
            $"""SELECT "State" AS "Value" FROM brokerage_initial_activations WHERE "BrokerageId" = {cancelled}""").SingleAsync());
        Assert.Equal(1, await db.AuditEvents.CountAsync(x => x.AggregateId == brokerage && x.Action == "brokerage_initial_activation_authorized"));
        Assert.Equal(1, await db.AuditEvents.CountAsync(x => x.AggregateId == brokerage && x.Action == "brokerage_initial_activation_confirmed"));
        Assert.Equal(1, await db.AuditEvents.CountAsync(x => x.AggregateId == cancelled && x.Action == "brokerage_initial_activation_cancelled"));
    }

    private sealed class ActivationFixtureRole(string subject) : IClaimsTransformation
    {
        public async Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
        {
            principal = await new FixtureAdminRole().TransformAsync(principal);
            if (principal.Identity is ClaimsIdentity identity && principal.FindFirstValue("sub") == subject)
            {
                identity.AddClaim(new Claim("charkhoone_roles", "brokerage-staff-manager"));
                identity.AddClaim(new Claim("phone_number_verified", "true"));
                identity.AddClaim(new Claim("phone_number", "+10000000000"));
            }
            return principal;
        }
    }

    public sealed record AccountStateResponse(string AccountState);
    public sealed record RoleStateResponse(string RoleState);

    private sealed class AccountStateFixture(string subject) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public HttpStatusCode Status { get; set; }
        public string Body { get; set; } = "{}";
        public Guid ClientId { get; } = Guid.NewGuid();
        public string ClientBody { get; set; } = "[]";
        public string RoleBody { get; set; } = "[]";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Assert.Equal("identity.invalid", request.RequestUri!.Host);
            if (request.Method == HttpMethod.Post && request.RequestUri.AbsolutePath == "/realms/fixture/protocol/openid-connect/token")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"access_token":"synthetic-fixture-token"}""")
                });
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("synthetic-fixture-token", request.Headers.Authorization?.Parameter);
            if (request.RequestUri.AbsolutePath == "/admin/realms/fixture/clients")
            {
                Assert.Equal("?clientId=charkhoone-api", request.RequestUri.Query);
                return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(ClientBody) });
            }
            if (request.RequestUri.AbsolutePath == $"/admin/realms/fixture/users/{subject}/role-mappings/clients/{ClientId:D}/composite")
                return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(RoleBody) });
            Assert.Equal($"/admin/realms/fixture/users/{subject}", request.RequestUri.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(Body) });
        }
    }

    public sealed record MembershipEntry(Guid UserId, string? Role, bool IsActive);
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
            if (principal.Identity is ClaimsIdentity managerIdentity &&
                principal.FindFirstValue("sub")?.StartsWith("central-manager-fixture-", StringComparison.Ordinal) == true &&
                !principal.HasClaim("charkhoone_roles", "brokerage-staff-manager"))
                managerIdentity.AddClaim(new Claim("charkhoone_roles", "brokerage-staff-manager"));
            return Task.FromResult(principal);
        }
    }
}
