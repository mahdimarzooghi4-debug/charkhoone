using System.Globalization;
using Charkhoone.Application.BankFunding;
using Charkhoone.Domain.CreditApplications;
using Charkhoone.Domain.Finance;
using Charkhoone.Infrastructure.CreditApplications;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Charkhoone.Infrastructure.Partners;

public sealed class BankManualReviewGrant
{
    public Guid NominationId { get; set; }
    public Guid UserId { get; set; }
    public string BankId { get; set; } = "";
    public string Subject { get; set; } = "";
    public DateTimeOffset AuthorizedAtUtc { get; set; }
    public DateTimeOffset? RevokedAtUtc { get; set; }
}

public sealed record BankManualReviewItem(Guid ApprovalId, Guid ApplicationId, string PlanTitle, string Grade,
    string MaximumEligibleLoanRial, string Revision, bool DecisionRecorded, DateTimeOffset CreatedAtUtc);
public sealed record BankManualReviewPage(int Page, int PageSize, bool HasMore, IReadOnlyList<BankManualReviewItem> Items);
public enum ManualBankDecisionOutcome { Recorded, Existing, NotFound, Invalid, Conflict }

// This is an independently authorized, immutable bank decision ingress. It is
// not an external payment confirmation, fund freeze, contract activation or ledger posting.
public sealed class EfBankManualReview(CharkhooneDbContext db, IConfiguration config)
{
    public const string ProviderName = "manual-bank-review";
    public const string PendingReason = "manual_bank_review_pending";

    // Deliberately not a configuration flag. A bank manager cannot safely
    // correlate consented queue rows to external bank decisions until a
    // reviewed, signed/consented genuine bank-facing reference contract is
    // implemented. Domain candidates remain testable; operational admission,
    // queue presentation and decision submission remain blocked.
    public static bool OperationalDecisionsReady() => false;
    public static bool Enabled(IConfiguration configuration) =>
        configuration.GetValue<bool>("CentralPartnerDirectory:BanksEnabled") &&
        configuration.GetValue<bool>("CentralPartnerDirectory:ManagerNominationsEnabled") &&
        configuration.GetValue<bool>("BankManualReview:Enabled");

    // Exact, positively configured bank keys; no normalization, wildcard, or
    // display-name match. A mapped key stays reserved even with runtime off.
    public static bool IsMappedBank(IConfiguration configuration,string bankId) =>
        RealBankKey(bankId) && configuration.GetSection("BankManualReview:BankIds").GetChildren()
            .Any(x=>string.Equals(x.Value,bankId,StringComparison.Ordinal));

    private sealed class Scope
    {
        public Guid NominationId { get; set; }
        public Guid UserId { get; set; }
        public string Subject { get; set; } = "";
        public string BankId { get; set; } = "";
        public string ExpectedMobile { get; set; } = "";
    }
    private sealed class Decision
    {
        public Guid ApprovalId { get; set; }
        public Guid ApplicationId { get; set; }
        public Guid NominationId { get; set; }
        public string BankId { get; set; } = "";
        public Guid PlanId { get; set; }
        public string PlanVersion { get; set; } = "";
        public string ConsentRevision { get; set; } = "";
        public decimal MaximumEligibleLoanRial { get; set; }
        public string Outcome { get; set; } = "";
        public decimal? ApprovedLoanRial { get; set; }
        public string DecisionReference { get; set; } = "";
        public Guid DecidedBy { get; set; }
    }

