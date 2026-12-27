using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Charkhoone.Api.Identity;
using Charkhoone.Api.Security;
using Charkhoone.Application.IdentityVerification;
using Charkhoone.Infrastructure.IdentityVerification;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;

internal static class OrganizationBeneficiaryAccountConsentEndpoints
{
    internal static bool Enabled(IConfiguration config)=>OrganizationBeneficiaryEligibility.Enabled(config)&&
        config.GetValue<bool>("OrganizationBeneficiaryRoster:AccountConsentEnabled");
    internal static void Map(RouteGroupBuilder api){
        var route=api.MapGroup("/mobile/account/organization-links").RequireAuthorization();
        route.MapGet("",ReadAsync);
        route.MapPost("/preview",PreviewAsync).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        route.MapPost("/consent",ConsentAsync).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        route.MapPost("/{consentId:guid}/revoke",RevokeAsync).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
    }

    private sealed record LinkInput(int Code,Guid? OrganizationId);
    public sealed class Candidate { public Guid RosterId{get;set;}public Guid OrganizationId{get;set;}public string Name{get;set;}="";public int PartnerCode{get;set;} }
    public sealed class LinkRow { public Guid Id{get;set;}public Guid OrganizationId{get;set;}public string Name{get;set;}="";public int PartnerCode{get;set;}public bool IsCurrent{get;set;}public DateTimeOffset ConsentedAtUtc{get;set;} }
    public sealed class ExistingConsent {public Guid Id{get;set;}public Guid UserId{get;set;}public DateTimeOffset ProfileUpdatedAtUtc{get;set;}public DateTimeOffset VerifiedUntilUtc{get;set;}}
    private static bool Customer(ClaimsPrincipal p,out string subject)
    {
        subject=p.FindFirstValue("sub")??"";
        return p.Identity?.IsAuthenticated==true&&subject.Length is >0 and <=256&&
            p.HasClaim("charkhoone_roles","customer")&&!p.FindAll("charkhoone_roles").Any(x=>x.Value!="customer");
    }
    private static async Task<Guid> OwnUserAsync(CharkhooneDbContext db,string subject,CancellationToken ct)
    {
        // Profile write uses a lock on the user row; consent rechecks the
        // exact profile/proof under that same lock before any disclosure.
        var ids=await db.Database.SqlQuery<Guid>($"""
            SELECT "Id" AS "Value" FROM public.users WHERE "OidcSubject"={subject} FOR UPDATE
            """).ToListAsync(ct);
        return ids.Count==1?ids[0]:Guid.Empty;
    }
    private static async Task<LinkInput?> InputAsync(HttpRequest request,bool confirm,CancellationToken ct)
    {
        if(!request.HasJsonContentType()||request.ContentLength is >256)return null;
        if(request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is {IsReadOnly:false} limit)limit.MaxRequestBodySize=256;
        try{
            using var doc=await JsonDocument.ParseAsync(request.Body,cancellationToken:ct);
            if(doc.RootElement.ValueKind!=JsonValueKind.Object)return null;
            var seen=new HashSet<string>();int code=0;Guid? org=null;bool confirmed=false;
            foreach(var field in doc.RootElement.EnumerateObject()){
                if(!seen.Add(field.Name))return null;
                if(field.Name=="organizationCode"&&field.Value.ValueKind==JsonValueKind.Number&&field.Value.TryGetInt32(out var n))code=n;
                else if(confirm&&field.Name=="organizationId"&&field.Value.ValueKind==JsonValueKind.String&&
                    Guid.TryParseExact(field.Value.GetString(),"D",out var id)&&id!=Guid.Empty)org=id;
                else if(confirm&&field.Name=="confirm"&&field.Value.ValueKind==JsonValueKind.True)confirmed=true;
                else return null;
            }
            return code>0&&(!confirm||org is not null&&confirmed)?new LinkInput(code,org):null;
        }catch(JsonException){return null;}catch(BadHttpRequestException){return null;}
    }
    private static Task<IResult> PreviewAsync(HttpRequest request,ClaimsPrincipal principal,HttpContext http,
        IConfiguration config,CharkhooneDbContext db,IPhoneNationalMatchService matches,TimeProvider clock,CancellationToken ct)=>
        PreviewOrConsentAsync(false,request,principal,http,config,db,matches,clock,ct);
    private static Task<IResult> ConsentAsync(HttpRequest request,ClaimsPrincipal principal,HttpContext http,
        IConfiguration config,CharkhooneDbContext db,IPhoneNationalMatchService matches,TimeProvider clock,CancellationToken ct)=>
        PreviewOrConsentAsync(true,request,principal,http,config,db,matches,clock,ct);
    private static async Task<IResult> PreviewOrConsentAsync(bool confirm,HttpRequest request,ClaimsPrincipal principal,HttpContext http,
        IConfiguration config,CharkhooneDbContext db,IPhoneNationalMatchService matches,TimeProvider clock,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!Enabled(config))return Results.NotFound();
        if(!Customer(principal,out var subject))return Results.Forbid();
        var input=await InputAsync(request,confirm,ct);if(input is null)return Results.BadRequest();
        if(!string.Equals(principal.FindFirstValue("phone_number_verified"),"true",StringComparison.OrdinalIgnoreCase)||
            EfPhoneNationalMatchService.NormalizeMobile(principal.FindFirstValue("phone_number")) is not {} mobile)return Results.NotFound();
        var rosterKey=OrganizationBeneficiaryEligibility.ReadKey(config);var profileKey=CustomerProfileNationalId.ReadKey(config);
        try{
            if(rosterKey is null||profileKey is null)return Results.StatusCode(503);
            await using var tx=await db.Database.BeginTransactionAsync(ct);
            var user=await OwnUserAsync(db,subject,ct);if(user==Guid.Empty)return Results.Forbid();
            if(!await OrganizationBeneficiaryEligibility.KeyMatchesAsync(db,rosterKey,false,ct))return Results.NotFound();
            var profile=await CustomerProfileNationalId.ReadAsync(db,user,ct);
            var national=profile is null?null:CustomerProfileNationalId.Decrypt(user,profile.Ciphertext,profileKey);
            if(profile is null||national is null)return Results.NotFound();
            var until=await matches.ReadVerifiedPairUntilAsync(user,mobile,national,ct);
            if(until is null||until<=clock.GetUtcNow())return Results.NotFound();
            var nationalDigest=OrganizationBeneficiaryEligibility.NationalDigest(rosterKey,national);
            var mobileDigest=OrganizationBeneficiaryEligibility.MobileDigest(rosterKey,mobile);
            try{
                // No arbitrary national-ID/phone query, even from a customer.
                // The code alone cannot reveal any organization or another user.
                // A legacy national-only row can never create a new consent.
                var rows=await db.Database.SqlQuery<Candidate>($"""
                    SELECT r."Id" AS "RosterId",o."Id" AS "OrganizationId",o."Name",o."PartnerCode"
                    FROM public.central_organization_directory o
                    JOIN public.organization_beneficiary_roster r ON r."OrganizationId"=o."Id"
                    WHERE o."PartnerCode"={input.Code} AND r."RevokedAtUtc" IS NULL AND
                        r."NationalDigest"={nationalDigest} AND r."MobileDigest"={mobileDigest}
                    FOR UPDATE OF r
                    """).ToListAsync(ct);
                if(rows.Count!=1)return Results.NotFound();
                var row=rows[0];if(confirm&&row.OrganizationId!=input.OrganizationId)return Results.NotFound();
                if(!confirm){await tx.CommitAsync(ct);return Results.Ok(new{organizationId=row.OrganizationId,organizationName=row.Name,organizationCode=row.PartnerCode});}
                // Serialized by roster lock for consent to prevent conflicting
                // links; the unique active-member index is a second guard.
                var locked=await db.Database.SqlQuery<Guid>($"""
                    SELECT "Id" AS "Value" FROM public.organization_beneficiary_roster
                    WHERE "Id"={row.RosterId} AND "RevokedAtUtc" IS NULL AND "NationalDigest"={nationalDigest} AND "MobileDigest"={mobileDigest}
                    FOR UPDATE
                    """).ToListAsync(ct);
                if(locked.Count!=1)return Results.NotFound();
                var existing=await db.Database.SqlQuery<ExistingConsent>($"""
                    SELECT "Id","UserId","ProfileUpdatedAtUtc","VerifiedUntilUtc" FROM public.organization_beneficiary_account_consents
                    WHERE "RosterId"={row.RosterId} AND "RevokedAtUtc" IS NULL FOR UPDATE
                    """).ToListAsync(ct);
                if(existing.Count>1||existing.Any(x=>x.UserId!=user))return Results.NotFound();
                var now=clock.GetUtcNow();if(until<=now)return Results.NotFound();
                if(existing.Count==1&&existing[0].ProfileUpdatedAtUtc==profile.UpdatedAtUtc&&existing[0].VerifiedUntilUtc>=until){
                    await tx.CommitAsync(ct);return Results.NoContent();
                }
                if(existing.Count==1)
                    await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE public.organization_beneficiary_account_consents SET "RevokedAtUtc"={now} WHERE "Id"={existing[0].Id} AND "UserId"={user} AND "RevokedAtUtc" IS NULL""",ct);
                var consentId=Guid.NewGuid();
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO public.organization_beneficiary_account_consents
                    ("Id","RosterId","UserId","ProfileUpdatedAtUtc","VerifiedUntilUtc","ConsentedAtUtc")
                    VALUES({consentId},{row.RosterId},{user},{profile.UpdatedAtUtc},{until.Value},{now})
                    """,ct);
                db.AuditEvents.Add(new AuditEventRow{Id=Guid.NewGuid(),AggregateType="OrganizationBeneficiary",AggregateId=row.RosterId,
                    ActorId=$"user:{user:D}",Action="organization_beneficiary_account_consented",Reason=$"organization:{row.OrganizationId:D}",OccurredAtUtc=now});
                await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return Results.NoContent();
            }finally{CryptographicOperations.ZeroMemory(nationalDigest);CryptographicOperations.ZeroMemory(mobileDigest);}
        }finally{
            if(rosterKey is not null)CryptographicOperations.ZeroMemory(rosterKey);
            if(profileKey is not null)CryptographicOperations.ZeroMemory(profileKey);
        }
    }

    private static async Task<IResult> ReadAsync(ClaimsPrincipal principal,HttpContext http,IConfiguration config,
        CharkhooneDbContext db,TimeProvider clock,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!Enabled(config))return Results.NotFound();
        if(!Customer(principal,out var subject))return Results.Forbid();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var user=await OwnUserAsync(db,subject,ct);if(user==Guid.Empty)return Results.Forbid();
        var now=clock.GetUtcNow();
        var rows=await db.Database.SqlQuery<LinkRow>($"""
            SELECT c."Id",o."Id" AS "OrganizationId",o."Name",o."PartnerCode",c."ConsentedAtUtc",
              (r."RevokedAtUtc" IS NULL AND c."VerifiedUntilUtc">{now} AND
                EXISTS(SELECT 1 FROM public.customer_profile_national_id p WHERE p.user_id=c."UserId" AND p.updated_at=c."ProfileUpdatedAtUtc")) AS "IsCurrent"
            FROM public.organization_beneficiary_account_consents c
            JOIN public.organization_beneficiary_roster r ON r."Id"=c."RosterId"
            JOIN public.central_organization_directory o ON o."Id"=r."OrganizationId"
            WHERE c."UserId"={user} AND c."RevokedAtUtc" IS NULL ORDER BY c."ConsentedAtUtc" DESC,c."Id" LIMIT 1001
            """).ToListAsync(ct);
        if(rows.Count>1000)return Results.Conflict();
        await tx.CommitAsync(ct);
        return Results.Ok(new{items=rows.Select(x=>new{id=x.Id,organizationId=x.OrganizationId,organizationName=x.Name,organizationCode=x.PartnerCode,
            current=x.IsCurrent,consentedAtUtc=x.ConsentedAtUtc})});
    }
    private static async Task<IResult> RevokeAsync(Guid consentId,ClaimsPrincipal principal,HttpContext http,IConfiguration config,
        CharkhooneDbContext db,TimeProvider clock,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!Enabled(config))return Results.NotFound();
        if(!Customer(principal,out var subject))return Results.Forbid();
        if(consentId==Guid.Empty||http.Request.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody!=false)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var user=await OwnUserAsync(db,subject,ct);if(user==Guid.Empty)return Results.Forbid();
        var now=clock.GetUtcNow();
        var ids=await db.Database.SqlQuery<Guid>($"""
            SELECT "RosterId" AS "Value" FROM public.organization_beneficiary_account_consents WHERE "Id"={consentId} AND "UserId"={user} FOR UPDATE
            """).ToListAsync(ct);
        if(ids.Count!=1)return Results.NotFound();
        if(await db.Database.ExecuteSqlInterpolatedAsync($"""
          UPDATE public.organization_beneficiary_account_consents SET "RevokedAtUtc"={now} WHERE "Id"={consentId} AND "UserId"={user} AND "RevokedAtUtc" IS NULL
          """,ct)==1){
            db.AuditEvents.Add(new AuditEventRow{Id=Guid.NewGuid(),AggregateType="OrganizationBeneficiary",AggregateId=ids[0],
              ActorId=$"user:{user:D}",Action="organization_beneficiary_account_consent_revoked",Reason="customer_revoked_consent",OccurredAtUtc=now});
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);return Results.NoContent();
    }
}
