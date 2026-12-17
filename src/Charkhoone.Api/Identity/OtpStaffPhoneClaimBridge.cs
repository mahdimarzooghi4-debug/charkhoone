using System.Text.Json.Serialization;
using Charkhoone.Infrastructure.IdentityMessaging;
using Charkhoone.Infrastructure.Partners;
using Microsoft.AspNetCore.Mvc;

namespace Charkhoone.Api.Identity;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StaffPhoneClaimRequest(string Realm, string ClientId, string Subject);

public static class OtpStaffPhoneClaimBridge
{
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
