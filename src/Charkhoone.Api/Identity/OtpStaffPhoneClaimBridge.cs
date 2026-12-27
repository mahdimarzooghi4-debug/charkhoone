using System.Text.Json.Serialization;
using Charkhoone.Infrastructure.IdentityMessaging;
using Charkhoone.Infrastructure.Partners;
using Microsoft.AspNetCore.Mvc;

namespace Charkhoone.Api.Identity;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StaffPhoneClaimRequest(string Realm, string ClientId, string Subject);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PartnerPhoneClaimRequest(string Realm, string ClientId, string Subject, string Category);

public static class OtpStaffPhoneClaimBridge
{
    // Evidence only. The issuer does not obtain a new role or authentication
    // assurance from this endpoint; partner authorization remains independent.
    public static void MapPartnerPhoneClaimCandidate(this IEndpointRouteBuilder endpoints, IEnumerable<string> clients)
    {
        var allowed = new HashSet<string>(clients, StringComparer.Ordinal);
        endpoints.MapPost("/internal/identity/otp/partner-phone-claim",
            async (PartnerPhoneClaimRequest request, [FromServices] OtpIssuerBridgeOptions settings,
                [FromServices] EfCentralAccountProvisioning provisioning,
                [FromServices] PostgresVerifiedMobileRegistry registry, HttpContext http, CancellationToken ct) =>
            {
                http.Response.Headers["Cache-Control"] = "no-store";
                if (request.Realm != settings.Realm || request.ClientId is null ||
                    !allowed.Contains(request.ClientId) || !settings.IsAllowedClient(request.ClientId) ||
                    request.Category is not ("bank-manager" or "organization-manager" or "brokerage-manager" or "brokerage-staff" or "bank-staff" or "organization-staff") ||
                    (request.Category=="bank-staff" && (request.ClientId!="charkhoone-bank-web" ||
                      !http.RequestServices.GetRequiredService<IConfiguration>().GetValue<bool>("IdentityOtp:BankEmployeePhoneClaimsEnabled") ||
                      !http.RequestServices.GetRequiredService<IConfiguration>().GetValue<bool>("PartnerStaff:BankEmployeePortalEnabled"))) ||
                    (request.Category=="organization-staff" && (request.ClientId!="charkhoone-organization-web" ||
                      !http.RequestServices.GetRequiredService<IConfiguration>().GetValue<bool>("IdentityOtp:OrganizationEmployeePhoneClaimsEnabled") ||
                      !http.RequestServices.GetRequiredService<IConfiguration>().GetValue<bool>("PartnerStaff:OrganizationEmployeePortalEnabled"))) ||
                    (request.Category=="brokerage-staff" && (request.ClientId!="charkhoone-brokerage-web" ||
                      !http.RequestServices.GetRequiredService<IConfiguration>().GetValue<bool>("IdentityOtp:BrokerageEmployeePhoneClaimsEnabled") ||
                      !http.RequestServices.GetRequiredService<IConfiguration>().GetValue<bool>("BrokerageStaff:EmployeePortalEnabled"))) ||
                    (request.Category is not ("brokerage-staff" or "bank-staff" or "organization-staff") && StaffInitialPasswordAdmission.ExpectedPartnerCategory(request.ClientId) is { } category && category != request.Category) ||
                    !Guid.TryParseExact(request.Subject, "D", out var subject) || subject == Guid.Empty ||
                    request.Subject != subject.ToString("D")) return Results.StatusCode(403);
                var mobile = request.Category switch {
                    "brokerage-staff"=>await provisioning.FindActivatedBrokerageEmployeeMobileAsync(subject,ct),
                    "bank-staff"=>await provisioning.FindActivatedScopedPartnerEmployeeMobileAsync(CentralPartnerKind.Bank,subject,ct),
                    "organization-staff"=>await provisioning.FindActivatedScopedPartnerEmployeeMobileAsync(CentralPartnerKind.Organization,subject,ct),
                    _=>await provisioning.FindActivatedPartnerManagerMobileAsync(subject,request.Category,ct)
                };
                if (mobile is null || !await registry.HasConfirmedStaffPasswordAsync(settings.Realm, mobile, request.Subject, ct))
                    return Results.Ok(new { subject = request.Subject, mobile = (string?)null });
                return Results.Ok(new { subject = request.Subject, mobile });
            }).RequireAuthorization(OtpIssuerBridge.Policy);
    }

    public static void MapStaffLoginLookupCandidate(this IEndpointRouteBuilder endpoints, IEnumerable<string> clients)
    {
        var allowed = new HashSet<string>(clients, StringComparer.Ordinal);
        endpoints.MapPost("/internal/identity/otp/staff-identify",
            async (OtpMobileLookupRequest request, [FromServices] OtpIssuerBridgeOptions settings,
                [FromServices] EfCentralAccountProvisioning provisioning,
                [FromServices] PostgresVerifiedMobileRegistry registry, HttpContext http, CancellationToken ct) =>
            {
                http.Response.Headers["Cache-Control"] = "no-store";
                if (request.Realm != settings.Realm || request.ClientId is null ||
                    !allowed.Contains(request.ClientId) || !settings.IsAllowedClient(request.ClientId) ||
                    request.Mobile is null || request.Mobile.Length != 11 ||
                    !request.Mobile.StartsWith("09", StringComparison.Ordinal) || !request.Mobile.All(char.IsAsciiDigit))
                    return Results.StatusCode(403);
                var id = await provisioning.FindActivatedInternalStaffSubjectAsync(request.Mobile, ct);
                string? subject = id?.ToString("D");
                if (subject is not null &&
                    !await registry.HasConfirmedStaffPasswordAsync(settings.Realm, request.Mobile, subject, ct))
                    subject = null;
                return Results.Ok(new { subject });
            }).RequireAuthorization(OtpIssuerBridge.Policy);
    }

    // Only the trusted issuer service may ask for its authenticated session's
    // subject. This is phone evidence, never proof of MFA or a permission.
    public static void MapStaffPhoneClaimCandidate(this IEndpointRouteBuilder endpoints, IEnumerable<string> clients)
    {
        var allowed = new HashSet<string>(clients, StringComparer.Ordinal);
        endpoints.MapPost("/internal/identity/otp/staff-phone-claim",
            async (StaffPhoneClaimRequest request, [FromServices] OtpIssuerBridgeOptions settings,
                [FromServices] EfCentralAccountProvisioning provisioning,
                [FromServices] PostgresVerifiedMobileRegistry registry, HttpContext http, CancellationToken ct) =>
            {
                http.Response.Headers["Cache-Control"] = "no-store";
                if (request.Realm != settings.Realm || request.ClientId is null ||
                    !allowed.Contains(request.ClientId) || !settings.IsAllowedClient(request.ClientId) ||
                    !Guid.TryParseExact(request.Subject, "D", out var subject) || subject == Guid.Empty ||
                    request.Subject != subject.ToString("D")) return Results.StatusCode(403);
                var mobile = await provisioning.FindActivatedInternalStaffMobileAsync(subject, ct);
                if (mobile is null || !await registry.HasConfirmedStaffPasswordAsync(settings.Realm, mobile, request.Subject, ct))
                    return Results.Ok(new { subject = request.Subject, mobile = (string?)null });
                return Results.Ok(new { subject = request.Subject, mobile });
            }).RequireAuthorization(OtpIssuerBridge.Policy);
    }
}
