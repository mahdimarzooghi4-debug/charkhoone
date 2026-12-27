using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Charkhoone.Api.Identity;
using Charkhoone.Api.Security;
using Charkhoone.Infrastructure.IdentityVerification;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;

internal static class OrganizationBeneficiaryRosterEndpoints
{
    internal static void Map(RouteGroupBuilder api)
    {
        var r=api.MapGroup("/partners/organizations/{partnerId:guid}/beneficiaries").RequireAuthorization();
        r.MapGet("",ReadAsync);
        r.MapGet("/export",ExportAsync);
        r.MapPost("",AddAsync).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        r.MapPost("/bulk",AddBulkAsync).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        r.MapPost("/{memberId:guid}/complete",CompleteAsync).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        r.MapPost("/{memberId:guid}/revoke",RevokeAsync).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        // Ordinary employees receive only separately authorized new enrollment (single/batch).
        // Existing manager routes, completion, cancellation and exports retain manager-only checks.
        var e=api.MapGroup("/partners/organizations/{partnerId:guid}/employee-beneficiaries").RequireAuthorization();
        e.MapPost("",(Guid partnerId,HttpRequest request,ClaimsPrincipal principal,HttpContext http,IConfiguration config,CharkhooneDbContext db,TimeProvider clock,CancellationToken ct)=>
            AddOrCompleteAsync(partnerId,null,request,principal,http,config,db,clock,ct,true)).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        e.MapPost("/bulk",(Guid partnerId,HttpRequest request,ClaimsPrincipal principal,HttpContext http,IConfiguration config,CharkhooneDbContext db,TimeProvider clock,CancellationToken ct)=>
            AddBulkCoreAsync(partnerId,request,principal,http,config,db,clock,ct,true)).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        OrganizationBeneficiaryGrantEndpoints.Map(api);
        OrganizationBeneficiaryAccountConsentEndpoints.Map(api);
    }

    public sealed class RosterRow
    {
        public Guid Id {get;set;}
        public string LastFour {get;set;}="";
        public string? FirstName {get;set;}
        public string? LastName {get;set;}
        public string? MobileLastFour {get;set;}
        public DateTimeOffset AddedAtUtc {get;set;}
        public bool AccountLinked {get;set;}
    }

    private static string? DisplayName(string? value) => value is { Length: >0 and <=80 } && System.Text.RegularExpressions.Regex.IsMatch(value.Trim(),@"^\p{L}[\p{L}\p{M} .‌\u200d\x27’\-]*$") ? value.Trim().Normalize() : null;
    private sealed record NamedMember(string NationalId,string FirstName,string LastName,string Mobile);

    private static bool ValidPrincipal(ClaimsPrincipal p,out Guid subject,out string mobile)
    {
        subject=Guid.Empty;mobile="";
        var normalized=EfPhoneNationalMatchService.NormalizeMobile(p.FindFirstValue("phone_number"));
        if(p.HasClaim("charkhoone_roles","customer")||!p.HasClaim("charkhoone_roles","organization-staff")||
          !string.Equals(p.FindFirstValue("phone_number_verified"),"true",StringComparison.OrdinalIgnoreCase)||
          !Guid.TryParseExact(p.FindFirstValue("sub"),"D",out subject)||subject==Guid.Empty||normalized is null)return false;
        mobile=normalized;return true;
    }

    private static async Task<Guid> AuthorizedManagerAsync(CharkhooneDbContext db,Guid partner,Guid subject,string mobile,CancellationToken ct)
    {
        var ids=await db.Database.SqlQuery<Guid>($"""
            SELECT DISTINCT n."UserId" AS "Value" FROM public.central_organization_manager_nominations n
            JOIN public.users u ON u."Id"=n."UserId"
            JOIN public.central_organization_beneficiary_grants bg ON bg."NominationId"=n."Id"
                AND bg."Subject"=u."OidcSubject" AND bg."RevokedAtUtc" IS NULL
            JOIN public.central_organization_read_grants rg ON rg."NominationId"=n."Id"
                AND rg."Subject"=u."OidcSubject" AND rg."RevokedAtUtc" IS NULL
            JOIN public.central_account_provisioning p ON p."Subject"={subject} AND p."Subject"::text=u."OidcSubject"
            WHERE n."PartnerId"={partner} AND n."CancelledAtUtc" IS NULL
              AND p."Category"='organization-manager' AND p."OrganizationId"={partner}
              AND p."State"='created' AND p."ActivationState"='activated' AND p."ExpectedMobile"={mobile}
              AND NOT EXISTS (SELECT 1 FROM public.central_account_provisioning x WHERE x."Subject"=p."Subject"
                AND (x."Category"<>'organization-manager' OR x."OrganizationId" IS DISTINCT FROM {partner}
                 OR x."State"<>'created' OR x."ActivationState"<>'activated'))
            LIMIT 2
            """).ToListAsync(ct);
        return ids.Count==1?ids[0]:Guid.Empty;
    }

