using System.Security.Cryptography;
using Charkhoone.Application.IdentityMessaging;
using Charkhoone.Infrastructure.IdentityMessaging;
using Npgsql;

namespace Charkhoone.Api.Identity;

// Explicit opt-in. The identity database and issuer credentials are provisioned
// separately; no schema, budget, Keycloak flow or SMS is created at startup.
public static class OtpRegistrationRuntime
{
    public static bool AddOtpRegistrationRuntime(this IServiceCollection services, IConfiguration config)
    {
        if (!config.GetValue<bool>("IdentityOtp:Enabled")) return false;
        string Required(string key) => !string.IsNullOrWhiteSpace(config[key])
            ? config[key]!.Trim() : throw new InvalidOperationException($"Missing {key}.");
        string[] List(string key) => Required(key).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

        var settings = new OtpIssuerBridgeOptions(Required("Authentication:Authority"),
            Required("IdentityOtp:BridgeAudience"), Required("Authentication:Audience"),
            Required("IdentityOtp:ServiceClient"), Required("IdentityOtp:ServiceSubject"),
            Required("IdentityOtp:Realm"), List("IdentityOtp:AllowedClients"));
        var evidenceClient = Required("IdentityOtp:EvidenceClient");
        var evidenceSecret = Required("IdentityOtp:EvidenceSecret");
        var customerRole = Required("IdentityOtp:CustomerRoleId");
        var allowedRoles = List("IdentityOtp:AllowedRoleIds");
        var offlineRole = config["IdentityOtp:CustomerOfflineAccessRoleId"];
        if (string.IsNullOrWhiteSpace(offlineRole)) offlineRole = null;
        if (offlineRole is not null &&
            (!Guid.TryParseExact(offlineRole, "D", out var offlineId) || offlineId == Guid.Empty ||
             offlineRole != offlineId.ToString("D") || offlineRole == customerRole || !allowedRoles.Contains(offlineRole, StringComparer.Ordinal)))
            throw new InvalidOperationException("Exact customer offline-access role must be explicitly allowed.");
        var connection = Required("IdentityOtp:ConnectionString");
        var keyId = Required("IdentityOtp:MacKeyId");
        var encodedKey = Required("IdentityOtp:MacKeyBase64");
        var key = Convert.FromBase64String(encodedKey);
        try
        {
            if (key.Length < 32) throw new InvalidOperationException("OTP MAC key must contain at least 256 bits.");
        }
        finally { CryptographicOperations.ZeroMemory(key); }
        if (config["IdentityMessaging:Mode"] != "SmsIr")
            throw new InvalidOperationException("OTP registration requires the configured SMS transport.");

        services.AddOtpIssuerBridgeCandidate(settings);
        services.AddSingleton(_ => new OtpDatabase(NpgsqlDataSource.Create(connection)));
        services.AddSingleton(_ =>
        {
            var bytes = Convert.FromBase64String(encodedKey);
            try { return new OtpChallengeKernel(keyId, bytes); }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        });
        services.AddSingleton(sp => new PostgresOtpChallengeStore(
            sp.GetRequiredService<OtpDatabase>().Source, sp.GetRequiredService<OtpChallengeKernel>()));
        services.AddSingleton(sp => new PostgresVerifiedMobileRegistry(sp.GetRequiredService<OtpDatabase>().Source));
        services.AddSingleton(sp =>
        {
            if (sp.GetRequiredService<IOtpSmsTransport>() is not SmsIrOtpTransport transport)
                throw new InvalidOperationException("The OTP SMS transport is unavailable.");
            return new OtpDeliveryCoordinator(sp.GetRequiredService<PostgresOtpChallengeStore>(), transport);
        });
        services.AddSingleton<IOtpIssuerOperations, OtpIssuerOperations>();
        services.AddSingleton(sp => new KeycloakOtpLoginFlowResolver(settings, evidenceClient, evidenceSecret,
            customerRole, allowedRoles, sp.GetRequiredService<PostgresVerifiedMobileRegistry>(),
            sp.GetRequiredService<ILogger<KeycloakOtpLoginFlowResolver>>(), offlineRole));
        if (config.GetValue<bool>("IdentityOtp:StaffInitialPasswordEnabled"))
        {
            if (!config.GetValue<bool>("CentralAccountProvisioning:Enabled"))
                throw new InvalidOperationException("Staff initial password requires central provisioning.");
            // Explicit empty role list means no effective roles are permitted.
            var roleSetting = config["IdentityOtp:StaffInitialPasswordAllowedRoleIds"];
            if (roleSetting is null) throw new InvalidOperationException("Missing staff initial-password role policy.");
            var admission = new StaffInitialPasswordAdmission(settings, List("IdentityOtp:StaffInitialPasswordClients"),
                roleSetting.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries), customerRole);
            services.AddSingleton<IStaffInitialPasswordFlowResolver>(sp => new KeycloakStaffInitialPasswordFlowResolver(
                settings, evidenceClient, evidenceSecret, admission, sp.GetRequiredService<IServiceScopeFactory>(),
                sp.GetRequiredService<PostgresVerifiedMobileRegistry>()));
        }
        if (config.GetValue<bool>("IdentityOtp:BrokerageRoleEvidenceEnabled"))
        {
            if (!config.GetValue<bool>("IdentityOtp:StaffInitialPasswordEnabled"))
                throw new InvalidOperationException("Brokerage role evidence requires isolated staff onboarding.");
            services.AddSingleton<IBrokerageManagerRoleEvidence>(_ =>
                new KeycloakBrokerageManagerRoleEvidence(settings, evidenceClient, evidenceSecret));
        }
        if (config.GetValue<bool>("IdentityOtp:PartnerPhoneClaimsEnabled") && !config.GetValue<bool>("IdentityOtp:StaffInitialPasswordEnabled"))
            throw new InvalidOperationException("Partner phone claims require verified onboarding.");
        if (config.GetValue<bool>("IdentityOtp:StaffRecoveryEnabled") && !config.GetValue<bool>("IdentityOtp:StaffLoginEnabled"))
            throw new InvalidOperationException("Staff recovery requires staff login configuration.");
        if (config.GetValue<bool>("IdentityOtp:StaffLoginEnabled"))
        {
            if (!config.GetValue<bool>("IdentityOtp:StaffInitialPasswordEnabled"))
                throw new InvalidOperationException("Staff OTP login requires verified onboarding.");
            services.AddSingleton(sp => new KeycloakStaffLoginFlowResolver(settings, evidenceClient, evidenceSecret,
                List("IdentityOtp:StaffInitialPasswordClients"),
                (config["IdentityOtp:StaffInitialPasswordAllowedRoleIds"] ?? "").Split(',',
                    StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries), customerRole,
                sp.GetRequiredService<IServiceScopeFactory>(), sp.GetRequiredService<PostgresVerifiedMobileRegistry>(),
                config.GetValue<bool>("IdentityOtp:StaffRecoveryEnabled")));
        }
        services.AddSingleton(sp => new KeycloakOtpRegistrationFlowResolver(settings, evidenceClient, evidenceSecret,
            sp.GetRequiredService<KeycloakOtpLoginFlowResolver>(), sp.GetService<IStaffInitialPasswordFlowResolver>(),
            sp.GetService<KeycloakStaffLoginFlowResolver>()));
        services.AddSingleton<IOtpIssuerFlowResolver>(sp => sp.GetRequiredService<KeycloakOtpRegistrationFlowResolver>());
        services.AddSingleton<IOtpRegistrationFlowResolver>(sp => sp.GetRequiredService<KeycloakOtpRegistrationFlowResolver>());
        return true;
    }

    public static void MapOtpRegistrationRuntime(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapOtpIssuerBridgeCandidate();
        endpoints.MapOtpMobileLookupCandidate();
        endpoints.MapOtpRegistrationCandidate();
        if (endpoints.ServiceProvider.GetService<IStaffInitialPasswordFlowResolver>() is not null)
        {
            endpoints.MapStaffInitialPasswordCandidate();
            var config = endpoints.ServiceProvider.GetRequiredService<IConfiguration>();
            var staffClients = (config["IdentityOtp:StaffInitialPasswordClients"] ?? "")
                .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            endpoints.MapStaffPhoneClaimCandidate(staffClients);
            if (config.GetValue<bool>("IdentityOtp:PartnerPhoneClaimsEnabled"))
                endpoints.MapPartnerPhoneClaimCandidate(staffClients);
            if (endpoints.ServiceProvider.GetService<KeycloakStaffLoginFlowResolver>() is not null)
                endpoints.MapStaffLoginLookupCandidate(staffClients);
        }
    }

    private sealed class OtpDatabase(NpgsqlDataSource source) : IDisposable, IAsyncDisposable
    {
        public NpgsqlDataSource Source => source;
        public void Dispose() => source.Dispose();
        public ValueTask DisposeAsync() => source.DisposeAsync();
    }
}
