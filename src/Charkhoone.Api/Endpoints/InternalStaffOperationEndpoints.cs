using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Charkhoone.Api.Security;
using Charkhoone.Api.Identity;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Partners;

namespace Charkhoone.Api.Endpoints;

public static class InternalStaffOperationEndpoints
{
    public static RouteGroupBuilder MapInternalStaffOperationEndpoints(this RouteGroupBuilder api)
    {
        var admin = api.MapGroup("/admin/internal-staff/nomination/{id:guid}/operation-permissions")
            .RequireAuthorization(PlatformAdminRole.AuthorizationPolicy)
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        admin.MapGet("", ReadAsync);
        admin.MapPut("/{capability}", SetAsync);
        return api;
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record SetOperationRequest(long? ExpectedRevision, bool? Allowed);

    private static bool Enabled(IConfiguration config) =>
        config.GetValue<bool>("InternalStaffRegistry:NominationsEnabled") &&
        config.GetValue<bool>("InternalStaffRegistry:OperationPermissionsEnabled");

    internal static bool RuntimeEnabled(IConfiguration config, PilotOperationsOptions pilot) =>
        Enabled(config) && config.GetValue<bool>("InternalStaffRegistry:OperationRuntimeEnabled") && pilot.Enabled;

    internal static bool PaymentDetailPermissionsEnabled(IConfiguration config) =>
        Enabled(config) && config.GetValue<bool>("InternalStaffRegistry:PaymentDetailPermissionsEnabled");

    internal static bool PaymentDetailRuntimeEnabled(IConfiguration config, PilotOperationsOptions pilot) =>
        RuntimeEnabled(config, pilot) && PaymentDetailPermissionsEnabled(config) &&
        config.GetValue<bool>("InternalStaffRegistry:PaymentDetailRuntimeEnabled");

    internal static bool UserDirectoryRuntimeEnabled(IConfiguration config) =>
        Enabled(config) && config.GetValue<bool>("InternalStaffRegistry:UserDirectoryRuntimeEnabled");

    // A legacy generic grant is not admission to the new scoped provisioning contract.
    // Keep existing grant history; no configuration flag can reopen generic creation.
    internal static bool UserCreateRuntimeEnabled(IConfiguration config) => false;

    private static async Task<Guid?> Actor(ClaimsPrincipal principal, IUserIdentityLookup users, CancellationToken ct) =>
        principal.Identity?.IsAuthenticated == true && principal.FindFirstValue("sub") is { Length: > 0 } subject
            ? await users.FindInternalUserIdAsync(subject, ct) : null;

    internal static async Task<IResult> AuthorizeReadAsync(string capability, ClaimsPrincipal principal,
        IUserIdentityLookup users, EfInternalStaffOperations permissions, IConfiguration config,
        PilotOperationsOptions pilot, ScopedStaffPhoneEvidence phoneEvidence, Func<Task<IResult>> read, CancellationToken ct)
    {
        if (!RuntimeEnabled(config, pilot) ||
            (capability == InternalStaffOperation.PaymentDetailRead && !PaymentDetailRuntimeEnabled(config, pilot))) return Results.NotFound();
        if (await phoneEvidence.VerifiedInternalSubjectAsync(principal, ct) is not { } subject ||
            await users.FindInternalUserIdAsync(subject, ct) is not { } actor) return Results.Forbid();
        return await permissions.WithReadAccessAsync(actor, subject, capability, read, ct) ?? Results.NotFound();
    }

    private static async Task<IResult> ReadAsync(Guid id, ClaimsPrincipal principal, IUserIdentityLookup users,
        EfInternalStaffOperations permissions, IConfiguration config, CancellationToken ct)
    {
        if (!Enabled(config)) return Results.NotFound();
        if (await Actor(principal, users, ct) is null) return Results.Forbid();
        if (id == Guid.Empty) return Results.BadRequest();
        var rows = await permissions.ReadAsync(id, ct);
        return rows is null ? Results.NotFound() : Results.Ok(new { items = rows });
    }

    private static async Task<IResult> SetAsync(Guid id, string capability, HttpRequest request,
        ClaimsPrincipal principal, IUserIdentityLookup users, EfInternalStaffOperations permissions,
        IConfiguration config, TimeProvider time, CancellationToken ct)
    {
        if (!Enabled(config)) return Results.NotFound();
        if (await Actor(principal, users, ct) is not { } actor) return Results.Forbid();
        if (capability == InternalStaffOperation.PaymentDetailRead && !PaymentDetailPermissionsEnabled(config)) return Results.NotFound();
        if (id == Guid.Empty || !InternalStaffOperation.IsKnown(capability) || !request.HasJsonContentType())
            return Results.BadRequest();
        SetOperationRequest? input;
        try { input = await request.ReadFromJsonAsync<SetOperationRequest>(ct); }
        catch (JsonException) { return Results.BadRequest(); }
        catch (BadHttpRequestException e) when (e.StatusCode == 400) { return Results.BadRequest(); }
        if (input?.ExpectedRevision is not { } revision || revision < 0 || revision == long.MaxValue ||
            input.Allowed is not { } allowed) return Results.BadRequest();
        return await permissions.SetAsync(id, capability, revision, allowed, actor, time.GetUtcNow(), ct) switch
        {
            NominationOutcome.Created or NominationOutcome.Existing => Results.NoContent(),
            NominationOutcome.NotFound => Results.NotFound(),
            _ => Results.Conflict(new { code = "internal_staff_operation_conflict" })
        };
    }
}