    private static async Task<bool> LockOrganizationAsync(CharkhooneDbContext db,Guid partner,CancellationToken ct)=>
        (await db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM public.central_organization_directory WHERE "Id"={partner} FOR UPDATE""").ToListAsync(ct)).Count==1;

    private static void Audit(CharkhooneDbContext db,Guid rowId,Guid partner,Guid actor,string action,DateTimeOffset now)=>
        db.AuditEvents.Add(new AuditEventRow{Id=Guid.NewGuid(),AggregateType="OrganizationBeneficiary",AggregateId=rowId,
            ActorId=$"user:{actor:D}",Action=action,Reason=$"organization:{partner:D}",OccurredAtUtc=now});

    private static async Task<IResult> ReadAsync(Guid partnerId,int? page,ClaimsPrincipal principal,HttpContext http,
        IConfiguration config,CharkhooneDbContext db,TimeProvider clock,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!OrganizationBeneficiaryEligibility.Enabled(config))return Results.NotFound();
        if(!ValidPrincipal(principal,out var subject,out var mobile))return Results.Forbid();
        var number=page??1;const int pageSize=25;
        if(partnerId==Guid.Empty||number is <1 or >10000)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        // Same organization lock used by manager nomination and grant mutations.
        if(!await LockOrganizationAsync(db,partnerId,ct)||
            await AuthorizedManagerAsync(db,partnerId,subject,mobile,ct)==Guid.Empty)return Results.NotFound();
        var key=OrganizationBeneficiaryEligibility.ReadKey(config);
        var canAdd=false;
        try {
            canAdd=key is not null&&(
                await OrganizationBeneficiaryEligibility.KeyMatchesAsync(db,key,false,ct)||
                !await db.Database.SqlQuery<bool>($"""SELECT EXISTS(SELECT 1 FROM public.organization_beneficiary_roster_key) AS "Value" """).SingleAsync(ct));
        } finally {if(key is not null)CryptographicOperations.ZeroMemory(key);}
        var consentEnabled=OrganizationBeneficiaryAccountConsentEndpoints.Enabled(config);var now=clock.GetUtcNow();
        var rows=await db.Database.SqlQuery<RosterRow>($"""
            SELECT r."Id",r."LastFour",r."FirstName",r."LastName",r."MobileLastFour",r."AddedAtUtc",
                ({consentEnabled} AND EXISTS(SELECT 1 FROM public.organization_beneficiary_account_consents c
                    JOIN public.customer_profile_national_id p ON p.user_id=c."UserId" AND p.updated_at=c."ProfileUpdatedAtUtc"
                    WHERE c."RosterId"=r."Id" AND c."RevokedAtUtc" IS NULL AND c."VerifiedUntilUtc">{now})) AS "AccountLinked"
            FROM public.organization_beneficiary_roster r
            WHERE r."OrganizationId"={partnerId} AND r."RevokedAtUtc" IS NULL
            ORDER BY r."AddedAtUtc" DESC,r."Id" OFFSET {(number-1)*pageSize} LIMIT {pageSize+1}
            """).ToListAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new{organizationId=partnerId,page=number,pageSize,hasMore=rows.Count>pageSize,canAdd,
            items=rows.Take(pageSize).Select(x=>new{id=x.Id,maskedNationalId="••••••"+x.LastFour,firstName=x.FirstName,lastName=x.LastName,maskedMobile=x.MobileLastFour is null?null:"•••••••"+x.MobileLastFour,addedAtUtc=x.AddedAtUtc,accountLinkStatus=LinkStatus(x,consentEnabled)})});
    }

    private static string LinkStatus(RosterRow row,bool enabled)=>row.MobileLastFour is null?"NeedsCompletion":!enabled?"Unavailable":row.AccountLinked?"Linked":"Pending";

    // Export one complete, locked snapshot; never silently truncate or expose
    // raw national/mobile or roster digest, and never accept a caller-supplied list.
    private static async Task<IResult> ExportAsync(Guid partnerId,ClaimsPrincipal principal,HttpContext http,
        IConfiguration config,CharkhooneDbContext db,TimeProvider clock,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!OrganizationBeneficiaryEligibility.Enabled(config))return Results.NotFound();
        if(!ValidPrincipal(principal,out var subject,out var mobile))return Results.Forbid();
        if(partnerId==Guid.Empty)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!await LockOrganizationAsync(db,partnerId,ct)||
            await AuthorizedManagerAsync(db,partnerId,subject,mobile,ct)==Guid.Empty)return Results.NotFound();
        const int maxRows=10000;
        var consentEnabled=OrganizationBeneficiaryAccountConsentEndpoints.Enabled(config);var now=clock.GetUtcNow();
        var rows=await db.Database.SqlQuery<RosterRow>($"""
            SELECT r."Id",r."LastFour",r."FirstName",r."LastName",r."MobileLastFour",r."AddedAtUtc",
                ({consentEnabled} AND EXISTS(SELECT 1 FROM public.organization_beneficiary_account_consents c
                    JOIN public.customer_profile_national_id p ON p.user_id=c."UserId" AND p.updated_at=c."ProfileUpdatedAtUtc"
                    WHERE c."RosterId"=r."Id" AND c."RevokedAtUtc" IS NULL AND c."VerifiedUntilUtc">{now})) AS "AccountLinked"
            FROM public.organization_beneficiary_roster r
            WHERE r."OrganizationId"={partnerId} AND r."RevokedAtUtc" IS NULL
            ORDER BY r."AddedAtUtc" DESC,r."Id" LIMIT {maxRows+1}
            """).ToListAsync(ct);
        if(rows.Count>maxRows)return Results.Conflict();
        await tx.CommitAsync(ct);
        return Results.Ok(new{organizationId=partnerId,items=rows.Select(x=>new{
            maskedNationalId="••••••"+x.LastFour,firstName=x.FirstName,lastName=x.LastName,
            maskedMobile=x.MobileLastFour is null?null:"•••••••"+x.MobileLastFour,addedAtUtc=x.AddedAtUtc,accountLinkStatus=LinkStatus(x,consentEnabled)})});
    }

    private static Task<IResult> AddAsync(Guid partnerId,HttpRequest request,ClaimsPrincipal principal,HttpContext http,
        IConfiguration config,CharkhooneDbContext db,TimeProvider clock,CancellationToken ct)=>
        AddOrCompleteAsync(partnerId,null,request,principal,http,config,db,clock,ct);

    private static Task<IResult> CompleteAsync(Guid partnerId,Guid memberId,HttpRequest request,ClaimsPrincipal principal,HttpContext http,
        IConfiguration config,CharkhooneDbContext db,TimeProvider clock,CancellationToken ct)=>
        AddOrCompleteAsync(partnerId,memberId,request,principal,http,config,db,clock,ct);

    private static async Task<IResult> AddOrCompleteAsync(Guid partnerId,Guid? memberId,HttpRequest request,ClaimsPrincipal principal,HttpContext http,
        IConfiguration config,CharkhooneDbContext db,TimeProvider clock,CancellationToken ct,bool employee=false)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!OrganizationBeneficiaryEligibility.Enabled(config))return Results.NotFound();
        Guid subject;string mobile;
        if(employee?!ScopedPartnerEmployeeEndpoints.RosterEmployeeRegistrationPrincipal(principal,out subject,out mobile):!ValidPrincipal(principal,out subject,out mobile))return Results.Forbid();
        if(employee&&memberId is not null)return Results.Forbid();
        if(partnerId==Guid.Empty||memberId==Guid.Empty||!request.HasJsonContentType()||request.ContentLength is >1024)return Results.BadRequest();
        if(request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is {IsReadOnly:false} limit)limit.MaxRequestBodySize=1024;
        string? national=null,firstName=null,lastName=null,beneficiaryMobile=null;bool confirmed=false;
        try {
            using var doc=await JsonDocument.ParseAsync(request.Body,cancellationToken:ct);
            if(doc.RootElement.ValueKind!=JsonValueKind.Object)return Results.BadRequest();
            var seen=new HashSet<string>();
            foreach(var field in doc.RootElement.EnumerateObject()){
                if(!seen.Add(field.Name))return Results.BadRequest();
                if(field.Name=="nationalId"&&field.Value.ValueKind==JsonValueKind.String)national=CustomerProfileNationalId.Normalize(field.Value.GetString());
                else if(field.Name=="firstName"&&field.Value.ValueKind==JsonValueKind.String){firstName=DisplayName(field.Value.GetString());if(firstName is null)return Results.BadRequest();}
                else if(field.Name=="lastName"&&field.Value.ValueKind==JsonValueKind.String){lastName=DisplayName(field.Value.GetString());if(lastName is null)return Results.BadRequest();}
                else if(field.Name=="mobile"&&field.Value.ValueKind==JsonValueKind.String){beneficiaryMobile=EfPhoneNationalMatchService.NormalizeMobile(field.Value.GetString());if(beneficiaryMobile is null)return Results.BadRequest();}
                else if(field.Name=="confirm"&&field.Value.ValueKind==JsonValueKind.True)confirmed=true;
                else return Results.BadRequest();
            }
        } catch(JsonException) {return Results.BadRequest();}
          catch(BadHttpRequestException) {return Results.BadRequest();}
        if(national is null||!confirmed||firstName is null||lastName is null||beneficiaryMobile is null)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!await LockOrganizationAsync(db,partnerId,ct))return Results.NotFound();
        var actor=employee?await ScopedPartnerEmployeeEndpoints.RosterEmployeeRegistrationActor(db,config,partnerId,subject,mobile,ct):await AuthorizedManagerAsync(db,partnerId,subject,mobile,ct);
        if(actor==Guid.Empty)return Results.NotFound();
        var key=OrganizationBeneficiaryEligibility.ReadKey(config);
        if(key is null)return Results.StatusCode(503);
        try {
            if(!await OrganizationBeneficiaryEligibility.KeyMatchesAsync(db,key,true,ct))return Results.StatusCode(503);
            var digest=OrganizationBeneficiaryEligibility.NationalDigest(key,national);
            var mobileDigest=OrganizationBeneficiaryEligibility.MobileDigest(key,beneficiaryMobile);
            try {
                var id=Guid.NewGuid();var now=clock.GetUtcNow();var suffix=national[^4..];
                if(memberId is { } existingId){
                    // Complete missing information only, on the exact active roster
                    // row; keep the original national digest, creator and timestamp.
                    var updated=await db.Database.ExecuteSqlInterpolatedAsync($"""
                        UPDATE public.organization_beneficiary_roster
                        SET "FirstName"={firstName},"LastName"={lastName},"MobileDigest"={mobileDigest},"MobileLastFour"={beneficiaryMobile[^4..]}
                        WHERE "Id"={existingId} AND "OrganizationId"={partnerId} AND "NationalDigest"={digest}
                          AND "RevokedAtUtc" IS NULL AND "MobileDigest" IS NULL AND "MobileLastFour" IS NULL
                          AND ("FirstName" IS NULL OR "FirstName"={firstName}) AND ("LastName" IS NULL OR "LastName"={lastName})
                        """,ct);
                    if(updated==1){Audit(db,existingId,partnerId,actor,"organization_beneficiary_completed",now);await db.SaveChangesAsync(ct);}
                    else if(!await db.Database.SqlQuery<bool>($"""
                        SELECT EXISTS(SELECT 1 FROM public.organization_beneficiary_roster
                          WHERE "Id"={existingId} AND "OrganizationId"={partnerId} AND "NationalDigest"={digest}
                          AND "RevokedAtUtc" IS NULL AND "MobileDigest"={mobileDigest} AND "FirstName"={firstName} AND "LastName"={lastName}) AS "Value"
                        """).SingleAsync(ct))return Results.NotFound();
                    await tx.CommitAsync(ct);return Results.NoContent();
                }
                var inserted=await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO public.organization_beneficiary_roster
                    ("Id","OrganizationId","NationalDigest","LastFour","FirstName","LastName","MobileDigest","MobileLastFour","AddedBy","AddedAtUtc")
                    VALUES({id},{partnerId},{digest},{suffix},{firstName},{lastName},{mobileDigest},{beneficiaryMobile[^4..]},{actor},{now})
                    ON CONFLICT ("OrganizationId","NationalDigest") WHERE "RevokedAtUtc" IS NULL DO NOTHING
                    """,ct);
                if(inserted==1){Audit(db,id,partnerId,actor,"organization_beneficiary_added",now);await db.SaveChangesAsync(ct);}
                else if(!await db.Database.SqlQuery<bool>($"""
                    SELECT EXISTS(SELECT 1 FROM public.organization_beneficiary_roster
                      WHERE "OrganizationId"={partnerId} AND "NationalDigest"={digest} AND "RevokedAtUtc" IS NULL
                        AND "MobileDigest"={mobileDigest} AND "FirstName"={firstName} AND "LastName"={lastName}) AS "Value"
                    """).SingleAsync(ct))return Results.Conflict();
                await tx.CommitAsync(ct);return Results.NoContent();
            } finally {CryptographicOperations.ZeroMemory(digest);CryptographicOperations.ZeroMemory(mobileDigest);}
        } finally {CryptographicOperations.ZeroMemory(key);}
    }

    // Atomic bounded batch, same organization lock, HMAC boundary, current manager grant
    // and active uniqueness as individual enrollment; raw IDs never reach audit or response.
    private static Task<IResult> AddBulkAsync(Guid partnerId,HttpRequest request,ClaimsPrincipal principal,HttpContext http,
        IConfiguration config,CharkhooneDbContext db,TimeProvider clock,CancellationToken ct)=>AddBulkCoreAsync(partnerId,request,principal,http,config,db,clock,ct,false);
    private static async Task<IResult> AddBulkCoreAsync(Guid partnerId,HttpRequest request,ClaimsPrincipal principal,HttpContext http,
        IConfiguration config,CharkhooneDbContext db,TimeProvider clock,CancellationToken ct,bool employee)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!OrganizationBeneficiaryEligibility.Enabled(config))return Results.NotFound();
        Guid subject;string mobile;
        if(employee?!ScopedPartnerEmployeeEndpoints.RosterEmployeeRegistrationPrincipal(principal,out subject,out mobile):!ValidPrincipal(principal,out subject,out mobile))return Results.Forbid();
        if(partnerId==Guid.Empty||!request.HasJsonContentType()||request.ContentLength is >262144)return Results.BadRequest();
        if(request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is {IsReadOnly:false} limit)limit.MaxRequestBodySize=262144;
        List<NamedMember> members=[];bool confirmed=false;
        try{
            using var doc=await JsonDocument.ParseAsync(request.Body,cancellationToken:ct);
            if(doc.RootElement.ValueKind!=JsonValueKind.Object)return Results.BadRequest();
            var fields=new HashSet<string>();
            foreach(var field in doc.RootElement.EnumerateObject()){
                if(!fields.Add(field.Name))return Results.BadRequest();
                if(field.Name=="confirm"&&field.Value.ValueKind==JsonValueKind.True)confirmed=true;
                else if(field.Name=="members"&&field.Value.ValueKind==JsonValueKind.Array){
                    if(field.Value.GetArrayLength() is <1 or >500)return Results.BadRequest();
                    foreach(var item in field.Value.EnumerateArray()){
                        if(item.ValueKind!=JsonValueKind.Object)return Results.BadRequest();
                        var memberFields=new HashSet<string>();string? nationalId=null,first=null,last=null,beneficiaryMobile=null;
                        foreach(var column in item.EnumerateObject()){
                            if(!memberFields.Add(column.Name)||column.Value.ValueKind!=JsonValueKind.String)return Results.BadRequest();
                            if(column.Name=="nationalId")nationalId=CustomerProfileNationalId.Normalize(column.Value.GetString());
                            else if(column.Name=="firstName")first=DisplayName(column.Value.GetString());
                            else if(column.Name=="lastName")last=DisplayName(column.Value.GetString());
                            else if(column.Name=="mobile")beneficiaryMobile=EfPhoneNationalMatchService.NormalizeMobile(column.Value.GetString());
                            else return Results.BadRequest();
                        }
                        if(nationalId is null||first is null||last is null||beneficiaryMobile is null)return Results.BadRequest();
                        members.Add(new(nationalId,first,last,beneficiaryMobile));
                    }
                }else return Results.BadRequest();
            }
        }catch(JsonException){return Results.BadRequest();}
         catch(BadHttpRequestException){return Results.BadRequest();}
        if(!confirmed||members.Count==0)return Results.BadRequest();
        var groups=members.GroupBy(m=>m.NationalId,StringComparer.Ordinal).ToArray();
        if(groups.Any(g=>g.Distinct().Count()!=1))return Results.BadRequest();
        var unique=groups.Select(g=>g.First()).ToArray();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!await LockOrganizationAsync(db,partnerId,ct))return Results.NotFound();
        var actor=employee?await ScopedPartnerEmployeeEndpoints.RosterEmployeeRegistrationActor(db,config,partnerId,subject,mobile,ct):await AuthorizedManagerAsync(db,partnerId,subject,mobile,ct);
        if(actor==Guid.Empty)return Results.NotFound();
        var key=OrganizationBeneficiaryEligibility.ReadKey(config);
        if(key is null)return Results.StatusCode(503);
        try{
            if(!await OrganizationBeneficiaryEligibility.KeyMatchesAsync(db,key,true,ct))return Results.StatusCode(503);
            int added=0;var now=clock.GetUtcNow();
            foreach(var member in unique){
                var national=member.NationalId;var digest=OrganizationBeneficiaryEligibility.NationalDigest(key,national);
                var mobileDigest=OrganizationBeneficiaryEligibility.MobileDigest(key,member.Mobile);
                try{
                    var id=Guid.NewGuid();var suffix=national[^4..];
                    var inserted=await db.Database.ExecuteSqlInterpolatedAsync($"""
                        INSERT INTO public.organization_beneficiary_roster
                        ("Id","OrganizationId","NationalDigest","LastFour","FirstName","LastName","MobileDigest","MobileLastFour","AddedBy","AddedAtUtc")
                        VALUES({id},{partnerId},{digest},{suffix},{member.FirstName},{member.LastName},{mobileDigest},{member.Mobile[^4..]},{actor},{now})
                        ON CONFLICT ("OrganizationId","NationalDigest") WHERE "RevokedAtUtc" IS NULL DO NOTHING
                        """,ct);
                    if(inserted==1){added++;Audit(db,id,partnerId,actor,"organization_beneficiary_added",now);}
                    else if(employee&&!await db.Database.SqlQuery<bool>($"""
                        SELECT EXISTS(SELECT 1 FROM public.organization_beneficiary_roster WHERE "OrganizationId"={partnerId} AND "NationalDigest"={digest} AND "RevokedAtUtc" IS NULL AND "MobileDigest"={mobileDigest} AND "FirstName"={member.FirstName} AND "LastName"={member.LastName}) AS "Value"
                        """).SingleAsync(ct))return Results.Conflict();
                }finally{CryptographicOperations.ZeroMemory(digest);CryptographicOperations.ZeroMemory(mobileDigest);}
            }
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
            return Results.Ok(new{added,existing=unique.Length-added,duplicates=members.Count-unique.Length});
        }finally{CryptographicOperations.ZeroMemory(key);}
    }
    
    private static async Task<IResult> RevokeAsync(Guid partnerId,Guid memberId,HttpRequest request,ClaimsPrincipal principal,HttpContext http,
        IConfiguration config,CharkhooneDbContext db,TimeProvider clock,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!OrganizationBeneficiaryEligibility.Enabled(config))return Results.NotFound();
        if(!ValidPrincipal(principal,out var subject,out var mobile))return Results.Forbid();
        if(partnerId==Guid.Empty||memberId==Guid.Empty||
          request.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody!=false)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!await LockOrganizationAsync(db,partnerId,ct))return Results.NotFound();
        var actor=await AuthorizedManagerAsync(db,partnerId,subject,mobile,ct);
        if(actor==Guid.Empty)return Results.NotFound();
        var now=clock.GetUtcNow();
        var updated=await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE public.organization_beneficiary_roster SET "RevokedBy"={actor},"RevokedAtUtc"={now}
            WHERE "Id"={memberId} AND "OrganizationId"={partnerId} AND "RevokedAtUtc" IS NULL
            """,ct);
        if(updated==0){
            if(!await db.Database.SqlQuery<bool>($"""
                SELECT EXISTS(SELECT 1 FROM public.organization_beneficiary_roster WHERE "Id"={memberId} AND "OrganizationId"={partnerId}) AS "Value"
                """).SingleAsync(ct))return Results.NotFound();
        }else{Audit(db,memberId,partnerId,actor,"organization_beneficiary_revoked",now);await db.SaveChangesAsync(ct);}
        await tx.CommitAsync(ct);return Results.NoContent();
    }
}
