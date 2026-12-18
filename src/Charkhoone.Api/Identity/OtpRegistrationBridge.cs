using System.Text.Json.Serialization;
using Charkhoone.Infrastructure.IdentityMessaging;
using Microsoft.AspNetCore.Mvc;

namespace Charkhoone.Api.Identity;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record OtpRegistrationRequest(OtpIssuerFlow Flow, Guid ChallengeId);

public static class OtpRegistrationBridge
{
    // Explicit candidate mapping only. No public registration or production activation.
    public static IEndpointRouteBuilder MapOtpRegistrationCandidate(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/internal/identity/otp").RequireAuthorization(OtpIssuerBridge.Policy);
        group.MapPost("/reserve", async (OtpRegistrationRequest request,
            [FromServices] IOtpRegistrationFlowResolver resolver,
            [FromServices] PostgresVerifiedMobileRegistry registry, HttpContext http, CancellationToken ct) =>
        {
            http.Response.Headers["Cache-Control"] = "no-store";
            if (request.ChallengeId == Guid.Empty || request.Flow is null) return Results.BadRequest();
            var evidence = await resolver.ResolveRegistrationAsync(request.Flow, ct);
            if (evidence is null || evidence.CreatedSubject is not null) return Results.StatusCode(403);
            if (!await Charkhoone.Api.Endpoints.RuntimeIntakeGate.IsAllowedAsync(http,true,ct)) return Results.StatusCode(503);
            var subject = await registry.ReserveProvisioningAsync(request.ChallengeId, evidence.Binding, ct);
            return Results.Ok(new { subject });
        });
        group.MapPost("/complete", async (OtpRegistrationRequest request,
            [FromServices] IOtpRegistrationFlowResolver resolver,
            [FromServices] PostgresVerifiedMobileRegistry registry, HttpContext http, CancellationToken ct) =>
        {
            http.Response.Headers["Cache-Control"] = "no-store";
            if (request.ChallengeId == Guid.Empty || request.Flow is null) return Results.BadRequest();
            var evidence = await resolver.ResolveRegistrationAsync(request.Flow, ct);
            if (evidence?.CreatedSubject is null) return Results.StatusCode(403);
            var completed = await registry.CompleteProvisioningAsync(request.ChallengeId, evidence.Binding,
                evidence.CreatedSubject, ct);
            return Results.Ok(new { completed });
        });
        return endpoints;
    }
}
