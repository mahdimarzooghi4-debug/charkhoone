using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Charkhoone.Api.Security;
using Charkhoone.Api.Identity;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Partners;
using Microsoft.AspNetCore.Http.Features;

namespace Charkhoone.Api.Endpoints;

public static class InternalStaffPermissionEndpoints
{
    public static RouteGroupBuilder MapInternalStaffPermissionEndpoints(this RouteGroupBuilder api)
    {
        var admin = api.MapGroup("/admin/internal-staff/nomination/{id:guid}/directory-permissions")
            .RequireAuthorization(PlatformAdminRole.AuthorizationPolicy)
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        admin.MapPut("", AuthorizeAsync);
        admin.MapGet("", ReadAsync);
        admin.MapPost("/revoke", RevokeAsync);
        admin.MapPost("/change", ChangeAsync);
        var staff = api.MapGroup("/internal-staff/directories").RequireAuthorization()
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        staff.MapGet("/access", EffectiveAccessAsync);
        staff.MapGet("/panel-access", PanelAccessAsync);
        Map(staff, "/banks", InternalDirectory.Banks);
        Map(staff, "/organizations", InternalDirectory.Organizations);
        Map(staff, "/brokerages", InternalDirectory.Brokerages);
        return api;
    }

    private static void Map(RouteGroupBuilder route, string path, InternalDirectory directory) =>
        route.MapGet(path, (int? page, int? pageSize, ClaimsPrincipal principal, IUserIdentityLookup users,
            EfInternalStaffPermissions service, IConfiguration config, ScopedStaffPhoneEvidence phoneEvidence, CancellationToken ct) =>
            ListAsync(directory, page, pageSize, principal, users, service, config, phoneEvidence, ct));

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record PermissionRequest(bool? CanReadBanks, bool? CanReadOrganizations, bool? CanReadBrokerages);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ChangePermissionRequest(long? ExpectedRevision, bool? CanReadBanks,
        bool? CanReadOrganizations, bool? CanReadBrokerages);

    private static bool Enabled(IConfiguration config) =>
        config.GetValue<bool>("InternalStaffRegistry:NominationsEnabled") &&
        config.GetValue<bool>("InternalStaffRegistry:DirectoryPermissionsEnabled");

    private static Task<Guid?> Actor(ClaimsPrincipal principal, IUserIdentityLookup users, CancellationToken ct) =>
        principal.Identity?.IsAuthenticated == true && principal.FindFirstValue("sub") is { Length: > 0 } subject
            ? users.FindInternalUserIdAsync(subject, ct) : Task.FromResult<Guid?>(null);

    private static IResult Result(NominationOutcome outcome) => outcome switch
    {
        NominationOutcome.Created or NominationOutcome.Existing => Results.NoContent(),
        NominationOutcome.NotFound => Results.NotFound(),
        _ => Results.Conflict(new { code = "internal_directory_permission_conflict" })
    };

    private static async Task<IResult> AuthorizeAsync(Guid id, HttpRequest request, ClaimsPrincipal principal,
        IUserIdentityLookup users, EfInternalStaffPermissions service, IConfiguration config, TimeProvider time, CancellationToken ct)
    {
        if (!Enabled(config)) return Results.NotFound();
        if (await Actor(principal, users, ct) is not { } actor) return Results.Forbid();
        if (id == Guid.Empty || !request.HasJsonContentType()) return Results.BadRequest();
        PermissionRequest? input;
        try { input = await request.ReadFromJsonAsync<PermissionRequest>(ct); }
        catch (JsonException) { return Results.BadRequest(); }
        catch (BadHttpRequestException e) when (e.StatusCode == 400) { return Results.BadRequest(); }
        if (input?.CanReadBanks is not { } banks || input.CanReadOrganizations is not { } organizations ||
            input.CanReadBrokerages is not { } brokerages || (!banks && !organizations && !brokerages))
            return Results.BadRequest();
        return Result(await service.AuthorizeAsync(id, new(banks, organizations, brokerages), actor, time.GetUtcNow(), ct));
    }

