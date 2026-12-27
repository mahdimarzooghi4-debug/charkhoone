using System.Globalization;
using System.Security.Claims;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;

// Read-only canonical confirmed payments. The three safe projections expose no
// account ids, provider references, ledger ids, user ids or manual receipts.
internal static class SharedConfirmedPaymentEndpoints
{
    private const int PageSize=25;
    private const int ExportCap=10000;
    internal static void MapSharedConfirmedPaymentEndpoints(this RouteGroupBuilder api)
    {
        var bank=api.MapGroup("/partners/banks/{partnerId:guid}/confirmed-payments").RequireAuthorization();
        bank.MapGet("",ReadBank).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        bank.MapGet("/export",ExportBank).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        var org=api.MapGroup("/partners/organizations/{partnerId:guid}/confirmed-payments").RequireAuthorization();
        org.MapGet("",ReadOrganization).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        org.MapGet("/export",ExportOrganization).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        var admin=api.MapGroup("/admin/confirmed-payments").RequireAuthorization(PlatformAdminRole.AuthorizationPolicy);
        admin.MapGet("",ReadAdmin).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        admin.MapGet("/export",ExportAdmin).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
    }

    private static bool Enabled(IConfiguration c)=>c.GetValue<bool>("SharedConfirmedPayments:ReadEnabled");
    private static bool BankEnabled(IConfiguration c)=>Enabled(c)&&c.GetValue<bool>("CentralPartnerDirectory:BanksEnabled")&&
        c.GetValue<bool>("CentralPartnerDirectory:ManagerNominationsEnabled")&&c.GetValue<bool>("BankReadSummary:RuntimeEnabled")&&
        c.GetValue<bool>("BankReadSummary:RequestReferencesRuntimeEnabled");
    private static bool OrganizationEnabled(IConfiguration c)=>Enabled(c)&&c.GetValue<bool>("CentralPartnerDirectory:OrganizationsEnabled")&&
        c.GetValue<bool>("OrganizationPanel:ReadEnabled")&&c.GetValue<bool>("OrganizationPlanAcceptance:Enabled");
    private static void Private(HttpContext http)=>http.Response.Headers.CacheControl="private, no-store";
    private static bool ValidPage(int n)=>n is >=1 and <=10000;

    private sealed record BankActor(Guid UserId,string Subject,string Phone);
    private static async Task<BankActor?> BankReader(ClaimsPrincipal p,IUserIdentityLookup users,CancellationToken ct)
    {
        if(!p.HasClaim("charkhoone_roles","bank-staff")||p.HasClaim("charkhoone_roles","customer")||
            !string.Equals(p.FindFirstValue("phone_number_verified"),"true",StringComparison.OrdinalIgnoreCase)||
            p.FindFirstValue("phone_number") is not {Length:11} phone||!phone.StartsWith("09",StringComparison.Ordinal)||!phone.All(char.IsAsciiDigit)||
            p.FindAll("sub").Count()!=1||p.FindFirstValue("sub") is not {Length:>0} subject||
            !Guid.TryParseExact(subject,"D",out var id)||id==Guid.Empty||id.ToString("D")!=subject||
            await users.FindInternalUserIdAsync(subject,ct) is not {} actor)return null;
        return new(actor,subject,phone);
    }

