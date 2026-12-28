using System.Data;
using System.Security.Claims;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Brokerages;
using Charkhoone.Api.Security;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;

// Read-only, separately opt-in portal. A staff manager may read only the own
// directory already delegated to them, not settlement, fund or finance data.
internal static class BrokeragePortalEndpoints
{
    private const int PageSize = 25;

    internal static void Map(RouteGroupBuilder api)
    {
        var route = api.MapGroup("/brokerages").RequireAuthorization();
        route.MapGet("/own", ListOwnAsync);
        route.MapGet("/{brokerageId:guid}/overview", ReadOverviewAsync);
        route.MapGet("/{brokerageId:guid}/agreements", ReadAgreementsAsync);
        route.MapGet("/{brokerageId:guid}/agreements/export", ExportAgreementsAsync);
        route.MapGet("/{brokerageId:guid}/staff/export",ExportStaffAsync).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        BrokerageEmployeePortalEndpoints.Map(route);
        BrokerageEmployeeAgreementEndpoints.Map(route);
        BrokerageProfitEmployeeCapabilities.Map(route);
        BrokerageEmployeeRoleEndpoints.Map(route);
        BrokerageAgreementGrantEndpoints.Map(api);
        BrokerageDocumentaryEvidenceEndpoints.Map(api);
        BrokerageMonthlyProfitEndpoints.Map(api);
        BrokeragePlatformRevenueEndpoints.Map(api);
    }

    private static bool Enabled(IConfiguration config, string name) => bool.TryParse(config[name], out var enabled) && enabled;
    private static bool PortalEnabled(IConfiguration config) =>
        Enabled(config, "BrokeragePortal:Enabled") && Enabled(config, "BrokerageStaff:Enabled");
    private static IResult Missing() => Results.NotFound(new { code = "brokerage_portal_not_found" });
    private static void Private(HttpContext http) => http.Response.Headers.CacheControl = "private, no-store";

    private static async Task<bool> MayReadAgreements(IConfiguration config,CharkhooneDbContext db,Guid brokerageId,Guid manager,CancellationToken ct) =>
        Enabled(config,"BrokeragePortal:AgreementReadEnabled") && await BrokerageAgreementGrantEndpoints.IsGranted(db,brokerageId,manager,ct);

    public sealed class OwnBrokerageRow
    {
        public Guid BrokerageId { get; set; }
        public string Name { get; set; } = "";
    }

    public sealed class OverviewRow
    {
        public Guid BrokerageId { get; set; }
        public string Name { get; set; } = "";
        public long StaffCount { get; set; }
        public long ActiveStaffCount { get; set; }
        public long ActiveManagerCount { get; set; }
    }

    public sealed class AgreementRow
    {
        public Guid AgreementId { get; set; }
        public string ContractReference { get; set; } = "";
        public string RatePercent { get; set; } = "";
        public DateOnly StartsOn { get; set; }
        public DateOnly? EndsOn { get; set; }
    }

    private static Task<OwnBrokerageRow?> OwnAsync(CharkhooneDbContext db, Guid brokerage, Guid manager, CancellationToken ct) =>
        db.Database.SqlQuery<OwnBrokerageRow>($"""
            SELECT b."Id" AS "BrokerageId", b."Name"
            FROM brokerage_partners b INNER JOIN brokerage_staff s ON s."BrokerageId" = b."Id"
            WHERE b."Id" = {brokerage} AND b."IsActive" AND s."UserId" = {manager}
              AND s."Role" = 'manager' AND s."IsActive"
            """).SingleOrDefaultAsync(ct);

    private static async Task<IResult> ListOwnAsync(int? page, ClaimsPrincipal principal,
        IUserIdentityLookup users, CharkhooneDbContext db, IConfiguration config, HttpContext http, CancellationToken ct)
    {
        Private(http);
        if (!PortalEnabled(config)) return Results.NotFound();
        if (await BrokerageStaffEndpoints.ResolveManagerAsync(principal, users, ct) is not { } manager) return Results.Forbid();
        var number = page ?? 1;
        if (number is < 1 or > 10000) return Results.BadRequest();
        var rows = await db.Database.SqlQuery<OwnBrokerageRow>($"""
            SELECT b."Id" AS "BrokerageId", b."Name"
            FROM brokerage_partners b INNER JOIN brokerage_staff s ON s."BrokerageId" = b."Id"
            WHERE b."IsActive" AND s."UserId" = {manager} AND s."Role" = 'manager' AND s."IsActive"
            ORDER BY b."Id" LIMIT {PageSize + 1} OFFSET {(number - 1) * PageSize}
            """).ToListAsync(ct);
        return Results.Ok(new { page = number, hasMore = rows.Count > PageSize, items = rows.Take(PageSize) });
    }

