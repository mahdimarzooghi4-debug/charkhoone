using System.Security.Claims;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Brokerages;
using Charkhoone.Infrastructure.Partners;

namespace Charkhoone.Api.Endpoints;

public static class BrokerageStaffEndpoints
{
    public const string ManagerClaim = "brokerage-staff-manager";
    public const string ApplicationRolesClaim = "charkhoone_roles";

    public static RouteGroupBuilder MapBrokerageStaffEndpoints(this RouteGroupBuilder api)
    {
        var route = api.MapGroup("/brokerages/{brokerageId:guid}/staff").RequireAuthorization()
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        route.MapGet("", ListAsync);
        route.MapPut("/{userId:guid}", UpdateAsync);
        BrokeragePortalEndpoints.Map(api);
        return api;
    }

    private sealed record UpdateStaff(string? Role, bool? Active);

    private static async Task<IResult> ListAsync(Guid brokerageId, ClaimsPrincipal principal,
        IUserIdentityLookup users, EfBrokerageStaffDirectory staff, IConfiguration config,
        HttpContext context, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "private, no-store";
        if (!config.GetValue<bool>("BrokerageStaff:Enabled")) return Results.NotFound();
        if (await ResolveManagerAsync(principal, users, ct) is not { } manager) return Results.Forbid();
        var list = await staff.ListAsync(brokerageId, manager, ct);
        if (list is null) return Missing();
        // Only the current, successfully authorized manager may get a display fallback
        // from their own signed identity claims; never label a different roster member.
        var own = list.SingleOrDefault(row => row.UserId == manager && row.Role == "manager" && row.IsActive);
        if (own is not null && string.IsNullOrWhiteSpace(own.Name))
        {
            var first = principal.FindFirstValue("given_name");
            var last = principal.FindFirstValue("family_name");
            var name = !string.IsNullOrWhiteSpace(first) && !string.IsNullOrWhiteSpace(last)
                ? $"{first} {last}" : principal.FindFirstValue("name");
            if (name is { Length: > 0 and <= 120 } && !name.Any(char.IsControl)) own.Name = name;
        }
        return Results.Ok(list);
    }

    private static async Task<IResult> UpdateAsync(Guid brokerageId, Guid userId, UpdateStaff request,
        ClaimsPrincipal principal, IUserIdentityLookup users, EfBrokerageStaffDirectory staff, IConfiguration config,
        TimeProvider time, HttpContext context, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "private, no-store";
        if (!config.GetValue<bool>("BrokerageStaff:Enabled")) return Results.NotFound();
        if (await ResolveManagerAsync(principal, users, ct) is not { } manager) return Results.Forbid();
        if (request.Active is not { } active) return Results.BadRequest(new { code = "brokerage_staff_input_invalid" });
        StaffDelegationActor? scopedActor=null;
        if(principal.FindAll("sub").Count()==1&&principal.FindAll("phone_number").Count()==1&&principal.FindAll("phone_number_verified").Count()==1&&
            string.Equals(principal.FindFirstValue("phone_number_verified"),"true",StringComparison.OrdinalIgnoreCase)&&
            principal.FindFirstValue("sub") is {} subject&&principal.FindFirstValue("phone_number") is {} mobile)
            scopedActor=new(manager,subject,mobile);
        var result = await staff.UpdateAsync(brokerageId, manager, userId, request.Role, active, time.GetUtcNow(), ct,scopedActor);
        return result.Outcome switch
        {
            BrokerageStaffOutcome.Updated => Results.Ok(result.Entry),
            BrokerageStaffOutcome.Invalid => Results.BadRequest(new { code = "brokerage_staff_input_invalid" }),
            _ => Missing(),
        };
    }

    private static IResult Missing() => Results.NotFound(new { code = "brokerage_staff_not_found" });

    internal static Task<Guid?> ResolveManagerAsync(ClaimsPrincipal principal, IUserIdentityLookup users, CancellationToken ct) =>
        principal.Identity?.IsAuthenticated == true && principal.Claims.Any(claim =>
            string.Equals(claim.Type, ApplicationRolesClaim, StringComparison.Ordinal) &&
            string.Equals(claim.Value, ManagerClaim, StringComparison.Ordinal))
            && principal.FindFirstValue("sub") is { Length: > 0 } subject
            ? users.FindInternalUserIdAsync(subject, ct)
            : Task.FromResult<Guid?>(null);
}