    private static async Task<IResult> ChangeAsync(Guid id, HttpRequest request, ClaimsPrincipal principal,
        IUserIdentityLookup users, EfInternalStaffPermissions service, IConfiguration config, TimeProvider time, CancellationToken ct)
    {
        if (!Enabled(config)) return Results.NotFound();
        if (await Actor(principal, users, ct) is not { } actor) return Results.Forbid();
        if (id == Guid.Empty || !request.HasJsonContentType()) return Results.BadRequest();
        ChangePermissionRequest? input;
        try { input = await request.ReadFromJsonAsync<ChangePermissionRequest>(ct); }
        catch (JsonException) { return Results.BadRequest(); }
        catch (BadHttpRequestException e) when (e.StatusCode == 400) { return Results.BadRequest(); }
        if (input?.ExpectedRevision is not { } revision || revision < 1 || revision == long.MaxValue ||
            input.CanReadBanks is not { } banks || input.CanReadOrganizations is not { } organizations ||
            input.CanReadBrokerages is not { } brokerages || (!banks && !organizations && !brokerages))
            return Results.BadRequest();
        return Result(await service.ChangeAsync(id, revision, new(banks, organizations, brokerages), actor, time.GetUtcNow(), ct));
    }

    private static async Task<IResult> ReadAsync(Guid id, ClaimsPrincipal principal, IUserIdentityLookup users,
        EfInternalStaffPermissions service, IConfiguration config, CancellationToken ct)
    {
        if (!Enabled(config)) return Results.NotFound();
        if (await Actor(principal, users, ct) is null) return Results.Forbid();
        if (id == Guid.Empty) return Results.BadRequest();
        var entry = await service.ReadAsync(id, ct);
        return entry is null ? Results.NotFound() : Results.Ok(entry);
    }

    private static async Task<IResult> RevokeAsync(Guid id, HttpRequest request, ClaimsPrincipal principal,
        IUserIdentityLookup users, EfInternalStaffPermissions service, IConfiguration config, TimeProvider time, CancellationToken ct)
    {
        if (!Enabled(config)) return Results.NotFound();
        if (await Actor(principal, users, ct) is not { } actor) return Results.Forbid();
        if (id == Guid.Empty || request.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody != false)
            return Results.BadRequest();
        return Result(await service.RevokeAsync(id, actor, time.GetUtcNow(), ct));
    }

    private static bool RuntimeEnabled(IConfiguration config) =>
        Enabled(config) && config.GetValue<bool>("InternalStaffRegistry:DirectoryRuntimeEnabled");

    private static bool SourceEnabled(InternalDirectory directory, IConfiguration config) => directory switch
    {
        InternalDirectory.Banks => config.GetValue<bool>("CentralPartnerDirectory:BanksEnabled"),
        InternalDirectory.Organizations => config.GetValue<bool>("CentralPartnerDirectory:OrganizationsEnabled"),
        InternalDirectory.Brokerages => config.GetValue<bool>("CentralBrokerageRegistry:Enabled"),
        _ => false
    };

