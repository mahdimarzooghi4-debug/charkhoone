using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Charkhoone.Api.Identity;
using Charkhoone.Application.IdentityMessaging;
using Charkhoone.Infrastructure.IdentityMessaging;
using Charkhoone.Infrastructure.Partners;
using Npgsql;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public sealed class InternalStaffRegistryIntegrationTests(CharkhooneApiFactory factory)
    : IClassFixture<CharkhooneApiFactory>, IAsyncLifetime
{
    public Task InitializeAsync() => factory.MigrateAsync();
    public Task DisposeAsync() => Task.CompletedTask;


    [Fact]
    public async Task CentralUserDirectoryReadsCustomerProfileByExactSubjectWithoutWritingIdentity()
    {
        await using var isolated = new IsolatedQueueDatabase(factory.ConnectionString);
        await isolated.Factory.MigrateAsync();
        var adminSubject = $"internal-staff-admin-{Guid.NewGuid():D}";
        var customerSubject = Guid.NewGuid();
        var issuerNamedSubject = Guid.NewGuid();
        var unrelatedSubject = Guid.NewGuid();
        var caseMismatchSubject = Guid.Parse("a" + Guid.NewGuid().ToString("D")[1..]);
        const string initialName = "نام ثبت‌شده مشتری";
        const string updatedName = "نام ویرایش‌شده مشتری";
        var accounts = new[]
        {
            new { id = customerSubject.ToString("D"), username = "same-mobile", firstName = (string?)null, lastName = (string?)null, enabled = true, emailVerified = false },
            new { id = issuerNamedSubject.ToString("D"), username = "issuer-name", firstName = (string?)"نام هویتی", lastName = (string?)"واقعی", enabled = true, emailVerified = false },
            new { id = unrelatedSubject.ToString("D"), username = "same-mobile", firstName = (string?)null, lastName = (string?)null, enabled = true, emailVerified = false },
            new { id = caseMismatchSubject.ToString("D"), username = "case-mismatch", firstName = (string?)null, lastName = (string?)null, enabled = true, emailVerified = false },
        };
        await using var db = new CharkhooneDbContext(
            new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(isolated.Factory.ConnectionString).Options);
        db.Users.AddRange(
            new UserRow { Id = Guid.NewGuid(), OidcSubject = adminSubject, CreatedAtUtc = DateTimeOffset.UtcNow },
            new UserRow { Id = unrelatedSubject, OidcSubject = Guid.NewGuid().ToString("D"), PreferredName = "نباید از شناسه داخلی خوانده شود", CreatedAtUtc = DateTimeOffset.UtcNow },
            new UserRow { Id = Guid.NewGuid(), OidcSubject = caseMismatchSubject.ToString("D").ToUpperInvariant(), PreferredName = "نباید با مقایسه غیر دقیق خوانده شود", CreatedAtUtc = DateTimeOffset.UtcNow },
            new UserRow { Id = Guid.NewGuid(), OidcSubject = issuerNamedSubject.ToString("D"), PreferredName = "نام نمایشی دیگر", CreatedAtUtc = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        using var provider = new ProfileDirectoryFixture(System.Text.Json.JsonSerializer.Serialize(accounts));
        using var host = isolated.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Authentication:Authority", "https://identity.invalid/realms/fixture");
            builder.UseSetting("Authentication:Audience", "charkhoone-api");
            builder.UseSetting("KeycloakAdmin:BaseUrl", "https://identity.invalid/");
            builder.UseSetting("KeycloakAdmin:Realm", "fixture");
            builder.UseSetting("KeycloakAdmin:ClientId", "fixture-client");
            builder.UseSetting("KeycloakAdmin:ClientSecret", "fixture-only-not-a-real-credential");
            builder.ConfigureServices(services =>
            {
                services.AddTransient<IClaimsTransformation, FixtureRole>();
                services.AddHttpClient(nameof(KeycloakAdminUsersClient)).ConfigurePrimaryHttpMessageHandler(() => provider);
            });
        });

        using var admin = host.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Test-Subject", adminSubject);
        using var customer = host.CreateClient();
        customer.DefaultRequestHeaders.Add("X-Test-Subject", customerSubject.ToString("D"));
        const string mobilePath = "/api/v1/mobile/account";
        const string directoryPath = "/api/v1/admin/users/directory";
        Assert.Equal(HttpStatusCode.NoContent, (await customer.PostAsync(mobilePath + "/activate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await customer.PutAsJsonAsync(mobilePath + "/name", new { preferredName = initialName })).StatusCode);
        var self = await customer.GetFromJsonAsync<System.Text.Json.JsonElement>(mobilePath);
        Assert.Equal(initialName, self.GetProperty("preferredName").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await customer.GetAsync(directoryPath)).StatusCode);
        Assert.Equal(0, provider.Calls);

        var response = await admin.GetAsync(directoryPath);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var directory = (await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("items")
            .EnumerateArray().ToDictionary(x => x.GetProperty("id").GetString()!, StringComparer.Ordinal);
        var account = directory[customerSubject.ToString("D")];
        Assert.Equal(initialName, account.GetProperty("profileName").GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, account.GetProperty("firstName").ValueKind);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, account.GetProperty("lastName").ValueKind);
        Assert.Equal("نام هویتی", directory[issuerNamedSubject.ToString("D")].GetProperty("firstName").GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, directory[issuerNamedSubject.ToString("D")].GetProperty("profileName").ValueKind);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, directory[unrelatedSubject.ToString("D")].GetProperty("profileName").ValueKind);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, directory[caseMismatchSubject.ToString("D")].GetProperty("profileName").ValueKind);
        Assert.All(directory.Values, row =>
        {
            Assert.False(row.TryGetProperty("preferredName", out _));
            Assert.False(row.TryGetProperty("avatarDataUrl", out _));
        });
        Assert.Equal(2, provider.Calls);

        Assert.Equal(HttpStatusCode.OK, (await customer.PutAsJsonAsync(mobilePath + "/name", new { preferredName = updatedName })).StatusCode);
        var current = (await admin.GetFromJsonAsync<System.Text.Json.JsonElement>(directoryPath)).GetProperty("items")
            .EnumerateArray().Single(x => x.GetProperty("id").GetString() == customerSubject.ToString("D"));
        Assert.Equal(updatedName, current.GetProperty("profileName").GetString());
        Assert.Equal(4, provider.Calls);

        // Legacy and scoped delegated projections must not be silently widened.
        var legacy = (await admin.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/v1/admin/users")).GetProperty("items");
        Assert.All(legacy.EnumerateArray(), row => Assert.False(row.TryGetProperty("profileName", out _)));
        Assert.Equal(6, provider.Calls);
    }

    [Fact]
    public async Task DirectoryCustomerLabelUsesExactExclusiveIssuerRoleAndDoesNotInferFromMobile()
    {
        await using var isolated = new IsolatedQueueDatabase(factory.ConnectionString);
        await isolated.Factory.MigrateAsync();
        var customer = Guid.NewGuid();
        var unknown = Guid.NewGuid();
        var mixed = Guid.NewGuid();
        var realmAdmin = Guid.NewGuid();
        var malformed = Guid.NewGuid();
        var verifiedAdmin = Guid.NewGuid();
        var moreCustomers = Enumerable.Range(0, 27).Select(_ => Guid.NewGuid()).ToArray();
        using var provider = new DirectoryRoleFixture(customer, unknown, mixed, realmAdmin, malformed, verifiedAdmin, moreCustomers);
        using var host = isolated.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Authentication:Authority", "https://identity.invalid/realms/fixture");
            builder.UseSetting("Authentication:Audience", "charkhoone-api");
            builder.UseSetting("KeycloakAdmin:BaseUrl", "https://identity.invalid/");
            builder.UseSetting("KeycloakAdmin:Realm", "fixture");
            builder.UseSetting("KeycloakAdmin:ClientId", "fixture-client");
            builder.UseSetting("KeycloakAdmin:ClientSecret", "fixture-only-not-a-real-credential");
            builder.UseSetting("CentralAccountProvisioning:DirectoryCustomerRoleDisplayEnabled", "true");
            builder.ConfigureServices(services =>
            {
                services.AddTransient<IClaimsTransformation, FixtureRole>();
                services.AddHttpClient(nameof(KeycloakAdminUsersClient)).ConfigurePrimaryHttpMessageHandler(() => provider);
            });
        });
        using var admin = host.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Test-Subject", $"internal-staff-admin-{Guid.NewGuid():D}");
        var response = await admin.GetAsync("/api/v1/admin/users/directory");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rows = (await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("items")
            .EnumerateArray().ToDictionary(x => x.GetProperty("id").GetString()!, StringComparer.Ordinal);
        Assert.True(rows[customer.ToString("D")].GetProperty("isCustomer").GetBoolean());
        foreach (var id in new[] { unknown, mixed, realmAdmin, malformed })
            Assert.False(rows[id.ToString("D")].GetProperty("isCustomer").GetBoolean());
        Assert.True(rows[verifiedAdmin.ToString("D")].GetProperty("isPlatformAdmin").GetBoolean());
        Assert.False(rows[verifiedAdmin.ToString("D")].GetProperty("isCustomer").GetBoolean());
        Assert.False(rows[realmAdmin.ToString("D")].GetProperty("isPlatformAdmin").GetBoolean());
        Assert.All(rows.Values, row => Assert.False(row.TryGetProperty("roles", out _)));
        // A bounded 33-account export must not drop verified customer labels at 26.
        var export = await admin.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/v1/admin/users/directory/export");
        var exportedRows = export.GetProperty("rows").EnumerateArray().ToArray();
        Assert.Equal(33, exportedRows.Length);
        Assert.Equal(28, exportedRows.Count(row => row[4].GetString() == "customer"));
        Assert.Single(exportedRows.Where(row => row[4].GetString() == "platform-admin"));
        Assert.All(exportedRows, row => Assert.StartsWith("••••", row[3].GetString()));
        Assert.Equal(HttpStatusCode.Conflict,
            (await admin.GetAsync("/api/v1/admin/users/directory/export?search=too-many")).StatusCode);
        // Legacy/delegated user directories must not expose role evidence.
        var legacy = (await admin.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/v1/admin/users")).GetProperty("items");
        Assert.All(legacy.EnumerateArray(), row => { Assert.False(row.TryGetProperty("isCustomer", out _)); Assert.False(row.TryGetProperty("isPlatformAdmin", out _)); });
    }

    private sealed class DirectoryRoleFixture(Guid customer, Guid unknown, Guid mixed, Guid realmAdmin, Guid malformed, Guid verifiedAdmin, Guid[] moreCustomers) : HttpMessageHandler
    {
        private readonly Guid client = Guid.NewGuid();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            object body;
            if (request.Method == HttpMethod.Post && path.EndsWith("/protocol/openid-connect/token", StringComparison.Ordinal))
                body = new { access_token = "synthetic-fixture-token" };
            else
            {
                Assert.Equal(HttpMethod.Get, request.Method);
                if (path == "/admin/realms/fixture/users")
                {
                    var all = new[] { customer, unknown, mixed, realmAdmin, malformed, verifiedAdmin };
                    if (request.RequestUri.Query.Contains("search=too-many", StringComparison.Ordinal))
                        all = Enumerable.Range(0, 101).Select(_ => Guid.NewGuid()).ToArray();
                    else if (request.RequestUri.Query.Contains("max=101", StringComparison.Ordinal))
                        all = all.Concat(moreCustomers).ToArray();
                    body = all.Select((id, i) => new { id = id.ToString("D"), username = $"0912{i:0000000}", enabled = true, emailVerified = false });
                }
                else if (path == "/admin/realms/fixture/clients")
                    body = new[] { new { clientId = "charkhoone-api", id = client.ToString("D") } };
                else
                {
                    var prefix = "/admin/realms/fixture/users/";
                    Assert.StartsWith(prefix, path);
                    var id = Guid.Parse(path[prefix.Length..].Split('/')[0]);
                    Assert.Contains(id, new[] { customer, unknown, mixed, realmAdmin, malformed, verifiedAdmin }.Concat(moreCustomers));
                    if (path.EndsWith($"/role-mappings/clients/{client:D}/composite", StringComparison.Ordinal))
                    {
                        if (id == unknown || id == verifiedAdmin) body = Array.Empty<object>();
                        else if (id == malformed) body = new[] { new { name = "customer", clientRole = true, containerId = Guid.NewGuid().ToString("D") } };
                        else if (id == mixed) body = new[] { "customer", "bank-staff" }.Select(name => new { name, clientRole = true, containerId = client.ToString("D") });
                        else body = new[] { new { name = "customer", clientRole = true, containerId = client.ToString("D") } };
                    }
                    else
                    {
                        Assert.EndsWith("/role-mappings/realm/composite", path);
                        body = id == realmAdmin || id == verifiedAdmin ? new[] { new { name = "platform-admin", clientRole = false, containerId = "fixture" } } : Array.Empty<object>();
                    }
                }
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = JsonContent.Create(body) });
        }
    }

    private sealed class ProfileDirectoryFixture(string accountJson) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            Assert.Equal("identity.invalid", request.RequestUri!.Host);
            if (request.Method == HttpMethod.Post && request.RequestUri.AbsolutePath == "/realms/fixture/protocol/openid-connect/token")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"access_token":"synthetic-fixture-token"}""") });
            // All provider requests other than acquiring the read token are GETs.
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("/admin/realms/fixture/users", request.RequestUri.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(accountJson) });
        }
    }

    [Fact]
    public async Task BindingAndStaffNominationAreExplicitRepeatSafeAndNeverGrantRoles()
    {
        var actor = Guid.NewGuid();
        var subject = Guid.NewGuid();
        var nomination = Guid.NewGuid();
        var actorSubject = $"internal-staff-admin-{actor:D}";
        await using var db = new CharkhooneDbContext(
            new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(factory.ConnectionString).Options);
        db.Users.Add(new UserRow { Id = actor, OidcSubject = actorSubject, CreatedAtUtc = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        using var provider = new IdentityFixture(subject);
        using var enabled = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("InternalStaffRegistry:IdentityBindingEnabled", "true");
            builder.UseSetting("InternalStaffRegistry:NominationsEnabled", "true");
            builder.UseSetting("Authentication:Authority", "https://identity.invalid/realms/fixture");
            builder.UseSetting("Authentication:Audience", "charkhoone-api");
            builder.UseSetting("KeycloakAdmin:BaseUrl", "https://identity.invalid/");
            builder.UseSetting("KeycloakAdmin:Realm", "fixture");
            builder.UseSetting("KeycloakAdmin:ClientId", "fixture-client");
            builder.UseSetting("KeycloakAdmin:ClientSecret", "fixture-only-not-a-real-credential");
            builder.ConfigureServices(services =>
            {
                services.AddTransient<IClaimsTransformation, FixtureRole>();
                services.AddHttpClient(nameof(KeycloakAdminUsersClient)).ConfigurePrimaryHttpMessageHandler(() => provider);
            });
        });
        using var disabled = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddTransient<IClaimsTransformation, FixtureRole>()));
        using var admin = enabled.CreateClient();
        using var ordinary = enabled.CreateClient();
        using var off = disabled.CreateClient();
        using var unmapped = enabled.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Test-Subject", actorSubject);
        ordinary.DefaultRequestHeaders.Add("X-Test-Subject", subject.ToString("D"));
        off.DefaultRequestHeaders.Add("X-Test-Subject", actorSubject);
        unmapped.DefaultRequestHeaders.Add("X-Test-Subject", $"internal-staff-admin-{Guid.NewGuid():D}");
        var binding = $"/api/v1/admin/users/{subject:D}/internal-identity";
        var staff = "/api/v1/admin/internal-staff/nomination";
        var path = $"{staff}/{nomination:D}";

        Assert.Equal(HttpStatusCode.Forbidden, (await ordinary.PutAsync(binding, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await unmapped.PutAsync(binding, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await off.PutAsync(binding, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(binding)).StatusCode);
        Assert.Equal(0, provider.Calls);
        provider.Status = HttpStatusCode.NotFound;
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsync(binding, null)).StatusCode);
        provider.Status = HttpStatusCode.OK;
        provider.Enabled = false;
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsync(binding, null)).StatusCode);
        provider.Status = HttpStatusCode.ServiceUnavailable;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await admin.PutAsync(binding, null)).StatusCode);
        Assert.Equal(0, await db.Users.CountAsync(x => x.OidcSubject == subject.ToString("D")));
        provider.Status = HttpStatusCode.OK;
        provider.Enabled = true;
        var attempts = await Task.WhenAll(admin.PutAsync(binding, null), admin.PutAsync(binding, null));
        Assert.All(attempts, x => Assert.Equal(HttpStatusCode.OK, x.StatusCode));
        var first = await attempts[0].Content.ReadFromJsonAsync<Binding>();
        var second = await attempts[1].Content.ReadFromJsonAsync<Binding>();
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(first.UserId, second.UserId);
        Assert.Equal(first.UserId, (await admin.GetFromJsonAsync<Binding>(binding))!.UserId);
        Assert.Equal(1, await db.Users.CountAsync(x => x.OidcSubject == subject.ToString("D")));
        Assert.Equal(1, await db.AuditEvents.CountAsync(x => x.AggregateId == first.UserId && x.Action == "internal_identity_bound"));

        var input = new { userId = first.UserId };
        Assert.Equal(HttpStatusCode.Forbidden, (await ordinary.PutAsJsonAsync(path, input)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await off.PutAsJsonAsync(path, input)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(path, new { userId = actor })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(path, new { userId = first.UserId, role = "platform-admin" })).StatusCode);
        var nominations = await Task.WhenAll(admin.PutAsJsonAsync(path, input), admin.PutAsJsonAsync(path, input));
        Assert.Single(nominations, x => x.StatusCode == HttpStatusCode.Created);
        Assert.Single(nominations, x => x.StatusCode == HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync($"{staff}/{Guid.NewGuid():D}", input)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ordinary.GetAsync(staff)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(staff)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync($"{staff}?pageSize=101")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"{path}/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"{path}/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(path, input)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await admin.PutAsJsonAsync($"{staff}/{Guid.NewGuid():D}", input)).StatusCode);
        Assert.Equal(1, await db.AuditEvents.CountAsync(x => x.AggregateId == nomination && x.Action == "internal_staff_nominated"));
        Assert.Equal(1, await db.AuditEvents.CountAsync(x => x.AggregateId == nomination && x.Action == "internal_staff_nomination_cancelled"));
        Assert.Equal(0, await db.Database.SqlQuery<int>(
            $"""SELECT count(*)::int AS "Value" FROM brokerage_staff WHERE "UserId" = {first.UserId}""").SingleAsync());
    }

    [Fact]
    public async Task DirectoryPermissionsAreExplicitReadOnlyAndRevocable()
    {
        var adminId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var nominee = Guid.NewGuid();
        var bank = Guid.NewGuid();
        var adminSubject = $"internal-staff-admin-{adminId:D}";
        var staffSubject = $"staff-permissions-{staffId:D}";
        await using var db = new CharkhooneDbContext(
            new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(factory.ConnectionString).Options);
        db.Users.AddRange(
            new UserRow { Id = adminId, OidcSubject = adminSubject, CreatedAtUtc = DateTimeOffset.UtcNow },
            new UserRow { Id = staffId, OidcSubject = staffSubject, CreatedAtUtc = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""INSERT INTO central_bank_directory ("Id", "BankId", "Name") VALUES ({bank}, {$"fixture-{bank:D}"}, 'Directory fixture')""");
        using var enabled = factory.WithWebHostBuilder(builder =>
        {
            foreach (var flag in new[] { "NominationsEnabled", "DirectoryPermissionsEnabled", "DirectoryRuntimeEnabled" })
                builder.UseSetting($"InternalStaffRegistry:{flag}", "true");
            builder.UseSetting("CentralPartnerDirectory:BanksEnabled", "true");
            builder.UseSetting("CentralPartnerDirectory:OrganizationsEnabled", "true");
            builder.UseSetting("CentralBrokerageRegistry:Enabled", "true");
            builder.ConfigureServices(services => services.AddTransient<IClaimsTransformation, FixtureRole>());
        });
        using var disabled = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("InternalStaffRegistry:NominationsEnabled", "true");
            builder.UseSetting("InternalStaffRegistry:DirectoryPermissionsEnabled", "true");
            builder.UseSetting("CentralPartnerDirectory:BanksEnabled", "true");
            builder.ConfigureServices(services => services.AddTransient<IClaimsTransformation, FixtureRole>());
        });
        using var admin = enabled.CreateClient();
        using var staff = enabled.CreateClient();
        using var unverified = enabled.CreateClient();
        using var off = disabled.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Test-Subject", adminSubject);
        foreach (var client in new[] { staff, off, unverified })
            client.DefaultRequestHeaders.Add("X-Test-Subject", staffSubject);
        foreach (var client in new[] { staff, off })
        {
            client.DefaultRequestHeaders.Add("X-Test-Phone", "+10000000000");
            client.DefaultRequestHeaders.Add("X-Test-Phone-Verified", "true");
        }
        var nomination = $"/api/v1/admin/internal-staff/nomination/{nominee:D}";
        var grant = nomination + "/directory-permissions";
        var banks = "/api/v1/internal-staff/directories/banks";
        var orgs = "/api/v1/internal-staff/directories/organizations";
        var brokers = "/api/v1/internal-staff/directories/brokerages";
        var access = "/api/v1/internal-staff/directories/access";
        var panelAccess = "/api/v1/internal-staff/directories/panel-access";
        var permission = new { canReadBanks = true, canReadOrganizations = false, canReadBrokerages = false };

        Assert.Equal(HttpStatusCode.Created, (await admin.PutAsJsonAsync(nomination, new { userId = staffId })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(banks)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(panelAccess)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await unverified.GetAsync(panelAccess)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await off.GetAsync(panelAccess)).StatusCode);
        Assert.Equal("admin", (await admin.GetFromJsonAsync<PanelAccess>(panelAccess))!.Mode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(access)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await unverified.GetAsync(access)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await off.GetAsync(access)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PutAsJsonAsync(grant, permission)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(grant, new { canReadBanks = true })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(grant, new { canReadBanks = true, canReadOrganizations = false, canReadBrokerages = false, canPay = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(grant, permission)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(grant, permission)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(grant, new { canReadBanks = true, canReadOrganizations = true, canReadBrokerages = false })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(grant)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync(banks)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await staff.GetAsync(banks + "?pageSize=101")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(orgs)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(brokers)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await unverified.GetAsync(banks)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await off.GetAsync(banks)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync("/api/v1/admin/banks")).StatusCode);
        Assert.Equal(new EffectiveDirectoryAccess(true, false, false), await staff.GetFromJsonAsync<EffectiveDirectoryAccess>(access));
        Assert.Equal(new PanelAccess("staff", new EffectiveDirectoryAccess(true, false, false)),
            await staff.GetFromJsonAsync<PanelAccess>(panelAccess));
        using var bankDisabled = factory.WithWebHostBuilder(builder =>
        {
            foreach (var flag in new[] { "NominationsEnabled", "DirectoryPermissionsEnabled", "DirectoryRuntimeEnabled" })
                builder.UseSetting($"InternalStaffRegistry:{flag}", "true");
            builder.UseSetting("CentralPartnerDirectory:BanksEnabled", "false");
            builder.UseSetting("CentralPartnerDirectory:OrganizationsEnabled", "true");
            builder.ConfigureServices(services => services.AddTransient<IClaimsTransformation, FixtureRole>());
        });
        using var filtered = bankDisabled.CreateClient();
        filtered.DefaultRequestHeaders.Add("X-Test-Subject", staffSubject);
        filtered.DefaultRequestHeaders.Add("X-Test-Phone", "+10000000000");
        filtered.DefaultRequestHeaders.Add("X-Test-Phone-Verified", "true");
        Assert.Equal(HttpStatusCode.NotFound, (await filtered.GetAsync(access)).StatusCode);
        var increase = new { expectedRevision = 1L, canReadBanks = true, canReadOrganizations = true, canReadBrokerages = false };
        var reduce = new { expectedRevision = 2L, canReadBanks = false, canReadOrganizations = true, canReadBrokerages = false };
        var clear = new { expectedRevision = 1L, canReadBanks = false, canReadOrganizations = false, canReadBrokerages = false };
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PostAsJsonAsync(grant + "/change", increase)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(grant + "/change", clear)).StatusCode);
        var concurrent = await Task.WhenAll(admin.PostAsJsonAsync(grant + "/change", increase),
            admin.PostAsJsonAsync(grant + "/change", increase));
        Assert.All(concurrent, x => Assert.Equal(HttpStatusCode.NoContent, x.StatusCode));
        Assert.Equal(2L, (await admin.GetFromJsonAsync<GrantRevision>(grant))!.Revision);
        Assert.Equal(new EffectiveDirectoryAccess(true, true, false), await staff.GetFromJsonAsync<EffectiveDirectoryAccess>(access));
        Assert.Equal(new EffectiveDirectoryAccess(false, true, false), await filtered.GetFromJsonAsync<EffectiveDirectoryAccess>(access));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(grant, permission)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(grant, new
        {
            canReadBanks = true, canReadOrganizations = true, canReadBrokerages = false
        })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(grant + "/change", new
        {
            expectedRevision = 2L, canReadBanks = true, canReadOrganizations = true, canReadBrokerages = false
        })).StatusCode);
        Assert.Equal(2L, (await admin.GetFromJsonAsync<GrantRevision>(grant))!.Revision);
        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync(orgs)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync(banks)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(grant + "/change", reduce)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(banks)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync(orgs)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(grant + "/change", increase)).StatusCode);
        Assert.Equal(3L, (await admin.GetFromJsonAsync<GrantRevision>(grant))!.Revision);
        Assert.Equal(new EffectiveDirectoryAccess(false, true, false), await staff.GetFromJsonAsync<EffectiveDirectoryAccess>(access));
        Assert.Equal(new PanelAccess("staff", new EffectiveDirectoryAccess(false, true, false)),
            await staff.GetFromJsonAsync<PanelAccess>(panelAccess));
        Assert.Equal(2, await db.Database.SqlQuery<int>(
            $"""SELECT count(*)::int AS "Value" FROM internal_staff_directory_permission_changes WHERE "NominationId" = {nominee}""").SingleAsync());
        Assert.Equal(2, await db.AuditEvents.CountAsync(x => x.AggregateId == nominee && x.Action == "internal_directory_permission_changed"));
        Assert.Equal(1, await db.Database.SqlQuery<int>(
            $"""
            SELECT count(*)::int AS "Value" FROM internal_staff_directory_permission_changes
            WHERE "NominationId" = {nominee} AND "Revision" = 2 AND "ChangedBy" = {adminId}
              AND "OldCanReadBanks" AND NOT "OldCanReadOrganizations" AND NOT "OldCanReadBrokerages"
              AND "NewCanReadBanks" AND "NewCanReadOrganizations" AND NOT "NewCanReadBrokerages"
            """).SingleAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync(grant + "/revoke", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(orgs)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(access)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(panelAccess)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(grant + "/change", reduce)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync(grant + "/revoke", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(banks)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(grant, permission)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync(nomination + "/cancel", null)).StatusCode);
        var second = $"/api/v1/admin/internal-staff/nomination/{Guid.NewGuid():D}";
        Assert.Equal(HttpStatusCode.Created, (await admin.PutAsJsonAsync(second, new { userId = staffId })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(second + "/directory-permissions", permission)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync(banks)).StatusCode);
        Assert.Equal(new EffectiveDirectoryAccess(true, false, false), await staff.GetFromJsonAsync<EffectiveDirectoryAccess>(access));
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync(second + "/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(access)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(banks)).StatusCode);
        Assert.Equal(1, await db.AuditEvents.CountAsync(x => x.AggregateId == nominee && x.Action == "internal_directory_permission_authorized"));
        Assert.Equal(1, await db.AuditEvents.CountAsync(x => x.AggregateId == nominee && x.Action == "internal_directory_permission_revoked"));
    }

    [Fact]
    public async Task OperationPermissionsAreIndependentVersionedAndNeverGrantPilotMutation()
    {
        await using var isolated = new IsolatedQueueDatabase(factory.ConnectionString);
        var isolatedFactory = isolated.Factory;
        await isolatedFactory.MigrateAsync();
        var adminId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var nominationId = Guid.NewGuid();
        var adminSubject = $"internal-staff-admin-{adminId:D}";
        var staffSubject = $"staff-operation-{staffId:D}";
        await using var db = new CharkhooneDbContext(
            new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(isolatedFactory.ConnectionString).Options);
        db.Users.AddRange(
            new UserRow { Id = adminId, OidcSubject = adminSubject, CreatedAtUtc = DateTimeOffset.UtcNow },
            new UserRow { Id = staffId, OidcSubject = staffSubject, CreatedAtUtc = DateTimeOffset.UtcNow });
        var applicationId = Guid.NewGuid();
        db.CreditApplications.Add(new CreditApplicationRow
        {
            Id = applicationId, ApplicantUserId = staffId,
            Status = Charkhoone.Domain.CreditApplications.CreditApplicationStatus.IdentityPending,
            CreatedAtUtc = DateTimeOffset.UtcNow, UpdatedAtUtc = DateTimeOffset.UtcNow
        });
        db.AuditEvents.Add(new AuditEventRow
        {
            Id = Guid.NewGuid(), AggregateType = "CreditApplication", AggregateId = applicationId,
            ActorId = "fixture-actor", Action = "fixture-case-event", Reason = "internal-audit-reason", OccurredAtUtc = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
        using var enabled = isolatedFactory.WithWebHostBuilder(builder =>
        {
            foreach (var flag in new[] { "NominationsEnabled", "OperationPermissionsEnabled", "OperationRuntimeEnabled" })
                builder.UseSetting($"InternalStaffRegistry:{flag}", "true");
            builder.UseSetting("PilotOperations:Enabled", "true");
            builder.UseSetting("PilotOperations:AllowedSubjects:0", adminSubject);
            builder.ConfigureServices(services => services.AddTransient<IClaimsTransformation, FixtureRole>());
        });
        using var disabled = isolatedFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("InternalStaffRegistry:NominationsEnabled", "true");
            builder.UseSetting("InternalStaffRegistry:OperationPermissionsEnabled", "true");
            builder.UseSetting("InternalStaffRegistry:OperationRuntimeEnabled", "false");
            builder.UseSetting("PilotOperations:Enabled", "true");
            builder.UseSetting("PilotOperations:AllowedSubjects:0", adminSubject);
            builder.ConfigureServices(services => services.AddTransient<IClaimsTransformation, FixtureRole>());
        });
        using var admin = enabled.CreateClient();
        using var staff = enabled.CreateClient();
        using var unverified = enabled.CreateClient();
        using var off = disabled.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Test-Subject", adminSubject);
        foreach (var client in new[] { staff, unverified, off })
            client.DefaultRequestHeaders.Add("X-Test-Subject", staffSubject);
        foreach (var client in new[] { staff, off })
        {
            client.DefaultRequestHeaders.Add("X-Test-Phone", "+10000000000");
            client.DefaultRequestHeaders.Add("X-Test-Phone-Verified", "true");
        }
        var nomination = $"/api/v1/admin/internal-staff/nomination/{nominationId:D}";
        var operations = nomination + "/operation-permissions";
        var cases = "/api/v1/internal-staff/operations/cases?page=1&pageSize=1";
        var payments = "/api/v1/internal-staff/operations/payments?page=1&pageSize=1";
        var grantCase = new { expectedRevision = 0L, allowed = true };
        var panel = "/api/v1/internal-staff/directories/panel-access";
        var detail = $"/api/v1/internal-staff/operations/cases/{applicationId:D}";
        Assert.Equal(HttpStatusCode.Created, (await admin.PutAsJsonAsync(nomination, new { userId = staffId })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(cases)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PutAsJsonAsync(operations + "/cases.queue.read", grantCase)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(operations + "/cases.reconcile", grantCase)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(operations + "/cases.queue.read", new { allowed = true })).StatusCode);
        var concurrent = await Task.WhenAll(admin.PutAsJsonAsync(operations + "/cases.queue.read", grantCase),
            admin.PutAsJsonAsync(operations + "/cases.queue.read", grantCase));
        Assert.All(concurrent, x => Assert.Equal(HttpStatusCode.NoContent, x.StatusCode));
        Assert.Equal(new QueueAccess(true, false), (await staff.GetFromJsonAsync<QueuePanelAccess>(panel))!.Operations);
        Assert.Equal(HttpStatusCode.NotFound, (await off.GetAsync(panel)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync(cases)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(detail)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(payments)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await unverified.GetAsync(cases)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await off.GetAsync(cases)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync("/api/v1/pilot/cases")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PostAsJsonAsync($"/api/v1/pilot/cases/{Guid.NewGuid():D}/reconcile",
            new { operation = "Identity", reason = "not authorized" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(operations + "/payments.queue.read", grantCase)).StatusCode);
        using (var paymentResponse = await staff.GetAsync(payments))
        {
            Assert.True(paymentResponse.StatusCode == HttpStatusCode.OK,
                $"Expected staff payment queue HTTP 200, got {(int)paymentResponse.StatusCode}: {await paymentResponse.Content.ReadAsStringAsync()}");
        }
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(operations + "/cases.queue.read",
            new { expectedRevision = 1L, allowed = false })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(cases)).StatusCode);
        Assert.Equal(new QueueAccess(false, true), (await staff.GetFromJsonAsync<QueuePanelAccess>(panel))!.Operations);
        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync(payments)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(operations + "/cases.detail.read", grantCase)).StatusCode);
        using (var doc = System.Text.Json.JsonDocument.Parse(await staff.GetStringAsync(detail)))
        {
            Assert.Equal(applicationId, doc.RootElement.GetProperty("creditApplicationId").GetGuid());
            Assert.Equal(0, doc.RootElement.GetProperty("recentAuditEvents").GetArrayLength());
        }
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(cases)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await unverified.GetAsync(detail)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await off.GetAsync(detail)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync($"/api/v1/internal-staff/operations/cases/{Guid.NewGuid():D}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync($"/api/v1/pilot/cases/{applicationId:D}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PostAsJsonAsync($"/api/v1/pilot/cases/{applicationId:D}/reconcile", new { operation = "Identity", reason = "blocked" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(operations + "/cases.detail.read",
            new { expectedRevision = 1L, allowed = false })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(detail)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(operations + "/cases.queue.read", grantCase)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(operations + "/cases.queue.read",
            new { expectedRevision = 2L, allowed = true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync(cases)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(operations)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync(operations)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync(nomination + "/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(panel)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(cases)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(payments)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsJsonAsync(operations + "/cases.queue.read",
            new { expectedRevision = 3L, allowed = false })).StatusCode);
        Assert.Equal(6, await db.Database.SqlQuery<int>(
            $"""SELECT count(*)::int AS "Value" FROM internal_staff_operation_revisions WHERE "NominationId" = {nominationId}""").SingleAsync());
        Assert.Equal(6, await db.AuditEvents.CountAsync(x => x.AggregateId == nominationId &&
            x.AggregateType == "InternalStaffOperationPermission"));
    }

    [Fact]
    public async Task PaymentDetailReadIsIndependentRedactedRevocableAndFeatureGated()
    {
        await using var isolated=new IsolatedQueueDatabase(factory.ConnectionString);
        var host=isolated.Factory;await host.MigrateAsync();
        var adminId=Guid.NewGuid();var staffId=Guid.NewGuid();var queueStaffId=Guid.NewGuid();var outsiderId=Guid.NewGuid();
        var owner=Guid.NewGuid();var tenant=Guid.NewGuid();var nomination=Guid.NewGuid();var queueNomination=Guid.NewGuid();
        var adminSubject=$"internal-staff-admin-{adminId:D}";var staffSubject=$"detail-staff-{staffId:D}";
        var queueSubject=$"queue-staff-{queueStaffId:D}";var outsiderSubject=$"outside-{outsiderId:D}";
        var application=Guid.NewGuid();var contract=Guid.NewGuid();var obligation=Guid.NewGuid();var payment=Guid.NewGuid();var external=Guid.NewGuid();
        var now=DateTimeOffset.UtcNow;
        await using var db=new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(host.ConnectionString).Options);
        db.Users.AddRange(new[]{(adminId,adminSubject),(staffId,staffSubject),(queueStaffId,queueSubject),(outsiderId,outsiderSubject),(owner,"owner-"+owner),(tenant,"tenant-"+tenant)}
            .Select(u=>new UserRow{Id=u.Item1,OidcSubject=u.Item2,CreatedAtUtc=now,PreferredName=u.Item1==staffId?"کارمند نمونه":null}));
        db.CreditApplications.Add(new CreditApplicationRow{Id=application,ApplicantUserId=tenant,
            Status=Charkhoone.Domain.CreditApplications.CreditApplicationStatus.ApprovedFunded,CreatedAtUtc=now,UpdatedAtUtc=now});
        db.LeaseContracts.Add(new LeaseContractRow{Id=contract,TenantUserId=tenant,OwnerUserId=owner,PropertyId=Guid.NewGuid(),CreditApplicationId=application,
            Status=Charkhoone.Domain.Contracts.LeaseContractStatus.Active,CreatedAtUtc=now,UpdatedAtUtc=now});
        db.MonthlyObligations.Add(new MonthlyObligationRow{Id=obligation,ContractId=contract,ContractMonthNumber=3,DueAtUtc=now.AddDays(1),
            Status=Charkhoone.Domain.Payments.MonthlyObligationStatus.Open,CreatedAtUtc=now,UpdatedAtUtc=now});
        db.PaymentInstructions.Add(new PaymentInstructionRow{Id=payment,ObligationId=obligation,DueAtUtc=now.AddDays(1),
            BeneficiaryId="private-fixture-beneficiary",AmountRial=1234567890123456.78m,IdempotencyKey="detail-payment-"+payment,
            Status=Charkhoone.Domain.Payments.PaymentInstructionStatus.ReconciliationRequired,CreatedAtUtc=now,UpdatedAtUtc=now});
        db.MonthlyObligationComponents.Add(new MonthlyObligationComponentRow{PaymentInstructionId=payment,MonthlyObligationId=obligation,
            Kind=Charkhoone.Domain.Payments.MonthlyObligationComponentKind.OwnerPayment});
        db.ExternalTransactions.Add(new ExternalTransactionRow{Id=external,Provider="private-fixture-provider",OperationType="payment_reconciliation",
            AggregateType="PaymentInstruction",AggregateId=payment,Status=Charkhoone.Domain.Payments.ExternalTransactionStatus.Unknown,
            AmountRial=1234567890123456.78m,Currency="IRR",IdempotencyKey="detail-external-"+payment,
            ExternalReference="private-fixture-reference",ReasonCode="private-fixture-reason",CreatedAtUtc=now,UpdatedAtUtc=now});
        await db.SaveChangesAsync();
        void Configure(IWebHostBuilder builder,bool detail){
            foreach(var flag in new[]{"NominationsEnabled","OperationPermissionsEnabled","OperationRuntimeEnabled"})
                builder.UseSetting($"InternalStaffRegistry:{flag}","true");
            builder.UseSetting("InternalStaffRegistry:PaymentDetailPermissionsEnabled",detail?"true":"false");
            builder.UseSetting("InternalStaffRegistry:PaymentDetailRuntimeEnabled",detail?"true":"false");
            builder.UseSetting("PilotOperations:Enabled","true");builder.UseSetting("PilotOperations:AllowedSubjects:0",adminSubject);
            builder.ConfigureServices(services=>services.AddTransient<IClaimsTransformation,FixtureRole>());
        }
        using var enabled=host.WithWebHostBuilder(b=>Configure(b,true));
        using var disabled=host.WithWebHostBuilder(b=>Configure(b,false));
        HttpClient Client(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> f,string subject,bool verified=true){
            var c=f.CreateClient();c.DefaultRequestHeaders.Add("X-Test-Subject",subject);
            if(verified){c.DefaultRequestHeaders.Add("X-Test-Phone","+10000000000");c.DefaultRequestHeaders.Add("X-Test-Phone-Verified","true");}
            return c;
        }
        using var admin=Client(enabled,adminSubject);using var staff=Client(enabled,staffSubject);
        using var queueStaff=Client(enabled,queueSubject);using var outsider=Client(enabled,outsiderSubject);
        using var unverified=Client(enabled,staffSubject,false);using var off=Client(disabled,staffSubject);using var disabledAdmin=Client(disabled,adminSubject);
        var nominationPath=$"/api/v1/admin/internal-staff/nomination/{nomination:D}";
        var queueNominationPath=$"/api/v1/admin/internal-staff/nomination/{queueNomination:D}";
        var permission=nominationPath+"/operation-permissions/payments.detail.read";
        var paymentPath=$"/api/v1/internal-staff/operations/payments/{payment:D}";
        var queuePath="/api/v1/internal-staff/operations/payments";
        var panel="/api/v1/internal-staff/directories/panel-access";
        var grant=new{expectedRevision=0L,allowed=true};
        Assert.Equal(HttpStatusCode.Created,(await admin.PutAsJsonAsync(nominationPath,new{userId=staffId})).StatusCode);
        Assert.Equal(HttpStatusCode.Created,(await admin.PutAsJsonAsync(queueNominationPath,new{userId=queueStaffId})).StatusCode);
        using(var roster=System.Text.Json.JsonDocument.Parse(await admin.GetStringAsync("/api/v1/admin/internal-staff/nomination"))){
            var named=roster.RootElement.GetProperty("items").EnumerateArray().Single(x=>x.GetProperty("id").GetGuid()==nomination);
            Assert.Equal("کارمند نمونه",named.GetProperty("displayName").GetString());
            Assert.False(named.TryGetProperty("subject",out _));
        }
        Assert.Equal(HttpStatusCode.NoContent,(await admin.PutAsJsonAsync(queueNominationPath+"/operation-permissions/payments.queue.read",grant)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await queueStaff.GetAsync(paymentPath)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await queueStaff.GetAsync(queuePath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await staff.GetAsync(paymentPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await staff.PutAsJsonAsync(permission,grant)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await disabledAdmin.PutAsJsonAsync(permission,grant)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await admin.PutAsJsonAsync(permission,grant)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await off.GetAsync(paymentPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await outsider.GetAsync(paymentPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await unverified.GetAsync(paymentPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await staff.GetAsync(queuePath)).StatusCode);
        using(var context=System.Text.Json.JsonDocument.Parse(await staff.GetStringAsync(panel))){
            Assert.Equal("staff",context.RootElement.GetProperty("mode").GetString());
            Assert.True(context.RootElement.GetProperty("operations").GetProperty("canReadPaymentDetail").GetBoolean());
            Assert.False(context.RootElement.GetProperty("operations").GetProperty("canReadPaymentQueue").GetBoolean());
        }
        using(var response=await staff.GetAsync(paymentPath)){
            Assert.Equal(HttpStatusCode.OK,response.StatusCode);Assert.True(response.Headers.CacheControl!.NoStore);
            var raw=await response.Content.ReadAsStringAsync();Assert.DoesNotContain("private-fixture",raw);
            Assert.DoesNotContain(contract.ToString("D"),raw);Assert.DoesNotContain(application.ToString("D"),raw);Assert.DoesNotContain(external.ToString("D"),raw);
            using var detail=System.Text.Json.JsonDocument.Parse(raw);var d=detail.RootElement;
            Assert.Equal(payment,d.GetProperty("paymentInstructionId").GetGuid());Assert.Equal("1234567890123456.78",d.GetProperty("amountRial").GetString());
            Assert.Equal("ReconciliationRequired",d.GetProperty("paymentStatus").GetString());Assert.Equal("Unknown",d.GetProperty("externalTransactionStatus").GetString());
            Assert.True(d.GetProperty("hasExternalReference").GetBoolean());Assert.True(d.GetProperty("hasReason").GetBoolean());
            Assert.False(d.TryGetProperty("externalReference",out _));Assert.False(d.TryGetProperty("beneficiaryId",out _));Assert.False(d.TryGetProperty("provider",out _));
        }
        Assert.Equal(HttpStatusCode.NotFound,(await staff.GetAsync(queuePath+"/"+Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await staff.GetAsync($"/api/v1/pilot/payments/{payment:D}")).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed,(await staff.PostAsync(paymentPath,null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await admin.PutAsJsonAsync(permission,new{expectedRevision=1L,allowed=false})).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await staff.GetAsync(paymentPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await staff.GetAsync(panel)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await admin.PutAsJsonAsync(permission,grant)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await admin.PutAsJsonAsync(permission,new{expectedRevision=2L,allowed=true})).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await staff.GetAsync(paymentPath)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await admin.PostAsync(nominationPath+"/cancel",null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await staff.GetAsync(paymentPath)).StatusCode);
        Assert.Equal(Charkhoone.Domain.Payments.PaymentInstructionStatus.ReconciliationRequired,
            (await db.PaymentInstructions.AsNoTracking().SingleAsync(p=>p.Id==payment)).Status);
    }

    public sealed record QueueAccess(bool CanReadCaseQueue, bool CanReadPaymentQueue);
    public sealed record QueuePanelAccess(string Mode, QueueAccess Operations);
    [Fact]
    public async Task UserDirectoryReadGrantIsIndependentAndCannotMutateAccounts()
    {
        var adminId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var nominationId = Guid.NewGuid();
        var adminSubject = $"internal-staff-admin-{adminId:D}";
        var staffSubject = $"staff-user-directory-{staffId:D}";
        await using var db = new CharkhooneDbContext(
            new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(factory.ConnectionString).Options);
        db.Users.AddRange(
            new UserRow { Id = adminId, OidcSubject = adminSubject, CreatedAtUtc = DateTimeOffset.UtcNow },
            new UserRow { Id = staffId, OidcSubject = staffSubject, CreatedAtUtc = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        using var provider = new DirectorySearchFixture();
        using var enabled = factory.WithWebHostBuilder(builder =>
        {
            foreach (var flag in new[] { "NominationsEnabled", "OperationPermissionsEnabled", "UserDirectoryRuntimeEnabled" })
                builder.UseSetting($"InternalStaffRegistry:{flag}", "true");
            builder.UseSetting("Authentication:Authority", "https://identity.invalid/realms/fixture");
            builder.UseSetting("Authentication:Audience", "charkhoone-api");
            builder.UseSetting("KeycloakAdmin:BaseUrl", "https://identity.invalid/");
            builder.UseSetting("KeycloakAdmin:Realm", "fixture");
            builder.UseSetting("KeycloakAdmin:ClientId", "fixture-client");
            builder.UseSetting("KeycloakAdmin:ClientSecret", "fixture-only-not-a-real-credential");
            builder.ConfigureServices(services =>
            {
                services.AddTransient<IClaimsTransformation, FixtureRole>();
                services.AddHttpClient(nameof(KeycloakAdminUsersClient)).ConfigurePrimaryHttpMessageHandler(() => provider);
            });
        });
        using var admin = enabled.CreateClient();
        using var staff = enabled.CreateClient();
        using var unverified = enabled.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Test-Subject", adminSubject);
        staff.DefaultRequestHeaders.Add("X-Test-Subject", staffSubject);
        staff.DefaultRequestHeaders.Add("X-Test-Phone", "+10000000000");
        staff.DefaultRequestHeaders.Add("X-Test-Phone-Verified", "true");
        unverified.DefaultRequestHeaders.Add("X-Test-Subject", staffSubject);
        var nomination = $"/api/v1/admin/internal-staff/nomination/{nominationId:D}";
        var grant = nomination + "/operation-permissions/users.directory.read";
        var list = "/api/v1/internal-staff/operations/users?search=fixture&page=1&pageSize=25";
        var panel = "/api/v1/internal-staff/directories/panel-access";
        Assert.Equal(HttpStatusCode.Created, (await admin.PutAsJsonAsync(nomination, new { userId = staffId })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(list)).StatusCode);
        Assert.Equal(0, provider.Calls);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(grant, new { expectedRevision = 0L, allowed = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await unverified.GetAsync(list)).StatusCode);
        Assert.Equal(0, provider.Calls);
        using var context = System.Text.Json.JsonDocument.Parse(await staff.GetStringAsync(panel));
        Assert.True(context.RootElement.GetProperty("operations").GetProperty("canReadUserDirectory").GetBoolean());
        Assert.False(context.RootElement.GetProperty("operations").GetProperty("canReadCaseQueue").GetBoolean());
        using var data = System.Text.Json.JsonDocument.Parse(await staff.GetStringAsync(list));
        Assert.Equal("fixture-account", data.RootElement.GetProperty("items")[0].GetProperty("username").GetString());
        Assert.Equal(2, provider.Calls);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync("/api/v1/admin/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PostAsJsonAsync("/api/v1/admin/users", new { username = "blocked" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PatchAsJsonAsync($"/api/v1/admin/users/{Guid.NewGuid():D}/enabled", new { enabled = false })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync("/api/v1/internal-staff/operations/cases")).StatusCode);
        Assert.Equal(2, provider.Calls);
        provider.BeforeSearchResponse = async () =>
        {
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(grant, new { expectedRevision = 1L, allowed = false })).StatusCode);
        };
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(list)).StatusCode);
        Assert.Equal(4, provider.Calls);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(panel)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(list)).StatusCode);
        Assert.Equal(4, provider.Calls);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync(nomination + "/cancel", null)).StatusCode);
    }

    [Fact]
    public async Task ScopedAccountProvisioningRequiresExactCategoryAndRegisteredPartnerAndNeverActivates()
    {
        var actor = Guid.NewGuid();
        var actorSubject = $"internal-staff-admin-{actor:D}";
        var bank = Guid.NewGuid();
        var org = Guid.NewGuid();
        var brokerage = Guid.NewGuid();
        var otherBank = Guid.NewGuid();
        var mobileSeed = Random.Shared.Next(0, 999999980);
        string Mobile(int offset) => $"09{mobileSeed + offset:D9}";
        await using var db = new CharkhooneDbContext(
            new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(factory.ConnectionString).Options);
        db.Users.Add(new UserRow { Id = actor, OidcSubject = actorSubject, CreatedAtUtc = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""INSERT INTO central_bank_directory ("Id","BankId","Name") VALUES ({bank},{bank.ToString("D")},'Fixture bank')""");
        await db.Database.ExecuteSqlInterpolatedAsync($"""INSERT INTO central_bank_directory ("Id","BankId","Name") VALUES ({otherBank},{otherBank.ToString("D")},'Other fixture bank')""");
        await db.Database.ExecuteSqlInterpolatedAsync($"""INSERT INTO central_organization_directory ("Id","Name") VALUES ({org},'Fixture organization')""");
        await db.Database.ExecuteSqlInterpolatedAsync($"""INSERT INTO brokerage_partners ("Id","Name","IsActive") VALUES ({brokerage},'Fixture brokerage',false)""");
        using var provider = new ScopedProvisioningFixture();
        using var enabled = factory.WithWebHostBuilder(builder =>
        {
            foreach (var flag in new[] { "CentralAccountProvisioning:Enabled", "InternalStaffRegistry:NominationsEnabled",
                "CentralPartnerDirectory:BanksEnabled", "CentralPartnerDirectory:OrganizationsEnabled", "CentralBrokerageRegistry:Enabled" })
                builder.UseSetting(flag, "true");
            builder.UseSetting("Authentication:Authority", "https://identity.invalid/realms/fixture");
            builder.UseSetting("Authentication:Audience", "charkhoone-api");
            builder.UseSetting("KeycloakAdmin:BaseUrl", "https://identity.invalid/");
            builder.UseSetting("KeycloakAdmin:Realm", "fixture");
            builder.UseSetting("KeycloakAdmin:ClientId", "fixture-client");
            builder.UseSetting("KeycloakAdmin:ClientSecret", "fixture-only-not-a-real-credential");
            builder.ConfigureServices(services =>
            {
                services.AddTransient<IClaimsTransformation, FixtureRole>();
                services.AddHttpClient(nameof(KeycloakAdminUsersClient)).ConfigurePrimaryHttpMessageHandler(() => provider);
            });
        });
        using var off = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddTransient<IClaimsTransformation, FixtureRole>()));
        using var admin = enabled.CreateClient();
        using var mobileHost = enabled.WithWebHostBuilder(_ => { });
        using var mobileAdmin = mobileHost.CreateClient();
        using var ordinary = enabled.CreateClient();
        using var unmapped = enabled.CreateClient();
        using var disabled = off.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Test-Subject", actorSubject);
        mobileAdmin.DefaultRequestHeaders.Add("X-Test-Subject", actorSubject);
        ordinary.DefaultRequestHeaders.Add("X-Test-Subject", Guid.NewGuid().ToString("D"));
        unmapped.DefaultRequestHeaders.Add("X-Test-Subject", $"internal-staff-admin-{Guid.NewGuid():D}");
        disabled.DefaultRequestHeaders.Add("X-Test-Subject", actorSubject);
        string Path(Guid id) => $"/api/v1/admin/users/provisioning/{id:D}";
        var invalid = Path(Guid.NewGuid());
        var internalBody = new { category = "internal-staff", partnerId = (Guid?)null, username = $"fixture-internal-{actor:N}", mobile = Mobile(0) };
        Assert.Equal(HttpStatusCode.Forbidden, (await ordinary.PutAsJsonAsync(invalid, internalBody)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await unmapped.PutAsJsonAsync(invalid, internalBody)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await disabled.PutAsJsonAsync(invalid, internalBody)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(invalid, new { category = "owner", username = "fixture-owner", mobile = Mobile(1) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(invalid, new { category = "internal-staff", partnerId = bank, username = "fixture-invalid", mobile = Mobile(1) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(invalid, new { category = "internal-staff", username = "fixture-invalid", mobile = Mobile(1), password = "not-allowed" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsJsonAsync(invalid, new { category = "bank-manager", partnerId = org, username = "fixture-invalid", mobile = Mobile(1) })).StatusCode);
        Assert.Equal(0, provider.Calls);
        Assert.Equal(HttpStatusCode.BadRequest, (await mobileAdmin.PutAsJsonAsync(invalid, new { category = "internal-staff", username = "fixture-no-mobile" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await mobileAdmin.PutAsJsonAsync(invalid, new { category = "internal-staff", username = "fixture-bad-mobile", mobile = "+989123456789" })).StatusCode);
        Assert.Equal(0, provider.Calls);
        var mobileIndex = 1;
        foreach (var (category, partner) in new (string, Guid?)[] { ("internal-staff", null), ("bank-manager", bank),
            ("organization-manager", org), ("brokerage-manager", brokerage) })
        {
            var id = Guid.NewGuid();
            var body = new { category, partnerId = partner, username = $"fixture-{id:N}", mobile = Mobile(mobileIndex++) };
            var result = await admin.PutAsJsonAsync(Path(id), body);
            Assert.Equal(HttpStatusCode.Created, result.StatusCode);
            var entry = await result.Content.ReadFromJsonAsync<ProvisioningProjection>();
            Assert.NotNull(entry);
            Assert.Equal(id, entry.Id);
            Assert.Equal(category, entry.Category);
            Assert.Equal(partner, entry.PartnerId);
            Assert.Equal("created", entry.State);
            Assert.NotNull(entry.Subject);
            Assert.False(entry.ActivationAuthorized);
            Assert.True(entry.MobileRegistered);
            Assert.False(entry.MobileVerified);
            Assert.DoesNotContain(body.mobile, await result.Content.ReadAsStringAsync());
            var calls = provider.Calls;
            Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync(Path(id), body)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(Path(id))).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(Path(Guid.NewGuid()), new { category, partnerId = partner, username = body.username.ToUpperInvariant(), mobile = Mobile(12) })).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(Path(id), new { category, partnerId = partner, username = "fixture-different", mobile = body.mobile })).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await admin.PatchAsJsonAsync($"/api/v1/admin/users/{entry.Subject:D}/enabled", new { enabled = true })).StatusCode);
            var persianMobile = new string(body.mobile.Select(ch => (char)('۰' + ch - '0')).ToArray());
            Assert.Equal(HttpStatusCode.OK, (await mobileAdmin.PutAsJsonAsync(Path(id), new { category, partnerId = partner, username = body.username, mobile = persianMobile })).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await mobileAdmin.PutAsJsonAsync(Path(id), new { category, partnerId = partner, username = body.username, mobile = Mobile(13) })).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await mobileAdmin.PutAsJsonAsync(Path(Guid.NewGuid()), new { category, partnerId = partner, username = $"fixture-duplicate-{id:N}", mobile = body.mobile })).StatusCode);
            var provisioning = new Charkhoone.Infrastructure.Partners.EfCentralAccountProvisioning(db);
            Assert.Equal(id, await provisioning.FindInitialPasswordRequestAsync(entry.Subject!.Value, body.mobile, default));
            Assert.Null(await provisioning.FindInitialPasswordRequestAsync(entry.Subject.Value, Mobile(13), default));
            Assert.Null(await provisioning.FindInitialPasswordRequestAsync(Guid.NewGuid(), body.mobile, default));
            Assert.Equal(calls, provider.Calls);
            Assert.False(await db.Users.AnyAsync(x => x.OidcSubject == entry.Subject.ToString()));
            Assert.Equal(2, await db.AuditEvents.CountAsync(x => x.AggregateType == "CentralAccountProvisioning" && x.AggregateId == id));
            // Test-only mapped identity simulates a later trusted onboarding result.
            // These inserts are not an application activation or credential path.
            var target = Guid.NewGuid();
            db.Users.Add(new UserRow { Id = target, OidcSubject = entry.Subject!.Value.ToString("D"), CreatedAtUtc = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            var now = DateTimeOffset.UtcNow;
            var internalStaff = new Charkhoone.Infrastructure.Partners.EfInternalStaffRegistry(db);
            var manager = new Charkhoone.Infrastructure.Partners.EfPartnerManagerNominations(db);
            var staff = new Charkhoone.Infrastructure.Partners.EfPartnerStaffNominations(db);
            var broker = new Charkhoone.Infrastructure.Brokerages.EfCentralBrokerageRegistry(db);
            Assert.Equal(NominationOutcome.Conflict, (await internalStaff.NominateAsync(Guid.NewGuid(), target, actor, now, default)).Outcome);
            // Simulate the separately tested activation completion for these
            // appointment-scope fixtures; no real provider mutation in this test.
            Assert.True(await provisioning.AdmitActivationAsync(id, entry.Subject.Value, actor, now, default));
            Assert.True(!await provisioning.AdmitActivationAsync(id, entry.Subject.Value, actor, now, default));
            await provisioning.CompleteActivationAsync(id, actor, true, now, default);
            foreach (var claimCategory in new[] { "internal-staff", "bank-manager", "organization-manager", "brokerage-manager", "platform-admin" })
                Assert.Equal(claimCategory == category && category != "internal-staff" ? body.mobile : null,
                    await provisioning.FindActivatedPartnerManagerMobileAsync(entry.Subject.Value, claimCategory, default));
            Assert.Equal(category == "internal-staff" ? body.mobile : null,
                await provisioning.FindActivatedInternalStaffMobileAsync(entry.Subject.Value, default));
            var internalResult = await internalStaff.NominateAsync(Guid.NewGuid(), target, actor, now, default);
            Assert.Equal(category == "internal-staff" ? Charkhoone.Infrastructure.Partners.NominationOutcome.Created :
                Charkhoone.Infrastructure.Partners.NominationOutcome.Conflict, internalResult.Outcome);
            var wrongBank = await manager.NominateAsync(Charkhoone.Infrastructure.Partners.CentralPartnerKind.Bank, otherBank, Guid.NewGuid(), target, actor, now, default);
            Assert.Equal(Charkhoone.Infrastructure.Partners.NominationOutcome.Conflict, wrongBank.Outcome);
            var bankResult = await manager.NominateAsync(Charkhoone.Infrastructure.Partners.CentralPartnerKind.Bank, bank, Guid.NewGuid(), target, actor, now, default);
            Assert.Equal(category == "bank-manager" ? Charkhoone.Infrastructure.Partners.NominationOutcome.Created :
                Charkhoone.Infrastructure.Partners.NominationOutcome.Conflict, bankResult.Outcome);
            var orgResult = await manager.NominateAsync(Charkhoone.Infrastructure.Partners.CentralPartnerKind.Organization, org, Guid.NewGuid(), target, actor, now, default);
            Assert.Equal(category == "organization-manager" ? Charkhoone.Infrastructure.Partners.NominationOutcome.Created :
                Charkhoone.Infrastructure.Partners.NominationOutcome.Conflict, orgResult.Outcome);
            var brokerResult = await broker.PrepareMembershipAsync(brokerage, target, actor, true, now, default);
            Assert.Equal(category == "brokerage-manager" ? Charkhoone.Infrastructure.Brokerages.CentralBrokerageMembershipOutcome.Created :
                Charkhoone.Infrastructure.Brokerages.CentralBrokerageMembershipOutcome.Conflict, brokerResult.Outcome);
            Assert.Equal(Charkhoone.Infrastructure.Partners.StaffNominationOutcome.Conflict,
                (await staff.NominateAsync(Charkhoone.Infrastructure.Partners.CentralPartnerKind.Bank, bank, Guid.NewGuid(), target, actor, now, default)).Outcome);
            Assert.Equal(Charkhoone.Infrastructure.Brokerages.CentralBrokerageMembershipOutcome.Conflict,
                (await broker.PrepareMembershipAsync(brokerage, target, actor, false, now, default)).Outcome);
        }
        Assert.Equal(12, provider.Calls);
        // Exercise the uncertain-result scenario in an independent test host with
        // the same persisted database and actor, but a fresh rate-limit window.
        // Do not change or bypass the application's sensitive-mutation policy.
        using var uncertaintyHost = enabled.WithWebHostBuilder(_ => { });
        using var uncertaintyAdmin = uncertaintyHost.CreateClient();
        uncertaintyAdmin.DefaultRequestHeaders.Add("X-Test-Subject", actorSubject);
        provider.FailConfirmation = true;
        var uncertain = Path(Guid.NewGuid());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await uncertaintyAdmin.PutAsJsonAsync(uncertain, internalBody)).StatusCode);
        Assert.Equal(15, provider.Calls);
        Assert.Equal(HttpStatusCode.Conflict, (await uncertaintyAdmin.PutAsJsonAsync(uncertain, internalBody)).StatusCode);
        Assert.Equal(15, provider.Calls);
        var evidence = await uncertaintyAdmin.GetFromJsonAsync<ProvisioningProjection>(uncertain);
        Assert.Equal("unknown", evidence?.State);
        Assert.Null(evidence?.Subject);
        var knownUncertain = provider.LastSubject;
        Assert.Null(await new Charkhoone.Infrastructure.Partners.EfCentralAccountProvisioning(db).FindInitialPasswordRequestAsync(knownUncertain, internalBody.mobile, default));
        Assert.Equal(HttpStatusCode.Conflict, (await uncertaintyAdmin.PatchAsJsonAsync($"/api/v1/admin/users/{knownUncertain:D}/enabled", new { enabled = true })).StatusCode);
        Assert.Equal(15, provider.Calls);
        provider.FailConfirmation = false;
        provider.OmitLocation = true;
        var unknownBody = new { category = "internal-staff", username = $"fixture-no-location-{actor:N}", mobile = Mobile(14) };
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await uncertaintyAdmin.PutAsJsonAsync(Path(Guid.NewGuid()), unknownBody)).StatusCode);
        Assert.Equal(17, provider.Calls);
        Assert.Equal(HttpStatusCode.Conflict, (await uncertaintyAdmin.PutAsJsonAsync(Path(Guid.NewGuid()), unknownBody)).StatusCode);
        Assert.Equal(17, provider.Calls);
        Assert.Equal(HttpStatusCode.Conflict, (await uncertaintyAdmin.PatchAsJsonAsync($"/api/v1/admin/users/{provider.LastSubject:D}/enabled", new { enabled = true })).StatusCode);
        Assert.Equal(19, provider.Calls);

        // Directory and request-history views are read-only and use separate fresh admission.
        using var directoryHost = enabled.WithWebHostBuilder(_ => { });
        using var directoryAdmin = directoryHost.CreateClient();
        directoryAdmin.DefaultRequestHeaders.Add("X-Test-Subject", actorSubject);
        var otherActor = Guid.NewGuid();
        var otherSubject = $"internal-staff-admin-{otherActor:D}";
        db.Users.Add(new UserRow { Id = otherActor, OidcSubject = otherSubject, CreatedAtUtc = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        using var otherAdmin = directoryHost.CreateClient();
        otherAdmin.DefaultRequestHeaders.Add("X-Test-Subject", otherSubject);
        const string historyPath = "/api/v1/admin/users/provisioning";
        const string directoryPath = "/api/v1/admin/users/directory";
        Assert.Equal(HttpStatusCode.Forbidden, (await ordinary.GetAsync(historyPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ordinary.GetAsync(directoryPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await disabled.GetAsync(historyPath)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await directoryAdmin.GetAsync(historyPath + "?page=0")).StatusCode);
        var history = await directoryAdmin.GetFromJsonAsync<System.Text.Json.JsonElement>(historyPath);
        var entries = history.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(6, entries.Length);
        Assert.Equal(4, entries.Count(x => x.GetProperty("state").GetString() == "created"));
        Assert.All(entries, x => {
            foreach (var key in new[] { "actorId", "expectedMobile", "usernameHash", "payloadHash" })
                Assert.False(x.TryGetProperty(key, out _));
        });
        Assert.Empty((await otherAdmin.GetFromJsonAsync<System.Text.Json.JsonElement>(historyPath)).GetProperty("items").EnumerateArray());
        var directory = await directoryAdmin.GetFromJsonAsync<System.Text.Json.JsonElement>(directoryPath);
        var accounts = directory.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(6, accounts.Length);
        Assert.All(accounts, x => Assert.Equal("onboarding", x.GetProperty("enabledAction").GetString()));
        Assert.Equal(4, accounts.Count(x => x.GetProperty("provisioningCategory").ValueKind == System.Text.Json.JsonValueKind.String));
        var otherDirectory = await otherAdmin.GetFromJsonAsync<System.Text.Json.JsonElement>(directoryPath);
        Assert.All(otherDirectory.GetProperty("items").EnumerateArray(), x =>
            Assert.Equal(System.Text.Json.JsonValueKind.Null, x.GetProperty("provisioningId").ValueKind));
        Assert.Equal(0, provider.EnabledWrites);
    }

    [Fact]
    public async Task ScopedActivationRequiresConfirmedOtpAndFreshIssuerAndNeverReplaysMutation()
    {
        await using var isolated = new IsolatedQueueDatabase(factory.ConnectionString);
        await isolated.Factory.MigrateAsync();
        await using var source = NpgsqlDataSource.Create(isolated.Factory.ConnectionString);
        await using var setup = await source.OpenConnectionAsync();
        var sql = await File.ReadAllTextAsync(System.IO.Path.Combine(AppContext.BaseDirectory, "otp-challenge-store-candidate.sql"));
        await using (var command = new NpgsqlCommand(sql, setup)) await command.ExecuteNonQueryAsync();
        await using (var command = new NpgsqlCommand("INSERT INTO identity_otp.admission_policy VALUES (true, 100)", setup))
            await command.ExecuteNonQueryAsync();
        var registry = new PostgresVerifiedMobileRegistry(source);
        using var kernel = new OtpChallengeKernel("test-key", new byte[32]);
        var store = new PostgresOtpChallengeStore(source, kernel);
        var actor = Guid.NewGuid();
        var otherActor = Guid.NewGuid();
        var actorSubject = $"internal-staff-admin-{actor:D}";
        var otherSubject = $"internal-staff-admin-{otherActor:D}";
        await using var db = new CharkhooneDbContext(
            new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(isolated.Factory.ConnectionString).Options);
        db.Users.AddRange(
            new UserRow { Id = actor, OidcSubject = actorSubject, CreatedAtUtc = DateTimeOffset.UtcNow },
            new UserRow { Id = otherActor, OidcSubject = otherSubject, CreatedAtUtc = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        using var provider = new ScopedProvisioningFixture();
        var proof = new ActivationFixture();
        using var host = isolated.Factory.WithWebHostBuilder(builder =>
        {
            foreach (var flag in new[] { "CentralAccountProvisioning:Enabled", "CentralAccountProvisioning:ActivationEnabled",
                "IdentityOtp:StaffInitialPasswordEnabled", "InternalStaffRegistry:NominationsEnabled", "InternalStaffRegistry:IdentityBindingEnabled" })
                builder.UseSetting(flag, "true");
            builder.UseSetting("Authentication:Authority", "https://identity.invalid/realms/fixture");
            builder.UseSetting("Authentication:Audience", "charkhoone-api");
            builder.UseSetting("KeycloakAdmin:BaseUrl", "https://identity.invalid/");
            builder.UseSetting("KeycloakAdmin:Realm", "fixture");
            builder.UseSetting("KeycloakAdmin:ClientId", "fixture-client");
            builder.UseSetting("KeycloakAdmin:ClientSecret", "fixture-only");
            builder.ConfigureServices(services =>
            {
                services.AddTransient<IClaimsTransformation, FixtureRole>();
                services.AddSingleton(registry);
                services.AddSingleton(new OtpIssuerBridgeOptions("https://identity.invalid/realms/fixture", "bridge",
                    "charkhoone-api", "issuer", "service", "fixture", new[] { "staff-web" }));
                services.AddSingleton<IStaffInitialPasswordFlowResolver>(proof);
                services.AddHttpClient(nameof(KeycloakAdminUsersClient)).ConfigurePrimaryHttpMessageHandler(() => provider);
            });
        });
        using var admin = host.CreateClient();
        using var other = host.CreateClient();
        using var ordinary = host.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Test-Subject", actorSubject);
        other.DefaultRequestHeaders.Add("X-Test-Subject", otherSubject);
        ordinary.DefaultRequestHeaders.Add("X-Test-Subject", Guid.NewGuid().ToString("D"));
        string Path(Guid id) => $"/api/v1/admin/users/provisioning/{id:D}";
        async Task<ProvisioningProjection> Create(Guid id, string mobile)
        {
            var response = await admin.PutAsJsonAsync(Path(id), new { category = "internal-staff", username = $"staff-{id:N}", mobile });
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<ProvisioningProjection>())!;
        }
        async Task Confirm(ProvisioningProjection entry, string mobile)
        {
            var binding = new OtpBinding("fixture", "staff-web", $"session-{entry.Id:D}",
                OtpPurpose.InitialPassword, entry.Subject!.Value.ToString("D"), mobile);
            var challenge = (await store.IssueAsync(binding, new(6, TimeSpan.FromMinutes(2), 5)))!;
            Assert.Equal(OtpStoreResult.SendRecorded, await store.RecordSendAsync(challenge.Challenge.Id, binding, 0,
                new(OtpSmsStatus.Accepted, 1)));
            Assert.Equal(OtpStoreResult.ConsumptionCommitted, await store.VerifyAsync(challenge.Challenge.Id, binding, 1, challenge.Code));
            Assert.True(await registry.ReserveStaffInitialPasswordAsync(challenge.Challenge.Id, binding));
            Assert.True(await registry.ClaimStaffPasswordWriteAsync(challenge.Challenge.Id, binding));
            Assert.True(await registry.ConfirmStaffPasswordAsync(challenge.Challenge.Id, binding));
        }
        var entry = await Create(Guid.NewGuid(), "09120000000");
        var activate = Path(entry.Id) + "/activate";
        Assert.Equal(HttpStatusCode.Forbidden, (await ordinary.PostAsync(activate, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync(activate, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync(activate, null)).StatusCode);
        Assert.Equal(0, proof.Calls);
        Assert.Equal(0, provider.EnabledWrites);
        await Confirm(entry, "09120000000");
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync(activate, null)).StatusCode);
        Assert.Equal(0, provider.EnabledWrites);
        proof.Allowed = true;
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync(activate, null)).StatusCode);
        var service = new EfCentralAccountProvisioning(db);
        Assert.True(await service.IsActivatedSubjectAsync(entry.Subject!.Value, default));
        Assert.Equal("activated", (await service.ReadAsync(entry.Id, default))!.ActivationState);
        Assert.Equal(1, provider.EnabledWrites);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync(activate, null)).StatusCode);
        Assert.Equal(1, provider.EnabledWrites);
        Assert.False(await db.Users.AnyAsync(x => x.OidcSubject == entry.Subject.ToString()));
        Assert.Equal(4, await db.AuditEvents.CountAsync(x => x.AggregateType == "CentralAccountProvisioning" && x.AggregateId == entry.Id));
        // Read projections in a separate test host/window; no runtime limit changes.
        using var readHost = host.WithWebHostBuilder(_ => { });
        using var reader = readHost.CreateClient();
        reader.DefaultRequestHeaders.Add("X-Test-Subject", actorSubject);
        var ready = await reader.GetFromJsonAsync<ProvisioningProjection>(Path(entry.Id));
        Assert.NotNull(ready);
        Assert.Equal("enabled", ready.AccountState);
        Assert.True(ready.BindingAvailable);
        Assert.Null(ready.InternalUserId);
        // Identity binding is a separate explicit action, not an activation side effect.
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsync($"/api/v1/admin/users/{entry.Subject:D}/internal-identity", null)).StatusCode);
        var target = await db.Users.SingleAsync(x => x.OidcSubject == entry.Subject.ToString());
        Assert.False(await db.Database.SqlQuery<bool>($"""SELECT EXISTS (SELECT 1 FROM internal_staff_nominations WHERE "UserId" = {target.Id}) AS "Value" """).SingleAsync());

        var bound = await reader.GetFromJsonAsync<ProvisioningProjection>(Path(entry.Id));
        Assert.NotNull(bound);
        Assert.Equal(target.Id, bound.InternalUserId);
        Assert.False(bound.BindingAvailable);
        // Existing permission endpoints remain authoritative. Exercise them with
        // synthetic signed-claim equivalents, never pretend these are real JWTs.
        using var accessHost = host.WithWebHostBuilder(builder =>
        {
            foreach (var flag in new[] { "DirectoryPermissionsEnabled", "DirectoryRuntimeEnabled",
                "OperationPermissionsEnabled", "UserDirectoryRuntimeEnabled" })
                builder.UseSetting($"InternalStaffRegistry:{flag}", "true");
            builder.UseSetting("CentralPartnerDirectory:BanksEnabled", "true");
            builder.UseSetting("CentralPartnerDirectory:OrganizationsEnabled", "true");
        });
        using var permissionAdmin = accessHost.CreateClient();
        permissionAdmin.DefaultRequestHeaders.Add("X-Test-Subject", actorSubject);
        using var staff = accessHost.CreateClient();
        using var wrong = accessHost.CreateClient();
        using var unverified = accessHost.CreateClient();
        foreach (var client in new[] { staff, wrong, unverified })
            client.DefaultRequestHeaders.Add("X-Test-Subject", entry.Subject!.Value.ToString("D"));
        staff.DefaultRequestHeaders.Add("X-Test-Phone", "09120000000");
        staff.DefaultRequestHeaders.Add("X-Test-Phone-Verified", "true");
        wrong.DefaultRequestHeaders.Add("X-Test-Phone", "09120000001");
        wrong.DefaultRequestHeaders.Add("X-Test-Phone-Verified", "true");
        unverified.DefaultRequestHeaders.Add("X-Test-Phone", "09120000000");
        var nomination = $"/api/v1/admin/internal-staff/nomination/{Guid.NewGuid():D}";
        var grant = nomination + "/directory-permissions";
        const string panel = "/api/v1/internal-staff/directories/panel-access";
        const string banks = "/api/v1/internal-staff/directories/banks";
        const string organizations = "/api/v1/internal-staff/directories/organizations";
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(panel)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await permissionAdmin.PutAsJsonAsync(nomination, new { userId = target.Id })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(panel)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await permissionAdmin.PutAsJsonAsync(grant,
            new { canReadBanks = true, canReadOrganizations = false, canReadBrokerages = false })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync(panel)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync(banks)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(organizations)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await wrong.GetAsync(panel)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await wrong.GetAsync(banks)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await unverified.GetAsync(panel)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await wrong.GetAsync("/api/v1/internal-staff/operations/users")).StatusCode);
        provider.FailEnableReadback = true;
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync(panel)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync(banks)).StatusCode);
        provider.FailEnableReadback = false;
        Assert.Equal(HttpStatusCode.NoContent, (await permissionAdmin.PostAsync(grant + "/revoke", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(panel)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(banks)).StatusCode);
        provider.FailEnableReadback = true;
        var unavailable = await reader.GetFromJsonAsync<ProvisioningProjection>(Path(entry.Id));
        Assert.NotNull(unavailable);
        Assert.Equal("unavailable", unavailable.AccountState);
        Assert.Null(unavailable.InternalUserId);
        Assert.False(unavailable.BindingAvailable);
        provider.FailEnableReadback = false;
        var uncertain = await Create(Guid.NewGuid(), "09120000001");
        await Confirm(uncertain, "09120000001");
        provider.FailEnableReadback = true;
        var unknown = Path(uncertain.Id) + "/activate";
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await admin.PostAsync(unknown, null)).StatusCode);
        Assert.Equal("unknown", (await service.ReadAsync(uncertain.Id, default))!.ActivationState);
        Assert.False(await service.IsActivatedSubjectAsync(uncertain.Subject!.Value, default));
        Assert.Equal(2, provider.EnabledWrites);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync(unknown, null)).StatusCode);
        Assert.Equal(2, provider.EnabledWrites);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsync($"/api/v1/admin/users/{uncertain.Subject:D}/internal-identity", null)).StatusCode);
        var unresolved = await reader.GetFromJsonAsync<ProvisioningProjection>(Path(uncertain.Id));
        Assert.NotNull(unresolved);
        Assert.Null(unresolved.InternalUserId);
        Assert.False(unresolved.BindingAvailable);
    }

    private sealed class ActivationFixture : IStaffInitialPasswordFlowResolver
    {
        public bool Allowed { get; set; }
        public int Calls { get; private set; }
        public Task<bool> CheckActivationAsync(CentralAccountProvisioningEntry entry, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(Allowed);
        }
        public Task<OtpBinding?> ResolveAsync(OtpIssuerFlow flow, CancellationToken ct) => Task.FromResult<OtpBinding?>(null);
        public Task<OtpBinding?> ResolvePasswordWriteAsync(OtpIssuerFlow flow, CancellationToken ct) => Task.FromResult<OtpBinding?>(null);
        public Task<OtpBinding?> ResolvePasswordConfirmationAsync(OtpIssuerFlow flow, CancellationToken ct) => Task.FromResult<OtpBinding?>(null);
    }

    private sealed record ProvisioningProjection(Guid Id, string Category, Guid? PartnerId, string State, Guid? Subject, bool ActivationAuthorized, bool MobileRegistered, bool MobileVerified, string? AccountState, Guid? InternalUserId, bool BindingAvailable);

    private sealed class ScopedProvisioningFixture : HttpMessageHandler
    {
        private int calls;
        public int Calls => calls;
        public bool FailConfirmation { get; set; }
        public bool OmitLocation { get; set; }
        public bool FailEnableReadback { get; set; }
        private int enabledWrites;
        public int EnabledWrites => enabledWrites;
        private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid,bool> enabledStates = new();
        public Guid LastSubject { get; private set; }
        private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid,string> users = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref calls);
            Assert.Equal("identity.invalid", request.RequestUri!.Host);
            var path = request.RequestUri.AbsolutePath;
            if (path == "/realms/fixture/protocol/openid-connect/token")
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"access_token":"synthetic-fixture-token"}""") };
            if (path == "/admin/realms/fixture/users")
            {
                if (request.Method == HttpMethod.Get)
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(users.Select(x =>
                        new { id = x.Key, username = x.Value, enabled = enabledStates.GetValueOrDefault(x.Key) }).ToArray()) };
                Assert.Equal(HttpMethod.Post, request.Method);
                using var payload = System.Text.Json.JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
                var root = payload.RootElement;
                Assert.False(root.GetProperty("enabled").GetBoolean());
                Assert.False(root.GetProperty("emailVerified").GetBoolean());
                foreach (var key in new[] { "credentials", "realmRoles", "clientRoles", "roles", "requiredActions", "attributes", "mobile", "phone_number", "phone_number_verified" })
                    Assert.False(root.TryGetProperty(key, out _), key);
                var subject = Guid.NewGuid();
                LastSubject = subject;
                users[subject] = root.GetProperty("username").GetString()!;
                var result = new HttpResponseMessage(HttpStatusCode.Created);
                if (!OmitLocation) result.Headers.Location = new Uri($"https://identity.invalid/admin/realms/fixture/users/{subject:D}");
                return result;
            }
            Assert.True(Guid.TryParse(path.Split('/').Last(), out var id));
            Assert.True(users.TryGetValue(id, out var username));
            if (request.Method == HttpMethod.Put)
            {
                using var payload = System.Text.Json.JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
                Assert.Equal(1, payload.RootElement.EnumerateObject().Count());
                Assert.True(payload.RootElement.GetProperty("enabled").GetBoolean());
                Interlocked.Increment(ref enabledWrites);
                enabledStates[id] = true;
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
            Assert.Equal(HttpMethod.Get, request.Method);
            var enabled = enabledStates.GetValueOrDefault(id);
            if (FailConfirmation || (enabled && FailEnableReadback)) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { id, username, enabled }) };
        }
    }

    [Fact]
    public async Task LegacyUserCreateGrantCannotInvokeUnscopedProvisioning()
    {
        var adminId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var nominationId = Guid.NewGuid();
        var adminSubject = $"internal-staff-admin-{adminId:D}";
        var staffSubject = $"staff-user-create-{staffId:D}";
        await using var db = new CharkhooneDbContext(
            new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(factory.ConnectionString).Options);
        db.Users.AddRange(
            new UserRow { Id = adminId, OidcSubject = adminSubject, CreatedAtUtc = DateTimeOffset.UtcNow },
            new UserRow { Id = staffId, OidcSubject = staffSubject, CreatedAtUtc = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        using var provider = new AccountCreateFixture();
        using var enabled = factory.WithWebHostBuilder(builder =>
        {
            foreach (var flag in new[] { "NominationsEnabled", "OperationPermissionsEnabled", "UserCreateRuntimeEnabled" })
                builder.UseSetting($"InternalStaffRegistry:{flag}", "true");
            builder.UseSetting("Authentication:Authority", "https://identity.invalid/realms/fixture");
            builder.UseSetting("Authentication:Audience", "charkhoone-api");
            builder.UseSetting("KeycloakAdmin:BaseUrl", "https://identity.invalid/");
            builder.UseSetting("KeycloakAdmin:Realm", "fixture");
            builder.UseSetting("KeycloakAdmin:ClientId", "fixture-client");
            builder.UseSetting("KeycloakAdmin:ClientSecret", "fixture-only-not-a-real-credential");
            builder.ConfigureServices(services =>
            {
                services.AddTransient<IClaimsTransformation, FixtureRole>();
                services.AddHttpClient(nameof(KeycloakAdminUsersClient)).ConfigurePrimaryHttpMessageHandler(() => provider);
            });
        });
        using var admin = enabled.CreateClient();
        using var staff = enabled.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Test-Subject", adminSubject);
        staff.DefaultRequestHeaders.Add("X-Test-Subject", staffSubject);
        staff.DefaultRequestHeaders.Add("X-Test-Phone", "+10000000000");
        staff.DefaultRequestHeaders.Add("X-Test-Phone-Verified", "true");
        var nomination = $"/api/v1/admin/internal-staff/nomination/{nominationId:D}";
        var grant = nomination + "/operation-permissions/users.account.create";
        var create = "/api/v1/internal-staff/operations/users/create";
        var body = new { username = "fixture-created-account", email = "fixture@example.invalid" };
        Assert.Equal(HttpStatusCode.Created, (await admin.PutAsJsonAsync(nomination, new { userId = staffId })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.PostAsJsonAsync(create, body)).StatusCode);
        Assert.Equal(0, provider.Calls);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(grant, new { expectedRevision = 0L, allowed = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.PostAsJsonAsync(create, new { username = "fixture-created-account", roles = new[] { "platform-admin" } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.PostAsJsonAsync(create, body)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync("/api/v1/admin/users", body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PostAsJsonAsync("/api/v1/admin/users", body)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync("/api/v1/internal-staff/operations/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PatchAsJsonAsync($"/api/v1/admin/users/{Guid.NewGuid():D}/enabled", new { enabled = false })).StatusCode);
        Assert.Equal(0, provider.Calls);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(grant, new { expectedRevision = 1L, allowed = false })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.PostAsJsonAsync(create, body)).StatusCode);
        Assert.Equal(0, provider.Calls);
        Assert.False(await db.AuditEvents.AsNoTracking().AnyAsync(x => x.AggregateType == "InternalStaffAccountCreate" && x.ActorId == $"user:{staffId:D}"));
    }

    private sealed class AccountCreateFixture : HttpMessageHandler
    {
        private int calls;
        public int Calls => calls;
        public Func<Task>? BeforeCreateResponse { get; set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref calls);
            Assert.Equal("identity.invalid", request.RequestUri!.Host);
            Assert.Equal(HttpMethod.Post, request.Method);
            if (request.RequestUri.AbsolutePath == "/realms/fixture/protocol/openid-connect/token")
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"access_token":"synthetic-fixture-token"}""") };
            Assert.Equal("/admin/realms/fixture/users", request.RequestUri.AbsolutePath);
            using var payload = System.Text.Json.JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            Assert.Equal("fixture-created-account", payload.RootElement.GetProperty("username").GetString());
            Assert.False(payload.RootElement.TryGetProperty("roles", out _));
            Assert.False(payload.RootElement.TryGetProperty("credentials", out _));
            Assert.Equal("UPDATE_PASSWORD", payload.RootElement.GetProperty("requiredActions")[0].GetString());
            if (BeforeCreateResponse is not null) await BeforeCreateResponse();
            return new HttpResponseMessage(HttpStatusCode.Created);
        }
    }

    [Fact]
    public async Task AccountStatusRequiresExplicitBooleanAndExactProviderTarget()
    {
        var target = Guid.NewGuid();
        var adminSubject = $"internal-staff-admin-{Guid.NewGuid():D}";
        using var provider = new AccountStatusFixture(target);
        using var enabled = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Authentication:Authority", "https://identity.invalid/realms/fixture");
            builder.UseSetting("Authentication:Audience", "charkhoone-api");
            builder.UseSetting("KeycloakAdmin:BaseUrl", "https://identity.invalid/");
            builder.UseSetting("KeycloakAdmin:Realm", "fixture");
            builder.UseSetting("KeycloakAdmin:ClientId", "fixture-client");
            builder.UseSetting("KeycloakAdmin:ClientSecret", "fixture-only-not-a-real-credential");
            builder.ConfigureServices(services =>
            {
                services.AddTransient<IClaimsTransformation, FixtureRole>();
                services.AddHttpClient(nameof(KeycloakAdminUsersClient)).ConfigurePrimaryHttpMessageHandler(() => provider);
            });
        });
        using var admin = enabled.CreateClient();
        using var staff = enabled.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Test-Subject", adminSubject);
        staff.DefaultRequestHeaders.Add("X-Test-Subject", $"staff-status-{Guid.NewGuid():D}");
        var path = $"/api/v1/admin/users/{target:D}/enabled";
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PatchAsJsonAsync(path, new { enabled = false })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PatchAsJsonAsync(path, new { })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PatchAsJsonAsync(path, new { enabled = (bool?)null })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PatchAsJsonAsync(path, new { enabled = false, roles = new[] { "platform-admin" } })).StatusCode);
        Assert.Equal(0, provider.Calls);
        provider.ReturnedId = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await admin.PatchAsJsonAsync(path, new { enabled = false })).StatusCode);
        Assert.Equal(0, provider.Writes);
        provider.ReturnedId = target;
        provider.Malformed = true;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await admin.PatchAsJsonAsync(path, new { enabled = false })).StatusCode);
        Assert.Equal(0, provider.Writes);
        provider.Malformed = false;
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PatchAsJsonAsync(path, new { enabled = true })).StatusCode);
        Assert.Equal(0, provider.Writes);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PatchAsJsonAsync(path, new { enabled = false })).StatusCode);
        Assert.Equal(1, provider.Writes);
        Assert.False(provider.Enabled);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PatchAsJsonAsync(path, new { enabled = false })).StatusCode);
        Assert.Equal(1, provider.Writes);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PatchAsJsonAsync(path, new { enabled = true })).StatusCode);
        Assert.Equal(2, provider.Writes);
        Assert.True(provider.Enabled);
    }

    private sealed class AccountStatusFixture(Guid target) : HttpMessageHandler
    {
        public Guid ReturnedId { get; set; } = target;
        public bool Enabled { get; private set; } = true;
        public bool Malformed { get; set; }
        public int Calls { get; private set; }
        public int Writes { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            Assert.Equal("identity.invalid", request.RequestUri!.Host);
            if (request.Method == HttpMethod.Post && request.RequestUri.AbsolutePath == "/realms/fixture/protocol/openid-connect/token")
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"access_token":"synthetic-fixture-token"}""") };
            Assert.Equal($"/admin/realms/fixture/users/{target:D}", request.RequestUri.AbsolutePath);
            if (request.Method == HttpMethod.Get)
            {
                var response = Malformed
                    ? System.Text.Json.JsonSerializer.Serialize(new { id = ReturnedId, username = "fixture-target" })
                    : System.Text.Json.JsonSerializer.Serialize(new { id = ReturnedId, username = "fixture-target", enabled = Enabled, attributes = new { sample = "not-for-update" }, realmRoles = new[] { "fixture-role" } });
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(response) };
            }
            Assert.Equal(HttpMethod.Put, request.Method);
            using var json = System.Text.Json.JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            Assert.Equal("enabled", Assert.Single(json.RootElement.EnumerateObject()).Name);
            Enabled = json.RootElement.GetProperty("enabled").GetBoolean();
            Writes++;
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
    }

    [Fact]
    public async Task ProtectionEvidenceObservesBothRoleNamespacesButNeverAuthorizesMutation()
    {
        var target = Guid.NewGuid();
        using var provider = new ProtectionEvidenceFixture(target);
        using var enabled = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("InternalStaffRegistry:AccountProtectionEvidenceEnabled", "true");
            builder.UseSetting("Authentication:Authority", "https://identity.invalid/realms/fixture");
            builder.UseSetting("Authentication:Audience", "charkhoone-api");
            builder.UseSetting("KeycloakAdmin:BaseUrl", "https://identity.invalid/");
            builder.UseSetting("KeycloakAdmin:Realm", "fixture");
            builder.UseSetting("KeycloakAdmin:ClientId", "fixture-client");
            builder.UseSetting("KeycloakAdmin:ClientSecret", "fixture-only-not-a-real-credential");
            builder.ConfigureServices(services =>
            {
                services.AddTransient<IClaimsTransformation, FixtureRole>();
                services.AddHttpClient(nameof(KeycloakAdminUsersClient)).ConfigurePrimaryHttpMessageHandler(() => provider);
            });
        });
        using var admin = enabled.CreateClient();
        using var staff = enabled.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Test-Subject", $"internal-staff-admin-{Guid.NewGuid():D}");
        staff.DefaultRequestHeaders.Add("X-Test-Subject", $"staff-protection-{Guid.NewGuid():D}");
        var path = $"/api/v1/admin/users/{target:D}/protection-evidence";
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync(path)).StatusCode);
        Assert.Equal(0, provider.Calls);
        async Task AssertEvidence(string expected)
        {
            using var document = System.Text.Json.JsonDocument.Parse(await admin.GetStringAsync(path));
            Assert.Equal(expected, document.RootElement.GetProperty("evidence").GetString());
            Assert.False(document.RootElement.GetProperty("delegatedMutationAuthorized").GetBoolean());
        }
        provider.RealmAdmin = true;
        await AssertEvidence("protected_role_observed");
        provider.RealmAdmin = false;
        provider.ClientRole = "platform-admin";
        await AssertEvidence("protected_role_observed");
        provider.ClientRole = "brokerage-staff-manager";
        await AssertEvidence("protected_role_observed");
        provider.ClientRole = "customer";
        await AssertEvidence("unclassified");
        provider.ClientRole = null;
        await AssertEvidence("unclassified");
        provider.DenyClientLookup = true;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await admin.GetAsync(path)).StatusCode);
        provider.DenyClientLookup = false;
        provider.MalformedRole = true;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await admin.GetAsync(path)).StatusCode);
        provider.MalformedRole = false;
        provider.WrongSubject = true;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await admin.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PatchAsJsonAsync($"/api/v1/admin/users/{target:D}/enabled", new { enabled = false })).StatusCode);
    }

    private sealed class ProtectionEvidenceFixture(Guid target) : HttpMessageHandler
    {
        private readonly Guid clientId = Guid.NewGuid();
        public bool RealmAdmin { get; set; }
        public string? ClientRole { get; set; }
        public bool DenyClientLookup { get; set; }
        public bool MalformedRole { get; set; }
        public bool WrongSubject { get; set; }
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            Assert.Equal("identity.invalid", request.RequestUri!.Host);
            var path = request.RequestUri.AbsolutePath;
            if (path == "/realms/fixture/protocol/openid-connect/token")
            {
                Assert.Equal(HttpMethod.Post, request.Method);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    { Content = new StringContent("""{"access_token":"synthetic-fixture-token"}""") });
            }
            Assert.Equal(HttpMethod.Get, request.Method);
            var root = $"/admin/realms/fixture/users/{target:D}";
            object payload;
            if (path == root)
                payload = new { id = WrongSubject ? Guid.NewGuid() : target, enabled = true };
            else if (path == root + "/role-mappings/realm/composite")
                payload = RealmAdmin ? new[] { new { name = "platform-admin", clientRole = false, containerId = "fixture-realm-id" } } : Array.Empty<object>();
            else if (path == "/admin/realms/fixture/clients")
            {
                Assert.Equal("?clientId=charkhoone-api", request.RequestUri.Query);
                if (DenyClientLookup) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden));
                payload = new[] { new { id = clientId, clientId = "charkhoone-api" } };
            }
            else
            {
                Assert.Equal(root + $"/role-mappings/clients/{clientId:D}/composite", path);
                payload = MalformedRole ? new[] { new { name = "customer", clientRole = true, containerId = Guid.NewGuid().ToString("D") } } :
                    ClientRole is null ? Array.Empty<object>() : new[] { new { name = ClientRole, clientRole = true, containerId = clientId.ToString("D") } };
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(payload)) });
        }
    }

    private sealed class DirectorySearchFixture : HttpMessageHandler
    {
        private int calls;
        public int Calls => calls;
        public Func<Task>? BeforeSearchResponse { get; set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref calls);
            Assert.Equal("identity.invalid", request.RequestUri!.Host);
            if (request.Method == HttpMethod.Post && request.RequestUri.AbsolutePath == "/realms/fixture/protocol/openid-connect/token")
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"access_token":"synthetic-fixture-token"}""") };
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("/admin/realms/fixture/users", request.RequestUri.AbsolutePath);
            Assert.Contains("search=fixture", request.RequestUri.Query);
            if (BeforeSearchResponse is not null) await BeforeSearchResponse();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""[{"id":"fixture-id","username":"fixture-account","enabled":true,"emailVerified":false}]""")
            };
        }
    }

    public sealed record Binding(Guid UserId);
    public sealed record GrantRevision(long Revision);
    public sealed record EffectiveDirectoryAccess(bool CanReadBanks, bool CanReadOrganizations, bool CanReadBrokerages);
    public sealed record PanelAccess(string Mode, EffectiveDirectoryAccess? Permissions);

    private sealed class IdentityFixture(Guid subject) : HttpMessageHandler
    {
        private int calls;
        public int Calls => calls;
        public bool Enabled { get; set; }
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref calls);
            Assert.Equal("identity.invalid", request.RequestUri!.Host);
            if (request.Method == HttpMethod.Post && request.RequestUri.AbsolutePath == "/realms/fixture/protocol/openid-connect/token")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"access_token":"synthetic-fixture-token"}""")
                });
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal($"/admin/realms/fixture/users/{subject:D}", request.RequestUri.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(Status)
            {
                Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(new { id = subject, enabled = Enabled }))
            });
        }
    }

    private sealed class FixtureRole : IClaimsTransformation
    {
        public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
        {
            if (principal.Identity is ClaimsIdentity identity &&
                principal.FindFirstValue("sub")?.StartsWith("internal-staff-admin-", StringComparison.Ordinal) == true &&
                !principal.HasClaim(c => c.Type == "realm_access"))
                identity.AddClaim(new Claim("realm_access", """{"roles":["platform-admin"]}"""));
            return Task.FromResult(principal);
        }
    }
}
