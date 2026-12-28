using Charkhoone.Domain.Finance;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Partners;

public sealed class BankPlanAuthoringGrant
{
    public Guid NominationId { get; set; }
    public Guid UserId { get; set; }
    public string BankId { get; set; } = "";
    public string Subject { get; set; } = "";
    public DateTimeOffset AuthorizedAtUtc { get; set; }
    public DateTimeOffset? RevokedAtUtc { get; set; }
}

public sealed class BankPlanDraft
{
    public Guid Id { get; set; }
    public Guid PlanId { get; set; }
    public string Version { get; set; } = "";
    public Guid? SourceVersionId { get; set; }
    public string Title { get; set; } = "";
    public string InterestTerms { get; set; } = "";
    public string? DetailsJson { get; set; }
    public Guid? BrokerageRelationshipId { get; set; }
    public Guid? RevenueAgreementId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? PublishedAtUtc { get; set; }
}
public sealed record BankPlanRevisionSource(Guid Id, string Title, string InterestTerms, string Version,string? DetailsJson,Guid? BrokerageRelationshipId=null,Guid? RevenueAgreementId=null);
public sealed record BankPlanRevenueChoice(Guid Id,string ContractReference,string RatePercent,DateOnly StartsOn,DateOnly? EndsOn);
public sealed record BankPlanOrganizationChoice(Guid Id,string Name);
public sealed record BankPlanAuthoringPage(Guid PartnerId, string BankName, int Page, bool HasMoreDrafts,
    bool HasMoreSources, bool CanPublish, int TermMonths, IReadOnlyList<BankPlanDraft> Drafts,
    IReadOnlyList<BankPlanRevisionSource> PublishedPlans,IReadOnlyList<BankPlanOrganizationChoice> Organizations,bool CanPublishStructured,
    bool BrokerageBindingEnabled,IReadOnlyList<BankPlanBrokerageChoice> Brokerages,bool RevenueAgreementBindingEnabled,IReadOnlyList<BankPlanRevenueChoice> RevenueAgreements);

