using System.Data;
using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;

// Documentary intake only: no allocation, settlement, transfer, balance, provider or payment posting.
internal static class BrokerageDocumentaryEvidenceEndpoints
{
    internal static void Map(RouteGroupBuilder api)
    {
        var owner=api.MapGroup("/brokerages/{brokerageId:guid}/documentary-evidence").RequireAuthorization();
        owner.MapGet("",ReadOwn);
        owner.MapGet("/export",ExportOwn).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        owner.MapPost("",Submit).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        var admin=api.MapGroup("/pilot/brokerage-documentary/{brokerageId:guid}/managers/{managerId:guid}")
            .RequireAuthorization(PlatformAdminRole.AuthorizationPolicy,PilotOperationsOptions.AuthorizationPolicy);
        admin.MapGet("",ReadAdmin);
        admin.MapPost("/grants",Grant).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        admin.MapPost("/grants/batch",GrantBatch).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        admin.MapPost("/grants/{grantId:guid}/revoke",Revoke).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
    }

    private static bool Runtime(IConfiguration c)=>c.GetValue<bool>("PilotOperations:Enabled")&&c.GetValue<bool>("ManualPaymentEvidence:Enabled")&&c.GetValue<bool>("BrokerageStaff:Enabled")&&c.GetValue<bool>("BrokeragePortal:Enabled")&&c.GetValue<bool>("BrokerageDocumentaryEvidence:Enabled");
    private static bool Administration(IConfiguration c)=>c.GetValue<bool>("PilotOperations:Enabled")&&c.GetValue<bool>("ManualPaymentEvidence:Enabled")&&c.GetValue<bool>("CentralBrokerageRegistry:Enabled")&&c.GetValue<bool>("BrokerageDocumentaryEvidence:GrantAdministrationEnabled");
    private static void Private(HttpContext c)=>c.Response.Headers.CacheControl="private, no-store";
    private static string Sha(byte[] b)=>Convert.ToHexString(SHA256.HashData(b));
    private static string Normalize(string s)=>string.Concat(s.Trim().Select(c=>c switch { >= '۰' and <= '۹'=>(char)('0'+c-'۰'), >= '٠' and <= '٩'=>(char)('0'+c-'٠'), _=>c }));
    private static bool Amount(string? s,out decimal value) {value=0;return s is not null&&Regex.IsMatch(s,@"^[0-9]{1,20}(\.[0-9]{1,4})?$",RegexOptions.CultureInvariant)&&decimal.TryParse(s,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out value)&&value>0;}
    private static bool Ref(string? s,out string value) {value=s is null?"":Normalize(s).ToUpperInvariant();return Regex.IsMatch(value,@"^[A-Z0-9][A-Z0-9._/-]{0,119}$",RegexOptions.CultureInvariant);}
    private static bool Clean(string? s,int max)=>s is {Length:>0}&&s.Length<=max&&s.Trim().Length>0&&!s.Any(char.IsControl);
    private static string? Mime(byte[] b)=>b.AsSpan().StartsWith("%PDF-"u8)?"application/pdf":b.AsSpan().StartsWith(new byte[]{137,80,78,71,13,10,26,10})?"image/png":b.AsSpan().StartsWith(new byte[]{255,216,255})?"image/jpeg":null;
    private static async Task<T?> Json<T>(HttpRequest r,long limit,CancellationToken ct) where T:class {
        if(!r.HasJsonContentType()||r.ContentLength is not >0||r.ContentLength>limit)return null;
        try{return await r.ReadFromJsonAsync<T>(ct);}catch(JsonException){return null;}catch(BadHttpRequestException){return null;}
    }
    private static Task<Guid?> AdminActor(ClaimsPrincipal p,IUserIdentityLookup u,CancellationToken ct)=>p.FindFirstValue("sub") is {Length:>0} s?u.FindInternalUserIdAsync(s,ct):Task.FromResult<Guid?>(null);
    private static async Task<bool> LockPartner(CharkhooneDbContext db,Guid b,CancellationToken ct)=>
        await db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM brokerage_partners WHERE "Id"={b} AND "IsActive" FOR UPDATE""").SingleOrDefaultAsync(ct)!=Guid.Empty;
    public sealed class Membership {public string Subject{get;set;}="";public DateTimeOffset UpdatedAtUtc{get;set;}}
    private static Task<Membership?> Member(CharkhooneDbContext db,Guid b,Guid u,CancellationToken ct)=>db.Database.SqlQuery<Membership>($"""
        SELECT u."OidcSubject" AS "Subject",s."UpdatedAtUtc"
        FROM brokerage_staff s JOIN brokerage_partners p ON p."Id"=s."BrokerageId" JOIN users u ON u."Id"=s."UserId"
        WHERE s."BrokerageId"={b} AND s."UserId"={u} AND s."Role"='manager' AND s."IsActive" AND p."IsActive" AND u."OidcSubject"<>''
        """).SingleOrDefaultAsync(ct);
    public sealed class GrantRow {
        public Guid Id{get;set;} public Guid IssuerBankId{get;set;} public Guid CounterpartyBankId{get;set;}
        public string IssuerName{get;set;}="";public string CounterpartyName{get;set;}="";public string Direction{get;set;}="";
        public string MaxAmountRial{get;set;}="";public string AuthorizationReference{get;set;}="";
        public DateTimeOffset AuthorizedAtUtc{get;set;} public DateTimeOffset? RevokedAtUtc{get;set;} public bool Available{get;set;}
    }
    public sealed class EvidenceRow {
        public Guid Id{get;set;} public string Direction{get;set;}="";public string IssuerName{get;set;}="";public string CounterpartyName{get;set;}="";
        public string BankReference{get;set;}="";public string AmountRial{get;set;}="";public DateTimeOffset PaidAtUtc{get;set;} public string Status{get;set;}="";
    }
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record GrantInput(Guid Id,Guid IssuerBankId,Guid CounterpartyBankId,string? Direction,string? MaxAmountRial,string? AuthorizationReference);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record EvidenceInput(Guid Id,Guid GrantId,string? BankReference,string? AmountRial,string? PaidAtLocal,string? Method,string? Reason,string? ReceiptBase64);
    private static Task<List<GrantRow>> Grants(CharkhooneDbContext db,Guid b,Guid u,int page,bool activeOnly,CancellationToken ct)=>db.Database.SqlQuery<GrantRow>($"""
        SELECT g."Id",g."IssuerBankId",g."CounterpartyBankId",i."Name" AS "IssuerName",c."Name" AS "CounterpartyName",
            g."Direction",g."MaxAmountRial"::text AS "MaxAmountRial",g."AuthorizationReference",g."AuthorizedAtUtc",g."RevokedAtUtc",
            (g."RevokedAtUtc" IS NULL AND s."IsActive" AND s."Role"='manager' AND p."IsActive" AND s."UpdatedAtUtc"=g."MembershipUpdatedAtUtc" AND u."OidcSubject"=g."Subject") AS "Available"
        FROM brokerage_documentary_grants g JOIN brokerage_staff s ON s."BrokerageId"=g."BrokerageId" AND s."UserId"=g."UserId"
        JOIN users u ON u."Id"=g."UserId" JOIN brokerage_partners p ON p."Id"=g."BrokerageId"
        JOIN central_bank_directory i ON i."Id"=g."IssuerBankId" JOIN central_bank_directory c ON c."Id"=g."CounterpartyBankId"
        WHERE g."BrokerageId"={b} AND g."UserId"={u} AND (NOT {activeOnly} OR
            (g."RevokedAtUtc" IS NULL AND s."IsActive" AND s."Role"='manager' AND p."IsActive" AND s."UpdatedAtUtc"=g."MembershipUpdatedAtUtc" AND u."OidcSubject"=g."Subject"))
        ORDER BY g."AuthorizedAtUtc" DESC,g."Id" LIMIT 26 OFFSET {(page-1)*25}
        """).ToListAsync(ct);
    private static Task<List<EvidenceRow>> Evidence(CharkhooneDbContext db,Guid b,Guid u,string subject,int page,CancellationToken ct,int size=25)=>db.Database.SqlQuery<EvidenceRow>($"""
        SELECT e."Id",g."Direction",i."Name" AS "IssuerName",c."Name" AS "CounterpartyName",e."BankReference",
            e."AmountRial"::text AS "AmountRial",e."PaidAtUtc",e."Status"
        FROM brokerage_documentary_evidence l JOIN brokerage_documentary_grants g ON g."Id"=l."GrantId"
        JOIN manual_payment_evidence e ON e."Id"=l."EvidenceId" AND e."PartnerBrokerageId"=g."BrokerageId" AND e."IssuerBankId"=g."IssuerBankId" AND e."ActorSubject"=g."Subject"
        JOIN central_bank_directory i ON i."Id"=g."IssuerBankId" JOIN central_bank_directory c ON c."Id"=g."CounterpartyBankId"
        WHERE g."BrokerageId"={b} AND g."UserId"={u} AND ({subject}='' OR g."Subject"={subject})
        ORDER BY e."CreatedAtUtc" DESC,e."Id" LIMIT {size+1} OFFSET {(page-1)*size}
        """).ToListAsync(ct);
    private static async Task<IResult> ReadOwn(Guid brokerageId,int? page,ClaimsPrincipal p,IUserIdentityLookup users,CharkhooneDbContext db,IConfiguration config,HttpContext http,CancellationToken ct)
    {
        Private(http);if(!Runtime(config))return Results.NotFound();
        if(await BrokerageStaffEndpoints.ResolveManagerAsync(p,users,ct) is not {} u)return Results.Forbid();
        var n=page??1;if(n is <1 or >10000)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        if(await Member(db,brokerageId,u,ct) is not {} member||member.Subject!=p.FindFirstValue("sub"))return Results.NotFound();
        var grants=await Grants(db,brokerageId,u,n,true,ct);var items=await Evidence(db,brokerageId,u,member.Subject,n,ct);
        await tx.CommitAsync(ct);return Results.Ok(new{brokerageId,page=n,hasMore=grants.Count>25||items.Count>25,grants=grants.Take(25),items=items.Take(25)});
    }
    private static async Task<IResult> ExportOwn(Guid brokerageId,ClaimsPrincipal p,IUserIdentityLookup users,CharkhooneDbContext db,IConfiguration config,HttpContext http,CancellationToken ct)
    {
        Private(http);if(!Runtime(config))return Results.NotFound();
        if(await BrokerageStaffEndpoints.ResolveManagerAsync(p,users,ct) is not {} u)return Results.Forbid();
        if(brokerageId==Guid.Empty)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        if(await Member(db,brokerageId,u,ct) is not {} member||member.Subject!=p.FindFirstValue("sub"))return Results.NotFound();
        var rows=await Evidence(db,brokerageId,u,member.Subject,1,ct,10000);
        if(rows.Count>10000)return Results.Conflict();
        await tx.CommitAsync(ct);
        return Results.Ok(new{scopeId=brokerageId,report="brokerage-evidence",rows=rows.Select(r=>new[]{
            r.Direction,r.CounterpartyName,r.IssuerName,r.BankReference.Length>4?"••••"+r.BankReference[^4..]:"••••",r.AmountRial,r.PaidAtUtc.ToString("O"),r.Status})});
    }
    private static async Task<IResult> ReadAdmin(Guid brokerageId,Guid managerId,int? page,ClaimsPrincipal p,IUserIdentityLookup users,CharkhooneDbContext db,IConfiguration config,HttpContext http,CancellationToken ct)
    {
        Private(http);if(!Administration(config))return Results.NotFound();if(await AdminActor(p,users,ct) is null)return Results.Forbid();
        var n=page??1;if(n is <1 or >10000)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        if(!await db.Database.SqlQuery<bool>($"""SELECT EXISTS(SELECT 1 FROM brokerage_staff WHERE "BrokerageId"={brokerageId} AND "UserId"={managerId}) AS "Value" """).SingleAsync(ct)) return Results.NotFound();
        var grants=await Grants(db,brokerageId,managerId,n,false,ct);var items=await Evidence(db,brokerageId,managerId,"",n,ct);
        await tx.CommitAsync(ct);return Results.Ok(new{brokerageId,managerId,page=n,hasMore=grants.Count>25||items.Count>25,grants=grants.Take(25),items=items.Take(25)});
    }
    private static Task<IResult> Grant(Guid brokerageId,Guid managerId,HttpRequest request,ClaimsPrincipal p,IUserIdentityLookup users,CharkhooneDbContext db,IConfiguration config,TimeProvider time,CancellationToken ct) =>
        GrantCore(brokerageId,managerId,request,p,users,db,config,time,ct,false);
    private static Task<IResult> GrantBatch(Guid brokerageId,Guid managerId,HttpRequest request,ClaimsPrincipal p,IUserIdentityLookup users,CharkhooneDbContext db,IConfiguration config,TimeProvider time,CancellationToken ct) =>
        GrantCore(brokerageId,managerId,request,p,users,db,config,time,ct,true);
    private static async Task<IResult> GrantCore(Guid brokerageId,Guid managerId,HttpRequest request,ClaimsPrincipal p,IUserIdentityLookup users,CharkhooneDbContext db,IConfiguration config,TimeProvider time,CancellationToken ct,bool batch)
    {
        Private(request.HttpContext);if(!Administration(config))return Results.NotFound();if(await AdminActor(p,users,ct) is not {} actor)return Results.Forbid();
        if(actor==managerId)return Results.Conflict();
        GrantInput[]? inputs;
        if(batch) inputs=await Json<GrantInput[]>(request,8192,ct);
        else {var one=await Json<GrantInput>(request,8192,ct);inputs=one is null?null:[one];}
        if(inputs is null||inputs.Length is <1 or >2||inputs.Any(input=>input is null||input.Id==Guid.Empty||input.IssuerBankId==Guid.Empty||input.CounterpartyBankId==Guid.Empty||input.Direction is not ("receive" or "pay")||!Amount(input.MaxAmountRial,out _)||!Clean(input.AuthorizationReference,120)))return Results.BadRequest();
        if(inputs.Select(i=>i.Id).Distinct().Count()!=inputs.Length||inputs.Select(i=>i.Direction).Distinct().Count()!=inputs.Length)return Results.BadRequest();
        if(batch&&inputs.Any(i=>i.IssuerBankId!=inputs[0].IssuerBankId||i.CounterpartyBankId!=inputs[0].CounterpartyBankId||i.MaxAmountRial!=inputs[0].MaxAmountRial||i.AuthorizationReference!=inputs[0].AuthorizationReference))return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!await LockPartner(db,brokerageId,ct)||await Member(db,brokerageId,managerId,ct) is not {} member)return Results.NotFound();
        if(member.Subject.Length>200)return Results.Conflict();
        foreach(var input in inputs)
        {
        if(!Amount(input.MaxAmountRial,out var amount))return Results.BadRequest();
        var authRef=input.AuthorizationReference!.Trim();
        if(!await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM central_bank_directory WHERE "Id"={input.IssuerBankId}) AND EXISTS(SELECT 1 FROM central_bank_directory WHERE "Id"={input.CounterpartyBankId}) AS "Value"
            """).SingleAsync(ct))return Results.NotFound();
        var now=time.GetUtcNow();
        var inserted=await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO brokerage_documentary_grants ("Id","BrokerageId","UserId","Subject","MembershipUpdatedAtUtc","IssuerBankId","CounterpartyBankId","Direction","MaxAmountRial","AuthorizationReference","AuthorizedBy","AuthorizedAtUtc")
            VALUES ({input.Id},{brokerageId},{managerId},{member.Subject},{member.UpdatedAtUtc},{input.IssuerBankId},{input.CounterpartyBankId},{input.Direction},{amount},{authRef},{actor},{now})
            ON CONFLICT DO NOTHING
            """,ct);
        if(inserted==0)return Results.Conflict();
        db.AuditEvents.Add(new AuditEventRow{Id=Guid.NewGuid(),AggregateType="BrokerageDocumentaryGrant",AggregateId=input.Id,ActorId=$"user:{actor:D}",Action="brokerage_documentary_scope_granted",Reason="Exact bank/issuer/direction scope permits documentary intake only.",OccurredAtUtc=now});
        }
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return Results.NoContent();
    }
    private static async Task<IResult> Revoke(Guid brokerageId,Guid managerId,Guid grantId,HttpRequest request,ClaimsPrincipal p,IUserIdentityLookup users,CharkhooneDbContext db,IConfiguration config,TimeProvider time,CancellationToken ct){
        Private(request.HttpContext);if(!Administration(config))return Results.NotFound();if(await AdminActor(p,users,ct) is not {} actor)return Results.Forbid();if(actor==managerId)return Results.Conflict();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        // Revoke remains possible after membership/partner suspension; lock exact parent without active filter.
        if(await db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM brokerage_partners WHERE "Id"={brokerageId} FOR UPDATE""").SingleOrDefaultAsync(ct)==Guid.Empty)return Results.NotFound();
        var now=time.GetUtcNow();
        var updated=await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE brokerage_documentary_grants SET "RevokedAtUtc"={now},"RevokedBy"={actor}
            WHERE "Id"={grantId} AND "BrokerageId"={brokerageId} AND "UserId"={managerId} AND "RevokedAtUtc" IS NULL
            """,ct);
        if(updated!=1)return Results.NotFound();
        db.AuditEvents.Add(new AuditEventRow{Id=Guid.NewGuid(),AggregateType="BrokerageDocumentaryGrant",AggregateId=grantId,ActorId=$"user:{actor:D}",Action="brokerage_documentary_scope_revoked",Reason="Future documentary intake revoked; historical evidence retained.",OccurredAtUtc=now});
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return Results.NoContent();
    }
    public sealed class Scope {public Guid IssuerBankId{get;set;}public Guid CounterpartyBankId{get;set;}public string Direction{get;set;}="";public decimal MaxAmountRial{get;set;}}
    private static async Task<IResult> Submit(Guid brokerageId,HttpRequest request,ClaimsPrincipal p,IUserIdentityLookup users,CharkhooneDbContext db,IConfiguration config,TimeProvider time,CancellationToken ct)
    {
        Private(request.HttpContext);if(!Runtime(config))return Results.NotFound();
        if(await BrokerageStaffEndpoints.ResolveManagerAsync(p,users,ct) is not {} manager||p.FindFirstValue("sub") is not {Length:>0 and <=200} actor)return Results.Forbid();
        var input=await Json<EvidenceInput>(request,2_900_000,ct);
        if(input is null||input.Id==Guid.Empty||input.GrantId==Guid.Empty||!Ref(input.BankReference,out var reference)||!Amount(input.AmountRial,out var amount)||!Clean(input.Reason,700)||input.Method is not ("transfer" or "paya" or "satna" or "cash")||
           !DateTime.TryParseExact(input.PaidAtLocal,"yyyy-MM-dd'T'HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out var local)||input.ReceiptBase64 is not {Length:>0 and <=2_796_204})return Results.BadRequest();
        var zone=TimeZoneInfo.FindSystemTimeZoneById("Asia/Tehran");if(zone.IsAmbiguousTime(local)||zone.IsInvalidTime(local))return Results.BadRequest();
        DateTimeOffset paid;try{paid=new DateTimeOffset(local,zone.GetUtcOffset(local)).ToUniversalTime();}catch(ArgumentException){return Results.BadRequest();}
        var now=time.GetUtcNow();if(paid>now)return Results.BadRequest();
        byte[] receipt;try{receipt=Convert.FromBase64String(input.ReceiptBase64);}catch(FormatException){return Results.BadRequest();}
        var mime=Mime(receipt);if(receipt.Length>2*1024*1024||mime is null)return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!await LockPartner(db,brokerageId,ct)||await Member(db,brokerageId,manager,ct) is not {} member||member.Subject!=actor)return Results.NotFound();
        var scope=await db.Database.SqlQuery<Scope>($"""
            SELECT "IssuerBankId","CounterpartyBankId","Direction","MaxAmountRial" FROM brokerage_documentary_grants
            WHERE "Id"={input.GrantId} AND "BrokerageId"={brokerageId} AND "UserId"={manager} AND "Subject"={actor} AND "MembershipUpdatedAtUtc"={member.UpdatedAtUtc} AND "RevokedAtUtc" IS NULL
            """).SingleOrDefaultAsync(ct);
        if(scope is null)return Results.NotFound();if(amount>scope.MaxAmountRial)return Results.BadRequest();
        var reason=(scope.Direction=="receive"?"ثبت مستند دریافت کارگزاری؛ ":"ثبت مستند پرداخت کارگزاری؛ ")+input.Reason!.Trim();
        var receiptHash=Sha(receipt);
        var hash=Sha(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new{brokerageId,input.GrantId,scope.IssuerBankId,scope.CounterpartyBankId,scope.Direction,reference,Amount=amount.ToString("G29",CultureInfo.InvariantCulture),paid,input.Method,reason,receiptHash})));
        var inserted=await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO manual_payment_evidence ("Id","ActorSubject","PaymentType","PartnerBrokerageId","IssuerBankId","BankReference","AmountRial","PaidAtUtc","Method","Reason","ReceiptMime","Receipt","ReceiptSha256","PayloadHash","CreatedAtUtc")
            VALUES ({input.Id},{actor},'partner',{brokerageId},{scope.IssuerBankId},{reference},{amount},{paid},{input.Method},{reason},{mime},{receipt},{receiptHash},{hash},{now})
            ON CONFLICT DO NOTHING
            """,ct);
        if(inserted==0){
            if(!await db.Database.SqlQuery<bool>($"""
                SELECT EXISTS(SELECT 1 FROM manual_payment_evidence e JOIN brokerage_documentary_evidence l ON l."EvidenceId"=e."Id"
                 WHERE e."Id"={input.Id} AND e."ActorSubject"={actor} AND e."PartnerBrokerageId"={brokerageId} AND e."PayloadHash"={hash} AND l."GrantId"={input.GrantId}) AS "Value"
                """).SingleAsync(ct))return Results.Conflict();
        }else{
            await db.Database.ExecuteSqlInterpolatedAsync($"""INSERT INTO brokerage_documentary_evidence ("EvidenceId","GrantId") VALUES ({input.Id},{input.GrantId})""",ct);
            db.AuditEvents.Add(new AuditEventRow{Id=Guid.NewGuid(),AggregateType="ManualPaymentEvidence",AggregateId=input.Id,ActorId="oidc:"+actor,Action="brokerage_documentary_evidence_recorded",Reason="Own brokerage documentary evidence recorded; unallocated, pending reconciliation, not posted.",OccurredAtUtc=now});
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return Results.Ok(new{input.Id,status="PendingReconciliation"});
    }
}