    private static async Task<IResult> PanelAccessAsync(ClaimsPrincipal principal, IUserIdentityLookup users,
        EfInternalStaffPermissions service, EfInternalStaffOperations operations, IConfiguration config,
        PilotOperationsOptions pilot, ScopedStaffPhoneEvidence phoneEvidence, CancellationToken ct)
    {
        if (principal.Identity?.IsAuthenticated != true) return Results.Forbid();
        // This is a presentation context, not a grant or replacement for endpoint authorization.
        if (PlatformAdminRole.IsAssigned(principal))
            return Results.Ok(new { mode = "admin" });
        var directoryEnabled = RuntimeEnabled(config);
        var operationsEnabled = InternalStaffOperationEndpoints.RuntimeEnabled(config, pilot);
        var userDirectoryEnabled = InternalStaffOperationEndpoints.UserDirectoryRuntimeEnabled(config);
        var userCreateEnabled = InternalStaffOperationEndpoints.UserCreateRuntimeEnabled(config);
        if (!directoryEnabled && !operationsEnabled && !userDirectoryEnabled && !userCreateEnabled) return Results.NotFound();
        if (await phoneEvidence.VerifiedInternalSubjectAsync(principal, ct) is not { } subject ||
            await users.FindInternalUserIdAsync(subject, ct) is not { } actor) return Results.Forbid();
        var effective = directoryEnabled ? await ReadAvailableAsync(actor, subject, service, config, ct) : null;
        IReadOnlyList<string> keys = operationsEnabled || userDirectoryEnabled || userCreateEnabled ? await operations.ReadEffectiveKeysAsync(actor, subject, ct) : [];
        var cases = operationsEnabled && keys.Contains(InternalStaffOperation.CaseQueueRead);
        var payments = operationsEnabled && keys.Contains(InternalStaffOperation.PaymentQueueRead);
        var caseDetail = operationsEnabled && keys.Contains(InternalStaffOperation.CaseDetailRead);
        var paymentDetail = InternalStaffOperationEndpoints.PaymentDetailRuntimeEnabled(config,pilot) && keys.Contains(InternalStaffOperation.PaymentDetailRead);
        var userDirectory = userDirectoryEnabled && keys.Contains(InternalStaffOperation.UserDirectoryRead);
        var userCreate = userCreateEnabled && keys.Contains(InternalStaffOperation.UserCreate);
        if (effective is null && !cases && !payments && !userDirectory && !userCreate && !caseDetail && !paymentDetail) return Results.NotFound();
        return Results.Ok(new
        {
            mode = "staff",
            permissions = effective ?? new InternalDirectoryPermissionSet(false, false, false),
            operations = new
            {
                canReadCaseQueue = cases,
                canReadCaseDetail = caseDetail,
                canReadPaymentQueue = payments,
                canReadPaymentDetail = paymentDetail,
                canReadUserDirectory = userDirectory,
                canCreateUser = userCreate
            }
        });
    }

    private static async Task<InternalDirectoryPermissionSet?> ReadAvailableAsync(Guid actor, string subject,
        EfInternalStaffPermissions service, IConfiguration config, CancellationToken ct)
    {
        var grant = await service.ReadEffectiveAsync(actor, subject, ct);
        if (grant is null) return null;
        var effective = new InternalDirectoryPermissionSet(
            grant.CanReadBanks && SourceEnabled(InternalDirectory.Banks, config),
            grant.CanReadOrganizations && SourceEnabled(InternalDirectory.Organizations, config),
            grant.CanReadBrokerages && SourceEnabled(InternalDirectory.Brokerages, config));
        return effective.CanReadBanks || effective.CanReadOrganizations || effective.CanReadBrokerages ? effective : null;
    }

    private static async Task<IResult> EffectiveAccessAsync(ClaimsPrincipal principal, IUserIdentityLookup users,
        EfInternalStaffPermissions service, IConfiguration config, ScopedStaffPhoneEvidence phoneEvidence, CancellationToken ct)
    {
        if (!RuntimeEnabled(config)) return Results.NotFound();
        if (await phoneEvidence.VerifiedInternalSubjectAsync(principal, ct) is not { } subject ||
            await users.FindInternalUserIdAsync(subject, ct) is not { } actor) return Results.Forbid();
        var effective = await ReadAvailableAsync(actor, subject, service, config, ct);
        return effective is null ? Results.NotFound() : Results.Ok(effective);
    }

    private static async Task<IResult> ListAsync(InternalDirectory directory, int? page, int? pageSize,
        ClaimsPrincipal principal, IUserIdentityLookup users, EfInternalStaffPermissions service,
        IConfiguration config, ScopedStaffPhoneEvidence phoneEvidence, CancellationToken ct)
    {
        if (!RuntimeEnabled(config) || !SourceEnabled(directory, config)) return Results.NotFound();
        if (await phoneEvidence.VerifiedInternalSubjectAsync(principal, ct) is not { } subject ||
            await users.FindInternalUserIdAsync(subject, ct) is not { } actor) return Results.Forbid();
        var number = page ?? 1;
        var size = pageSize ?? 25;
        if (number is < 1 or > 10000 || size is < 1 or > 100) return Results.BadRequest();
        var rows = await service.ListAsync(directory, actor, subject, (number - 1) * size, size + 1, ct);
        return rows is null ? Results.NotFound() : Results.Ok(new { items = rows.Take(size), page = number, pageSize = size, hasMore = rows.Count > size });
    }
}
