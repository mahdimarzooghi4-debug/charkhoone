using System.Globalization;
using System.Security.Claims;
using System.Text.Json.Serialization;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Domain.Finance;
using Charkhoone.Infrastructure.Partners;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;

internal static class AdminCatalogEndpoints
{
    internal static void Map(RouteGroupBuilder settings)
    {
        settings.MapGet("/catalog-status", (IConfiguration config) => Results.Ok(new { enabled=Enabled(config) }));
        settings.MapGet("/financial-products/lenders", ReadLendersAsync);
        settings.MapPost("/financial-products/draft", CreateFinancialDraftAsync);
        settings.MapGet("/financial-products/draft/{id:guid}", ReadDraftAsync);
        settings.MapPut("/financial-products/draft/{id:guid}", EditDraftAsync);
        settings.MapPost("/financial-products/publish", PublishFinancialAsync);
        settings.MapGet("/membership-plans", ReadMembershipAsync);
        settings.MapPost("/membership-plans/save", SaveMembershipAsync);
        settings.MapPost("/membership-plans/status", ChangeMembershipStatusAsync);
    }

    private static bool Enabled(IConfiguration config) => config.GetValue<bool>("AdminCatalog:Enabled");
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record FinancialDraft(Guid Id, Guid BankDirectoryId, string? Title, string? InterestTerms);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record FinancialPublish(Guid Id, string? ApprovalReference, string? ExpectedTitle, string? ExpectedTerms);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record FinancialEdit(string? Title,string? InterestTerms,string? ExpectedTitle,string? ExpectedTerms);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record MembershipWrite(Guid Id, int Revision, string? Name, int Uses, string? CapRial, string? FeeRial);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record MembershipStatus(Guid Id, int Revision, string? Status);

    private static bool ValidText(string? value,int limit) =>
        !string.IsNullOrWhiteSpace(value) && value.Length<=limit && value==value.Trim() && !value.Any(char.IsControl);

    private static Task<Guid?> ResolveActor(ClaimsPrincipal principal, IUserIdentityLookup users, CancellationToken ct) =>
        principal.FindFirstValue("sub") is {Length: > 0} subject ? users.FindInternalUserIdAsync(subject,ct) : Task.FromResult<Guid?>(null);

    public sealed class LenderRow
    {
        public Guid Id {get;set;}
        public int PartnerCode {get;set;}
        public string Name {get;set;}="";
    }

    private static async Task<IResult> ReadLendersAsync(CharkhooneDbContext db,IConfiguration config,CancellationToken ct)
    {
        if(!Enabled(config))return Results.NotFound();
        var rows=await db.Database.SqlQuery<LenderRow>($"""
            SELECT b."Id",b."PartnerCode",b."Name" FROM central_bank_directory b
            WHERE b."BankId" NOT LIKE 'central-directory:%' AND EXISTS (
                SELECT 1 FROM bank_loan_plan_versions p WHERE p."BankId"=b."BankId" AND p."Status"='Published')
            ORDER BY b."PartnerCode" LIMIT 100
            """).ToListAsync(ct);
        return Results.Ok(rows);
    }

    private static async Task<IResult> CreateFinancialDraftAsync(FinancialDraft input, CharkhooneDbContext db,
        EfCentralPartnerDirectory directory, IConfiguration config, ClaimsPrincipal principal, IUserIdentityLookup users, TimeProvider clock, CancellationToken ct)
    {
        if (!Enabled(config)) return Results.NotFound();
        if (await ResolveActor(principal,users,ct) is not { } actor) return Results.Forbid();
        if (input.Id==Guid.Empty || input.BankDirectoryId==Guid.Empty ||
            !ValidText(input.Title,120) || !ValidText(input.InterestTerms,500)) return Results.BadRequest();
        var bank=await directory.ReadBankAsync(input.BankDirectoryId,ct);
        // Never infer a provider binding from a display/name-only directory record.
        if (bank is null || bank.BankId.StartsWith("central-directory:",StringComparison.OrdinalIgnoreCase) ||
            !await db.BankLoanPlanVersions.AnyAsync(x=>x.BankId==bank.BankId&&x.Status==BankLoanPlanStatus.Published,ct))
            return Results.Conflict();
        var now=clock.GetUtcNow();
        var row=new BankLoanPlanVersionRow {Id=input.Id,PlanId=input.Id,Version="v1",BankId=bank.BankId,Title=input.Title!,
            InterestTerms=input.InterestTerms!,Scope=BankLoanPlanScope.Public,Status=BankLoanPlanStatus.Draft,TermMonths=12,CreatedAtUtc=now};
        db.BankLoanPlanVersions.Add(row);
        Audit(db,actor,input.Id,now,"bank_plan_draft_created","central_admin_draft");
        try {await db.SaveChangesAsync(ct);} catch(DbUpdateException) {return Results.Conflict();}
        return Results.NoContent();
    }