    private sealed record Snapshot(BankApprovalRow Approval, CreditApplicationRow App, BankLoanPlanVersionRow Plan,
        CreditEligibilityAssessmentRow Eligibility, string ConsentRevision);
    private static bool RealBankKey(string bankId) => !string.IsNullOrWhiteSpace(bankId) &&
        !bankId.StartsWith("central-directory:", StringComparison.OrdinalIgnoreCase);
    private Task<Guid> LockBank(Guid partner, CancellationToken ct) =>
        db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM central_bank_directory WHERE "Id"={partner} FOR UPDATE""").SingleOrDefaultAsync(ct);
    private Task<Guid> LockBankKey(string bankId, CancellationToken ct) =>
        db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM central_bank_directory WHERE "BankId"={bankId} FOR UPDATE""").SingleOrDefaultAsync(ct);

    // Every runtime use is serialized on the same partner lock as nomination
    // cancellation, and is restricted to the currently activated provisioning.
    private async Task<Scope?> CurrentScope(Guid partner, CancellationToken ct)
    {
        var scope = await db.Database.SqlQuery<Scope>($"""
            SELECT n."Id" AS "NominationId", n."UserId", u."OidcSubject" AS "Subject", b."BankId",
                   p."ExpectedMobile"
            FROM central_bank_manager_nominations n
            JOIN central_bank_directory b ON b."Id"=n."PartnerId"
            JOIN users u ON u."Id"=n."UserId"
            JOIN central_bank_manual_review_grants g ON g."NominationId"=n."Id"
            JOIN central_account_provisioning p ON p."Subject"::text=u."OidcSubject"
            WHERE n."PartnerId"={partner} AND n."CancelledAtUtc" IS NULL AND g."RevokedAtUtc" IS NULL
              AND g."Subject"=u."OidcSubject" AND g."BankId"=b."BankId"
              AND p."Category"='bank-manager' AND p."BankId"=b."Id" AND p."State"='created'
              AND p."ActivationState"='activated' AND length(p."ExpectedMobile")=11 AND p."ExpectedMobile" ~ '^09[0-9]+$'
              AND NOT EXISTS (SELECT 1 FROM central_account_provisioning x
                WHERE x."Subject"::text=u."OidcSubject" AND (x."State"<>'created' OR x."ActivationState"<>'activated'
                OR x."Category"<>'bank-manager' OR x."BankId" IS DISTINCT FROM b."Id"))
            """).ToListAsync(ct);
        return scope.Count==1 && IsMappedBank(config,scope[0].BankId) ? scope[0] : null;
    }

    private static bool Owns(Scope? scope, Guid user, string subject, string phone) =>
        scope is not null && scope.UserId==user && scope.Subject==subject && scope.ExpectedMobile==phone;

    // Called inside an existing transaction. At admission this locks the bank
    // after the exact credit application (same order as decision submission).
    public async Task<bool> CanReceiveAsync(string bankId, CancellationToken ct)
    {
        if (!Enabled(config) || !IsMappedBank(config,bankId) || db.Database.CurrentTransaction is null) return false;
        var partner=await LockBankKey(bankId,ct);
        return partner!=Guid.Empty && await CurrentScope(partner,ct) is not null;
    }

    public Task<BankManualReviewGrant?> ReadGrantAsync(Guid partner, Guid nomination, CancellationToken ct)=>
        db.Database.SqlQuery<BankManualReviewGrant>($"""
          SELECT g."NominationId",n."UserId",g."BankId",g."Subject",g."AuthorizedAtUtc",g."RevokedAtUtc"
          FROM central_bank_manual_review_grants g JOIN central_bank_manager_nominations n ON n."Id"=g."NominationId"
          WHERE n."PartnerId"={partner} AND n."Id"={nomination}
          """).SingleOrDefaultAsync(ct);

    public async Task<NominationOutcome> AuthorizeAsync(Guid partner, Guid nomination, Guid actor, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(await LockBank(partner,ct)==Guid.Empty)return NominationOutcome.NotFound;
        var targets=await db.Database.SqlQuery<Scope>($"""
            SELECT n."Id" AS "NominationId",n."UserId",u."OidcSubject" AS "Subject",b."BankId",p."ExpectedMobile"
            FROM central_bank_manager_nominations n
            JOIN central_bank_directory b ON b."Id"=n."PartnerId"
            JOIN users u ON u."Id"=n."UserId"
            JOIN central_account_provisioning p ON p."Subject"::text=u."OidcSubject"
            WHERE n."PartnerId"={partner} AND n."Id"={nomination} AND n."CancelledAtUtc" IS NULL
              AND p."Category"='bank-manager' AND p."BankId"=b."Id" AND p."State"='created'
              AND p."ActivationState"='activated' AND length(p."ExpectedMobile")=11 AND p."ExpectedMobile" ~ '^09[0-9]+$'
              AND NOT EXISTS (SELECT 1 FROM central_account_provisioning x
                WHERE x."Subject"::text=u."OidcSubject" AND (x."State"<>'created' OR x."ActivationState"<>'activated'
                OR x."Category"<>'bank-manager' OR x."BankId" IS DISTINCT FROM b."Id"))
            """).ToListAsync(ct);
        if(targets.Count!=1)return NominationOutcome.NotFound;
        var target=targets[0];
        if(target.UserId==actor || !IsMappedBank(config,target.BankId) || string.IsNullOrWhiteSpace(target.Subject) ||
            !await db.BankLoanPlanVersions.AnyAsync(x=>x.BankId==target.BankId&&x.Status==BankLoanPlanStatus.Published,ct))
            return NominationOutcome.Conflict;
        var existing=await ReadGrantAsync(partner,nomination,ct);
        if(existing is not null)
            return existing.RevokedAtUtc is null && existing.UserId==target.UserId && existing.Subject==target.Subject &&
                   existing.BankId==target.BankId ? NominationOutcome.Existing : NominationOutcome.Conflict;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
          INSERT INTO central_bank_manual_review_grants
          ("NominationId","Subject","BankId","AuthorizedBy","AuthorizedAtUtc")
          VALUES({nomination},{target.Subject},{target.BankId},{actor},{now})
          """,ct);
        Audit("BankManualReviewGrant",nomination,actor,"bank_manual_review_authorized",now);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return NominationOutcome.Created;
    }

    public async Task<NominationOutcome> RevokeAsync(Guid partner, Guid nomination, Guid actor, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(await LockBank(partner,ct)==Guid.Empty)return NominationOutcome.NotFound;
        var existing=await ReadGrantAsync(partner,nomination,ct);
        if(existing is null)return NominationOutcome.NotFound;
        if(existing.RevokedAtUtc is not null)return NominationOutcome.Existing;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
          UPDATE central_bank_manual_review_grants SET "RevokedAtUtc"={now},"RevokedBy"={actor}
          WHERE "NominationId"={nomination} AND "RevokedAtUtc" IS NULL
          """,ct);
        Audit("BankManualReviewGrant",nomination,actor,"bank_manual_review_revoked",now);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return NominationOutcome.Existing;
    }

    private async Task<Snapshot?> ReadSnapshot(Guid approvalId, string bankId, CancellationToken ct)
    {
        var approval=await db.BankApprovals.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==approvalId && x.Provider==ProviderName && x.Status=="Indeterminate",ct);
        if(approval is null)return null;
        var app=await db.CreditApplications.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==approval.CreditApplicationId &&
          (x.Status==CreditApplicationStatus.BankApprovalPending||x.Status==CreditApplicationStatus.ExternalCheckIndeterminate),ct);
        if(app is null||app.BankLoanPlanId is null||await db.FundingAllocations.AnyAsync(x=>x.CreditApplicationId==app.Id,ct))return null;
        var plan=await db.BankLoanPlanVersions.AsNoTracking().SingleOrDefaultAsync(x=>x.PlanId==app.BankLoanPlanId&&x.Version==app.BankLoanPlanVersion&&x.BankId==bankId,ct);
        var eligibility=await db.CreditEligibilityAssessments.AsNoTracking().SingleOrDefaultAsync(x=>x.CreditApplicationId==app.Id,ct);
        var contract=await db.LeaseContracts.AsNoTracking().SingleOrDefaultAsync(x=>x.CreditApplicationId==app.Id&&x.TenantUserId==app.ApplicantUserId&&x.BankLoanPlanId==app.BankLoanPlanId&&x.BankLoanPlanVersion==app.BankLoanPlanVersion,ct);
        var intake=await CustomerIntakeSummary.ReadAsync(db,app.Id,ct);
        if(plan is null||plan.TermMonths!=12||contract is null||intake?.UserId!=app.ApplicantUserId||string.IsNullOrWhiteSpace(intake.BankConsentRevision)||
           eligibility is null||eligibility.Status!="Valid"||string.IsNullOrWhiteSpace(eligibility.ExternalSubGrade)||
           eligibility.MaximumEligibleLoanRial is not >0m||eligibility.MaximumEligibleLoanRial.Value!=decimal.Truncate(eligibility.MaximumEligibleLoanRial.Value)||
           approval.MaximumEligibleLoanRial!=eligibility.MaximumEligibleLoanRial.Value)return null;
        var terms=await db.LeaseContractTerms.AsNoTracking().SingleOrDefaultAsync(x=>x.ContractId==contract.Id,ct);
        if(terms is null||terms.Calendar!="Persian"||terms.TermMonths!=12||string.IsNullOrWhiteSpace(terms.SourceReference)||
          terms.FullDepositEquivalentRial!=eligibility.FullDepositEquivalentRial||eligibility.MaximumEligibleLoanRial>terms.FullDepositEquivalentRial)return null;
        var revision=CustomerIntakeSummary.BankRevision(intake,app,eligibility,terms,plan);
        return revision==intake.BankConsentRevision ? new(approval,app,plan,eligibility,revision) : null;
    }

    private Task<Decision?> ReadDecision(Guid approvalId,CancellationToken ct)=>db.Database.SqlQuery<Decision>($"""
      SELECT "ApprovalId","ApplicationId","NominationId","BankId","PlanId","PlanVersion","ConsentRevision",
        "MaximumEligibleLoanRial","Decision" AS "Outcome","ApprovedLoanRial","DecisionReference","DecidedBy"
      FROM bank_manual_review_decisions WHERE "ApprovalId"={approvalId}
      """).SingleOrDefaultAsync(ct);

    private static bool Matches(Decision d,Snapshot s,Scope scope)=>d.ApprovalId==s.Approval.Id&&d.ApplicationId==s.App.Id&&
      d.NominationId==scope.NominationId&&d.DecidedBy==scope.UserId&&d.BankId==s.Plan.BankId&&d.PlanId==s.Plan.PlanId&&
      d.PlanVersion==s.Plan.Version&&d.ConsentRevision==s.ConsentRevision&&d.MaximumEligibleLoanRial==s.Approval.MaximumEligibleLoanRial;

    public async Task<BankManualReviewPage?> ReadQueueAsync(Guid partner,Guid user,string subject,string phone,int page,int size,CancellationToken ct)
    {
        if(!Enabled(config))return null;
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        if(await LockBank(partner,ct)==Guid.Empty)return null;
        var scope=await CurrentScope(partner,ct);if(!Owns(scope,user,subject,phone))return null;
        // First constrain by exact persisted plan+version and provider. No private customer content is decrypted.
        var candidates=await (from a in db.CreditApplications.AsNoTracking()
          join b in db.BankApprovals.AsNoTracking() on a.Id equals b.CreditApplicationId
          where b.Provider==ProviderName&&b.Status=="Indeterminate"&&
            (a.Status==CreditApplicationStatus.BankApprovalPending||a.Status==CreditApplicationStatus.ExternalCheckIndeterminate)&&
            db.BankLoanPlanVersions.Any(p=>p.PlanId==a.BankLoanPlanId&&p.Version==a.BankLoanPlanVersion&&p.BankId==scope!.BankId)&&
            !db.FundingAllocations.Any(f=>f.CreditApplicationId==a.Id)
          orderby a.CreatedAtUtc descending,a.Id
          select b.Id).Skip((page-1)*size).Take(size+1).ToListAsync(ct);
        var items=new List<BankManualReviewItem>(size);
        foreach(var id in candidates.Take(size))
        {
            var s=await ReadSnapshot(id,scope!.BankId,ct);if(s is null)continue;
            var decision=await ReadDecision(id,ct);
            if(decision is not null&&!Matches(decision,s,scope))continue; // requires separate operator review after grant replacement
            items.Add(new(s.Approval.Id,s.App.Id,s.Plan.Title,s.Eligibility.ExternalSubGrade!,
              s.Approval.MaximumEligibleLoanRial.ToString("0",CultureInfo.InvariantCulture),s.ConsentRevision,decision is not null,s.App.CreatedAtUtc));
        }
        await tx.CommitAsync(ct);return new(page,size,candidates.Count>size,items);
    }

    public async Task<ManualBankDecisionOutcome> DecideAsync(Guid partner,Guid user,string subject,string phone,Guid approvalId,
        string revision,string decision,string? amountRial,string reference,DateTimeOffset now,CancellationToken ct)
    {
        if(!Enabled(config))return ManualBankDecisionOutcome.NotFound;
        if(revision.Length!=64||!revision.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f')||
          decision is not ("Approved" or "Declined")||reference.Length is <1 or >200||reference!=reference.Trim()||reference.Any(char.IsControl))
            return ManualBankDecisionOutcome.Invalid;
        decimal? amount=null;
        if(decision=="Approved")
        {
            if(amountRial is null||!amountRial.All(char.IsAsciiDigit)||amountRial.Length>16||
               !decimal.TryParse(amountRial,NumberStyles.None,CultureInfo.InvariantCulture,out var parsed)||parsed<=0)return ManualBankDecisionOutcome.Invalid;
            amount=parsed;
        }
        else if(amountRial is not null)return ManualBankDecisionOutcome.Invalid;
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        // Cheap scoped precheck before taking an application row lock. A
        // foreign/unknown approval, invalid nomination or mismatched verified
        // phone must never cause a lock on somebody else's application.
        var preScope=await CurrentScope(partner,ct);
        if(!Owns(preScope,user,subject,phone))return ManualBankDecisionOutcome.NotFound;
        var applicationId=await (from a in db.CreditApplications.AsNoTracking()
          join b in db.BankApprovals.AsNoTracking() on a.Id equals b.CreditApplicationId
          where b.Id==approvalId && b.Provider==ProviderName && b.Status=="Indeterminate" &&
            (a.Status==CreditApplicationStatus.BankApprovalPending||a.Status==CreditApplicationStatus.ExternalCheckIndeterminate) &&
            db.BankLoanPlanVersions.Any(p=>p.PlanId==a.BankLoanPlanId&&p.Version==a.BankLoanPlanVersion&&p.BankId==preScope!.BankId)
          select a.Id).SingleOrDefaultAsync(ct);
        if(applicationId==Guid.Empty)return ManualBankDecisionOutcome.NotFound;
        // Global order: application row, bank directory row. Compare consent and exact plan under lock.
        var locked=await db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM credit_applications WHERE "Id"={applicationId} FOR UPDATE""").SingleOrDefaultAsync(ct);
        if(locked==Guid.Empty||await LockBank(partner,ct)==Guid.Empty)return ManualBankDecisionOutcome.NotFound;
        var scope=await CurrentScope(partner,ct);if(!Owns(scope,user,subject,phone))return ManualBankDecisionOutcome.NotFound;
        var s=await ReadSnapshot(approvalId,scope!.BankId,ct);if(s is null)return ManualBankDecisionOutcome.NotFound;
        if(revision!=s.ConsentRevision||amount>s.Approval.MaximumEligibleLoanRial)return ManualBankDecisionOutcome.Conflict;
        var existing=await ReadDecision(approvalId,ct);
        if(existing is not null)
            return Matches(existing,s,scope)&&existing.Outcome==decision&&existing.ApprovedLoanRial==amount&&existing.DecisionReference==reference
              ?ManualBankDecisionOutcome.Existing:ManualBankDecisionOutcome.Conflict;
        var inserted=await db.Database.ExecuteSqlInterpolatedAsync($"""
          INSERT INTO bank_manual_review_decisions
          ("ApprovalId","ApplicationId","NominationId","BankId","PlanId","PlanVersion","ConsentRevision","MaximumEligibleLoanRial",
           "Decision","ApprovedLoanRial","DecisionReference","DecidedBy","DecidedAtUtc")
          VALUES ({approvalId},{s.App.Id},{scope.NominationId},{scope.BankId},{s.Plan.PlanId},{s.Plan.Version},{revision},
            {s.Approval.MaximumEligibleLoanRial},{decision},{amount},{reference},{user},{now}) ON CONFLICT DO NOTHING
          """,ct);
        if(inserted!=1)return ManualBankDecisionOutcome.Conflict;
        Audit("BankManualReviewDecision",approvalId,user,"bank_manual_decision_recorded",now);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
        return ManualBankDecisionOutcome.Recorded;
    }

    // Existing BankFundingService consumes only the exact immutable decision, after
    // rechecking the current consent, application state, bank and manager scope.
    // Requires an already held application lock and transaction.
    public async Task<BankApprovalResponse> CurrentResponseAsync(BankApprovalRequest request,CancellationToken ct)
    {
        var pending=new BankApprovalResponse(BankApprovalDecisionStatus.Indeterminate,ProviderName,ReasonCode:PendingReason);
        if(!Enabled(config)||!IsMappedBank(config,request.BankId)||db.Database.CurrentTransaction is null)return pending;
        var partner=await LockBankKey(request.BankId,ct);if(partner==Guid.Empty)return pending;
        var scope=await CurrentScope(partner,ct);if(scope is null)return pending;
        var s=await ReadSnapshot(request.ApprovalId,scope.BankId,ct);
        if(s is null||s.App.Id!=request.CreditApplicationId||s.App.ApplicantUserId!=request.ApplicantUserId||
           s.Plan.PlanId!=request.BankLoanPlanId||s.Plan.Version!=request.BankLoanPlanVersion||
           s.Approval.MaximumEligibleLoanRial!=request.MaximumEligibleLoanRial)return pending;
        var d=await ReadDecision(request.ApprovalId,ct);
        if(d is null||!Matches(d,s,scope))return pending;
        var status=d.Outcome=="Approved"?BankApprovalDecisionStatus.Approved:BankApprovalDecisionStatus.Declined;
        return new(status,ProviderName,d.ApprovedLoanRial,d.DecisionReference);
    }

    private void Audit(string aggregate,Guid id,Guid actor,string action,DateTimeOffset now)=>
      db.AuditEvents.Add(new AuditEventRow {Id=Guid.NewGuid(),AggregateType=aggregate,AggregateId=id,
        ActorId=$"user:{actor:D}",Action=action,Reason="Scoped manual bank review evidence",OccurredAtUtc=now});
}

// Never calls a banking provider or simulates success. Any indeterminate
// decision stays pending for the nominated manager; the normal authoritative
// funding service still controls all downstream financial state transitions.
public sealed class ManualBankApprovalAdapter(CharkhooneDbContext db, EfBankManualReview review):IExternalBankApprovalAdapter
{
    public string Provider=>EfBankManualReview.ProviderName;
    public async Task<BankApprovalResponse> CheckAsync(BankApprovalRequest request,CancellationToken cancellationToken=default)
    {
        if(!EfBankManualReview.OperationalDecisionsReady())
            return new(BankApprovalDecisionStatus.Indeterminate,Provider,ReasonCode:EfBankManualReview.PendingReason);
        await using var tx=await db.Database.BeginTransactionAsync(cancellationToken);
        var locked=await db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM credit_applications WHERE "Id"={request.CreditApplicationId} FOR UPDATE""").SingleOrDefaultAsync(cancellationToken);
        if(locked==Guid.Empty)return new(BankApprovalDecisionStatus.Indeterminate,Provider,ReasonCode:EfBankManualReview.PendingReason);
        var response=await review.CurrentResponseAsync(request,cancellationToken);
        await tx.CommitAsync(cancellationToken);return response;
    }
}

// Existing selected provider behavior is untouched for any unmapped key.
// A mapped bank cannot fall back to another provider when its grant/runtime
// is unavailable. The default production provider in this repository is
// unconfigured; this router does not claim an external connector exists.
public sealed class BankApprovalAdapterSelection(
    IConfiguration configuration,IExternalBankApprovalAdapter existing,ManualBankApprovalAdapter manual)
{
    public IExternalBankApprovalAdapter ForBank(string bankId) =>
        EfBankManualReview.IsMappedBank(configuration,bankId) ? manual : existing;
}
