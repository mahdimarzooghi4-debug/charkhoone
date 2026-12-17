using System.Text.Json.Serialization;
using Charkhoone.Application.IdentityMessaging;
using Charkhoone.Infrastructure.IdentityMessaging;
using Microsoft.AspNetCore.Mvc;

namespace Charkhoone.Api.Identity;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StaffInitialPasswordReservationRequest(OtpIssuerFlow Flow, Guid ChallengeId);

public static class OtpStaffInitialPasswordBridge
{
    // Candidate: the reservation is never a password-set or login authorization.
    public static void MapStaffInitialPasswordCandidate(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/internal/identity/otp/staff-initial-password/reserve",
            async (StaffInitialPasswordReservationRequest request,
                [FromServices] IStaffInitialPasswordFlowResolver resolver,
                [FromServices] PostgresVerifiedMobileRegistry registry,
                HttpContext http, CancellationToken ct) =>
            {
                http.Response.Headers["Cache-Control"] = "no-store";
                if (request.ChallengeId == Guid.Empty || request.Flow is null) return Results.BadRequest();
                if (request.Flow.Purpose != nameof(OtpPurpose.InitialPassword)) return Results.StatusCode(403);
                var binding = await resolver.ResolveAsync(request.Flow, ct);
                if (binding is null || binding.Purpose != OtpPurpose.InitialPassword ||
                    binding.Realm != request.Flow.Realm || binding.ClientId != request.Flow.ClientId ||
                    binding.AuthenticationSessionId != request.Flow.SessionId)
                    return Results.StatusCode(403);
                var reserved = await registry.ReserveStaffInitialPasswordAsync(request.ChallengeId, binding, ct);
                return Results.Ok(new { reserved });
            }).RequireAuthorization(OtpIssuerBridge.Policy);
        endpoints.MapPost("/internal/identity/otp/staff-initial-password/claim-write",
            async (StaffInitialPasswordReservationRequest request,
                [FromServices] IStaffInitialPasswordFlowResolver resolver,
                [FromServices] PostgresVerifiedMobileRegistry registry,
                HttpContext http, CancellationToken ct) =>
            {
                http.Response.Headers["Cache-Control"] = "no-store";
                if (request.ChallengeId == Guid.Empty || request.Flow is null) return Results.BadRequest();
                if (request.Flow.Purpose != nameof(OtpPurpose.InitialPassword)) return Results.StatusCode(403);
                var binding = await resolver.ResolvePasswordWriteAsync(request.Flow, ct);
                if (binding is null || binding.Purpose != OtpPurpose.InitialPassword ||
                    binding.Realm != request.Flow.Realm || binding.ClientId != request.Flow.ClientId ||
                    binding.AuthenticationSessionId != request.Flow.SessionId)
                    return Results.StatusCode(403);
                return Results.Ok(new { claimed = await registry.ClaimStaffPasswordWriteAsync(request.ChallengeId, binding, ct) });
            }).RequireAuthorization(OtpIssuerBridge.Policy);
        endpoints.MapPost("/internal/identity/otp/staff-initial-password/confirm-password",
            async (StaffInitialPasswordReservationRequest request,
                [FromServices] IStaffInitialPasswordFlowResolver resolver,
                [FromServices] PostgresVerifiedMobileRegistry registry,
                HttpContext http, CancellationToken ct) =>
            {
                http.Response.Headers["Cache-Control"] = "no-store";
                if (request.ChallengeId == Guid.Empty || request.Flow is null) return Results.BadRequest();
                if (request.Flow.Purpose != nameof(OtpPurpose.InitialPassword)) return Results.StatusCode(403);
                var binding = await resolver.ResolvePasswordConfirmationAsync(request.Flow, ct);
                if (binding is null || binding.Purpose != OtpPurpose.InitialPassword ||
                    binding.Realm != request.Flow.Realm || binding.ClientId != request.Flow.ClientId ||
                    binding.AuthenticationSessionId != request.Flow.SessionId)
                    return Results.StatusCode(403);
                return Results.Ok(new { confirmed = await registry.ConfirmStaffPasswordAsync(request.ChallengeId, binding, ct) });
            }).RequireAuthorization(OtpIssuerBridge.Policy);
    }
}