    private static async Task<IResult> ReadOverviewAsync(Guid brokerageId, ClaimsPrincipal principal,
        IUserIdentityLookup users, CharkhooneDbContext db, IConfiguration config, HttpContext http, CancellationToken ct)
    {
        Private(http);
        if (!PortalEnabled(config)) return Results.NotFound();
        if (await BrokerageStaffEndpoints.ResolveManagerAsync(principal, users, ct) is not { } manager) return Results.Forbid();
        if (brokerageId == Guid.Empty) return Results.BadRequest();
        // Authorization and counts share the same SQL snapshot. Counts are only
        // from the exact roster that this manager may already read.
        var row = await db.Database.SqlQuery<OverviewRow>($"""
            SELECT b."Id" AS "BrokerageId", b."Name",
                (SELECT COUNT(*) FROM brokerage_staff r WHERE r."BrokerageId" = b."Id") AS "StaffCount",
                (SELECT COUNT(*) FROM brokerage_staff r WHERE r."BrokerageId" = b."Id" AND r."IsActive") AS "ActiveStaffCount",
                (SELECT COUNT(*) FROM brokerage_staff r WHERE r."BrokerageId" = b."Id" AND r."IsActive" AND r."Role" = 'manager') AS "ActiveManagerCount"
            FROM brokerage_partners b INNER JOIN brokerage_staff s ON s."BrokerageId" = b."Id"
            WHERE b."Id" = {brokerageId} AND b."IsActive" AND s."UserId" = {manager}
              AND s."Role" = 'manager' AND s."IsActive"
            """).SingleOrDefaultAsync(ct);
        if (row is null) return Missing();
        return Results.Ok(new { row.BrokerageId, row.Name, row.StaffCount, row.ActiveStaffCount, row.ActiveManagerCount,
            agreementReadAvailable = await MayReadAgreements(config, db, brokerageId, manager, ct) });
    }

    private static async Task<IResult> ReadAgreementsAsync(Guid brokerageId, int? page, ClaimsPrincipal principal,
        IUserIdentityLookup users, CharkhooneDbContext db, IConfiguration config, HttpContext http, CancellationToken ct)
    {
        Private(http);
        if (!PortalEnabled(config) || !Enabled(config, "BrokeragePortal:AgreementReadEnabled")) return Results.NotFound();
        if (await BrokerageStaffEndpoints.ResolveManagerAsync(principal, users, ct) is not { } manager) return Results.Forbid();
        var number = page ?? 1;
        if (brokerageId == Guid.Empty || number is < 1 or > 10000) return Results.BadRequest();

        // Read-only consistent snapshot: no foreign membership or agreement
        // inference, no settlement journals, no financial state or payments.
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var own = await OwnAsync(db, brokerageId, manager, ct);
        if (own is null) return Missing();
        if (!await MayReadAgreements(config, db, brokerageId, manager, ct)) return Results.Forbid();
        var rows = await db.Database.SqlQuery<AgreementRow>($"""
            SELECT "Id" AS "AgreementId", "ContractReference", "RatePercent"::text AS "RatePercent", "StartsOn", "EndsOn"
            FROM partner_revenue_agreements
            WHERE "BrokerageId" = {brokerageId} AND "BankDirectoryId" IS NULL
            ORDER BY "StartsOn" DESC, "Id" LIMIT {PageSize + 1} OFFSET {(number - 1) * PageSize}
            """).ToListAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { own.BrokerageId, own.Name, page = number, hasMore = rows.Count > PageSize, items = rows.Take(PageSize) });
    }

    private static async Task<IResult> ExportAgreementsAsync(Guid brokerageId, ClaimsPrincipal principal,
        IUserIdentityLookup users, CharkhooneDbContext db, IConfiguration config, HttpContext http, CancellationToken ct)
    {
        Private(http);
        if (!PortalEnabled(config) || !Enabled(config, "BrokeragePortal:AgreementReadEnabled")) return Results.NotFound();
        if (await BrokerageStaffEndpoints.ResolveManagerAsync(principal, users, ct) is not { } manager) return Results.Forbid();
        if (brokerageId == Guid.Empty) return Results.BadRequest();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        if (await OwnAsync(db,brokerageId,manager,ct) is null) return Missing();
        if (!await MayReadAgreements(config, db, brokerageId, manager, ct)) return Results.Forbid();
        var rows=await db.Database.SqlQuery<AgreementRow>($"""
            SELECT "Id" AS "AgreementId", "ContractReference", "RatePercent"::text AS "RatePercent", "StartsOn", "EndsOn"
            FROM partner_revenue_agreements
            WHERE "BrokerageId" = {brokerageId} AND "BankDirectoryId" IS NULL
            ORDER BY "StartsOn" DESC, "Id" LIMIT 10001
            """).ToListAsync(ct);
        if(rows.Count>10000)return Results.Conflict();
        await tx.CommitAsync(ct);
        return Results.Ok(new {scopeId=brokerageId,report="brokerage-agreements",rows=rows.Select(r=>new[]{
            r.ContractReference.Length>4?"••••"+r.ContractReference[^4..]:"••••",r.RatePercent,r.StartsOn.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture),
            r.EndsOn?.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture)??""})});
    }

    private static async Task<IResult> ExportStaffAsync(Guid brokerageId,ClaimsPrincipal principal,IUserIdentityLookup users,
        EfBrokerageStaffDirectory staff,IConfiguration config,HttpContext http,CancellationToken ct)
    {
        Private(http);
        if (!Enabled(config,"BrokerageStaff:Enabled"))return Results.NotFound();
        if (await BrokerageStaffEndpoints.ResolveManagerAsync(principal,users,ct) is not {} manager)return Results.Forbid();
        if(brokerageId==Guid.Empty)return Results.BadRequest();
        var rows=await staff.ListAsync(brokerageId,manager,ct);
        if(rows is null)return Missing();
        if(rows.Count>10000)return Results.Conflict();
        return Results.Ok(new{scopeId=brokerageId,report="brokerage-staff",rows=rows.Select(r=>new[]{
            r.Name??"",r.Role??"",r.IsActive?"active":"inactive"})});
    }
}