    // Both existing explicit read grants are required, not write authority or
    // a generic role. Use the existing bank lock so nomination/grant changes
    // serialize with authorization and the exact payment projection.
    private static Task<Guid> LockBank(CharkhooneDbContext db,Guid partner,CancellationToken ct)=>
        db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM public.central_bank_directory WHERE "Id"={partner} FOR UPDATE""").SingleOrDefaultAsync(ct);
    private static Task<bool> BankAuthorized(CharkhooneDbContext db,Guid partner,BankActor actor,CancellationToken ct)=>
        db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM public.central_bank_directory b
              JOIN public.central_bank_manager_nominations n ON n."PartnerId"=b."Id" AND n."CancelledAtUtc" IS NULL
              JOIN public.users u ON u."Id"=n."UserId"
              WHERE b."Id"={partner} AND n."UserId"={actor.UserId} AND u."OidcSubject"={actor.Subject}
              AND EXISTS(SELECT 1 FROM public.central_bank_read_summary_grants g WHERE g."NominationId"=n."Id"
                AND g."Capability"='summary' AND g."RevokedAtUtc" IS NULL AND g."BankId"=b."BankId" AND g."Subject"=u."OidcSubject")
              AND EXISTS(SELECT 1 FROM public.central_bank_read_summary_grants g WHERE g."NominationId"=n."Id"
                AND g."Capability"='request-references' AND g."RevokedAtUtc" IS NULL AND g."BankId"=b."BankId" AND g."Subject"=u."OidcSubject")
              AND EXISTS(SELECT 1 FROM public.central_account_provisioning p WHERE p."Subject"::text=u."OidcSubject"
                AND p."Category"='bank-manager' AND p."BankId"=b."Id" AND p."State"='created' AND p."ActivationState"='activated' AND p."ExpectedMobile"={actor.Phone})
              AND NOT EXISTS(SELECT 1 FROM public.central_account_provisioning x WHERE x."Subject"::text=u."OidcSubject"
                AND (x."State"<>'created' OR x."ActivationState"<>'activated' OR x."Category"<>'bank-manager' OR x."BankId" IS DISTINCT FROM b."Id"))) AS "Value"
            """).SingleAsync(ct);

    public sealed class PaymentRow
    {
        public Guid Id{get;set;}public Guid? CaseReference{get;set;}public Guid? ContractId{get;set;}
        public string Purpose{get;set;}="";public string SourceKind{get;set;}="";public string DestinationKind{get;set;}="";
        public decimal AmountRial{get;set;}public DateTimeOffset ConfirmedAtUtc{get;set;}
    }
    private static Task<List<PaymentRow>> BankRows(CharkhooneDbContext db,Guid id,int offset,int limit,CancellationToken ct)=>
        db.Database.SqlQuery<PaymentRow>($"""
            SELECT "Id","CaseReference","ContractId","Purpose","SourceKind","DestinationKind","AmountRial","ConfirmedAtUtc"
            FROM public.shared_confirmed_bank_payments WHERE "BankPartnerId"={id}
            ORDER BY "ConfirmedAtUtc" DESC,"Id" DESC LIMIT {limit} OFFSET {offset}
            """).ToListAsync(ct);
    private static Task<List<PaymentRow>> OrganizationRows(CharkhooneDbContext db,Guid id,int offset,int limit,CancellationToken ct)=>
        db.Database.SqlQuery<PaymentRow>($"""
            SELECT "Id","CaseReference","ContractId","Purpose","SourceKind","DestinationKind","AmountRial","ConfirmedAtUtc"
            FROM public.shared_confirmed_organization_payments WHERE "OrganizationId"={id}
            ORDER BY "ConfirmedAtUtc" DESC,"Id" DESC LIMIT {limit} OFFSET {offset}
            """).ToListAsync(ct);
    private static Task<List<PaymentRow>> AdminRows(CharkhooneDbContext db,int offset,int limit,CancellationToken ct)=>
        db.Database.SqlQuery<PaymentRow>($"""
            SELECT "Id","CaseReference","ContractId","Purpose","SourceKind","DestinationKind","AmountRial","ConfirmedAtUtc"
            FROM public.shared_confirmed_admin_payments
            ORDER BY "ConfirmedAtUtc" DESC,"Id" DESC LIMIT {limit} OFFSET {offset}
            """).ToListAsync(ct);
    private static string Amount(decimal value)=>value.ToString("G29",CultureInfo.InvariantCulture);
    private static IResult Page(Guid? scopeId,int page,List<PaymentRow> rows)=>Results.Ok(new{scopeId,page,pageSize=PageSize,hasMore=rows.Count>PageSize,
        items=rows.Take(PageSize).Select(x=>new{x.Id,x.CaseReference,x.ContractId,x.Purpose,x.SourceKind,x.DestinationKind,
            amountRial=Amount(x.AmountRial),currency="IRR",x.ConfirmedAtUtc})});
    private static IResult Export(Guid? scopeId,string report,List<PaymentRow> rows)=>rows.Count>ExportCap?Results.Conflict():Results.Ok(new{scopeId,report,
        rows=rows.Select(x=>new[]{x.CaseReference?.ToString("D")??"",x.ContractId?.ToString("D")??"",x.Purpose,x.SourceKind,x.DestinationKind,
            Amount(x.AmountRial),x.ConfirmedAtUtc.ToString("O",CultureInfo.InvariantCulture)})});

    private static Task<IResult> ReadBank(Guid partnerId,int? page,ClaimsPrincipal p,IUserIdentityLookup users,HttpContext http,IConfiguration config,
        CharkhooneDbContext db,CancellationToken ct)=>ReadBankCore(partnerId,page??1,p,users,http,config,db,false,ct);
    private static Task<IResult> ExportBank(Guid partnerId,ClaimsPrincipal p,IUserIdentityLookup users,HttpContext http,IConfiguration config,
        CharkhooneDbContext db,CancellationToken ct)=>ReadBankCore(partnerId,1,p,users,http,config,db,true,ct);
    private static async Task<IResult> ReadBankCore(Guid partnerId,int page,ClaimsPrincipal p,IUserIdentityLookup users,HttpContext http,
        IConfiguration config,CharkhooneDbContext db,bool export,CancellationToken ct)
    {
        Private(http);if(!BankEnabled(config))return Results.NotFound();
        if(await BankReader(p,users,ct) is not {} actor)return Results.Forbid();
        if(partnerId==Guid.Empty||!ValidPage(page))return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(await LockBank(db,partnerId,ct)==Guid.Empty||!await BankAuthorized(db,partnerId,actor,ct))return Results.NotFound();
        var rows=await BankRows(db,partnerId,(page-1)*PageSize,(export?ExportCap:PageSize)+1,ct);
        await tx.CommitAsync(ct);return export?Export(partnerId,"bank-confirmed-payments",rows):Page(partnerId,page,rows);
    }

    private static Task<IResult> ReadOrganization(Guid partnerId,int? page,ClaimsPrincipal p,HttpContext http,IConfiguration config,
        CharkhooneDbContext db,CancellationToken ct)=>ReadOrganizationCore(partnerId,page??1,p,http,config,db,false,ct);
    private static Task<IResult> ExportOrganization(Guid partnerId,ClaimsPrincipal p,HttpContext http,IConfiguration config,
        CharkhooneDbContext db,CancellationToken ct)=>ReadOrganizationCore(partnerId,1,p,http,config,db,true,ct);
    private static async Task<IResult> ReadOrganizationCore(Guid partnerId,int page,ClaimsPrincipal p,HttpContext http,IConfiguration config,
        CharkhooneDbContext db,bool export,CancellationToken ct)
    {
        Private(http);if(!OrganizationEnabled(config))return Results.NotFound();
        if(p.HasClaim("charkhoone_roles","customer")||p.FindAll("sub").Count()!=1||OrganizationPlanAcceptanceEndpoints.VerifiedMobile(p) is not {} mobile)return Results.Forbid();
        if(partnerId==Guid.Empty||!ValidPage(page))return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(await OrganizationPlanAcceptanceEndpoints.LockOrg(db,partnerId,ct)==Guid.Empty||
            await OrganizationPlanAcceptanceEndpoints.Manager(db,partnerId,p.FindFirstValue("sub")!,mobile,ct) is null)return Results.NotFound();
        var rows=await OrganizationRows(db,partnerId,(page-1)*PageSize,(export?ExportCap:PageSize)+1,ct);
        await tx.CommitAsync(ct);return export?Export(partnerId,"organization-confirmed-payments",rows):Page(partnerId,page,rows);
    }

    private static Task<IResult> ReadAdmin(int? page,ClaimsPrincipal p,IUserIdentityLookup users,HttpContext http,IConfiguration config,
        CharkhooneDbContext db,CancellationToken ct)=>ReadAdminCore(page??1,p,users,http,config,db,false,ct);
    private static Task<IResult> ExportAdmin(ClaimsPrincipal p,IUserIdentityLookup users,HttpContext http,IConfiguration config,
        CharkhooneDbContext db,CancellationToken ct)=>ReadAdminCore(1,p,users,http,config,db,true,ct);
    private static async Task<IResult> ReadAdminCore(int page,ClaimsPrincipal p,IUserIdentityLookup users,HttpContext http,IConfiguration config,
        CharkhooneDbContext db,bool export,CancellationToken ct)
    {
        Private(http);if(!Enabled(config))return Results.NotFound();
        if(p.FindAll("sub").Count()!=1||p.FindFirstValue("sub") is not {Length:>0 and <=200} subject||
            await users.FindInternalUserIdAsync(subject,ct) is null)return Results.Forbid();
        if(!ValidPage(page))return Results.BadRequest();
        var rows=await AdminRows(db,(page-1)*PageSize,(export?ExportCap:PageSize)+1,ct);
        return export?Export(null,"admin-confirmed-payments",rows):Page(null,page,rows);
    }
}