    private static async Task<IResult> ReadDraftAsync(Guid id,CharkhooneDbContext db,IConfiguration config,CancellationToken ct)
    {
        if(!Enabled(config))return Results.NotFound();
        var draft=await db.BankLoanPlanVersions.AsNoTracking().Where(x=>x.Id==id&&x.Status==BankLoanPlanStatus.Draft&&x.Scope==BankLoanPlanScope.Public)
            .Select(x=>new {x.Id,x.Title,x.InterestTerms,x.TermMonths,x.Version}).SingleOrDefaultAsync(ct);
        return draft is null?Results.NotFound():Results.Ok(draft);
    }

    private static async Task<IResult> EditDraftAsync(Guid id,FinancialEdit input,CharkhooneDbContext db,IConfiguration config,
        ClaimsPrincipal principal,IUserIdentityLookup users,TimeProvider clock,CancellationToken ct)
    {
        if(!Enabled(config))return Results.NotFound();
        if(await ResolveActor(principal,users,ct) is not { } actor)return Results.Forbid();
        if(id==Guid.Empty||!ValidText(input.Title,120)||!ValidText(input.InterestTerms,500)||
            !ValidText(input.ExpectedTitle,256)||!ValidText(input.ExpectedTerms,4000))return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var count=await db.BankLoanPlanVersions.Where(x=>x.Id==id&&x.Status==BankLoanPlanStatus.Draft&&x.Scope==BankLoanPlanScope.Public&&
            x.Title==input.ExpectedTitle&&x.InterestTerms==input.ExpectedTerms)
            .ExecuteUpdateAsync(setters=>setters.SetProperty(x=>x.Title,input.Title!).SetProperty(x=>x.InterestTerms,input.InterestTerms!),ct);
        if(count!=1)return Results.Conflict();
        Audit(db,actor,id,clock.GetUtcNow(),"bank_plan_draft_edited","central_admin_draft");
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> PublishFinancialAsync(FinancialPublish input, CharkhooneDbContext db,
        IConfiguration config, ClaimsPrincipal principal, IUserIdentityLookup users, TimeProvider clock, CancellationToken ct)
    {
        if (!Enabled(config)) return Results.NotFound();
        if (await ResolveActor(principal,users,ct) is not { } actor) return Results.Forbid();
        if(input.Id==Guid.Empty || !ValidText(input.ApprovalReference,120) || !ValidText(input.ExpectedTitle,256) || !ValidText(input.ExpectedTerms,4000)) return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var plan=await db.BankLoanPlanVersions.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==input.Id,ct);
        if(plan is null) return Results.NotFound();
        if(plan.Status!=BankLoanPlanStatus.Draft || plan.Scope!=BankLoanPlanScope.Public ||
            plan.TermMonths!=BankLoanPlanVersion.RequiredTermMonths || plan.BankId.StartsWith("central-directory:",StringComparison.OrdinalIgnoreCase))
            return Results.Conflict();
        var lenderKnown=await db.BankLoanPlanVersions.AnyAsync(x=>x.BankId==plan.BankId && x.Id!=plan.Id &&
            x.Status==BankLoanPlanStatus.Published,ct);
        var registered=await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT 1 FROM central_bank_directory WHERE "BankId"={plan.BankId}) AS "Value"
            """).SingleAsync(ct);
        if(!lenderKnown || !registered) return Results.Conflict();
        var updated=await db.BankLoanPlanVersions.Where(x=>x.Id==input.Id&&x.Status==BankLoanPlanStatus.Draft&&x.Title==input.ExpectedTitle&&x.InterestTerms==input.ExpectedTerms)
            .ExecuteUpdateAsync(setters=>setters.SetProperty(x=>x.Status,BankLoanPlanStatus.Published),ct);
        if(updated!=1)return Results.Conflict();
        Audit(db,actor,input.Id,clock.GetUtcNow(),"bank_plan_published","operator_approval:"+input.ApprovalReference);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    public sealed class MembershipRow
    {
        public Guid Id {get;set;}
        public int Revision {get;set;}
        public string Name {get;set;}="";
        public int Uses {get;set;}
        public string CapRial {get;set;}="";
        public string FeeRial {get;set;}="";
        public string Status {get;set;}="";
    }

    private static async Task<IResult> ReadMembershipAsync(CharkhooneDbContext db,IConfiguration config,int? page,CancellationToken ct)
    {
        if(!Enabled(config))return Results.NotFound();
        var number=page??1;
        if(number is <1 or >10000)return Results.BadRequest();
        var rows=await db.Database.SqlQuery<MembershipRow>($"""
            SELECT "Id","Revision","Name","Uses","CapRial"::text AS "CapRial","FeeRial"::text AS "FeeRial","Status"
            FROM membership_plan_catalog ORDER BY "Name","Id" LIMIT 26 OFFSET {(number-1)*25}
            """).ToListAsync(ct);
        return Results.Ok(new {page=number,hasMore=rows.Count>25,items=rows.Take(25)});
    }

    private static async Task<IResult> SaveMembershipAsync(MembershipWrite input,CharkhooneDbContext db,
        IConfiguration config,ClaimsPrincipal principal,IUserIdentityLookup users,TimeProvider clock,CancellationToken ct)
    {
        if(!Enabled(config))return Results.NotFound();
        if(await ResolveActor(principal,users,ct) is not { } actor)return Results.Forbid();
        if(input.Id==Guid.Empty || input.Revision<0 || !ValidText(input.Name,120) ||
            input.Uses is <1 or >100 || !ParseRial(input.CapRial,out var cap) || cap<=0 || !ParseRial(input.FeeRial,out var fee))return Results.BadRequest();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        int affected=input.Revision==0?await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO membership_plan_catalog ("Id","Revision","Name","Uses","CapRial","FeeRial","Status")
            VALUES ({input.Id},1,{input.Name},{input.Uses},{cap},{fee},'Draft') ON CONFLICT DO NOTHING
            """,ct):await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE membership_plan_catalog SET "Name"={input.Name},"Uses"={input.Uses},"CapRial"={cap},"FeeRial"={fee},"Revision"="Revision"+1
            WHERE "Id"={input.Id} AND "Revision"={input.Revision} AND "Status"='Draft'
            """,ct);
        if(affected!=1)return Results.Conflict();
        Audit(db,actor,input.Id,clock.GetUtcNow(),"membership_draft_saved","catalog_only");
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> ChangeMembershipStatusAsync(MembershipStatus input,CharkhooneDbContext db,
        IConfiguration config,ClaimsPrincipal principal,IUserIdentityLookup users,TimeProvider clock,CancellationToken ct)
    {
        if(!Enabled(config))return Results.NotFound();
        if(await ResolveActor(principal,users,ct) is not { } actor)return Results.Forbid();
        if(input.Id==Guid.Empty||input.Revision<1||input.Status is not ("Published" or "Suspended" or "Deleted"))return Results.BadRequest();
        
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var count=input.Status=="Deleted"
            ?await db.Database.ExecuteSqlInterpolatedAsync($"""
                DELETE FROM membership_plan_catalog WHERE "Id"={input.Id} AND "Revision"={input.Revision} AND "Status"='Draft'
                """,ct)
            :await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE membership_plan_catalog SET "Status"={input.Status},"Revision"="Revision"+1
                WHERE "Id"={input.Id} AND "Revision"={input.Revision}
                  AND (({input.Status}='Published' AND "Status" IN ('Draft','Suspended'))
                       OR ({input.Status}='Suspended' AND "Status"='Published'))
                """,ct);
        if(count!=1)return Results.Conflict();
        Audit(db,actor,input.Id,clock.GetUtcNow(),"membership_catalog_status_changed","catalog_only:"+input.Status);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    private static bool ParseRial(string? value,out decimal amount) =>
        decimal.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out amount) && amount>=0 && amount<=999999999999999999m;

    private static void Audit(CharkhooneDbContext db,Guid actor,Guid entity,DateTimeOffset now,string action,string reason) =>
        db.AuditEvents.Add(new AuditEventRow {Id=Guid.NewGuid(),AggregateId=entity,AggregateType="AdminCatalog",
            ActorId=$"user:{actor:D}",Action=action,Reason=reason,OccurredAtUtc=now});
}
