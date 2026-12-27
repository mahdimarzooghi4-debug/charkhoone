using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;

// Documentary outbound payment evidence only. No case/obligation assignment,
// payment instruction, settlement, provider call or posting is possible here.
public static class OrganizationPaymentEvidenceEndpoints
{
    private const int PageSize=20;
    private const int MaxReceiptBytes=2*1024*1024;
    public static RouteGroupBuilder MapOrganizationPaymentEvidenceEndpoints(this RouteGroupBuilder api)
    {
        var route=api.MapGroup("/partners/organizations/{partnerId:guid}/payment-evidence")
            .RequireAuthorization().RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        route.MapGet("",Read);
        route.MapGet("/export",ExportHistory);
        route.MapPost("",Submit);
        var g=api.MapGroup("/admin/organizations/{partnerId:guid}/manager-nominations/{nominationId:guid}/organization-payment-evidence-grant")
            .RequireAuthorization(PlatformAdminRole.AuthorizationPolicy).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        g.MapGet("",ReadGrant);
        g.MapPut("",(Guid partnerId,Guid nominationId,HttpRequest req,ClaimsPrincipal principal,IUserIdentityLookup users,CharkhooneDbContext db,IConfiguration config,TimeProvider time,CancellationToken ct)=>
            ChangeGrant(partnerId,nominationId,req,principal,users,db,config,time,false,ct));
        g.MapPost("/revoke",(Guid partnerId,Guid nominationId,HttpRequest req,ClaimsPrincipal principal,IUserIdentityLookup users,CharkhooneDbContext db,IConfiguration config,TimeProvider time,CancellationToken ct)=>
            ChangeGrant(partnerId,nominationId,req,principal,users,db,config,time,true,ct));
        return api;
    }
    private static bool Runtime(IConfiguration c)=>c.GetValue<bool>("ManualPaymentEvidence:Enabled")&&c.GetValue<bool>("PilotOperations:Enabled")&&c.GetValue<bool>("CentralPartnerDirectory:OrganizationsEnabled")&&c.GetValue<bool>("OrganizationPanel:ReadEnabled")&&c.GetValue<bool>("OrganizationPaymentEvidence:Enabled");
    private static bool Admin(IConfiguration c)=>c.GetValue<bool>("CentralPartnerDirectory:OrganizationsEnabled")&&c.GetValue<bool>("OrganizationPaymentEvidence:GrantAdministrationEnabled");
    private static string? VerifiedMobile(ClaimsPrincipal p)
    {
        if(!p.HasClaim("charkhoone_roles","organization-staff")||
           !string.Equals(p.FindFirstValue("phone_number_verified"),"true",StringComparison.OrdinalIgnoreCase)||
           !Guid.TryParseExact(p.FindFirstValue("sub"),"D",out var subject)||subject==Guid.Empty)return null;
        var v=p.FindFirstValue("phone_number");
        var local=v is {Length:13}&&v.StartsWith("+98",StringComparison.Ordinal)?"0"+v[3..]:v;
        return local is {Length:11}&&local.StartsWith("09",StringComparison.Ordinal)&&local.All(char.IsAsciiDigit)?local:null;
    }
    private static Task<Guid?> Actor(ClaimsPrincipal p,IUserIdentityLookup users,CancellationToken ct)=>
        p.FindFirstValue("sub") is {Length:>0} s?users.FindInternalUserIdAsync(s,ct):Task.FromResult<Guid?>(null);
    private static Task<Guid> LockOrg(CharkhooneDbContext db,Guid org,CancellationToken ct)=>db.Database.SqlQuery<Guid>($"""
        SELECT "Id" AS "Value" FROM central_organization_directory WHERE "Id"={org} FOR UPDATE
        """).SingleOrDefaultAsync(ct);

