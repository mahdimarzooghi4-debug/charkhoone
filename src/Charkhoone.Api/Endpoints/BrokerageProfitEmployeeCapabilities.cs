using System.Security.Claims;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Partners;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;

// Independent manager delegation of reporting and read capabilities. Requesting
// a semantic profit payment is not debit authority or provider execution.
internal static class BrokerageProfitEmployeeCapabilities
{
    internal const string ResourcesRead = "resources.read";
    internal const string ProfitsReport = "profits.report";
    internal const string ProfitsRequest = "profits.request";
    private static bool Known(string capability) => capability is ResourcesRead or ProfitsReport or ProfitsRequest;
    private static bool Enabled(IConfiguration config) => BrokerageEmployeePortalEndpoints.Enabled(config)
        && config.GetValue<bool>("BrokerageMonthlyProfit:Enabled");
    private static void Private(HttpContext http) => http.Response.Headers.CacheControl = "private, no-store";

    internal static void Map(RouteGroupBuilder route)
    {
        route.MapGet("/{brokerageId:guid}/employee-profit-capabilities", ReadAsync);
        route.MapGet("/{brokerageId:guid}/staff/employee-profit-grants", ListAsync);
        route.MapPut("/{brokerageId:guid}/staff/{employeeId:guid}/profit-access/{capability}",
            (Guid brokerageId, Guid employeeId, string capability, HttpContext http, ClaimsPrincipal principal,
             IUserIdentityLookup users, CharkhooneDbContext db, EfCentralAccountProvisioning provisioning, IConfiguration config,
             TimeProvider time, CancellationToken ct) => MutateAsync(brokerageId, employeeId, capability, http, principal, users, db, provisioning, config, time, false, ct))
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        route.MapPost("/{brokerageId:guid}/staff/{employeeId:guid}/profit-access/{capability}/revoke",
            (Guid brokerageId, Guid employeeId, string capability, HttpContext http, ClaimsPrincipal principal,
             IUserIdentityLookup users, CharkhooneDbContext db, EfCentralAccountProvisioning provisioning, IConfiguration config,
             TimeProvider time, CancellationToken ct) => MutateAsync(brokerageId, employeeId, capability, http, principal, users, db, provisioning, config, time, true, ct))
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
    }

    private sealed class Binding
    {
        public Guid UserId { get; set; }
        public string Subject { get; set; } = "";
        public Guid ProvisioningId { get; set; }
        public DateTimeOffset MembershipUpdatedAtUtc { get; set; }
    }

    private sealed class GrantRow
    {
        public Guid Id { get; set; }
        public Guid EmployeeUserId { get; set; }
        public Guid ManagerUserId { get; set; }
        public string Capability { get; set; } = "";
    }

    private static Task<List<Binding>> Eligible(CharkhooneDbContext db, Guid brokerage, Guid? employee, CancellationToken ct) =>
        db.Database.SqlQuery<Binding>($"""
            SELECT s."UserId",u."OidcSubject" AS "Subject",p."Id" AS "ProvisioningId",s."UpdatedAtUtc" AS "MembershipUpdatedAtUtc"
            FROM brokerage_staff s JOIN users u ON u."Id"=s."UserId"
            JOIN central_account_provisioning p ON p."Subject"::text=u."OidcSubject"
            WHERE s."BrokerageId"={brokerage} AND ({employee}::uuid IS NULL OR s."UserId"={employee})
                AND s."IsActive" AND s."Role" IN ('viewer','operations')
                AND p."Category"='brokerage-staff' AND p."BrokerageId"={brokerage}
                AND p."BankId" IS NULL AND p."OrganizationId" IS NULL
                AND p."State"='created' AND p."ActivationState"='activated' AND length(p."ExpectedMobile")=11 AND p."ExpectedMobile" ~ '^09[0-9]+$'
                AND NOT EXISTS(SELECT 1 FROM central_account_provisioning x WHERE x."Subject"=p."Subject" AND x."Id"<>p."Id")
                AND NOT EXISTS(SELECT 1 FROM brokerage_staff x WHERE x."UserId"=u."Id" AND x."IsActive" AND x."BrokerageId"<>{brokerage})
            ORDER BY s."UserId" LIMIT 1001
            """).ToListAsync(ct);

