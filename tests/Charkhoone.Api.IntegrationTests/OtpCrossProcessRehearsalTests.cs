using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Charkhoone.Api.Identity;
using Charkhoone.Application.IdentityMessaging;
using Charkhoone.Infrastructure.IdentityMessaging;
using Charkhoone.Infrastructure.Partners;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

// Explicit CI-only process harness, never part of API Program or production DI.
// Invoked by the disposable Keycloak rehearsal after Release build.
public sealed class OtpCrossProcessRehearsalTests
{
    private static string Required(string name) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
            ? value : throw new InvalidOperationException("Missing OTP fixture configuration: " + name);

    [Fact]
    public async Task RealIssuerAndPostgresBridge()
    {
        if (Environment.GetEnvironmentVariable("CHARKHOONE_OTP_REHEARSAL") != "true") return;
        var authority = Required("OTP_FIXTURE_AUTHORITY");
        Assert.Equal("localhost", new Uri(authority).Host);
        var realm = Required("OTP_FIXTURE_REALM");
        var clients = Required("OTP_FIXTURE_CLIENTS").Split(',');
        var subjects = Required("OTP_FIXTURE_SUBJECTS").Split(',');
        var employeeSubjects=(Environment.GetEnvironmentVariable("OTP_FIXTURE_EMPLOYEE_SUBJECTS")??"").Split(',',StringSplitOptions.RemoveEmptyEntries);
        string[] employeeClients=employeeSubjects.Length==0?[]:["charkhoone-bank-web","charkhoone-organization-web"];
        Assert.Equal(employeeClients.Length,employeeSubjects.Length);
        var employeeNominations=new List<(CentralPartnerKind Kind,Guid Partner,Guid Nomination)>();
        Assert.Equal(2, subjects.Length);
        Assert.Equal(4, clients.Length);
        Assert.Equal("charkhoone-admin-web", clients[2]);
        Assert.Equal(4, clients.Distinct(StringComparer.Ordinal).Count());
        await using var isolated = new IsolatedQueueDatabase(Required("CHARKHOONE_INTEGRATION_POSTGRES"));
        await isolated.Factory.MigrateAsync();
        await using var source = NpgsqlDataSource.Create(isolated.Factory.ConnectionString);
        await using var setup = await source.OpenConnectionAsync();
        var sql = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "otp-challenge-store-candidate.sql"));
        await using (var command = new NpgsqlCommand(sql, setup)) await command.ExecuteNonQueryAsync();
        await using (var command = new NpgsqlCommand(
            "INSERT INTO identity_otp.admission_policy VALUES (true, 100)", setup))
            await command.ExecuteNonQueryAsync();
        using var kernel = new OtpChallengeKernel("rehearsal", RandomNumberGenerator.GetBytes(32));
        var store = new PostgresOtpChallengeStore(source, kernel);
        var registry = new PostgresVerifiedMobileRegistry(source);
        var policy = new OtpChallengePolicy(6, TimeSpan.FromMinutes(2), 5);
        // Existing disposable Keycloak accounts created by the Python fixture.
        // Establish synthetic registration evidence through the real store only;
        // this is not an issuer provisioning or public registration test.
        string[] mobiles = ["09120000000", "09120000001"];
        for (var i = 0; i < subjects.Length; i++)
        {
            var binding = new OtpBinding(realm, clients[i], "fixture-registration-" + i,
                OtpPurpose.Registration, null, mobiles[i]);
            var challenge = (await store.IssueAsync(binding, policy))!;
            Assert.Equal(OtpStoreResult.SendRecorded,
                await store.RecordSendAsync(challenge.Challenge.Id, binding, 0, new(OtpSmsStatus.Accepted, 1)));
            Assert.Equal(OtpStoreResult.ConsumptionCommitted,
                await store.VerifyAsync(challenge.Challenge.Id, binding, 1, challenge.Code));
            Assert.True(await registry.ReserveNewRegistrationAsync(challenge.Challenge.Id, binding));
            Assert.True(await registry.CompleteNewRegistrationAsync(challenge.Challenge.Id, binding, subjects[i]));
        }
        // Age fixture-only registration admissions, not the live policy.
        await using (var command = new NpgsqlCommand(
            "UPDATE identity_otp.challenges SET issued_utc_ticks = issued_utc_ticks - 610000000", setup))
            await command.ExecuteNonQueryAsync();

        var options = new OtpIssuerBridgeOptions(authority, Required("OTP_FIXTURE_AUDIENCE"),
            "charkhoone-api", Required("OTP_FIXTURE_SERVICE"), Required("OTP_FIXTURE_SERVICE_SUB"), realm, [..clients,..employeeClients]);
        using var loginResolver = new KeycloakOtpLoginFlowResolver(options, Required("OTP_FIXTURE_EVIDENCE_CLIENT"),
            Required("OTP_FIXTURE_EVIDENCE_SECRET"), Required("OTP_FIXTURE_CUSTOMER_ROLE"),
            Required("OTP_FIXTURE_ROLES").Split(','), registry,
            customerOfflineAccessRoleId: Required("OTP_FIXTURE_CUSTOMER_OFFLINE_ROLE"));
        var staffSubject = Environment.GetEnvironmentVariable("OTP_FIXTURE_STAFF_SUBJECT");
        var staffEnabled = !string.IsNullOrWhiteSpace(staffSubject);
        var partnerSubject = Environment.GetEnvironmentVariable("OTP_FIXTURE_PARTNER_SUBJECT");
        var partnerEnabled = staffEnabled && !string.IsNullOrWhiteSpace(partnerSubject);
        var actor = Guid.NewGuid();
        var requestId = Guid.NewGuid();
        var actorSubject = $"staff-fixture-admin-{actor:D}";
        if (staffEnabled)
        {
            // Real disposable Keycloak account, synthetic central admission.
            await using var db = new CharkhooneDbContext(
                new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(isolated.Factory.ConnectionString).Options);
            db.Users.Add(new UserRow { Id = actor, OidcSubject = actorSubject, CreatedAtUtc = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            var provisioning = new EfCentralAccountProvisioning(db);
            var admitted = await provisioning.AdmitAsync(requestId, "internal-staff", null, actor,
                new string('A', 64), "staff-initial-fixture", "09120000004", DateTimeOffset.UtcNow, default);
            Assert.Equal("admitted", admitted.Outcome);
            await provisioning.CompleteAsync(requestId, actor, "created", Guid.ParseExact(staffSubject!, "D"), DateTimeOffset.UtcNow, default);
            if (partnerEnabled)
            {
                // A synthetic, previously onboarded partner account in the disposable
                // realm. The production provisioning flow is not bypassed by any API.
                var bank = Guid.NewGuid();
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"""INSERT INTO central_bank_directory ("Id", "BankId", "Name") VALUES ({bank}, {$"fixture-{bank:D}"}, 'Fixture bank')""");
                var partnerId = Guid.ParseExact(partnerSubject!, "D");
                var request = Guid.NewGuid();
                const string phone = "09120000005";
                var admittedPartner = await provisioning.AdmitAsync(request, "bank-manager", bank, actor,
                    new string('B', 64), "partner-manager-fixture", phone, DateTimeOffset.UtcNow, default);
                Assert.Equal("admitted", admittedPartner.Outcome);
                await provisioning.CompleteAsync(request, actor, "created", partnerId, DateTimeOffset.UtcNow, default);
                var binding = new OtpBinding(realm, Required("OTP_FIXTURE_STAFF_CLIENT"), "fixture-partner-onboarding",
                    OtpPurpose.InitialPassword, partnerSubject, phone);
                var proof = (await store.IssueAsync(binding, policy))!;
                Assert.Equal(OtpStoreResult.SendRecorded, await store.RecordSendAsync(proof.Challenge.Id, binding, 0,
                    new(OtpSmsStatus.Accepted, 1)));
                Assert.Equal(OtpStoreResult.ConsumptionCommitted,
                    await store.VerifyAsync(proof.Challenge.Id, binding, 1, proof.Code));
                Assert.True(await registry.ReserveStaffInitialPasswordAsync(proof.Challenge.Id, binding));
                Assert.True(await registry.ClaimStaffPasswordWriteAsync(proof.Challenge.Id, binding));
                Assert.True(await registry.ConfirmStaffPasswordAsync(proof.Challenge.Id, binding));
                Assert.True(await provisioning.AdmitActivationAsync(request, partnerId, actor, DateTimeOffset.UtcNow, default));
                await provisioning.CompleteActivationAsync(request, actor, true, DateTimeOffset.UtcNow, default);
                db.Users.Add(new UserRow { Id = Guid.NewGuid(), OidcSubject = partnerSubject!, CreatedAtUtc = DateTimeOffset.UtcNow });
                await db.SaveChangesAsync();
            }
            for(var i=0;i<employeeSubjects.Length;i++){
                var kind=i==0?CentralPartnerKind.Bank:CentralPartnerKind.Organization;
                var partner=Guid.NewGuid();var person=Guid.NewGuid();var request=Guid.NewGuid();var nomination=Guid.NewGuid();
                var scopeSubject=Guid.ParseExact(employeeSubjects[i],"D");
                var phone="0912000000"+(6+i).ToString(System.Globalization.CultureInfo.InvariantCulture);
                var category=i==0?"bank-staff":"organization-staff";
                if(i==0)await db.Database.ExecuteSqlInterpolatedAsync($"""INSERT INTO central_bank_directory ("Id","BankId","Name") VALUES ({partner},{partner.ToString("D")},'Fixture employee bank')""");
                else await db.Database.ExecuteSqlInterpolatedAsync($"""INSERT INTO central_organization_directory ("Id","Name") VALUES ({partner},'Fixture employee organization')""");
                Assert.Equal("admitted",(await provisioning.AdmitAsync(request,category,partner,actor,new string('C',64),i==0?"fixture-bank-employee":"fixture-organization-employee",phone,DateTimeOffset.UtcNow,default,"Fixture Employee")).Outcome);
                await provisioning.CompleteAsync(request,actor,"created",scopeSubject,DateTimeOffset.UtcNow,default);
                var binding=new OtpBinding(realm,employeeClients[i],"fixture-employee-onboarding-"+i,OtpPurpose.InitialPassword,employeeSubjects[i],phone);
                var proof=(await store.IssueAsync(binding,policy))!;
                Assert.Equal(OtpStoreResult.SendRecorded,await store.RecordSendAsync(proof.Challenge.Id,binding,0,new(OtpSmsStatus.Accepted,1)));
                Assert.Equal(OtpStoreResult.ConsumptionCommitted,await store.VerifyAsync(proof.Challenge.Id,binding,1,proof.Code));
                Assert.True(await registry.ReserveStaffInitialPasswordAsync(proof.Challenge.Id,binding));
                Assert.True(await registry.ClaimStaffPasswordWriteAsync(proof.Challenge.Id,binding));
                Assert.True(await registry.ConfirmStaffPasswordAsync(proof.Challenge.Id,binding));
                Assert.True(await provisioning.AdmitActivationAsync(request,scopeSubject,actor,DateTimeOffset.UtcNow,default,adminScopedStaff:true));
                await provisioning.CompleteActivationAsync(request,actor,true,DateTimeOffset.UtcNow,default);
                db.Users.Add(new UserRow{Id=person,OidcSubject=employeeSubjects[i],CreatedAtUtc=DateTimeOffset.UtcNow});await db.SaveChangesAsync();
                Assert.Equal(StaffNominationOutcome.Created,(await new EfPartnerStaffNominations(db).NominateAsync(kind,partner,nomination,person,actor,DateTimeOffset.UtcNow,default)).Outcome);
                employeeNominations.Add((kind,partner,nomination));
            }
        }
        var sms = new FixtureSms(Required("OTP_FIXTURE_CODE"), [.. mobiles, "09120000002", "09120000003", "09120000004"]);
        var operations = new OtpIssuerOperations(new OtpDeliveryCoordinator(store, sms));
        using var cert = X509Certificate2.CreateFromPemFile(Required("OTP_FIXTURE_CERT"), Required("OTP_FIXTURE_KEY"));
        var builder = WebApplication.CreateBuilder();
        if(employeeSubjects.Length>0)foreach(var kind in new[]{"Bank","Organization"}){
            builder.Configuration["PartnerStaff:"+kind+"EmployeePortalEnabled"]="true";
            builder.Configuration["IdentityOtp:"+kind+"EmployeePhoneClaimsEnabled"]="true";
        }
        builder.WebHost.ConfigureKestrel(server => server.ListenLocalhost(
            int.Parse(Required("OTP_FIXTURE_PORT"), System.Globalization.CultureInfo.InvariantCulture),
            listen => listen.UseHttps(cert)));
        builder.Services.AddOtpIssuerBridgeCandidate(options);
        builder.Services.AddSingleton(registry);
        if (staffEnabled)
        {
            builder.Services.AddDbContext<CharkhooneDbContext>(db => db.UseNpgsql(isolated.Factory.ConnectionString));
            builder.Services.AddScoped<EfCentralAccountProvisioning>();
            var admission = new StaffInitialPasswordAdmission(options, [Required("OTP_FIXTURE_STAFF_CLIENT")],
                (Environment.GetEnvironmentVariable("OTP_FIXTURE_STAFF_ROLES") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries),
                Required("OTP_FIXTURE_CUSTOMER_ROLE"));
            builder.Services.AddSingleton<IStaffInitialPasswordFlowResolver>(sp => new KeycloakStaffInitialPasswordFlowResolver(
                options, Required("OTP_FIXTURE_EVIDENCE_CLIENT"), Required("OTP_FIXTURE_EVIDENCE_SECRET"),
                admission, sp.GetRequiredService<IServiceScopeFactory>(), registry));
            builder.Services.AddSingleton(sp => new KeycloakStaffLoginFlowResolver(options, Required("OTP_FIXTURE_EVIDENCE_CLIENT"),
                Required("OTP_FIXTURE_EVIDENCE_SECRET"), [Required("OTP_FIXTURE_STAFF_CLIENT")],
                (Environment.GetEnvironmentVariable("OTP_FIXTURE_STAFF_ROLES") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries),
                Required("OTP_FIXTURE_CUSTOMER_ROLE"), sp.GetRequiredService<IServiceScopeFactory>(), registry, recoveryEnabled: true));
        }
        builder.Services.AddSingleton(sp => new KeycloakOtpRegistrationFlowResolver(options, Required("OTP_FIXTURE_EVIDENCE_CLIENT"),
            Required("OTP_FIXTURE_EVIDENCE_SECRET"), loginResolver, sp.GetService<IStaffInitialPasswordFlowResolver>(),
            sp.GetService<KeycloakStaffLoginFlowResolver>()));
        builder.Services.AddSingleton<IOtpIssuerFlowResolver>(sp => sp.GetRequiredService<KeycloakOtpRegistrationFlowResolver>());
        builder.Services.AddSingleton<IOtpRegistrationFlowResolver>(sp => sp.GetRequiredService<KeycloakOtpRegistrationFlowResolver>());
        builder.Services.AddSingleton<IOtpIssuerOperations>(operations);
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapOtpIssuerBridgeCandidate();
        app.MapOtpMobileLookupCandidate();
        app.MapOtpRegistrationCandidate();
        if (staffEnabled)
        {
            app.MapStaffInitialPasswordCandidate();
            app.MapStaffPhoneClaimCandidate([Required("OTP_FIXTURE_STAFF_CLIENT"), Required("OTP_FIXTURE_INTERNAL_ROLE_CLIENT")]);
            app.MapStaffLoginLookupCandidate([Required("OTP_FIXTURE_STAFF_CLIENT")]);
            if (partnerEnabled) app.MapPartnerPhoneClaimCandidate([Required("OTP_FIXTURE_STAFF_CLIENT"),..employeeClients]);
        }
        await app.StartAsync();
        await File.WriteAllTextAsync(Required("OTP_FIXTURE_READY"), "ready");
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var age = Required("OTP_FIXTURE_AGE");
        var aged = false;
        var repeatAged = false;
        var staffAged = false;
        var activated = false;
        var permissionsVerified = false;
        var permissionTokenPath = Environment.GetEnvironmentVariable("OTP_FIXTURE_PERMISSION_TOKEN");
        var customerTokenPath = Required("OTP_FIXTURE_CUSTOMER_TOKENS");
        var customerPanelVerified = false;
        var revokeSignal=Environment.GetEnvironmentVariable("OTP_FIXTURE_EMPLOYEE_REVOKE");
        var employeeRevoked=false;
        while (!File.Exists(Required("OTP_FIXTURE_STOP")))
        {
            if(!employeeRevoked&&employeeNominations.Count>0&&revokeSignal is not null&&File.Exists(revokeSignal)){
                await using var db=new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(isolated.Factory.ConnectionString).Options);
                var staff=new EfPartnerStaffNominations(db);
                foreach(var (kind,partner,nomination) in employeeNominations)
                    Assert.Equal(StaffNominationOutcome.Existing,(await staff.CancelAsync(kind,partner,nomination,actor,DateTimeOffset.UtcNow,default)).Outcome);
                employeeRevoked=true;await File.WriteAllTextAsync(revokeSignal+".done","done");
            }
            if (staffEnabled && !activated && File.Exists(Required("OTP_FIXTURE_ACTIVATE")))
            {
                // Real API endpoints, real PostgreSQL and real disposable issuer.
                // Authentication of the central operator is a test-only fixture.
                using var host = isolated.Factory.WithWebHostBuilder(web =>
                {
                    foreach (var flag in new[] { "CentralAccountProvisioning:Enabled", "CentralAccountProvisioning:ActivationEnabled",
                        "IdentityOtp:StaffInitialPasswordEnabled", "InternalStaffRegistry:IdentityBindingEnabled",
                        "InternalStaffRegistry:NominationsEnabled" }) web.UseSetting(flag, "true");
                    web.UseSetting("Authentication:Authority", authority);
                    web.UseSetting("Authentication:Audience", "charkhoone-api");
                    web.UseSetting("KeycloakAdmin:BaseUrl", new Uri(authority).GetLeftPart(UriPartial.Authority) + "/");
                    web.UseSetting("KeycloakAdmin:Realm", realm);
                    web.UseSetting("KeycloakAdmin:ClientId", Required("OTP_FIXTURE_ACTIVATION_CLIENT"));
                    web.UseSetting("KeycloakAdmin:ClientSecret", Required("OTP_FIXTURE_ACTIVATION_SECRET"));
                    web.ConfigureServices(services =>
                    {
                        services.AddTransient<IClaimsTransformation, CentralFixtureRole>();
                        services.AddSingleton(registry);
                        services.AddSingleton(options);
                        services.AddSingleton(app.Services.GetRequiredService<IStaffInitialPasswordFlowResolver>());
                    });
                });
                using var admin = host.CreateClient();
                admin.DefaultRequestHeaders.Add("X-Test-Subject", actorSubject);
                var path = $"/api/v1/admin/users/provisioning/{requestId:D}";
                Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync(path + "/activate", null)).StatusCode);
                Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync(path + "/activate", null)).StatusCode);
                var enabled = await admin.GetFromJsonAsync<ActivationProjection>(path);
                Assert.NotNull(enabled);
                Assert.Equal("activated", enabled.ActivationState);
                Assert.Equal("enabled", enabled.AccountState);
                Assert.True(enabled.BindingAvailable);
                Assert.Null(enabled.InternalUserId);
                Assert.Equal(HttpStatusCode.OK, (await admin.PutAsync($"/api/v1/admin/users/{staffSubject}/internal-identity", null)).StatusCode);
                var bound = await admin.GetFromJsonAsync<ActivationProjection>(path);
                Assert.NotNull(bound);
                Assert.NotNull(bound.InternalUserId);
                Assert.False(bound.BindingAvailable);
                await using var verify = new CharkhooneDbContext(
                    new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(isolated.Factory.ConnectionString).Options);
                Assert.Equal(staffSubject, (await verify.Users.SingleAsync(u => u.Id == bound.InternalUserId)).OidcSubject);
                Assert.Equal(4, await verify.AuditEvents.CountAsync(a => a.AggregateType == "CentralAccountProvisioning" && a.AggregateId == requestId));
                Assert.False(await verify.Database.SqlQuery<bool>($"""
                    SELECT EXISTS (SELECT 1 FROM internal_staff_nominations WHERE "UserId" = {bound.InternalUserId}) AS "Value"
                    """).SingleAsync());
                await File.WriteAllTextAsync(Required("OTP_FIXTURE_ACTIVATE") + ".done", "done", timeout.Token);
                activated = true;
            }
            if (!aged && File.Exists(age))
            {
                // Disposable fixture only. Advance the shared send window so
                // the new accounts can immediately exercise subsequent login.
                await using var ageCommand = new NpgsqlCommand("""
                    UPDATE identity_otp.challenges SET issued_utc_ticks = issued_utc_ticks - 610000000
                    WHERE purpose IN ('Registration', 'Login', 'InitialPassword')
                    """, setup);
                await ageCommand.ExecuteNonQueryAsync(timeout.Token);
                await File.WriteAllTextAsync(age + ".done", "done", timeout.Token);
                aged = true;
            }
            if (!repeatAged && File.Exists(age + ".repeat"))
            {
                // Disposable verified mobile account only, never production.
                await using var ageRepeat = new NpgsqlCommand("""
                    UPDATE identity_otp.challenges SET issued_utc_ticks = issued_utc_ticks - 610000000
                    WHERE purpose IN ('Registration', 'Login') AND mobile = '09120000002'
                    """, setup);
                Assert.True(await ageRepeat.ExecuteNonQueryAsync(timeout.Token) > 0);
                await File.WriteAllTextAsync(age + ".repeat.done", "done", timeout.Token);
                repeatAged = true;
            }
            if (staffEnabled && !staffAged && File.Exists(age + ".staff"))
            {
                await using var ageStaff = new NpgsqlCommand("""
                    UPDATE identity_otp.challenges SET issued_utc_ticks = issued_utc_ticks - 610000000
                    WHERE purpose = 'Login' AND mobile = '09120000004'
                    """, setup);
                Assert.Equal(1, await ageStaff.ExecuteNonQueryAsync(timeout.Token));
                await File.WriteAllTextAsync(age + ".staff.done", "done", timeout.Token);
                staffAged = true;
            }
            if (!customerPanelVerified && File.Exists(customerTokenPath))
            {
                // Real JWT handler, actual API and PostgreSQL. No test header
                // authentication or mocked account bootstrap is permitted here.
                using var host = isolated.Factory.WithWebHostBuilder(web =>
                {
                    web.UseSetting("Authentication:Authority", authority);
                    web.UseSetting("Authentication:Audience", "charkhoone-api");
                    web.ConfigureServices(services => services.AddAuthentication(auth =>
                    {
                        auth.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
                        auth.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
                        auth.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
                        auth.DefaultForbidScheme = JwtBearerDefaults.AuthenticationScheme;
                    }));
                });
                using var customer = host.CreateClient();
                var tokens = System.Text.Json.JsonSerializer.Deserialize<string[]>(
                    await File.ReadAllTextAsync(customerTokenPath, timeout.Token))!;
                File.Delete(customerTokenPath);
                Assert.Equal(5, tokens.Length);
                // The genuine web OTP token without the expected audience must
                // fail both bootstrap and writes, before the repaired tokens.
                using var invalidAudience = host.CreateClient();
                invalidAudience.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens[4]);
                Assert.Equal(HttpStatusCode.Unauthorized,
                    (await invalidAudience.GetAsync("/api/v1/mobile/bootstrap", timeout.Token)).StatusCode);
                Assert.Equal(HttpStatusCode.Unauthorized,
                    (await invalidAudience.PostAsync("/api/v1/mobile/account/activate", null, timeout.Token)).StatusCode);
                var ids = new List<Guid>();
                Assert.Equal(HttpStatusCode.Unauthorized,
                    (await customer.GetAsync("/api/v1/mobile/bootstrap", timeout.Token)).StatusCode);
                foreach (var token in tokens.Take(4))
                {
                    customer.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    Assert.Equal(HttpStatusCode.NoContent,
                        (await customer.PostAsync("/api/v1/mobile/account/activate", null, timeout.Token)).StatusCode);
                    using var bootstrap = await customer.GetAsync("/api/v1/mobile/bootstrap", timeout.Token);
                    Assert.Equal(HttpStatusCode.OK, bootstrap.StatusCode);
                    using var json = System.Text.Json.JsonDocument.Parse(await bootstrap.Content.ReadAsStringAsync(timeout.Token));
                    ids.Add(json.RootElement.GetProperty("userId").GetGuid());
                    Assert.Equal(HttpStatusCode.OK,
                        (await customer.GetAsync("/api/v1/mobile/account", timeout.Token)).StatusCode);
                    Assert.Equal(HttpStatusCode.OK,
                        (await customer.GetAsync("/api/v1/mobile/account/identity-status", timeout.Token)).StatusCode);
                }
                Assert.NotEqual(ids[0], ids[1]);
                Assert.Equal(ids[0], ids[2]);
                Assert.Equal(ids[1], ids[3]);
                await File.WriteAllTextAsync(customerTokenPath + ".done", "done", timeout.Token);
                customerPanelVerified = true;
            }
            if (staffEnabled && !permissionsVerified && !string.IsNullOrEmpty(permissionTokenPath) && File.Exists(permissionTokenPath))
            {
                Assert.True(activated);
                // Only the central operator is synthetic. Staff requests below
                // use the actual API's JwtBearer handler and issuer discovery/JWKS.
                void ConfigureAccess(IWebHostBuilder web)
                {
                    foreach (var flag in new[] { "CentralAccountProvisioning:Enabled",
                        "IdentityOtp:StaffInitialPasswordEnabled", "InternalStaffRegistry:NominationsEnabled",
                        "InternalStaffRegistry:DirectoryPermissionsEnabled", "InternalStaffRegistry:DirectoryRuntimeEnabled",
                        "CentralPartnerDirectory:BanksEnabled", "CentralPartnerDirectory:OrganizationsEnabled" })
                        web.UseSetting(flag, "true");
                    web.UseSetting("Authentication:Authority", authority);
                    web.UseSetting("Authentication:Audience", "charkhoone-api");
                    web.UseSetting("KeycloakAdmin:BaseUrl", new Uri(authority).GetLeftPart(UriPartial.Authority) + "/");
                    web.UseSetting("KeycloakAdmin:Realm", realm);
                    web.UseSetting("KeycloakAdmin:ClientId", Required("OTP_FIXTURE_ACTIVATION_CLIENT"));
                    web.UseSetting("KeycloakAdmin:ClientSecret", Required("OTP_FIXTURE_ACTIVATION_SECRET"));
                    web.ConfigureServices(services =>
                    {
                        services.AddSingleton(registry);
                        services.AddSingleton(options);
                    });
                }
                using var adminHost = isolated.Factory.WithWebHostBuilder(web =>
                {
                    ConfigureAccess(web);
                    web.ConfigureServices(services => services.AddTransient<IClaimsTransformation, CentralFixtureRole>());
                });
                using var staffHost = isolated.Factory.WithWebHostBuilder(web =>
                {
                    ConfigureAccess(web);
                    web.UseSetting("InternalStaffRegistry:ScopedIssuerRoleRequired", "true");
                    web.ConfigureServices(services => services.AddAuthentication(auth =>
                    {
                        auth.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
                        auth.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
                        auth.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
                        auth.DefaultForbidScheme = JwtBearerDefaults.AuthenticationScheme;
                    }));
                });
                using var admin = adminHost.CreateClient();
                admin.DefaultRequestHeaders.Add("X-Test-Subject", actorSubject);
                using var staff = staffHost.CreateClient();
                using var unsigned = staffHost.CreateClient();
                using var forged = staffHost.CreateClient();
                var tokens = System.Text.Json.JsonSerializer.Deserialize<string[]>(await File.ReadAllTextAsync(permissionTokenPath, timeout.Token))!;
                File.Delete(permissionTokenPath);
                Assert.Equal(4, tokens.Length);
                var bearer = tokens[0];
                using var roleless = staffHost.CreateClient();
                using var wrongClient = staffHost.CreateClient();
                using var legacyClient = staffHost.CreateClient();
                roleless.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens[1]);
                wrongClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens[2]);
                legacyClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens[3]);
                staff.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
                unsigned.DefaultRequestHeaders.Add("X-Test-Subject", staffSubject!);
                unsigned.DefaultRequestHeaders.Add("X-Test-Phone", "09120000004");
                unsigned.DefaultRequestHeaders.Add("X-Test-Phone-Verified", "true");
                var parts = bearer.Split('.');
                Assert.Equal(3, parts.Length);
                Assert.NotEmpty(parts[2]);
                parts[2] = (parts[2][0] == 'A' ? 'B' : 'A') + parts[2][1..];
                forged.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", string.Join('.', parts));
                const string panel = "/api/v1/internal-staff/directories/panel-access";
                const string banks = "/api/v1/internal-staff/directories/banks";
                const string organizations = "/api/v1/internal-staff/directories/organizations";
                Assert.Equal(HttpStatusCode.Unauthorized, (await unsigned.GetAsync(panel, timeout.Token)).StatusCode);
                Assert.Equal(HttpStatusCode.Unauthorized, (await forged.GetAsync(panel, timeout.Token)).StatusCode);
                Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(panel, timeout.Token)).StatusCode);
                await using var verify = new CharkhooneDbContext(
                    new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(isolated.Factory.ConnectionString).Options);
                var target = await verify.Users.SingleAsync(u => u.OidcSubject == staffSubject, timeout.Token);
                var nomination = $"/api/v1/admin/internal-staff/nomination/{Guid.NewGuid():D}";
                var grant = nomination + "/directory-permissions";
                Assert.Equal(HttpStatusCode.Forbidden, (await staff.PutAsJsonAsync(nomination, new { userId = target.Id }, timeout.Token)).StatusCode);
                Assert.Equal(HttpStatusCode.Created, (await admin.PutAsJsonAsync(nomination, new { userId = target.Id }, timeout.Token)).StatusCode);
                Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(panel, timeout.Token)).StatusCode);
                Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(grant,
                    new { canReadBanks = true, canReadOrganizations = false, canReadBrokerages = false }, timeout.Token)).StatusCode);
                Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync(panel, timeout.Token)).StatusCode);
                Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync(banks, timeout.Token)).StatusCode);
                Assert.Equal(HttpStatusCode.Forbidden, (await roleless.GetAsync(banks, timeout.Token)).StatusCode);
                Assert.Equal(HttpStatusCode.Forbidden, (await wrongClient.GetAsync(banks, timeout.Token)).StatusCode);
                Assert.Equal(HttpStatusCode.Forbidden, (await legacyClient.GetAsync(banks, timeout.Token)).StatusCode);
                Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(organizations, timeout.Token)).StatusCode);
                Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync(grant + "/revoke", null, timeout.Token)).StatusCode);
                // The exact same valid signed token no longer grants the revoked access.
                Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(panel, timeout.Token)).StatusCode);
                Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(banks, timeout.Token)).StatusCode);
                await File.WriteAllTextAsync(permissionTokenPath + ".done", "done", timeout.Token);
                permissionsVerified = true;
            }
            await Task.Delay(200, timeout.Token);
        }
        await app.StopAsync();
        Assert.Equal(staffEnabled ? 11 : 8, sms.Calls);
        Assert.True(repeatAged);
        Assert.Equal(staffEnabled, staffAged);
        Assert.Equal(staffEnabled && !string.IsNullOrEmpty(permissionTokenPath), permissionsVerified);
        Assert.True(customerPanelVerified);
        Assert.Equal(staffEnabled, activated);
        if (staffEnabled)
        {
            await using var staff = new NpgsqlCommand("""
                SELECT count(*) FROM identity_otp.mobile_bindings b
                JOIN identity_otp.challenges c ON c.id = b.registration_challenge_id
                WHERE b.realm = @realm AND b.mobile = '09120000004' AND b.state = 'Reserved'
                  AND b.binding_purpose = 'InitialPassword' AND b.subject IS NULL AND b.password_write_claimed AND b.password_confirmed
                  AND b.reserved_subject = @subject AND c.subject = @subject
                  AND c.purpose = 'InitialPassword' AND c.state = 'Consumed'
                  AND c.attempts = 2 AND c.revision = 3
                """, setup);
            staff.Parameters.AddWithValue("realm", realm);
            staff.Parameters.AddWithValue("subject", staffSubject!);
            Assert.Equal(1L, await staff.ExecuteScalarAsync());
            await using var staffTotal = new NpgsqlCommand(
                "SELECT count(*) FROM identity_otp.challenges WHERE purpose = 'InitialPassword'", setup);
            Assert.Equal((partnerEnabled ? 2L : 1L)+employeeSubjects.Length, await staffTotal.ExecuteScalarAsync());
            Assert.Null(await registry.FindBoundSubjectAsync(realm, "09120000004"));
            await using var staffLogin = new NpgsqlCommand("""
                SELECT count(*) FROM identity_otp.challenges WHERE realm = @realm AND subject = @subject
                    AND mobile = '09120000004' AND purpose = 'Login' AND state = 'Consumed'
                    AND attempts = 2 AND revision = 3
                """, setup);
            staffLogin.Parameters.AddWithValue("realm", realm);
            staffLogin.Parameters.AddWithValue("subject", staffSubject!);
            Assert.Equal(1L, await staffLogin.ExecuteScalarAsync());
            await using var staffRecovery = new NpgsqlCommand("""
                SELECT count(*) FROM identity_otp.challenges WHERE realm = @realm AND subject = @subject
                    AND mobile = '09120000004' AND purpose = 'PasswordRecovery' AND state = 'Consumed'
                    AND attempts = 2 AND revision = 3
                """, setup);
            staffRecovery.Parameters.AddWithValue("realm", realm);
            staffRecovery.Parameters.AddWithValue("subject", staffSubject!);
            Assert.Equal(1L, await staffRecovery.ExecuteScalarAsync());
        }
        // Customer recovery is no longer enabled: even forged requests must
        // not create a challenge. The staff recovery above remains unchanged.
        await using var recovery = new NpgsqlCommand("""
            SELECT count(*) FROM identity_otp.challenges
            WHERE purpose = 'PasswordRecovery'
              AND mobile IN ('09120000000', '09120000001', '09120000002', '09120000003')
            """, setup);
        Assert.Equal(0L, await recovery.ExecuteScalarAsync());
        await using var recoveryTotal = new NpgsqlCommand(
            "SELECT count(*) FROM identity_otp.challenges WHERE purpose = 'PasswordRecovery'", setup);
        Assert.Equal(staffEnabled ? 1L : 0L, await recoveryTotal.ExecuteScalarAsync());
        // The rejected customer UPDATE_PASSWORD action uses one normal OTP
        // login proof, not a recovery challenge or a credential operation.
        await using var blockedActionLogin = new NpgsqlCommand("""
            SELECT count(*) FROM identity_otp.challenges
            WHERE purpose = 'Login' AND state = 'Consumed' AND attempts = 1 AND revision = 2
              AND mobile = '09120000000' AND subject = @subject
            """, setup);
        blockedActionLogin.Parameters.AddWithValue("subject", subjects[0]);
        Assert.Equal(1L, await blockedActionLogin.ExecuteScalarAsync());
        await using var check = new NpgsqlCommand("""
            SELECT count(*) FROM identity_otp.challenges
            WHERE purpose = 'Login' AND state = 'Consumed' AND attempts = 2 AND revision = 3
            """, setup);
        // The extra mobile re-login is intentional: it proves that the
        // reviewed offline_access-only account still passes OTP admission.
        // Demand one further consumed login, not merely a larger range.
        Assert.Equal(staffEnabled ? 6L : 5L, await check.ExecuteScalarAsync());
        await using var total = new NpgsqlCommand(
            "SELECT count(*) FROM identity_otp.challenges WHERE purpose = 'Login'", setup);
        Assert.Equal(staffEnabled ? 7L : 6L, await total.ExecuteScalarAsync());
        // The roleless mobile registration then logs in through web and mobile
        // with two distinct bound authentication sessions, not one replay.
        await using var offlineRepeat = new NpgsqlCommand("""
            SELECT count(*) FROM (
                SELECT c.subject FROM identity_otp.challenges c
                JOIN identity_otp.mobile_bindings b
                  ON b.realm = c.realm AND b.mobile = c.mobile AND b.subject = c.subject
                WHERE c.realm = @realm AND c.mobile = '09120000002' AND b.state = 'Bound'
                  AND b.binding_purpose = 'Registration' AND c.purpose = 'Login'
                  AND c.state = 'Consumed' AND c.attempts = 2 AND c.revision = 3
                  AND c.client_id IN ('charkhoone-customer-web', 'charkhoone-mobile')
                GROUP BY c.subject
                HAVING count(*) = 2 AND count(DISTINCT c.client_id) = 2
                    AND count(DISTINCT c.auth_session_id) = 2
            ) exact
            """, setup);
        offlineRepeat.Parameters.AddWithValue("realm", realm);
        Assert.Equal(1L, await offlineRepeat.ExecuteScalarAsync());
        await using var registrations = new NpgsqlCommand("""
            SELECT count(*) FROM identity_otp.mobile_bindings b
            JOIN identity_otp.challenges c ON c.id = b.registration_challenge_id
            WHERE b.mobile IN ('09120000002', '09120000003') AND b.state = 'Bound'
              AND b.subject = b.reserved_subject AND c.purpose = 'Registration'
              AND c.state = 'Consumed' AND c.attempts = 2 AND c.revision = 3
            """, setup);
        Assert.Equal(2L, await registrations.ExecuteScalarAsync());
    }

    private sealed record ActivationProjection(string ActivationState, string? AccountState, bool BindingAvailable, Guid? InternalUserId);

    private sealed class CentralFixtureRole : IClaimsTransformation
    {
        public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
        {
            if (principal.Identity is ClaimsIdentity identity &&
                principal.FindFirstValue("sub")?.StartsWith("staff-fixture-admin-", StringComparison.Ordinal) == true &&
                !principal.HasClaim(c => c.Type == "realm_access"))
                identity.AddClaim(new Claim("realm_access", """{"roles":["platform-admin"]}"""));
            return Task.FromResult(principal);
        }
    }

    private sealed class FixtureSms(string path, string[] allowedMobiles) : IOtpSmsTransport
    {
        private int calls;
        public int Calls => calls;
        public async Task<OtpSmsResult> SendAsync(string mobile, string code, CancellationToken ct = default)
        {
            Assert.Contains(mobile, allowedMobiles);
            Assert.False(File.Exists(path));
            // Local disposable test directory, not an endpoint or a log.
            await File.WriteAllTextAsync(path, code, ct);
            return new(OtpSmsStatus.Accepted, Interlocked.Increment(ref calls));
        }
    }
}