    internal sealed class ManagerRow {public Guid UserId{get;set;}public Guid NominationId{get;set;}public string OrganizationName{get;set;}="";}
    private static Task<ManagerRow?> Manager(CharkhooneDbContext db,Guid org,string subject,string mobile,CancellationToken ct)=>
        db.Database.SqlQuery<ManagerRow>($"""
            SELECT DISTINCT n."UserId",n."Id" AS "NominationId",o."Name" AS "OrganizationName"
            FROM central_organization_directory o
            JOIN central_organization_manager_nominations n ON n."PartnerId"=o."Id" AND n."CancelledAtUtc" IS NULL
            JOIN users u ON u."Id"=n."UserId" AND u."OidcSubject"={subject}
            JOIN central_organization_read_grants r ON r."NominationId"=n."Id" AND r."Subject"=u."OidcSubject" AND r."RevokedAtUtc" IS NULL
            JOIN organization_payment_evidence_grants g ON g."NominationId"=n."Id" AND g."Subject"=u."OidcSubject" AND g."RevokedAtUtc" IS NULL
            JOIN central_account_provisioning p ON p."Subject"::text=u."OidcSubject"
            WHERE o."Id"={org} AND p."Category"='organization-manager' AND p."OrganizationId"=o."Id"
              AND p."State"='created' AND p."ActivationState"='activated' AND p."ExpectedMobile"={mobile}
              AND NOT EXISTS(SELECT 1 FROM central_account_provisioning x WHERE x."Subject"=p."Subject" AND
                  (x."Category"<>'organization-manager' OR x."OrganizationId" IS DISTINCT FROM o."Id" OR x."State"<>'created' OR x."ActivationState"<>'activated'))
            """).SingleOrDefaultAsync(ct);