    private static Task<Binding?> ManagerBinding(CharkhooneDbContext db, Guid brokerage, StaffDelegationActor actor, CancellationToken ct) =>
        db.Database.SqlQuery<Binding>($"""
            SELECT s."UserId",u."OidcSubject" AS "Subject",p."Id" AS "ProvisioningId",s."UpdatedAtUtc" AS "MembershipUpdatedAtUtc"
            FROM brokerage_staff s JOIN users u ON u."Id"=s."UserId"
            JOIN central_account_provisioning p ON p."Subject"::text=u."OidcSubject"
            WHERE s."BrokerageId"={brokerage} AND s."UserId"={actor.UserId} AND s."Role"='manager' AND s."IsActive"
                AND u."OidcSubject"={actor.Subject} AND p."ExpectedMobile"={actor.VerifiedMobile}
                AND p."Category"='brokerage-manager' AND p."BrokerageId"={brokerage} AND p."BankId" IS NULL AND p."OrganizationId" IS NULL
                AND p."State"='created' AND p."ActivationState"='activated'
                AND NOT EXISTS(SELECT 1 FROM central_account_provisioning x WHERE x."Subject"=p."Subject" AND x."Id"<>p."Id")
                AND NOT EXISTS(SELECT 1 FROM brokerage_staff x WHERE x."UserId"=u."Id" AND x."IsActive" AND x."BrokerageId"<>{brokerage})
            """).SingleOrDefaultAsync(ct);

    private static async Task<Guid?> ResolveEmployeeAsync(IConfiguration config, CharkhooneDbContext db, Guid brokerageId,
        ClaimsPrincipal principal, IUserIdentityLookup users, CancellationToken ct)
    {
        // The same scope row protects staff mutation, all grant mutations and
        // the protected report/request transaction. Never authorize outside it.
        if (!Enabled(config) || brokerageId == Guid.Empty || db.Database.CurrentTransaction is null
            || !BrokerageEmployeePortalEndpoints.Principal(principal, out var subject, out var mobile)
            || await users.FindInternalUserIdAsync(subject.ToString("D"), ct) is not {} employee) return null;
        if (await db.Database.SqlQuery<Guid>($"""
            SELECT "Id" AS "Value" FROM brokerage_partners WHERE "Id"={brokerageId} AND "IsActive" FOR SHARE
            """).SingleOrDefaultAsync(ct) == Guid.Empty) return null;
        var rows = await BrokerageEmployeePortalEndpoints.Rows(db, subject, mobile, brokerageId, 0, 2, ct);
        return rows.Count == 1 ? employee : null;
    }