public sealed class EfBankPlanAuthoring(CharkhooneDbContext db)
{
    private const int PageSize = 20;
    private Task<Guid> LockBank(Guid partner, CancellationToken ct) =>
        db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM central_bank_directory WHERE "Id"={partner} FOR UPDATE""").SingleOrDefaultAsync(ct);

    public Task<BankPlanAuthoringGrant?> GrantAsync(Guid partner, Guid nomination, CancellationToken ct) =>
        db.Database.SqlQuery<BankPlanAuthoringGrant>($"""
            SELECT g."NominationId",n."UserId",g."BankId",g."Subject",g."AuthorizedAtUtc",g."RevokedAtUtc"
            FROM central_bank_plan_authoring_grants g
            JOIN central_bank_manager_nominations n ON n."Id"=g."NominationId"
            WHERE n."PartnerId"={partner} AND n."Id"={nomination}
            """).SingleOrDefaultAsync(ct);

    public async Task<NominationOutcome> AuthorizeAsync(Guid partner,Guid nomination,Guid actor,DateTimeOffset now,CancellationToken ct)
    {
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(await LockBank(partner,ct)==Guid.Empty)return NominationOutcome.NotFound;
        var target=await db.Database.SqlQuery<BankSummaryTarget>($"""
            SELECT n."UserId",u."OidcSubject" AS "Subject",b."BankId"
            FROM central_bank_manager_nominations n
            JOIN users u ON u."Id"=n."UserId"
            JOIN central_bank_directory b ON b."Id"=n."PartnerId"
            WHERE n."PartnerId"={partner} AND n."Id"={nomination} AND n."CancelledAtUtc" IS NULL
              AND EXISTS(SELECT 1 FROM central_account_provisioning p
                 WHERE p."Subject"::text=u."OidcSubject" AND p."Category"='bank-manager'
                 AND p."BankId"=b."Id" AND p."State"='created' AND p."ActivationState"='activated')
              AND NOT EXISTS(SELECT 1 FROM central_account_provisioning x
                 WHERE x."Subject"::text=u."OidcSubject"
                 AND (x."State"<>'created' OR x."ActivationState"<>'activated'
                    OR x."Category"<>'bank-manager' OR x."BankId" IS DISTINCT FROM b."Id"))
            """).SingleOrDefaultAsync(ct);
        if(target is null)return NominationOutcome.NotFound;
        if(target.UserId==actor || string.IsNullOrWhiteSpace(target.Subject) || string.IsNullOrWhiteSpace(target.BankId))
            return NominationOutcome.Conflict;
        var existing=await GrantAsync(partner,nomination,ct);
        if(existing is not null)return existing.RevokedAtUtc is null && existing.UserId==target.UserId
            && existing.Subject==target.Subject && existing.BankId==target.BankId?NominationOutcome.Existing:NominationOutcome.Conflict;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO central_bank_plan_authoring_grants
            ("NominationId","Subject","BankId","AuthorizedBy","AuthorizedAtUtc")
            VALUES({nomination},{target.Subject},{target.BankId},{actor},{now})
            """,ct);
        Audit(nomination,actor,partner,"bank_plan_authoring_authorized",now);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return NominationOutcome.Created;
    }

    public async Task<NominationOutcome> RevokeAsync(Guid partner,Guid nomination,Guid actor,DateTimeOffset now,CancellationToken ct)
    {
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(await LockBank(partner,ct)==Guid.Empty)return NominationOutcome.NotFound;
        var existing=await GrantAsync(partner,nomination,ct);
        if(existing is null)return NominationOutcome.NotFound;
        if(existing.RevokedAtUtc is not null)return NominationOutcome.Existing;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE central_bank_plan_authoring_grants SET "RevokedBy"={actor},"RevokedAtUtc"={now}
            WHERE "NominationId"={nomination} AND "RevokedAtUtc" IS NULL
            """,ct);
        Audit(nomination,actor,partner,"bank_plan_authoring_revoked",now);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return NominationOutcome.Existing;
    }

    // Same exact current manager, verified-phone evidence and current bank lock as
    // summary access, plus independent explicit authoring grant; no per-plan admin review.
    private Task<BankSummaryScope?> Scope(Guid partner,Guid user,string subject,string phone,CancellationToken ct) =>
        db.Database.SqlQuery<BankSummaryScope>($"""
            SELECT b."BankId",b."Name" AS "BankName"
            FROM central_bank_directory b
            JOIN central_bank_manager_nominations n ON n."PartnerId"=b."Id"
            JOIN central_bank_plan_authoring_grants g ON g."NominationId"=n."Id"
            JOIN central_bank_read_summary_grants s ON s."NominationId"=n."Id" AND s."Capability"='summary'
            JOIN users u ON u."Id"=n."UserId"
            WHERE b."Id"={partner} AND n."UserId"={user} AND n."CancelledAtUtc" IS NULL
              AND g."RevokedAtUtc" IS NULL AND g."BankId"=b."BankId" AND g."Subject"={subject}
              AND s."RevokedAtUtc" IS NULL AND s."BankId"=b."BankId" AND s."Subject"={subject}
              AND u."OidcSubject"={subject}
              AND EXISTS(SELECT 1 FROM central_account_provisioning p
                 WHERE p."Subject"::text=u."OidcSubject" AND p."Category"='bank-manager'
                 AND p."BankId"=b."Id" AND p."State"='created' AND p."ActivationState"='activated'
                 AND p."ExpectedMobile"={phone})
              AND NOT EXISTS(SELECT 1 FROM central_account_provisioning x
                 WHERE x."Subject"::text=u."OidcSubject"
                 AND (x."State"<>'created' OR x."ActivationState"<>'activated'
                    OR x."Category"<>'bank-manager' OR x."BankId" IS DISTINCT FROM b."Id"))
            """).SingleOrDefaultAsync(ct);

    // Keep the existing central catalog's independently verified lender boundary.
    // A name-only test directory is not provider evidence, and no plan authoring
    // permission substitutes for that binding. Drafts remain possible for planning.
    private async Task<bool> KnownLender(string bankId,CancellationToken ct) =>
        !bankId.StartsWith("central-directory:",StringComparison.OrdinalIgnoreCase) &&
        await db.BankLoanPlanVersions.AnyAsync(p=>p.BankId==bankId&&p.Status==BankLoanPlanStatus.Published&&!p.CatalogOnly,ct);

    private Task<BankPlanDraft?> FindDraft(Guid partner,string bankId,Guid id,CancellationToken ct)=>
        db.Database.SqlQuery<BankPlanDraft>($"""
            SELECT "Id","PlanId","Version","SourceVersionId","Title","InterestTerms","DetailsJson","BrokerageRelationshipId","RevenueAgreementId","CreatedAtUtc","PublishedAtUtc"
            FROM central_bank_plan_drafts WHERE "PartnerId"={partner} AND "BankId"={bankId} AND "Id"={id}
            """).SingleOrDefaultAsync(ct);

    public async Task<BankPlanAuthoringPage?> ReadAsync(Guid partner,Guid user,string subject,string phone,int page,CancellationToken ct,bool structuredPublicationEnabled=false,bool brokerageBindingEnabled=false,bool revenueAgreementBindingEnabled=false,bool catalogPublicationEnabled=false)
    {
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(await LockBank(partner,ct)==Guid.Empty)return null;
        var scope=await Scope(partner,user,subject,phone,ct);
        if(scope is null)return null;
        var drafts=await db.Database.SqlQuery<BankPlanDraft>($"""
            SELECT "Id","PlanId","Version","SourceVersionId","Title","InterestTerms","DetailsJson","BrokerageRelationshipId","RevenueAgreementId","CreatedAtUtc","PublishedAtUtc"
            FROM central_bank_plan_drafts WHERE "PartnerId"={partner} AND "BankId"={scope.BankId}
                AND "PublishedAtUtc" IS NULL
            ORDER BY "CreatedAtUtc" DESC,"Id" LIMIT {PageSize+1} OFFSET {(page-1)*PageSize}
            """).ToListAsync(ct);
        var sources=await db.BankLoanPlanVersions.AsNoTracking()
            .Where(p=>p.BankId==scope.BankId&&p.Status==BankLoanPlanStatus.Published
                &&(p.StructuredDetailsJson!=null||(p.Scope==BankLoanPlanScope.Public&&p.TermMonths==BankLoanPlanVersion.RequiredTermMonths)))
            .OrderBy(p=>p.Title).ThenBy(p=>p.Id).Skip((page-1)*PageSize).Take(PageSize+1)
            .Select(p=>new BankPlanRevisionSource(p.Id,p.Title,p.InterestTerms,p.Version,p.StructuredDetailsJson,null)).ToListAsync(ct);
        var knownLender=await KnownLender(scope.BankId,ct);
        var canPublish=knownLender||(catalogPublicationEnabled&&brokerageBindingEnabled);
        var organizations=await db.Database.SqlQuery<BankPlanOrganizationChoice>($"""
            SELECT "Id","Name" FROM central_organization_directory ORDER BY "Name","Id" LIMIT 500
            """).ToListAsync(ct);
        var brokerages=brokerageBindingEnabled?await BankPlanBrokerageBinding.ChoicesAsync(db,partner,ct):Array.Empty<BankPlanBrokerageChoice>();
        var agreements=revenueAgreementBindingEnabled?await db.Database.SqlQuery<BankPlanRevenueChoice>($"""
            SELECT "Id","ContractReference","RatePercent"::text AS "RatePercent","StartsOn","EndsOn" FROM public.partner_revenue_agreements
              WHERE "BankDirectoryId"={partner} AND "BrokerageId" IS NULL ORDER BY "StartsOn" DESC,"Id" LIMIT 500
            """).ToListAsync(ct):new List<BankPlanRevenueChoice>();
        var sourcePage=new List<BankPlanRevisionSource>();
        foreach(var source in sources.Take(PageSize))
        {
            var binding=await BankPlanBrokerageBinding.ReadPublishedAsync(db,source.Id,ct);
            var revenueId=await ReadRevenueBindingAsync(source.Id,ct);
            sourcePage.Add(source with{BrokerageRelationshipId=binding?.RelationshipId,RevenueAgreementId=revenueId});
        }
        await tx.CommitAsync(ct);
        return new(partner,scope.BankName,page,drafts.Count>PageSize,sources.Count>PageSize,canPublish,
            BankLoanPlanVersion.RequiredTermMonths,drafts.Take(PageSize).ToArray(),sourcePage,organizations,(knownLender&&structuredPublicationEnabled)||(catalogPublicationEnabled&&brokerageBindingEnabled),
            brokerageBindingEnabled,brokerages,revenueAgreementBindingEnabled,agreements);
    }

    private Task<Guid?> ReadRevenueBindingAsync(Guid version,CancellationToken ct)=>
        db.Database.SqlQuery<Guid?>($"""SELECT "AgreementId" AS "Value" FROM public.bank_plan_revenue_agreement_bindings WHERE "PlanVersionId"={version}""").SingleOrDefaultAsync(ct);
    private Task<bool> EligibleRevenueAsync(Guid partner,Guid agreement,CancellationToken ct)=>
        db.Database.SqlQuery<bool>($"""SELECT EXISTS(SELECT 1 FROM public.partner_revenue_agreements WHERE "Id"={agreement} AND "BankDirectoryId"={partner} AND "BrokerageId" IS NULL) AS "Value" """).SingleAsync(ct);

    private static bool ValidText(string value,int limit)=> !string.IsNullOrWhiteSpace(value)
        && value.Length<=limit && value==value.Trim() && !value.Any(char.IsControl);

    public async Task<NominationOutcome> CreateDraftAsync(Guid partner,Guid user,string subject,string phone,Guid id,
        Guid? sourceId,string title,string terms,DateTimeOffset now,CancellationToken ct,string? detailsJson=null,
        Guid? brokerageRelationshipId=null,bool brokerageBindingEnabled=false,Guid? revenueAgreementId=null,bool revenueAgreementBindingEnabled=false)
    {
        if(id==Guid.Empty || sourceId==Guid.Empty || brokerageRelationshipId==Guid.Empty||revenueAgreementId==Guid.Empty||(!revenueAgreementBindingEnabled&&revenueAgreementId is not null)||
            (!brokerageBindingEnabled&&brokerageRelationshipId is not null)||!ValidText(title,120)||!ValidText(terms,500))return NominationOutcome.Conflict;
        var details=BankPlanDraftDetails.Parse(detailsJson);
        if(detailsJson is not null && details is null)return NominationOutcome.Conflict;
        detailsJson=details?.CanonicalJson();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(await LockBank(partner,ct)==Guid.Empty)return NominationOutcome.NotFound;
        var scope=await Scope(partner,user,subject,phone,ct);
        if(scope is null)return NominationOutcome.NotFound;
        if(details is not null&&!await details.OrganizationsExistAsync(db,ct))return NominationOutcome.Conflict;
        if(brokerageRelationshipId is Guid relationship&&!await BankPlanBrokerageBinding.IsEligibleAsync(db,partner,relationship,ct))return NominationOutcome.Conflict;
        if(revenueAgreementId is Guid ag&&!await EligibleRevenueAsync(partner,ag,ct))return NominationOutcome.Conflict;
        var existing=await FindDraft(partner,scope.BankId,id,ct);
        if(existing is not null)return existing.Title==title&&existing.InterestTerms==terms&&existing.SourceVersionId==sourceId&&existing.DetailsJson==detailsJson&&existing.BrokerageRelationshipId==brokerageRelationshipId&&existing.RevenueAgreementId==revenueAgreementId
            ?NominationOutcome.Existing:NominationOutcome.Conflict;
        if(await db.BankLoanPlanVersions.AnyAsync(p=>p.Id==id,ct))return NominationOutcome.Conflict;
        Guid plan=id;string version="v1";
        if(sourceId is Guid source)
        {
            var original=await db.BankLoanPlanVersions.AsNoTracking().SingleOrDefaultAsync(p=>p.Id==source&&p.BankId==scope.BankId,ct);
            if(original is null)return NominationOutcome.NotFound;
            if(original.Status!=BankLoanPlanStatus.Published||
               (details is null&&(original.StructuredDetailsJson is not null||original.Scope!=BankLoanPlanScope.Public||
               original.TermMonths!=BankLoanPlanVersion.RequiredTermMonths)))return NominationOutcome.Conflict;
            plan=original.PlanId;
            var versions=await db.BankLoanPlanVersions.AsNoTracking().Where(p=>p.PlanId==plan).Take(1001).ToListAsync(ct);
            if(versions.Count>1000||versions.Any(v=>v.BankId!=scope.BankId||(details is null&&(v.Scope!=BankLoanPlanScope.Public||v.StructuredDetailsJson!=null)))||
                versions.Count(v=>v.Status==BankLoanPlanStatus.Published)!=1)return NominationOutcome.Conflict;
            // Sequence only version labels, never infer financial terms from a label.
            var number=versions.Count+1;
            foreach(var v in versions)
                if(v.Version.StartsWith("v",StringComparison.Ordinal)&&int.TryParse(v.Version.AsSpan(1),out var n))
                {
                    if(n>=1000000)return NominationOutcome.Conflict;
                    number=Math.Max(number,n+1);
                }
            version="v"+number.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        else if(await db.BankLoanPlanVersions.AnyAsync(p=>p.PlanId==plan,ct))return NominationOutcome.Conflict;
        var draft=new BankLoanPlanVersion(plan,version,scope.BankId,title,terms,BankLoanPlanScope.Public,null,BankLoanPlanStatus.Draft);
        var count=await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO central_bank_plan_drafts
            ("Id","PartnerId","BankId","PlanId","Version","SourceVersionId","Title","InterestTerms","DetailsJson","BrokerageRelationshipId","RevenueAgreementId","CreatedBy","CreatedAtUtc")
            VALUES ({id},{partner},{scope.BankId},{draft.PlanId},{draft.Version},{sourceId},{draft.Title},{draft.InterestTerms},{detailsJson},{brokerageRelationshipId},{revenueAgreementId},{user},{now})
            ON CONFLICT DO NOTHING
            """,ct);
        if(count!=1)return NominationOutcome.Conflict;
        Audit(id,user,partner,"bank_plan_draft_created",now);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return NominationOutcome.Created;
    }

    public async Task<NominationOutcome> EditDraftAsync(Guid partner,Guid user,string subject,string phone,Guid id,
        string title,string terms,string expectedTitle,string expectedTerms,DateTimeOffset now,CancellationToken ct,string? detailsJson=null,string? expectedDetailsJson=null,Guid? brokerageRelationshipId=null,
        Guid? expectedBrokerageRelationshipId=null,bool brokerageBindingEnabled=false,Guid? revenueAgreementId=null,Guid? expectedRevenueAgreementId=null,bool revenueAgreementBindingEnabled=false)
    {
        if(id==Guid.Empty||brokerageRelationshipId==Guid.Empty||expectedBrokerageRelationshipId==Guid.Empty||revenueAgreementId==Guid.Empty||expectedRevenueAgreementId==Guid.Empty||(!revenueAgreementBindingEnabled&&(revenueAgreementId is not null||expectedRevenueAgreementId is not null))||
            (!brokerageBindingEnabled&&(brokerageRelationshipId is not null||expectedBrokerageRelationshipId is not null)) || !ValidText(title,120)||!ValidText(terms,500)||!ValidText(expectedTitle,120)||!ValidText(expectedTerms,500))
            return NominationOutcome.Conflict;
        var details=BankPlanDraftDetails.Parse(detailsJson);
        if(detailsJson is not null&&details is null || expectedDetailsJson is not null&&details is null)return NominationOutcome.Conflict;
        detailsJson=details?.CanonicalJson();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(await LockBank(partner,ct)==Guid.Empty)return NominationOutcome.NotFound;
        var scope=await Scope(partner,user,subject,phone,ct);
        if(scope is null)return NominationOutcome.NotFound;
        var draft=await FindDraft(partner,scope.BankId,id,ct);
        if(draft is null)return NominationOutcome.NotFound;
        if(draft.PublishedAtUtc is not null || draft.Title!=expectedTitle || draft.InterestTerms!=expectedTerms ||
            draft.DetailsJson!=expectedDetailsJson||draft.BrokerageRelationshipId!=expectedBrokerageRelationshipId||draft.RevenueAgreementId!=expectedRevenueAgreementId)return NominationOutcome.Conflict;
        if(details is not null&&!await details.OrganizationsExistAsync(db,ct))return NominationOutcome.Conflict;
        if(brokerageRelationshipId is Guid relationship&&!await BankPlanBrokerageBinding.IsEligibleAsync(db,partner,relationship,ct))return NominationOutcome.Conflict;
        if(revenueAgreementId is Guid ag&&!await EligibleRevenueAsync(partner,ag,ct))return NominationOutcome.Conflict;
        if(draft.Title==title&&draft.InterestTerms==terms&&draft.DetailsJson==detailsJson&&draft.BrokerageRelationshipId==brokerageRelationshipId&&draft.RevenueAgreementId==revenueAgreementId)return NominationOutcome.Existing;
        var count=await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE central_bank_plan_drafts SET "Title"={title},"InterestTerms"={terms},"DetailsJson"={detailsJson},"BrokerageRelationshipId"={brokerageRelationshipId},"RevenueAgreementId"={revenueAgreementId}
            WHERE "Id"={id} AND "PartnerId"={partner} AND "BankId"={scope.BankId} AND "PublishedAtUtc" IS NULL
              AND "Title"={expectedTitle} AND "InterestTerms"={expectedTerms} AND "DetailsJson" IS NOT DISTINCT FROM {expectedDetailsJson}
              AND "BrokerageRelationshipId" IS NOT DISTINCT FROM {expectedBrokerageRelationshipId}
              AND "RevenueAgreementId" IS NOT DISTINCT FROM {expectedRevenueAgreementId}
            """,ct);
        if(count!=1)return NominationOutcome.Conflict;
        Audit(id,user,partner,"bank_plan_draft_edited",now);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return NominationOutcome.Existing;
    }

    public async Task<NominationOutcome> PublishAsync(Guid partner,Guid user,string subject,string phone,Guid id,
        string expectedTitle,string expectedTerms,DateTimeOffset now,CancellationToken ct,string? expectedDetailsJson=null,bool structuredPublicationEnabled=false,Guid? expectedBrokerageRelationshipId=null,
        bool brokerageBindingEnabled=false,Guid? expectedRevenueAgreementId=null,bool revenueAgreementBindingEnabled=false,bool catalogPublicationEnabled=false)
    {
        if(id==Guid.Empty||expectedRevenueAgreementId==Guid.Empty||expectedBrokerageRelationshipId==Guid.Empty||!ValidText(expectedTitle,120)||!ValidText(expectedTerms,500))return NominationOutcome.Conflict;
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(await LockBank(partner,ct)==Guid.Empty)return NominationOutcome.NotFound;
        var scope=await Scope(partner,user,subject,phone,ct);
        if(scope is null)return NominationOutcome.NotFound;
        var draft=await FindDraft(partner,scope.BankId,id,ct);
        if(draft is null)return NominationOutcome.NotFound;
        if(draft.Title!=expectedTitle||draft.InterestTerms!=expectedTerms||draft.DetailsJson!=expectedDetailsJson||
            draft.BrokerageRelationshipId!=expectedBrokerageRelationshipId||draft.RevenueAgreementId!=expectedRevenueAgreementId)return NominationOutcome.Conflict;
        var details=BankPlanDraftDetails.Parse(draft.DetailsJson);
        if(draft.DetailsJson is not null&&((!structuredPublicationEnabled&&!catalogPublicationEnabled)||details is null||!await details.OrganizationsExistAsync(db,ct)))return NominationOutcome.Conflict;
        var targetScope=details?.Scope=="Organizational"?BankLoanPlanScope.Organizational:BankLoanPlanScope.Public;
        if(draft.PublishedAtUtc is not null)
        {
            var existingBinding=await BankPlanBrokerageBinding.ReadPublishedAsync(db,id,ct);
            return existingBinding?.RelationshipId==draft.BrokerageRelationshipId && await ReadRevenueBindingAsync(id,ct)==draft.RevenueAgreementId &&
                await db.BankLoanPlanVersions.AnyAsync(p=>p.Id==id&&p.BankId==scope.BankId&&
                    p.PlanId==draft.PlanId&&p.Version==draft.Version&&p.Title==draft.Title&&p.InterestTerms==draft.InterestTerms&&p.StructuredDetailsJson==draft.DetailsJson,ct)
                ?NominationOutcome.Existing:NominationOutcome.Conflict;
        }
        if(brokerageBindingEnabled)
        {
            if(draft.BrokerageRelationshipId is not Guid relationship||
                !await BankPlanBrokerageBinding.IsEligibleAsync(db,partner,relationship,ct))return NominationOutcome.Conflict;
        }
        else if(draft.BrokerageRelationshipId is not null)return NominationOutcome.Conflict;
        if(revenueAgreementBindingEnabled?(draft.RevenueAgreementId is not Guid revenueId||!await EligibleRevenueAsync(partner,revenueId,ct)):draft.RevenueAgreementId is not null)return NominationOutcome.Conflict;
        var known=await KnownLender(scope.BankId,ct);
        var catalogOnly=details is not null&&catalogPublicationEnabled&&brokerageBindingEnabled&&(!known||!structuredPublicationEnabled);
        if(!known&&!catalogOnly||details is not null&&!structuredPublicationEnabled&&!catalogOnly)return NominationOutcome.Conflict;
        if(await db.BankLoanPlanVersions.AnyAsync(p=>p.Id==id || p.PlanId==draft.PlanId&&
                (p.Version==draft.Version||p.BankId!=scope.BankId||(details==null&&(p.Scope!=BankLoanPlanScope.Public||p.StructuredDetailsJson!=null))),ct))return NominationOutcome.Conflict;
        if(draft.SourceVersionId is Guid source)
        {
            if(await db.BankLoanPlanVersions.CountAsync(p=>p.PlanId==draft.PlanId&&p.Status==BankLoanPlanStatus.Published,ct)!=1)
                return NominationOutcome.Conflict;
            var retired=await db.BankLoanPlanVersions.Where(p=>p.Id==source&&p.PlanId==draft.PlanId&&p.BankId==scope.BankId&&
                p.Status==BankLoanPlanStatus.Published&&(details!=null||(p.Scope==BankLoanPlanScope.Public&&p.TermMonths==BankLoanPlanVersion.RequiredTermMonths&&p.StructuredDetailsJson==null)))
                .ExecuteUpdateAsync(setters=>setters.SetProperty(p=>p.Status,BankLoanPlanStatus.Retired),ct);
            if(retired!=1)return NominationOutcome.Conflict;
        }
        else if(await db.BankLoanPlanVersions.AnyAsync(p=>p.PlanId==draft.PlanId,ct))return NominationOutcome.Conflict;
        // The customer catalog finally reads the exact immutable version. No provider
        // transaction, approval/disbursement, price parsing or term recalculation.
        var plan=new BankLoanPlanVersion(draft.PlanId,draft.Version,scope.BankId,draft.Title,draft.InterestTerms,
            targetScope,details?.OrganizationIds.ToHashSet(),BankLoanPlanStatus.Published,details?.TermMonths??BankLoanPlanVersion.RequiredTermMonths,details is not null);
        db.BankLoanPlanVersions.Add(new BankLoanPlanVersionRow {Id=draft.Id,PlanId=plan.PlanId,Version=plan.Version,
            BankId=plan.BankId,Title=plan.Title,InterestTerms=plan.InterestTerms,Scope=plan.Scope,Status=plan.Status,
            TermMonths=plan.TermMonths,CreatedAtUtc=draft.CreatedAtUtc,StructuredDetailsJson=draft.DetailsJson,CatalogOnly=catalogOnly,
            AllowedOrganizations=plan.AllowedOrganizations.Select(org=>new BankLoanPlanOrganizationRow{PlanVersionId=draft.Id,OrganizationId=org}).ToList()});
        var updated=await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE central_bank_plan_drafts SET "PublishedBy"={user},"PublishedAtUtc"={now}
            WHERE "Id"={id} AND "PartnerId"={partner} AND "BankId"={scope.BankId} AND "PublishedAtUtc" IS NULL
            """,ct);
        if(updated!=1)return NominationOutcome.Conflict;
        Audit(id,user,partner,catalogOnly?"bank_plan_catalog_published":"bank_plan_published",now);
        try{await db.SaveChangesAsync(ct);}catch(DbUpdateException){return NominationOutcome.Conflict;}
        if(draft.BrokerageRelationshipId is Guid selectedRelationship&&
            !await BankPlanBrokerageBinding.PublishAsync(db,id,partner,selectedRelationship,now,ct))return NominationOutcome.Conflict;
        if(draft.RevenueAgreementId is Guid agreementId)
        {
            var linked=await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO public.bank_plan_revenue_agreement_bindings ("PlanVersionId","AgreementId","BankPartnerId","BoundAtUtc")
                VALUES({id},{agreementId},{partner},{now}) ON CONFLICT DO NOTHING
                """,ct);
            if(linked!=1)return NominationOutcome.Conflict;
        }
        await tx.CommitAsync(ct);return NominationOutcome.Created;
    }

    private void Audit(Guid id,Guid actor,Guid partner,string action,DateTimeOffset now)=>
        db.AuditEvents.Add(new AuditEventRow {Id=Guid.NewGuid(),AggregateId=id,AggregateType="BankPlanAuthoring",
            ActorId=$"user:{actor:D}",Action=action,Reason=$"partner:{partner:D}",OccurredAtUtc=now});
}