    internal sealed class BankChoice {public Guid Id{get;set;}public string Name{get;set;}="";}
    internal sealed class EvidenceRow {public Guid Id{get;set;}public string BankReference{get;set;}="";public string IssuerName{get;set;}="";public decimal AmountRial{get;set;}public DateTimeOffset PaidAtUtc{get;set;}public DateTimeOffset CreatedAtUtc{get;set;}public string Status{get;set;}="";}
    private static async Task<IResult> Read(Guid partnerId,int? page,int? bankPage,ClaimsPrincipal principal,HttpContext http,IConfiguration config,CharkhooneDbContext db,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!Runtime(config))return Results.NotFound();if(VerifiedMobile(principal) is not {} mobile)return Results.Forbid();
        var current=page??1;var bp=bankPage??1;
        if(partnerId==Guid.Empty||current is <1 or >10000||bp is <1 or >10000)return Results.BadRequest();
        if(await Manager(db,partnerId,principal.FindFirstValue("sub")!,mobile,ct) is null)return Results.NotFound();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(await LockOrg(db,partnerId,ct)==Guid.Empty)return Results.NotFound();
        var manager=await Manager(db,partnerId,principal.FindFirstValue("sub")!,mobile,ct);if(manager is null)return Results.NotFound();
        var banks=await db.Database.SqlQuery<BankChoice>($"""
            SELECT "Id","Name" FROM central_bank_directory ORDER BY "Name","Id" LIMIT {PageSize+1} OFFSET {(bp-1)*PageSize}
            """).ToListAsync(ct);
        var rows=await db.Database.SqlQuery<EvidenceRow>($"""
            SELECT e."Id",e."BankReference",b."Name" AS "IssuerName",e."AmountRial",e."PaidAtUtc",e."CreatedAtUtc",e."Status"
            FROM organization_payment_evidence_submissions s
            JOIN manual_payment_evidence e ON e."Id"=s."EvidenceId" AND e."PartnerOrganizationId"=s."OrganizationId"
            JOIN central_bank_directory b ON b."Id"=e."IssuerBankId"
            WHERE s."OrganizationId"={partnerId} AND e."PaymentType"='partner' AND e."CaseId" IS NULL
            ORDER BY e."CreatedAtUtc" DESC,e."Id" DESC LIMIT {PageSize+1} OFFSET {(current-1)*PageSize}
            """).ToListAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new{organizationId=partnerId,page=current,bankPage=bp,pageSize=PageSize,hasMore=rows.Count>PageSize,banksHaveMore=banks.Count>PageSize,
            banks=banks.Take(PageSize),items=rows.Take(PageSize).Select(x=>new{x.Id,x.BankReference,x.IssuerName,amountRial=x.AmountRial.ToString("G29",CultureInfo.InvariantCulture),x.PaidAtUtc,x.CreatedAtUtc,x.Status})});
    }

    private static async Task<IResult> ExportHistory(Guid partnerId,ClaimsPrincipal principal,HttpContext http,IConfiguration config,CharkhooneDbContext db,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!Runtime(config))return Results.NotFound();if(VerifiedMobile(principal) is not {} mobile)return Results.Forbid();
        if(partnerId==Guid.Empty)return Results.BadRequest();
        if(await Manager(db,partnerId,principal.FindFirstValue("sub")!,mobile,ct) is null)return Results.NotFound();
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        if(await LockOrg(db,partnerId,ct)==Guid.Empty||await Manager(db,partnerId,principal.FindFirstValue("sub")!,mobile,ct) is null)return Results.NotFound();
        var rows=await db.Database.SqlQuery<EvidenceRow>($"""
            SELECT e."Id",e."BankReference",b."Name" AS "IssuerName",e."AmountRial",e."PaidAtUtc",e."CreatedAtUtc",e."Status"
            FROM organization_payment_evidence_submissions s
            JOIN manual_payment_evidence e ON e."Id"=s."EvidenceId" AND e."PartnerOrganizationId"=s."OrganizationId"
            JOIN central_bank_directory b ON b."Id"=e."IssuerBankId"
            WHERE s."OrganizationId"={partnerId} AND e."PaymentType"='partner' AND e."CaseId" IS NULL
            ORDER BY e."CreatedAtUtc" DESC,e."Id" DESC LIMIT 10001
            """).ToListAsync(ct);
        if(rows.Count>10000)return Results.Conflict();
        await tx.CommitAsync(ct);
        return Results.Ok(new{scopeId=partnerId,report="organization-evidence",rows=rows.Select(x=>new[]{
            x.IssuerName,x.BankReference.Length>4?"••••"+x.BankReference[^4..]:"••••",x.AmountRial.ToString("G29",CultureInfo.InvariantCulture),
            x.PaidAtUtc.ToString("O"),x.CreatedAtUtc.ToString("O"),x.Status})});
    }

    private static bool ExactFields(JsonElement e,params string[] names)
    {
        if(e.ValueKind!=JsonValueKind.Object)return false;
        var seen=new HashSet<string>(StringComparer.Ordinal);
        return e.EnumerateObject().All(x=>names.Contains(x.Name,StringComparer.Ordinal)&&seen.Add(x.Name))&&seen.Count==names.Length;
    }
    private static string? Field(JsonElement e,string key)=>e.GetProperty(key).ValueKind==JsonValueKind.String?e.GetProperty(key).GetString():null;
    private static bool GuidField(JsonElement e,string key,out Guid value)
    {value=Guid.Empty;return e.GetProperty(key).ValueKind==JsonValueKind.String&&e.GetProperty(key).TryGetGuid(out value)&&value!=Guid.Empty;}
    private static string Sha(byte[] value)=>Convert.ToHexString(SHA256.HashData(value));
    private static string? ReceiptMime(byte[] value)
    {
        ReadOnlySpan<byte> prefix=value;
        if(prefix.StartsWith("%PDF-"u8))return "application/pdf";
        if(prefix.StartsWith(new byte[]{137,80,78,71,13,10,26,10}))return "image/png";
        if(prefix.StartsWith(new byte[]{255,216,255}))return "image/jpeg";
        return null;
    }
    private static async Task<IResult> Submit(Guid partnerId,HttpRequest req,ClaimsPrincipal principal,HttpContext http,IConfiguration config,CharkhooneDbContext db,TimeProvider time,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!Runtime(config))return Results.NotFound();if(VerifiedMobile(principal) is not {} mobile)return Results.Forbid();
        if(partnerId==Guid.Empty||!req.HasJsonContentType()||req.ContentLength is not (>0 and <=2900000))return Results.BadRequest();
        if(req.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is {IsReadOnly:false} limit)limit.MaxRequestBodySize=2900000;
        JsonDocument doc;
        try{doc=await JsonDocument.ParseAsync(req.Body,cancellationToken:ct);}
        catch(JsonException){return Results.BadRequest();}catch(BadHttpRequestException){return Results.BadRequest();}
        using var parsed=doc;
        var body=doc.RootElement;
        if(!ExactFields(body,"id","issuerBankId","bankReference","amountRial","paidAtLocal","method","reason","receiptBase64","confirm")||
           !GuidField(body,"id",out var id)||!GuidField(body,"issuerBankId",out var issuer)||body.GetProperty("confirm").ValueKind!=JsonValueKind.True||
           Field(body,"bankReference")?.Trim() is not {Length:>0 and <=120} reference||reference.Any(char.IsControl)||
           Field(body,"reason")?.Trim() is not {Length:>0 and <=900} reason||reason.Any(char.IsControl)||
           Field(body,"method") is not ("transfer" or "paya" or "satna" or "cash")||
           Field(body,"amountRial") is not {} amountText||!Regex.IsMatch(amountText,@"^[1-9][0-9]{0,19}$",RegexOptions.CultureInvariant)||
           !decimal.TryParse(amountText,NumberStyles.None,CultureInfo.InvariantCulture,out var amount)||
           !DateTime.TryParseExact(Field(body,"paidAtLocal"),"yyyy-MM-dd'T'HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out var paidLocal)||
           Field(body,"receiptBase64") is not {Length:>0 and <=2796204} receiptText)return Results.BadRequest();
        var method=Field(body,"method")!;
        reference=string.Concat(reference.Select(c=>c switch{>='۰' and <='۹'=>(char)('0'+c-'۰'),>='٠' and <='٩'=>(char)('0'+c-'٠'),_=>c})).ToUpperInvariant();
        if(!Regex.IsMatch(reference,@"^[A-Z0-9][A-Z0-9._/-]{0,119}$",RegexOptions.CultureInvariant))return Results.BadRequest();
        var tehran=TimeZoneInfo.FindSystemTimeZoneById("Asia/Tehran");if(tehran.IsInvalidTime(paidLocal)||tehran.IsAmbiguousTime(paidLocal))return Results.BadRequest();
        DateTimeOffset paid;try{paid=new DateTimeOffset(paidLocal,tehran.GetUtcOffset(paidLocal)).ToUniversalTime();}catch(ArgumentException){return Results.BadRequest();}
        var now=time.GetUtcNow();if(paid>now)return Results.BadRequest();
        byte[] receipt;try{receipt=Convert.FromBase64String(receiptText);}catch(FormatException){return Results.BadRequest();}
        var mime=ReceiptMime(receipt);if(receipt.Length>MaxReceiptBytes||mime is null)return Results.BadRequest();
        var receiptHash=Sha(receipt);
        var hash=Sha(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new{source="organization-outbound",partnerId,issuer,reference,amount=amount.ToString("G29",CultureInfo.InvariantCulture),paid,method,reason,receiptHash})));
        var subject=principal.FindFirstValue("sub")!;
        var reasonForReview="مستند پرداخت سازمان (ارسال مدیر سازمان؛ بدون انتساب به پرونده): "+reason;
        if(await Manager(db,partnerId,subject,mobile,ct) is null)return Results.NotFound();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(await LockOrg(db,partnerId,ct)==Guid.Empty)return Results.NotFound();
        var manager=await Manager(db,partnerId,subject,mobile,ct);if(manager is null)return Results.NotFound();
        if(!await db.Database.SqlQuery<bool>($"""SELECT EXISTS(SELECT 1 FROM central_bank_directory WHERE "Id"={issuer}) AS "Value" """).SingleAsync(ct))return Results.NotFound();
        var inserted=await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO manual_payment_evidence ("Id","ActorSubject","PaymentType","PartnerOrganizationId","IssuerBankId","BankReference","AmountRial","PaidAtUtc",
                "Method","Reason","ReceiptMime","Receipt","ReceiptSha256","PayloadHash","CreatedAtUtc")
            VALUES({id},{subject},'partner',{partnerId},{issuer},{reference},{amount},{paid},{method},{reasonForReview},{mime},{receipt},{receiptHash},{hash},{now})
            ON CONFLICT DO NOTHING
            """,ct);
        if(inserted==1)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO organization_payment_evidence_submissions ("EvidenceId","OrganizationId","NominationId") VALUES({id},{partnerId},{manager.NominationId})
                """,ct);
            Audit(db,id,manager.UserId,"organization_payment_evidence_recorded","Documentary outbound evidence only; unallocated and pending reconciliation.",now);
            await db.SaveChangesAsync(ct);
        }
        else
        {
            var same=await db.Database.SqlQuery<bool>($"""
                SELECT EXISTS(SELECT 1 FROM manual_payment_evidence e JOIN organization_payment_evidence_submissions s ON s."EvidenceId"=e."Id"
                WHERE e."Id"={id} AND e."PartnerOrganizationId"={partnerId} AND e."ActorSubject"={subject} AND e."PayloadHash"={hash}
                AND s."OrganizationId"={partnerId} AND s."NominationId"={manager.NominationId}) AS "Value"
                """).SingleAsync(ct);
            if(!same)return Results.Conflict();
        }
        await tx.CommitAsync(ct);
        return Results.Ok(new{id,status="PendingReconciliation"});
    }

    internal sealed class GrantRow {public Guid NominationId{get;set;}public Guid UserId{get;set;}public Guid PartnerId{get;set;}public DateTimeOffset AuthorizedAtUtc{get;set;}public DateTimeOffset? RevokedAtUtc{get;set;}}
    internal sealed class Target {public Guid UserId{get;set;}public string Subject{get;set;}="";}
    private static Task<GrantRow?> Grant(CharkhooneDbContext db,Guid p,Guid n,CancellationToken ct)=>db.Database.SqlQuery<GrantRow>($"""
        SELECT g."NominationId",n."UserId",n."PartnerId",g."AuthorizedAtUtc",g."RevokedAtUtc"
        FROM organization_payment_evidence_grants g JOIN central_organization_manager_nominations n ON n."Id"=g."NominationId"
        WHERE n."PartnerId"={p} AND g."NominationId"={n}
        """).SingleOrDefaultAsync(ct);
    private static async Task<IResult> ReadGrant(Guid partnerId,Guid nominationId,ClaimsPrincipal principal,IUserIdentityLookup users,CharkhooneDbContext db,IConfiguration config,HttpContext http,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";if(!Admin(config))return Results.NotFound();
        if(await Actor(principal,users,ct) is null)return Results.Forbid();
        if(partnerId==Guid.Empty||nominationId==Guid.Empty)return Results.BadRequest();
        var grant=await Grant(db,partnerId,nominationId,ct);return grant is null?Results.NotFound():Results.Ok(grant);
    }
    private static async Task<IResult> ChangeGrant(Guid p,Guid n,HttpRequest req,ClaimsPrincipal principal,IUserIdentityLookup users,CharkhooneDbContext db,IConfiguration config,TimeProvider time,bool revoke,CancellationToken ct)
    {
        if(!Admin(config))return Results.NotFound();if(await Actor(principal,users,ct) is not {} actor)return Results.Forbid();
        if(p==Guid.Empty||n==Guid.Empty||req.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody!=false)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);if(await LockOrg(db,p,ct)==Guid.Empty)return Results.NotFound();
        var prior=await Grant(db,p,n,ct);var now=time.GetUtcNow();
        if(revoke)
        {
            if(prior is null)return Results.NotFound();if(prior.RevokedAtUtc is not null)return Results.NoContent();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE organization_payment_evidence_grants SET "RevokedBy"={actor},"RevokedAtUtc"={now} WHERE "NominationId"={n} AND "RevokedAtUtc" IS NULL
                """,ct);
        }
        else
        {
            var target=await db.Database.SqlQuery<Target>($"""
                SELECT n."UserId",u."OidcSubject" AS "Subject" FROM central_organization_manager_nominations n JOIN users u ON u."Id"=n."UserId"
                JOIN central_organization_read_grants r ON r."NominationId"=n."Id" AND r."Subject"=u."OidcSubject" AND r."RevokedAtUtc" IS NULL
                WHERE n."Id"={n} AND n."PartnerId"={p} AND n."CancelledAtUtc" IS NULL AND u."OidcSubject"<>''
                AND EXISTS(SELECT 1 FROM central_account_provisioning e WHERE e."Subject"::text=u."OidcSubject" AND e."Category"='organization-manager' AND e."OrganizationId"={p} AND e."State"='created' AND e."ActivationState"='activated')
                AND NOT EXISTS(SELECT 1 FROM central_account_provisioning e WHERE e."Subject"::text=u."OidcSubject" AND(e."Category"<>'organization-manager' OR e."OrganizationId" IS DISTINCT FROM {p} OR e."State"<>'created' OR e."ActivationState"<>'activated'))
                """).SingleOrDefaultAsync(ct);
            if(target is null)return Results.NotFound();if(target.UserId==actor)return Results.Conflict();
            if(prior is not null)return prior.RevokedAtUtc is null&&await db.Database.SqlQuery<bool>($"""
                SELECT EXISTS(SELECT 1 FROM organization_payment_evidence_grants WHERE "NominationId"={n} AND "Subject"={target.Subject}) AS "Value"
                """).SingleAsync(ct)?Results.NoContent():Results.Conflict();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO organization_payment_evidence_grants ("NominationId","Subject","AuthorizedBy","AuthorizedAtUtc") VALUES({n},{target.Subject},{actor},{now})
                """,ct);
        }
        Audit(db,p,actor,revoke?"organization_payment_evidence_grant_revoked":"organization_payment_evidence_grant_granted",$"nomination:{n:D}",now);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return Results.NoContent();
    }
    private static void Audit(CharkhooneDbContext db,Guid id,Guid actor,string action,string reason,DateTimeOffset now)=>
        db.AuditEvents.Add(new AuditEventRow{Id=Guid.NewGuid(),AggregateType="OrganizationPaymentEvidence",AggregateId=id,
            ActorId=$"user:{actor:D}",Action=action,Reason=reason,OccurredAtUtc=now});
}
