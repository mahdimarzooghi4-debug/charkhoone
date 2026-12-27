using System.Security.Claims;
using Charkhoone.Infrastructure.IdentityMessaging;
using Charkhoone.Infrastructure.Partners;

namespace Charkhoone.Api.Identity;

// Phone ownership is not authentication strength, role or permission.
// Keep the existing signed phone-claim requirement, and for newly provisioned
// accounts independently require the exact activated central scope and OTP evidence.
public sealed class ScopedStaffPhoneEvidence(EfCentralAccountProvisioning provisioning,
    IServiceProvider services, IConfiguration configuration, KeycloakAdminUsersClient provider)
{
    public async Task<string?> VerifiedInternalSubjectAsync(ClaimsPrincipal principal, CancellationToken ct)
    {
        if (principal.Identity?.IsAuthenticated != true ||
            !string.Equals(principal.FindFirstValue("phone_number_verified"), "true", StringComparison.OrdinalIgnoreCase) ||
            principal.FindFirstValue("phone_number") is not { Length: > 0 } mobile ||
            string.IsNullOrWhiteSpace(mobile) ||
            principal.FindFirstValue("sub") is not { Length: > 0 } subject) return null;

        // An ingress role is not a permission; strict mode accepts only this
        // exact app role and admin web token, backed by activated provisioning.
        var strict = configuration.GetValue<bool>("InternalStaffRegistry:ScopedIssuerRoleRequired");
        if (strict && (!principal.FindAll("charkhoone_roles").Select(c => c.Value).SequenceEqual(["internal-staff"]) ||
            !principal.FindAll("azp").Select(c => c.Value).SequenceEqual(["charkhoone-admin-web"])))
            return null;
        // Existing installations retain the legacy claim contract only while strict mode is off.
        if (!Guid.TryParse(subject, out var id) || !await provisioning.IsProvisionedSubjectAsync(id, ct))
            return strict ? null : subject;
        if (subject != id.ToString("D") ||
            principal.FindAll("sub").Count() != 1 || principal.FindAll("phone_number").Count() != 1 ||
            principal.FindAll("phone_number_verified").Count() != 1 ||
            !configuration.GetValue<bool>("IdentityOtp:StaffInitialPasswordEnabled") ||
            !configuration.GetValue<bool>("CentralAccountProvisioning:Enabled") ||
            services.GetService<PostgresVerifiedMobileRegistry>() is not { } registry ||
            services.GetService<OtpIssuerBridgeOptions>() is not { } issuer ||
            configuration["Authentication:Authority"]?.Trim().TrimEnd('/') != issuer.Authority ||
            configuration["KeycloakAdmin:Realm"]?.Trim() != issuer.Realm)
            return null;
        if (!await provisioning.IsActivatedSubjectAsync(id, ct) ||
            await provisioning.FindInitialPasswordRequestAsync(id, mobile, ct) is not { } request)
            return null;
        var row = await provisioning.ReadAsync(request, ct);
        if (row is null || row.Category != "internal-staff" || row.Subject != id ||
            row.State != "created" || row.ActivationState != "activated" ||
            !await registry.HasConfirmedStaffPasswordAsync(issuer.Realm, mobile, subject, ct))
            return null;
        return await provider.ReadAccountStateAsync(subject, ct) == KeycloakAccountState.Enabled ? subject : null;
    }
}
