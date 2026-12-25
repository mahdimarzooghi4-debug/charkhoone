using Charkhoone.Api.Identity;
using Charkhoone.Application.IdentityMessaging;
using Charkhoone.Infrastructure.IdentityMessaging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public sealed class OtpRegistrationRuntimeTests
{
    [Fact]
    public void RegistrationIsOffByDefaultAndRequiresConfiguration()
    {
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder().Build();
        Assert.False(services.AddOtpRegistrationRuntime(config));
        Assert.Empty(services);
        config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["IdentityOtp:Enabled"] = "true",
        }).Build();
        Assert.Throws<InvalidOperationException>(() => services.AddOtpRegistrationRuntime(config));
    }

    [Theory]
    [InlineData(null, "customer", true)]
    [InlineData("91ae675c-cac2-4860-a606-d0ca775cad84", "customer,91ae675c-cac2-4860-a606-d0ca775cad84", true)]
    [InlineData("91ae675c-cac2-4860-a606-d0ca775cad84", "customer", false)]
    [InlineData("offline_access", "customer,offline_access", false)]
    [InlineData("00000000-0000-0000-0000-000000000000", "customer,00000000-0000-0000-0000-000000000000", false)]
    public void OfflineRoleIsOptionalAndMustBeAnExactExplicitlyAllowedId(string? roleId, string allowed, bool valid)
    {
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Authentication:Authority"] = "https://issuer.example/realms/test",
            ["Authentication:Audience"] = "application",
            ["IdentityOtp:Enabled"] = "true",
            ["IdentityOtp:BridgeAudience"] = "bridge",
            ["IdentityOtp:ServiceClient"] = "issuer",
            ["IdentityOtp:ServiceSubject"] = "service-subject",
            ["IdentityOtp:Realm"] = "test",
            ["IdentityOtp:AllowedClients"] = "charkhoone-customer-web,charkhoone-mobile",
            ["IdentityOtp:EvidenceClient"] = "evidence",
            ["IdentityOtp:EvidenceSecret"] = "fixture",
            ["IdentityOtp:CustomerRoleId"] = "customer",
            ["IdentityOtp:AllowedRoleIds"] = allowed,
            ["IdentityOtp:CustomerOfflineAccessRoleId"] = roleId,
            ["IdentityOtp:ConnectionString"] = "Host=localhost;Database=fixture;Username=fixture",
            ["IdentityOtp:MacKeyId"] = "fixture",
            ["IdentityOtp:MacKeyBase64"] = Convert.ToBase64String(new byte[32]),
            ["IdentityMessaging:Mode"] = "SmsIr"
        }).Build();
        if (valid) Assert.True(services.AddOtpRegistrationRuntime(config));
        else Assert.Throws<InvalidOperationException>(() => services.AddOtpRegistrationRuntime(config));
    }

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, false, false)]
    [InlineData(true, true, false, false)]
    [InlineData(true, true, true, true)]
    [InlineData(true, false, true, false)]
    public async Task OptInMapsOnlyServiceAuthorizedInternalRoutes(bool staffEnabled, bool staffLoginEnabled, bool staffRecoveryEnabled, bool partnerClaimsEnabled)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Authentication:Authority"] = "https://issuer.example/realms/test",
            ["Authentication:Audience"] = "application",
            ["IdentityOtp:Enabled"] = "true",
            ["IdentityOtp:BridgeAudience"] = "bridge",
            ["IdentityOtp:ServiceClient"] = "issuer",
            ["IdentityOtp:ServiceSubject"] = "service-subject",
            ["IdentityOtp:Realm"] = "test",
            ["IdentityOtp:AllowedClients"] = "web,mobile",
            ["IdentityOtp:EvidenceClient"] = "evidence",
            ["IdentityOtp:EvidenceSecret"] = "fixture",
            ["IdentityOtp:CustomerRoleId"] = "customer",
            ["IdentityOtp:AllowedRoleIds"] = "customer",
            ["IdentityOtp:ConnectionString"] = "Host=localhost;Database=fixture;Username=fixture",
            ["IdentityOtp:MacKeyId"] = "fixture",
            ["IdentityOtp:MacKeyBase64"] = Convert.ToBase64String(new byte[32]),
            ["IdentityMessaging:Mode"] = "SmsIr",
            ["IdentityMessaging:SmsIr:ApiKey"] = "fixture",
            ["IdentityMessaging:SmsIr:TemplateId"] = "1",
        });
        if (staffEnabled)
        {
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["CentralAccountProvisioning:Enabled"] = "true",
                ["IdentityOtp:StaffInitialPasswordEnabled"] = "true",
                ["IdentityOtp:StaffLoginEnabled"] = staffLoginEnabled.ToString(),
                ["IdentityOtp:StaffRecoveryEnabled"] = staffRecoveryEnabled.ToString(),
                ["IdentityOtp:PartnerPhoneClaimsEnabled"] = partnerClaimsEnabled.ToString(),
                ["IdentityOtp:StaffInitialPasswordClients"] = "web",
                ["IdentityOtp:StaffInitialPasswordAllowedRoleIds"] = "",
            });
        }
        builder.Services.AddSingleton<IOtpSmsTransport>(_ => SmsIrOtpTransport.FromConfiguration(builder.Configuration));
        if (staffRecoveryEnabled && !staffLoginEnabled)
        {
            Assert.Throws<InvalidOperationException>(() => builder.Services.AddOtpRegistrationRuntime(builder.Configuration));
            return;
        }
        Assert.True(builder.Services.AddOtpRegistrationRuntime(builder.Configuration));
        await using var app = builder.Build();
        app.MapOtpRegistrationRuntime();
        Assert.IsType<KeycloakOtpRegistrationFlowResolver>(app.Services.GetRequiredService<IOtpIssuerFlowResolver>());
        Assert.Same(app.Services.GetRequiredService<IOtpIssuerFlowResolver>(),
            app.Services.GetRequiredService<IOtpRegistrationFlowResolver>());
        Assert.IsType<OtpIssuerOperations>(app.Services.GetRequiredService<IOtpIssuerOperations>());
        var routes = ((IEndpointRouteBuilder)app).DataSources.SelectMany(s => s.Endpoints)
            .OfType<RouteEndpoint>().ToArray();
        Assert.Equal((staffLoginEnabled ? 11 : staffEnabled ? 10 : 6) + (partnerClaimsEnabled ? 1 : 0), routes.Length);
        Assert.Equal(partnerClaimsEnabled, routes.Any(r => r.RoutePattern.RawText == "/internal/identity/otp/partner-phone-claim"));
        Assert.Equal(staffLoginEnabled, routes.Any(r => r.RoutePattern.RawText == "/internal/identity/otp/staff-identify"));
        Assert.Equal(staffEnabled, routes.Any(r => r.RoutePattern.RawText == "/internal/identity/otp/staff-phone-claim"));
        Assert.Equal(staffEnabled, routes.Any(r => r.RoutePattern.RawText == "/internal/identity/otp/staff-initial-password/confirm-password"));
        Assert.Equal(staffEnabled, routes.Any(r => r.RoutePattern.RawText == "/internal/identity/otp/staff-initial-password/claim-write"));
        Assert.Equal(staffEnabled, routes.Any(r => r.RoutePattern.RawText == "/internal/identity/otp/staff-initial-password/reserve"));
        Assert.Equal(staffEnabled, app.Services.GetService<IStaffInitialPasswordFlowResolver>() is not null);
        Assert.All(routes, route =>
        {
            Assert.StartsWith("/internal/identity/otp/", route.RoutePattern.RawText);
            Assert.Contains(route.Metadata.GetOrderedMetadata<IAuthorizeData>(), a => a.Policy == OtpIssuerBridge.Policy);
        });
    }
}