    private static async Task<bool> IsGranted(CharkhooneDbContext db, Guid brokerage, Guid employee, string capability, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null) return false;
        // Hold the exact active grant as well as the cooperative scope lock.
        // A revocation racing this protected operation cannot slip between
        // authorization and commit, including a direct database revocation.
        if (await db.Database.SqlQuery<Guid>($"""
            SELECT "Id" AS "Value" FROM brokerage_employee_profit_grants
            WHERE "BrokerageId"={brokerage} AND "EmployeeUserId"={employee} AND "Capability"={capability} AND "RevokedAtUtc" IS NULL FOR SHARE
            """).SingleOrDefaultAsync(ct) == Guid.Empty) return false;
        return await db.Database.SqlQuery<bool>($"""
            SELECT public.brokerage_profit_employee_grant_current({brokerage},{employee},{capability}) AS "Value"
            """).SingleAsync(ct);
    }

    internal static async Task<Guid?> ResolveAsync(IConfiguration config, CharkhooneDbContext db, Guid brokerageId,
        ClaimsPrincipal principal, IUserIdentityLookup users, string capability, CancellationToken ct)
    {
        if (!Known(capability) || await ResolveEmployeeAsync(config, db, brokerageId, principal, users, ct) is not {} actor) return null;
        return await IsGranted(db, brokerageId, actor, capability, ct) ? actor : null;
    }

    private static async Task<IResult> ReadAsync(Guid brokerageId, HttpContext http, ClaimsPrincipal principal, IUserIdentityLookup users,
        CharkhooneDbContext db, IConfiguration config, CancellationToken ct)
    {
        Private(http);
        if (!Enabled(config)) return Results.NotFound();
        if (!BrokerageEmployeePortalEndpoints.Principal(principal, out _, out _)) return Results.Forbid();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await ResolveEmployeeAsync(config, db, brokerageId, principal, users, ct) is not {} actor) return Results.NotFound();
        var resourcesRead = await IsGranted(db, brokerageId, actor, ResourcesRead, ct);
        var profitsReport = await IsGranted(db, brokerageId, actor, ProfitsReport, ct);
        var profitsRequest = await IsGranted(db, brokerageId, actor, ProfitsRequest, ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { brokerageId, resourcesRead, profitsReport, profitsRequest });
    }

    private static async Task<IResult> ListAsync(Guid brokerageId, HttpContext http, ClaimsPrincipal principal, IUserIdentityLookup users,
        CharkhooneDbContext db, EfCentralAccountProvisioning provisioning, IConfiguration config, CancellationToken ct)
    {
        Private(http);
        if (!Enabled(config)) return Results.NotFound();
        if (await BrokerageEmployeeAgreementEndpoints.Manager(principal, users, ct) is not {} actor) return Results.Forbid();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await provisioning.RequireCurrentScopedBrokerageManagerAsync(brokerageId, actor, ct)
            || await ManagerBinding(db, brokerageId, actor, ct) is null) return Results.NotFound();
        var eligible = await Eligible(db, brokerageId, null, ct);
        if (eligible.Count > 1000) return Results.Conflict();
        var rows = await db.Database.SqlQuery<GrantRow>($"""
            SELECT "Id","EmployeeUserId","ManagerUserId","Capability" FROM brokerage_employee_profit_grants
            WHERE "BrokerageId"={brokerageId} AND "RevokedAtUtc" IS NULL ORDER BY "EmployeeUserId","Capability" LIMIT 3001
            """).ToListAsync(ct);
        if (rows.Count > 3000) return Results.Conflict();
        var valid = await db.Database.SqlQuery<Guid>($"""
            SELECT g."Id" AS "Value" FROM brokerage_employee_profit_grants g
            WHERE g."BrokerageId"={brokerageId} AND g."RevokedAtUtc" IS NULL
                AND public.brokerage_profit_employee_grant_current(g."BrokerageId",g."EmployeeUserId",g."Capability")
            """).ToListAsync(ct);
        var validIds = valid.ToHashSet();
        await tx.CommitAsync(ct);
        return Results.Ok(new { brokerageId, canGrant = true, eligibleUserIds = eligible.Select(x => x.UserId),
            items = rows.Select(x => new { userId = x.EmployeeUserId, capability = x.Capability, granted = validIds.Contains(x.Id) }) });
    }

    private static async Task<IResult> MutateAsync(Guid brokerage, Guid employee, string capability, HttpContext http,
        ClaimsPrincipal principal, IUserIdentityLookup users, CharkhooneDbContext db, EfCentralAccountProvisioning provisioning,
        IConfiguration config, TimeProvider time, bool revoke, CancellationToken ct)
    {
        Private(http);
        if (!Enabled(config)) return Results.NotFound();
        if (await BrokerageEmployeeAgreementEndpoints.Manager(principal, users, ct) is not {} actor) return Results.Forbid();
        if (brokerage == Guid.Empty || employee == Guid.Empty || employee == actor.UserId || !Known(capability)
            || http.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody != false) return Results.BadRequest();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await provisioning.RequireCurrentScopedBrokerageManagerAsync(brokerage, actor, ct)
            || await ManagerBinding(db, brokerage, actor, ct) is not {} manager) return Results.NotFound();
        var prior = await db.Database.SqlQuery<GrantRow>($"""
            SELECT "Id","EmployeeUserId","ManagerUserId","Capability" FROM brokerage_employee_profit_grants
            WHERE "BrokerageId"={brokerage} AND "EmployeeUserId"={employee} AND "Capability"={capability} AND "RevokedAtUtc" IS NULL
            """).SingleOrDefaultAsync(ct);
        var now = time.GetUtcNow();
        if (revoke)
        {
            if (prior is null) return Results.NoContent();
            if (!await RevokeAsync(db, prior.Id, actor.UserId, now, ct)) return Results.Conflict();
        }
        else
        {
            var targets = await Eligible(db, brokerage, employee, ct);
            if (targets.Count != 1) return Results.NotFound();
            var target = targets[0];
            if (prior is not null)
            {
                if (await IsGranted(db, brokerage, employee, capability, ct))
                    return prior.ManagerUserId == actor.UserId ? Results.NoContent() : Results.Conflict();
                // A stale grant is permanently closed, never revived by reactivation.
                if (!await RevokeAsync(db, prior.Id, actor.UserId, now, ct)) return Results.Conflict();
            }
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO brokerage_employee_profit_grants ("Id","BrokerageId","EmployeeUserId","EmployeeSubject","EmployeeProvisioningId","EmployeeMembershipUpdatedAtUtc",
                    "ManagerUserId","ManagerSubject","ManagerProvisioningId","ManagerMembershipUpdatedAtUtc","Capability","AuthorizedAtUtc")
                VALUES ({Guid.NewGuid()},{brokerage},{employee},{target.Subject},{target.ProvisioningId},{target.MembershipUpdatedAtUtc},
                    {actor.UserId},{manager.Subject},{manager.ProvisioningId},{manager.MembershipUpdatedAtUtc},{capability},{now})
                """, ct);
        }
        db.AuditEvents.Add(new AuditEventRow { Id = Guid.NewGuid(), AggregateType = "BrokerageStaff", AggregateId = brokerage,
            ActorId = $"user:{actor.UserId:D}", Action = revoke ? "brokerage_employee_profit_capability_revoked" : "brokerage_employee_profit_capability_granted",
            Reason = $"target:{employee:D};capability:{capability}", OccurredAtUtc = now });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task<bool> RevokeAsync(CharkhooneDbContext db, Guid grant, Guid actor, DateTimeOffset now, CancellationToken ct) =>
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE brokerage_employee_profit_grants SET "RevokedBy"={actor},"RevokedAtUtc"={now} WHERE "Id"={grant} AND "RevokedAtUtc" IS NULL
            """, ct) == 1;
}
