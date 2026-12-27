using System.Security.Claims;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Charkhoone.Api.Security;

namespace Charkhoone.Api.Endpoints;

public static class OrganizationPanelEndpoints
{
    // Explicit read-only capability, independent of staff nominations/delegations.
    // No application or finance record can be inferred from a plan allowance.
    public static RouteGroupBuilder MapOrganizationPanelEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/partners/organizations/{partnerId:guid}/overview", ReadAsync).RequireAuthorization();
        api.MapGet("/partners/organizations/{partnerId:guid}/overview/export",ExportPlansAsync).RequireAuthorization().RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        api.MapGet("/partners/organizations/accessible", AccessibleAsync).RequireAuthorization();
        OrganizationPanelGrantEndpoints.Map(api);
        OrganizationBeneficiaryRosterEndpoints.Map(api);
        return api;
    }

    private static Task<IResult> ReadAsync(Guid partnerId,int? page,ClaimsPrincipal principal,HttpContext http,IConfiguration config,CharkhooneDbContext db,CancellationToken ct)=>ReadCore(partnerId,page,principal,http,config,db,ct,false);
    private static Task<IResult> ExportPlansAsync(Guid partnerId,ClaimsPrincipal principal,HttpContext http,IConfiguration config,CharkhooneDbContext db,CancellationToken ct)=>ReadCore(partnerId,1,principal,http,config,db,ct,true);
    private static async Task<IResult> ReadCore(Guid partnerId, int? page, ClaimsPrincipal principal,
        HttpContext http, IConfiguration config, CharkhooneDbContext db, CancellationToken ct,bool export)
    {
        http.Response.Headers.CacheControl = "private, no-store";
        if (!config.GetValue<bool>("OrganizationPanel:ReadEnabled") ||
            !config.GetValue<bool>("CentralPartnerDirectory:OrganizationsEnabled")) return Results.NotFound();

        if (!principal.HasClaim("charkhoone_roles", "organization-staff") ||
            !string.Equals(principal.FindFirstValue("phone_number_verified"), "true", StringComparison.OrdinalIgnoreCase) ||
            !Guid.TryParseExact(principal.FindFirstValue("sub"), "D", out var subject) || subject == Guid.Empty ||
            NormalizeMobile(principal.FindFirstValue("phone_number")) is not { } mobile)
            return Results.Forbid();

        var pageSize = export?10000:25;
        var number = page ?? 1;
        if (partnerId == Guid.Empty || number is < 1 or > 10000)
            return Results.BadRequest(new { code = "organization_panel_page_invalid" });
        // Authorization and projection in one SQL statement: current appointment, exact provisioned scope,
        // activated account and bound verified mobile are all required, including on the next page.
        var rows = await db.Database.SqlQuery<OverviewRow>($"""
            SELECT o."Id" AS "OrganizationId", o."Name" AS "OrganizationName", o."PartnerCode",
                   plans."Id" AS "PlanVersionId", plans."Title", plans."Version", plans."BankName",
                   plans."TermMonths", plans."InterestTerms"
            FROM central_organization_directory o
            LEFT JOIN LATERAL (
                SELECT v."Id", v."Title", v."Version", b."Name" AS "BankName", v."TermMonths", v."InterestTerms"
                FROM bank_loan_plan_organizations a
                JOIN bank_loan_plan_versions v ON v."Id" = a."PlanVersionId"
                JOIN central_bank_directory b ON b."BankId" = v."BankId"
                WHERE a."OrganizationId" = o."Id" AND v."Scope" = 'Organizational' AND v."Status" = 'Published'
                ORDER BY v."Id" OFFSET {(number - 1) * pageSize} LIMIT {pageSize + 1}
            ) plans ON true
            WHERE o."Id" = {partnerId}
            AND EXISTS (
                SELECT 1
                FROM central_organization_manager_nominations n
                JOIN users u ON u."Id" = n."UserId"
                JOIN central_organization_read_grants g ON g."NominationId"=n."Id" AND g."Subject"=u."OidcSubject" AND g."RevokedAtUtc" IS NULL
                JOIN central_account_provisioning p ON p."Subject" = {subject}
                    AND u."OidcSubject" = p."Subject"::text
                WHERE n."PartnerId" = o."Id"
                    AND n."CancelledAtUtc" IS NULL
                    AND p."Category" = 'organization-manager' AND p."OrganizationId" = o."Id"
                    AND p."State" = 'created' AND p."ActivationState" = 'activated'
                    AND p."ExpectedMobile" = {mobile}
                    AND NOT EXISTS (
                        SELECT 1 FROM central_account_provisioning contradictory
                        WHERE contradictory."Subject" = p."Subject" AND contradictory."Id" <> p."Id"
                        AND (contradictory."State" <> 'created' OR contradictory."ActivationState" <> 'activated'
                            OR contradictory."Category" <> 'organization-manager'
                            OR contradictory."OrganizationId" IS DISTINCT FROM o."Id")
                    )
            )
            ORDER BY plans."Id"
            """).ToListAsync(ct);
        if (rows.Count == 0) return Results.NotFound();
        var profile = rows[0];
        var plans = rows.Where(x => x.PlanVersionId.HasValue).ToArray();
        if(export){
            if(plans.Length>pageSize)return Results.Conflict();
            return Results.Ok(new{scopeId=partnerId,report="organization-plans",rows=plans.Select(x=>new[]{x.BankName??"",x.Title??"",x.Version??"",x.TermMonths?.ToString(System.Globalization.CultureInfo.InvariantCulture)??"",x.InterestTerms??""})});
        }
        return Results.Ok(new {
            organization = new { id = profile.OrganizationId, name = profile.OrganizationName, profile.PartnerCode },
            plans = new { items = plans.Take(pageSize).Select(x => new {
                id = x.PlanVersionId!.Value, x.Title, x.Version, x.BankName, x.TermMonths, x.InterestTerms
            }), page = number, pageSize, hasMore = plans.Length > pageSize },
            casesAvailable = false
        });
    }

    private static async Task<IResult> AccessibleAsync(ClaimsPrincipal principal,HttpContext http,IConfiguration config,CharkhooneDbContext db,CancellationToken ct){
        http.Response.Headers.CacheControl="private, no-store";
        if(!config.GetValue<bool>("OrganizationPanel:ReadEnabled")||!config.GetValue<bool>("CentralPartnerDirectory:OrganizationsEnabled"))return Results.NotFound();
        if(!principal.HasClaim("charkhoone_roles","organization-staff")||!string.Equals(principal.FindFirstValue("phone_number_verified"),"true",StringComparison.OrdinalIgnoreCase)||!Guid.TryParseExact(principal.FindFirstValue("sub"),"D",out var subject)||subject==Guid.Empty||NormalizeMobile(principal.FindFirstValue("phone_number")) is not {} mobile)return Results.Forbid();
        var candidates=await db.Database.SqlQuery<OrgEntry>($"""
          SELECT DISTINCT o."Id",o."Name",o."PartnerCode" FROM central_organization_directory o JOIN central_organization_manager_nominations n ON n."PartnerId"=o."Id" JOIN users u ON u."Id"=n."UserId" JOIN central_organization_read_grants g ON g."NominationId"=n."Id" AND g."Subject"=u."OidcSubject" AND g."RevokedAtUtc" IS NULL
          JOIN central_account_provisioning p ON p."Subject"={subject} AND u."OidcSubject"=p."Subject"::text
          WHERE n."CancelledAtUtc" IS NULL AND p."Category"='organization-manager' AND p."OrganizationId"=o."Id" AND p."State"='created' AND p."ActivationState"='activated' AND p."ExpectedMobile"={mobile}
          AND NOT EXISTS(SELECT 1 FROM central_account_provisioning x WHERE x."Subject"=p."Subject" AND (x."Category"<>'organization-manager' OR x."OrganizationId" IS DISTINCT FROM o."Id" OR x."State"<>'created' OR x."ActivationState"<>'activated')) LIMIT 2
          """).ToListAsync(ct);
        return candidates.Count>1?Results.NotFound():Results.Ok(candidates);
    }
    public sealed class OrgEntry {public Guid Id{get;set;}public string Name{get;set;}="";public int PartnerCode{get;set;}}

    private static string? NormalizeMobile(string? value)
    {
        var local = value switch { { Length: 13 } when value.StartsWith("+98", StringComparison.Ordinal) => "0" + value[3..], _ => value };
        return local is { Length: 11 } && local.StartsWith("09", StringComparison.Ordinal) &&
               local.All(char.IsAsciiDigit) ? local : null;
    }

    public sealed class OverviewRow
    {
        public Guid OrganizationId { get; set; }
        public string OrganizationName { get; set; } = "";
        public int PartnerCode { get; set; }
        public Guid? PlanVersionId { get; set; }
        public string? Title { get; set; }
        public string? Version { get; set; }
        public string? BankName { get; set; }
        public int? TermMonths { get; set; }
        public string? InterestTerms { get; set; }
    }
}
