using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Partners;
using Microsoft.AspNetCore.Http.Features;

namespace Charkhoone.Api.Endpoints;

public static class PartnerStaffNominationEndpoints
{
    public static RouteGroupBuilder MapPartnerStaffNominationEndpoints(this RouteGroupBuilder api)
    {
        var route = api.MapGroup("/admin").RequireAuthorization(PlatformAdminRole.AuthorizationPolicy)
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        Map(route.MapGroup("/banks/{partnerId:guid}/staff-nominations"), CentralPartnerKind.Bank);
        Map(route.MapGroup("/organizations/{partnerId:guid}/staff-nominations"), CentralPartnerKind.Organization);
        var delegated = api.MapGroup("/partners").RequireAuthorization()
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        Map(delegated.MapGroup("/banks/{partnerId:guid}/staff-nominations"), CentralPartnerKind.Bank, true);
        Map(delegated.MapGroup("/organizations/{partnerId:guid}/staff-nominations"), CentralPartnerKind.Organization, true);
        return api;
    }

    private static void Map(RouteGroupBuilder route, CentralPartnerKind kind, bool delegated = false)
    {
        route.MapGet("", (Guid partnerId, int? page, int? pageSize, ClaimsPrincipal principal, IUserIdentityLookup users,
            EfPartnerStaffNominations service, IConfiguration config, CancellationToken ct) =>
            ListAsync(kind, partnerId, page, pageSize, principal, users, service, config, ct, delegated));
        if (delegated)
        {
            route.MapGet("/export",(Guid partnerId,ClaimsPrincipal principal,IUserIdentityLookup users,EfPartnerStaffNominations service,IConfiguration config,HttpContext http,CancellationToken ct)=>ExportAsync(kind,partnerId,principal,users,service,config,http,ct));
            route.MapGet("/workspace", (Guid partnerId, int? page, ClaimsPrincipal principal, IUserIdentityLookup users,
                EfPartnerStaffNominations service, IConfiguration config, HttpContext http, CancellationToken ct) =>
                WorkspaceAsync(kind, partnerId, page, principal, users, service, config, http, ct));
        }
        route.MapPut("/{nominationId:guid}", (Guid partnerId, Guid nominationId, HttpRequest request,
            ClaimsPrincipal principal, IUserIdentityLookup users, EfPartnerStaffNominations service,
            IConfiguration config, TimeProvider time, CancellationToken ct) =>
            NominateAsync(kind, partnerId, nominationId, request, principal, users, service, config, time, ct, delegated));
        route.MapPost("/{nominationId:guid}/cancel", (Guid partnerId, Guid nominationId, HttpRequest request,
            ClaimsPrincipal principal, IUserIdentityLookup users, EfPartnerStaffNominations service,
            IConfiguration config, TimeProvider time, CancellationToken ct) =>
            CancelAsync(kind, partnerId, nominationId, request, principal, users, service, config, time, ct, delegated));
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record NominationRequest(Guid? UserId,Guid? ProvisioningId=null);

    private static bool Enabled(CentralPartnerKind kind, IConfiguration config) =>
        config.GetValue<bool>("CentralPartnerDirectory:StaffNominationsEnabled") &&
        config.GetValue<bool>(kind == CentralPartnerKind.Bank
            ? "CentralPartnerDirectory:BanksEnabled" : "CentralPartnerDirectory:OrganizationsEnabled");

    private static Task<Guid?> Actor(ClaimsPrincipal principal, IUserIdentityLookup users, CancellationToken ct) =>
        principal.Identity?.IsAuthenticated == true && principal.FindFirstValue("sub") is { Length: > 0 } subject
            ? users.FindInternalUserIdAsync(subject, ct) : Task.FromResult<Guid?>(null);

    private static bool DelegatedEnabled(CentralPartnerKind kind, IConfiguration config) =>
        config.GetValue<bool>("CentralPartnerDirectory:DelegatedStaffRuntimeEnabled") &&
        PartnerStaffDelegationEndpoints.Enabled(kind, config);

    private static async Task<StaffDelegationActor?> DelegatedActor(CentralPartnerKind kind, ClaimsPrincipal principal,
        IUserIdentityLookup users, CancellationToken ct)
    {
        var role = kind == CentralPartnerKind.Bank ? "bank-staff" : "organization-staff";
        if (principal.Identity?.IsAuthenticated != true ||
            !principal.Claims.Any(c => c.Type == "charkhoone_roles" && c.Value == role) ||
            !string.Equals(principal.FindFirstValue("phone_number_verified"), "true", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(principal.FindFirstValue("phone_number")) ||
            principal.FindFirstValue("sub") is not { Length: > 0 } subject ||
            await users.FindInternalUserIdAsync(subject, ct) is not { } actor)
            return null;
        return new(actor,subject,principal.FindAll("phone_number").Count()==1&&principal.FindAll("phone_number_verified").Count()==1&&principal.FindAll("sub").Count()==1?principal.FindFirstValue("phone_number"):null);
    }

    private static IResult Invalid() => Results.BadRequest(new { code = "staff_nomination_invalid" });
    private static IResult Result(StaffNominationResult result) => result.Outcome switch
    {
        StaffNominationOutcome.Created => Results.Json(result.Entry, statusCode: StatusCodes.Status201Created),
        StaffNominationOutcome.Existing => Results.Ok(result.Entry),
        StaffNominationOutcome.NotFound => Results.NotFound(),
        _ => Results.Conflict(new { code = "staff_nomination_conflict" })
    };

    private static async Task<IResult> WorkspaceAsync(CentralPartnerKind kind, Guid partner, int? page,
        ClaimsPrincipal principal, IUserIdentityLookup users, EfPartnerStaffNominations service, IConfiguration config,
        HttpContext http, CancellationToken ct)
    {
        if (!Enabled(kind, config) || !DelegatedEnabled(kind, config)) return Results.NotFound();
        var context = await DelegatedActor(kind, principal, users, ct);
        if (context is null) return Results.Forbid();
        var number = page ?? 1;
        if (partner == Guid.Empty || number is < 1 or > 10000) return Invalid();
        var workspace = await service.WorkspaceAsync(kind,partner,number,25,context,ct,CentralAccountProvisioningEndpoints.PartnerStaffReady(kind,config));
        http.Response.Headers["Cache-Control"] = "no-store";
        return workspace is null ? Results.NotFound() : Results.Ok(workspace);
    }


    private static async Task<IResult> ExportAsync(CentralPartnerKind kind,Guid partner,ClaimsPrincipal principal,IUserIdentityLookup users,
        EfPartnerStaffNominations service,IConfiguration config,HttpContext http,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!Enabled(kind,config)||!DelegatedEnabled(kind,config))return Results.NotFound();
        if(await DelegatedActor(kind,principal,users,ct) is not {} actor)return Results.Forbid();
        if(partner==Guid.Empty)return Invalid();
        // Existing workspace enforces the exact current nomination and independent list grant
        // inside its scoped lock. Never include discoverable candidates or full contact details.
        var workspace=await service.WorkspaceAsync(kind,partner,1,10000,actor,ct,false);
        if(workspace is null||!workspace.CanList)return Results.NotFound();
        if(workspace.HasMore)return Results.Conflict();
        return Results.Ok(new{scopeId=partner,report=kind==CentralPartnerKind.Bank?"bank-staff":"organization-staff",
            rows=workspace.Items.Select(r=>new[]{r.DisplayName??"",r.NominatedAtUtc.ToString("O")})});
    }

    private static async Task<IResult> ListAsync(CentralPartnerKind kind, Guid partner, int? page, int? pageSize,
        ClaimsPrincipal principal, IUserIdentityLookup users, EfPartnerStaffNominations service, IConfiguration config,
        CancellationToken ct, bool delegated)
    {
        if (!Enabled(kind, config) || (delegated && !DelegatedEnabled(kind, config))) return Results.NotFound();
        var context = delegated ? await DelegatedActor(kind, principal, users, ct) : null;
        if (delegated ? context is null : await Actor(principal, users, ct) is null) return Results.Forbid();
        var number = page ?? 1;
        var size = pageSize ?? 25;
        if (partner == Guid.Empty || number is < 1 or > 10000 || size is < 1 or > 100) return Invalid();
        var rows = await service.ListAsync(kind, partner, (number - 1) * size, size + 1, ct, context);
        return rows is null ? Results.NotFound() : Results.Ok(new { items = rows.Take(size), page = number, pageSize = size, hasMore = rows.Count > size });
    }

    private static async Task<IResult> NominateAsync(CentralPartnerKind kind, Guid partner, Guid nomination,
        HttpRequest request, ClaimsPrincipal principal, IUserIdentityLookup users, EfPartnerStaffNominations service,
        IConfiguration config, TimeProvider time, CancellationToken ct, bool delegated)
    {
        if (!Enabled(kind, config) || (delegated && !DelegatedEnabled(kind, config))) return Results.NotFound();
        var context = delegated ? await DelegatedActor(kind, principal, users, ct) : null;
        var resolved = delegated ? context?.UserId : await Actor(principal, users, ct);
        if (resolved is not { } actor) return Results.Forbid();
        if (!request.HasJsonContentType()) return Invalid();
        NominationRequest? input;
        try { input = await request.ReadFromJsonAsync<NominationRequest>(ct); }
        catch (JsonException) { return Invalid(); }
        catch (BadHttpRequestException error) when (error.StatusCode == StatusCodes.Status400BadRequest) { return Invalid(); }
        if(partner==Guid.Empty||nomination==Guid.Empty||input is null||(input.UserId.HasValue==input.ProvisioningId.HasValue)||
            input.UserId==Guid.Empty||input.UserId==actor||input.ProvisioningId==Guid.Empty||(!delegated&&input.ProvisioningId.HasValue))return Invalid();
        return Result(await service.NominateAsync(kind,partner,nomination,input.UserId??Guid.Empty,actor,time.GetUtcNow(),ct,context,input.ProvisioningId,CentralAccountProvisioningEndpoints.PartnerStaffReady(kind,config)));
    }

    private static async Task<IResult> CancelAsync(CentralPartnerKind kind, Guid partner, Guid nomination,
        HttpRequest request, ClaimsPrincipal principal, IUserIdentityLookup users, EfPartnerStaffNominations service,
        IConfiguration config, TimeProvider time, CancellationToken ct, bool delegated)
    {
        if (!Enabled(kind, config) || (delegated && !DelegatedEnabled(kind, config))) return Results.NotFound();
        var context = delegated ? await DelegatedActor(kind, principal, users, ct) : null;
        var resolved = delegated ? context?.UserId : await Actor(principal, users, ct);
        if (resolved is not { } actor) return Results.Forbid();
        if (partner == Guid.Empty || nomination == Guid.Empty ||
            request.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody != false) return Invalid();
        return Result(await service.CancelAsync(kind, partner, nomination, actor, time.GetUtcNow(), ct, context));
    }
}
