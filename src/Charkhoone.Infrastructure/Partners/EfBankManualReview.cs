using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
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

public sealed record BankManualReviewItem(Guid ApprovalId, string PlanTitle, string Grade,
    string MaximumEligibleLoanRial, string Revision, string BankReference, DateTimeOffset ExpiresAtUtc, bool DecisionRecorded, DateTimeOffset CreatedAtUtc);
public sealed record BankManualReviewReceipt(string BankReference,string Decision,string? ApprovedLoanRial,DateTimeOffset DecidedAtUtc);
public sealed record BankManualReviewPage(int Page, int PageSize, bool HasMore, IReadOnlyList<BankManualReviewItem> Items);
public enum ManualBankDecisionOutcome { Recorded, Existing, NotFound, Invalid, Conflict }

// This is an independently authorized, immutable bank decision ingress. It is
// not an external payment confirmation, fund freeze, contract activation or ledger posting.
public sealed class EfBankManualReview(CharkhooneDbContext db, IConfiguration config, TimeProvider clock)
{
    public const string ProviderName = "manual-bank-review";
    public const string PendingReason = "manual_bank_review_pending";

    // Stable secret, separate opt-in, exact bank mapping and current grant.
    private byte[]? CorrelationKey()
    {
        if(!config.GetValue<bool>("BankManualReview:CorrelationEnabled"))return null;
        var raw=config["BankManualReview:CorrelationKey"];if(raw is null)return null;
        try { var key=Convert.FromBase64String(raw);
            if(key.Length==32 && Convert.ToBase64String(key)==raw)return key;
            CryptographicOperations.ZeroMemory(key);return null;
        }catch(FormatException){return null;}
    }
    public bool OperationalDecisionsReady()
    {
        var key=CorrelationKey();if(key is null)return false;
        CryptographicOperations.ZeroMemory(key);return true;
    }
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
        public string? CorrelationReference { get; set; }
        public string? DecisionSignature { get; set; }
        public DateTimeOffset DecidedAtUtc { get; set; }
    }

    private sealed class Reference
    {
        public string Code { get; set; } = "";
        public Guid ApprovalId { get; set; }
        public Guid ApplicationId { get; set; }
        public Guid ApplicantId { get; set; }
        public Guid NominationId { get; set; }
        public Guid ManagerId { get; set; }
        public string BankId { get; set; } = "";
        public Guid PlanRowId { get; set; }
        public Guid PlanId { get; set; }
        public string PlanVersion { get; set; } = "";
        public string ConsentRevision { get; set; } = "";
        public decimal MaximumEligibleLoanRial { get; set; }
        public string Grade { get; set; } = "";
        public int Generation { get; set; }
        public DateTimeOffset IssuedAtUtc { get; set; }
        public DateTimeOffset ExpiresAtUtc { get; set; }
        public string ScopeDigest { get; set; } = "";
        public string Signature { get; set; } = "";
    }
    private static string Mac(byte[] key,params object?[] fields)=>
        Convert.ToHexStringLower(HMACSHA256.HashData(key,JsonSerializer.SerializeToUtf8Bytes(fields)));
    private static bool FixedHex(string left,string right)=>left.Length==right.Length&&
        CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(left),System.Text.Encoding.ASCII.GetBytes(right));
    private static string ScopeMac(byte[] key,Scope scope)=>Mac(key,"bank-review-scope-v1",scope.NominationId,scope.UserId,
        scope.BankId,scope.Subject,scope.ExpectedMobile);
    private static string Sign(byte[] key,Reference r)=>Mac(key,"bank-review-reference-v1",r.Code,r.ApprovalId,
        r.ApplicationId,r.ApplicantId,r.NominationId,r.ManagerId,r.BankId,r.PlanRowId,r.PlanId,r.PlanVersion,r.ConsentRevision,
        r.MaximumEligibleLoanRial.ToString("0",CultureInfo.InvariantCulture),r.Grade,r.Generation,r.IssuedAtUtc.ToUnixTimeSeconds(),
        r.ExpiresAtUtc.ToUnixTimeSeconds(),r.ScopeDigest);
    private bool Authentic(Reference r)
    {
        var key=CorrelationKey();if(key is null)return false;
        try{return FixedHex(r.Signature,Sign(key,r));}
        finally{CryptographicOperations.ZeroMemory(key);}
    }
    private bool ReferenceScope(Reference r,Scope scope)
    {
        var key=CorrelationKey();if(key is null)return false;
        try{return r.NominationId==scope.NominationId&&r.ManagerId==scope.UserId&&r.BankId==scope.BankId&&
            FixedHex(r.ScopeDigest,ScopeMac(key,scope));}
        finally{CryptographicOperations.ZeroMemory(key);}
    }
    private bool Bound(Reference r,Snapshot s,Scope scope)=>Authentic(r)&&ReferenceScope(r,scope)&&r.ApprovalId==s.Approval.Id&&
        r.ApplicationId==s.App.Id&&r.ApplicantId==s.App.ApplicantUserId&&r.PlanRowId==s.Plan.Id&&r.PlanId==s.Plan.PlanId&&
        r.PlanVersion==s.Plan.Version&&r.BankId==s.Plan.BankId&&r.ConsentRevision==s.ConsentRevision&&
        r.MaximumEligibleLoanRial==s.Approval.MaximumEligibleLoanRial&&r.Grade==s.Eligibility.ExternalSubGrade;
    private static bool Live(Reference r,DateTimeOffset now)=>r.IssuedAtUtc<=now&&now<r.ExpiresAtUtc;
    private Task<Reference?> LatestReference(Guid approval,CancellationToken ct)=>db.Database.SqlQuery<Reference>($"""
        SELECT "Reference" AS "Code","ApprovalId","ApplicationId","ApplicantId","NominationId","ManagerId","BankId","PlanRowId",
               "PlanId","PlanVersion","ConsentRevision","MaximumEligibleLoanRial","Grade","Generation","IssuedAtUtc","ExpiresAtUtc",
               "ScopeDigest","Signature"
        FROM bank_manual_review_references WHERE "ApprovalId"={approval} ORDER BY "Generation" DESC LIMIT 1
        """).FirstOrDefaultAsync(ct);
    private async Task<bool> KeyMatchesAsync(CancellationToken ct,bool establish=false)
    {
        var key=CorrelationKey();if(key is null)return false;
        try
        {
            var fingerprint=Mac(key,"bank-review-key-guard-v1");
            if(establish)await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO bank_manual_review_key_guard ("Singleton","Fingerprint") VALUES(true,{fingerprint})
                ON CONFLICT DO NOTHING
                """,ct);
            var prior=await db.Database.SqlQuery<string>($"""
                SELECT "Fingerprint" AS "Value" FROM bank_manual_review_key_guard WHERE "Singleton"
                """).SingleOrDefaultAsync(ct);
            return prior is null?!establish:FixedHex(prior,fingerprint);
        }
        finally{CryptographicOperations.ZeroMemory(key);}
    }
    // Caller holds the exact application lock then bank lock, with the
    // persisted approval and submitted consent already verified.
    private async Task IssueReferenceAsync(Snapshot s,Scope scope,CancellationToken ct)
    {
        var key=CorrelationKey();if(key is null)return;
        try
        {
            if(await ReadDecision(s.Approval.Id,ct) is not null||!await KeyMatchesAsync(ct,true))return;
            var old=await LatestReference(s.Approval.Id,ct);
            var now=DateTimeOffset.FromUnixTimeSeconds(clock.GetUtcNow().ToUnixTimeSeconds());
            if(old is not null)
            {
                if(!Authentic(old)||old.Generation==int.MaxValue)return;
                if(Bound(old,s,scope)&&Live(old,now))return;
            }
            var reference=new Reference {
                Code="CKMR-"+Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16)),ApprovalId=s.Approval.Id,
                ApplicationId=s.App.Id,ApplicantId=s.App.ApplicantUserId,NominationId=scope.NominationId,ManagerId=scope.UserId,
                BankId=scope.BankId,PlanRowId=s.Plan.Id,PlanId=s.Plan.PlanId,PlanVersion=s.Plan.Version,
                ConsentRevision=s.ConsentRevision,MaximumEligibleLoanRial=s.Approval.MaximumEligibleLoanRial,
                Grade=s.Eligibility.ExternalSubGrade!,Generation=(old?.Generation??0)+1,IssuedAtUtc=now,
                ExpiresAtUtc=now.AddDays(7),ScopeDigest=ScopeMac(key,scope)
            };
            reference.Signature=Sign(key,reference);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO bank_manual_review_references
                ("Reference","ApprovalId","ApplicationId","ApplicantId","NominationId","ManagerId","BankId","PlanRowId",
                 "PlanId","PlanVersion","ConsentRevision","MaximumEligibleLoanRial","Grade","Generation","IssuedAtUtc","ExpiresAtUtc",
                 "ScopeDigest","Signature")
                VALUES({reference.Code},{reference.ApprovalId},{reference.ApplicationId},{reference.ApplicantId},{reference.NominationId},
                       {reference.ManagerId},{reference.BankId},{reference.PlanRowId},{reference.PlanId},{reference.PlanVersion},
                       {reference.ConsentRevision},{reference.MaximumEligibleLoanRial},{reference.Grade},{reference.Generation},
                       {reference.IssuedAtUtc},{reference.ExpiresAtUtc},{reference.ScopeDigest},{reference.Signature})
                """,ct);
        }
        finally{CryptographicOperations.ZeroMemory(key);}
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
        if (!Enabled(config) || !OperationalDecisionsReady() || !IsMappedBank(config,bankId) || db.Database.CurrentTransaction is null) return false;
        var partner=await LockBankKey(bankId,ct);
        return partner!=Guid.Empty && await CurrentScope(partner,ct) is not null && await KeyMatchesAsync(ct);
    }

    // Caller holds the exact bank directory lock. Published/accepted destination
    // identity is immutable, hence the existing signed plan/version reference
    // still pins the bank case; this does not authorize or initiate a transfer.
    internal async Task<bool> ReviewDestinationEligibleAsync(BankLoanPlanVersionRow plan,Guid contractId,CancellationToken ct)
    {
        if(db.Database.CurrentTransaction is null)return false;
        var published=await BankPlanBrokerageBinding.ReadPublishedAsync(db,plan.Id,ct);
        if(published is null)return !config.GetValue<bool>("BankPlanAuthoring:BrokerageBindingEnabled");
        if(!config.GetValue<bool>("BankPlanAuthoring:BrokerageBindingEnabled")||
           !config.GetValue<bool>("BankManualReview:BoundPlanReviewEnabled"))return false;
        var accepted=await BankPlanBrokerageBinding.ReadForContractAsync(db,contractId,ct);
        return accepted is not null&&accepted.PlanVersionId==published.PlanVersionId&&
            accepted.BankPartnerId==published.BankPartnerId&&accepted.BrokerageId==published.BrokerageId&&
            accepted.RelationshipId==published.RelationshipId&&
            await BankPlanBrokerageBinding.IsEligibleAsync(db,published.BankPartnerId,published.RelationshipId,ct);
    }

    // Customer summary/consent use the same gate as the eventual admission, so
    // a bound case cannot show "send to bank" when the only route is unavailable.
    public async Task<bool> CanSubmitForPlanAsync(BankLoanPlanVersionRow plan,Guid contractId,string provider,CancellationToken ct)
    {
        if(db.Database.CurrentTransaction is null)return false;
        if(provider==ProviderName)
            return await CanReceiveAsync(plan.BankId,ct)&&await ReviewDestinationEligibleAsync(plan,contractId,ct);
        return provider!="unconfigured"&&!config.GetValue<bool>("BankPlanAuthoring:BrokerageBindingEnabled")&&
            await BankPlanBrokerageBinding.ReadPublishedAsync(db,plan.Id,ct) is null;
    }

    internal async Task<bool> MatchesAppliedBoundDecisionAsync(BankLoanPlanVersionRow plan,BankApprovalRow approval,
        FundingAllocationRow allocation,CreditApplicationRow application,CreditEligibilityAssessmentRow eligibility,
        string consentRevision,CancellationToken ct)
    {
        if(db.Database.CurrentTransaction is null)return false;
        var destination=await BankPlanBrokerageBinding.ReadPublishedAsync(db,plan.Id,ct);
        if(destination is null)return false;
        var scope=await CurrentScope(destination.BankPartnerId,ct);
        var issued=await LatestReference(approval.Id,ct);
        var decision=await ReadDecision(approval.Id,ct);
        return scope is not null&&issued is not null&&decision is not null&&
            Authentic(issued)&&ReferenceScope(issued,scope)&&DecisionBound(decision,issued)&&
            issued.ApplicantId==application.ApplicantUserId&&issued.ApplicationId==application.Id&&
            issued.PlanRowId==plan.Id&&issued.PlanId==plan.PlanId&&issued.PlanVersion==plan.Version&&
            issued.BankId==plan.BankId&&issued.ConsentRevision==consentRevision&&
            issued.MaximumEligibleLoanRial==eligibility.MaximumEligibleLoanRial&&issued.Grade==eligibility.ExternalSubGrade&&
            decision.Outcome=="Approved"&&decision.ApprovedLoanRial==allocation.BankApprovedLoanRial&&
            approval.ExternalReference==issued.Code;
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
            !await db.BankLoanPlanVersions.AnyAsync(x=>x.BankId==target.BankId&&x.Status==BankLoanPlanStatus.Published&&!x.CatalogOnly,ct))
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
        if(plan is null||(plan.StructuredDetailsJson is null&&plan.Scope!=BankLoanPlanScope.Public)||plan.TermMonths!=12||contract is null||intake?.UserId!=app.ApplicantUserId||string.IsNullOrWhiteSpace(intake.BankConsentRevision)||
           eligibility is null||eligibility.Status!="Valid"||string.IsNullOrWhiteSpace(eligibility.ExternalSubGrade)||
           eligibility.MaximumEligibleLoanRial is not >0m||eligibility.MaximumEligibleLoanRial.Value!=decimal.Truncate(eligibility.MaximumEligibleLoanRial.Value)||
           approval.MaximumEligibleLoanRial!=eligibility.MaximumEligibleLoanRial.Value)return null;
        if(!await ReviewDestinationEligibleAsync(plan,contract.Id,ct))return null;
        var terms=await db.LeaseContractTerms.AsNoTracking().SingleOrDefaultAsync(x=>x.ContractId==contract.Id,ct);
        if(terms is null||terms.Calendar!="Persian"||terms.TermMonths!=12||string.IsNullOrWhiteSpace(terms.SourceReference)||
          terms.FullDepositEquivalentRial!=eligibility.FullDepositEquivalentRial||eligibility.MaximumEligibleLoanRial>terms.FullDepositEquivalentRial)return null;
        if(plan.StructuredDetailsJson is not null)
        {
            if(!StructuredPublicPlanPolicy.UnderwritingEnabled(config,plan))return null;
            var trusted=await StructuredPublicPlanPolicy.ReadTrustedTermsAsync(db,plan,contract,ct);
            if(trusted is null||!StructuredPublicPlanPolicy.MatchesEligibility(trusted,eligibility))return null;
        }
        var revision=CustomerIntakeSummary.BankRevision(intake,app,eligibility,terms,plan);
        return revision==intake.BankConsentRevision ? new(approval,app,plan,eligibility,revision) : null;
    }

    private Task<Decision?> ReadDecision(Guid approvalId,CancellationToken ct)=>db.Database.SqlQuery<Decision>($"""
      SELECT "ApprovalId","ApplicationId","NominationId","BankId","PlanId","PlanVersion","ConsentRevision",
        "MaximumEligibleLoanRial","Decision" AS "Outcome","ApprovedLoanRial","DecisionReference","DecidedBy","DecidedAtUtc","CorrelationReference","DecisionSignature"
      FROM bank_manual_review_decisions WHERE "ApprovalId"={approvalId}
      """).SingleOrDefaultAsync(ct);

    private static bool Matches(Decision d,Snapshot s,Scope scope)=>d.ApprovalId==s.Approval.Id&&d.ApplicationId==s.App.Id&&
      d.NominationId==scope.NominationId&&d.DecidedBy==scope.UserId&&d.BankId==s.Plan.BankId&&d.PlanId==s.Plan.PlanId&&
      d.PlanVersion==s.Plan.Version&&d.ConsentRevision==s.ConsentRevision&&d.MaximumEligibleLoanRial==s.Approval.MaximumEligibleLoanRial;

    public async Task<BankManualReviewPage?> ReadQueueAsync(Guid partner,Guid user,string subject,string phone,int page,int size,CancellationToken ct)
    {
        if(!Enabled(config)||!OperationalDecisionsReady())return null;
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
            var reference=await LatestReference(id,ct);if(reference is null||!Bound(reference,s,scope))continue;
            var decision=await ReadDecision(id,ct);
            if(decision is not null&&(!Matches(decision,s,scope)||!DecisionBound(decision,reference)))continue;
            if(decision is null&&!Live(reference,clock.GetUtcNow()))continue;
            items.Add(new(s.Approval.Id,s.Plan.Title,s.Eligibility.ExternalSubGrade!,
              s.Approval.MaximumEligibleLoanRial.ToString("0",CultureInfo.InvariantCulture),s.ConsentRevision,reference.Code,reference.ExpiresAtUtc,decision is not null,s.App.CreatedAtUtc));
        }
        await tx.CommitAsync(ct);return new(page,size,candidates.Count>size,items);
    }

    public async Task<ManualBankDecisionOutcome> DecideAsync(Guid partner,Guid user,string subject,string phone,Guid approvalId,
        string revision,string decision,string? amountRial,string reference,DateTimeOffset now,CancellationToken ct,
        IBankFundingService? funding=null)
    {
        if(!Enabled(config)||!OperationalDecisionsReady())return ManualBankDecisionOutcome.NotFound;
        if(revision.Length!=64||!revision.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f')||
          decision is not ("Approved" or "Declined")||!ValidReferenceCode(reference))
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
          where b.Id==approvalId && b.Provider==ProviderName &&
            db.BankLoanPlanVersions.Any(p=>p.PlanId==a.BankLoanPlanId&&p.Version==a.BankLoanPlanVersion&&p.BankId==preScope!.BankId)
          select a.Id).SingleOrDefaultAsync(ct);
        if(applicationId==Guid.Empty)return ManualBankDecisionOutcome.NotFound;
        // Global order: application row, bank directory row. Compare consent and exact plan under lock.
        var locked=await db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM credit_applications WHERE "Id"={applicationId} FOR UPDATE""").SingleOrDefaultAsync(ct);
        if(locked==Guid.Empty||await LockBank(partner,ct)==Guid.Empty)return ManualBankDecisionOutcome.NotFound;
        var scope=await CurrentScope(partner,ct);if(!Owns(scope,user,subject,phone))return ManualBankDecisionOutcome.NotFound;
        var issued=await LatestReference(approvalId,ct);
        if(issued is null||!Authentic(issued)||!ReferenceScope(issued,scope!)||issued.ApplicationId!=applicationId||
            issued.Code!=reference||issued.ConsentRevision!=revision||amount>issued.MaximumEligibleLoanRial)return ManualBankDecisionOutcome.Conflict;
        var existing=await ReadDecision(approvalId,ct);
        if(existing is not null)
            return DecisionBound(existing,issued)&&existing.Outcome==decision&&existing.ApprovedLoanRial==amount
              ?ManualBankDecisionOutcome.Existing:ManualBankDecisionOutcome.Conflict;
        var s=await ReadSnapshot(approvalId,scope!.BankId,ct);
        if(s is null)return ManualBankDecisionOutcome.NotFound;
        now=DateTimeOffset.FromUnixTimeSeconds(now.ToUnixTimeSeconds());
        if(!Bound(issued,s,scope)||!Live(issued,now))return ManualBankDecisionOutcome.Conflict;
        if(s.Plan.StructuredDetailsJson is not null&&amount.HasValue)
        {
            var contract=await db.LeaseContracts.AsNoTracking().SingleAsync(c=>c.CreditApplicationId==s.App.Id,ct);
            if(!await StructuredPublicPlanPolicy.ValidApprovedAmountAsync(db,s.Plan,contract,s.Eligibility,amount.Value,ct))
                return ManualBankDecisionOutcome.Conflict;
        }
        var signature=SignDecision(issued,decision,amount,now);
        if(signature is null)return ManualBankDecisionOutcome.Conflict;
        var inserted=await db.Database.ExecuteSqlInterpolatedAsync($"""
          INSERT INTO bank_manual_review_decisions
          ("ApprovalId","ApplicationId","NominationId","BankId","PlanId","PlanVersion","ConsentRevision","MaximumEligibleLoanRial",
           "Decision","ApprovedLoanRial","DecisionReference","DecidedBy","DecidedAtUtc","CorrelationReference","DecisionSignature")
          VALUES ({approvalId},{s.App.Id},{scope.NominationId},{scope.BankId},{s.Plan.PlanId},{s.Plan.Version},{revision},
            {s.Approval.MaximumEligibleLoanRial},{decision},{amount},{reference},{user},{now},{reference},{signature}) ON CONFLICT DO NOTHING
          """,ct);
        if(inserted!=1)return ManualBankDecisionOutcome.Conflict;
        Audit("BankManualReviewDecision",approvalId,user,"bank_manual_decision_recorded",now);
        await db.SaveChangesAsync(ct);
        // Only the exact immutable bound plan, already checked by ReadSnapshot,
        // consumes its new signed decision immediately. This commits the decision,
        // audit and non-financial application change together; any failure rolls
        // back all of them. Legacy review retains its independent reconciliation.
        if(await BankPlanBrokerageBinding.ReadPublishedAsync(db,s.Plan.Id,ct) is not null&&
           (funding is null||!await funding.ApplyBoundManualDecisionAsync(s.App.Id,s.App.ApplicantUserId,approvalId,s.Plan.Id,now,ct)))
            return ManualBankDecisionOutcome.Conflict;
        await tx.CommitAsync(ct);
        return ManualBankDecisionOutcome.Recorded;
    }

    // Existing BankFundingService consumes only the exact immutable decision, after
    // rechecking the current consent, application state, bank and manager scope.
    // Requires an already held application lock and transaction.
    public async Task<BankApprovalResponse> CurrentResponseAsync(BankApprovalRequest request,CancellationToken ct,bool issueReference=false)
    {
        var pending=new BankApprovalResponse(BankApprovalDecisionStatus.Indeterminate,ProviderName,ReasonCode:PendingReason);
        if(!Enabled(config)||!OperationalDecisionsReady()||!IsMappedBank(config,request.BankId)||db.Database.CurrentTransaction is null)return pending;
        var partner=await LockBankKey(request.BankId,ct);if(partner==Guid.Empty)return pending;
        var scope=await CurrentScope(partner,ct);if(scope is null)return pending;
        var s=await ReadSnapshot(request.ApprovalId,scope.BankId,ct);
        if(s is null||s.App.Id!=request.CreditApplicationId||s.App.ApplicantUserId!=request.ApplicantUserId||
           s.Plan.PlanId!=request.BankLoanPlanId||s.Plan.Version!=request.BankLoanPlanVersion||
           s.Approval.MaximumEligibleLoanRial!=request.MaximumEligibleLoanRial)return pending;
        var d=await ReadDecision(request.ApprovalId,ct);
        if(d is null)
        {
            if(issueReference)await IssueReferenceAsync(s,scope,ct);
            return pending;
        }
        var issued=await LatestReference(request.ApprovalId,ct);
        if(issued is null||!Matches(d,s,scope)||!Bound(issued,s,scope)||!DecisionBound(d,issued))return pending;
        var status=d.Outcome=="Approved"?BankApprovalDecisionStatus.Approved:BankApprovalDecisionStatus.Declined;
        return new(status,ProviderName,d.ApprovedLoanRial,d.DecisionReference);
    }

    public static bool ValidReferenceCode(string code)=>code.Length==37&&code.StartsWith("CKMR-",StringComparison.Ordinal)&&
        code.Skip(5).All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');
    private string? SignDecision(Reference r,string outcome,decimal? amount,DateTimeOffset at)
    {
        var key=CorrelationKey();if(key is null)return null;
        try{return Mac(key,"bank-review-decision-v1",r.Signature,r.Code,outcome,
            amount?.ToString("0",CultureInfo.InvariantCulture),at.ToUnixTimeSeconds());}
        finally{CryptographicOperations.ZeroMemory(key);}
    }
    private bool DecisionBound(Decision d,Reference r)=>d.CorrelationReference==r.Code&&d.DecisionReference==r.Code&&
        d.ApprovalId==r.ApprovalId&&d.ApplicationId==r.ApplicationId&&d.NominationId==r.NominationId&&d.DecidedBy==r.ManagerId&&
        d.BankId==r.BankId&&d.PlanId==r.PlanId&&d.PlanVersion==r.PlanVersion&&d.ConsentRevision==r.ConsentRevision&&
        d.MaximumEligibleLoanRial==r.MaximumEligibleLoanRial&&Live(r,d.DecidedAtUtc)&&
        d.DecisionSignature is not null&&SignDecision(r,d.Outcome,d.ApprovedLoanRial,d.DecidedAtUtc) is {} expected&&
        FixedHex(d.DecisionSignature,expected);
    // Historical receipt, not a financial approval or payment status.
    public async Task<BankManualReviewReceipt?> ReadReceiptAsync(Guid partner,Guid user,string subject,string phone,Guid approvalId,CancellationToken ct)
    {
        if(!Enabled(config)||!OperationalDecisionsReady())return null;
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(await LockBank(partner,ct)==Guid.Empty)return null;
        var scope=await CurrentScope(partner,ct);if(!Owns(scope,user,subject,phone))return null;
        var issued=await LatestReference(approvalId,ct);
        if(issued is null||!Authentic(issued)||!ReferenceScope(issued,scope!))return null;
        var d=await ReadDecision(approvalId,ct);
        if(d is null||!DecisionBound(d,issued))return null;
        await tx.CommitAsync(ct);
        return new(d.DecisionReference,d.Outcome,d.ApprovedLoanRial?.ToString("0",CultureInfo.InvariantCulture),d.DecidedAtUtc);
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
        if(!review.OperationalDecisionsReady())
            return new(BankApprovalDecisionStatus.Indeterminate,Provider,ReasonCode:EfBankManualReview.PendingReason);
        await using var tx=await db.Database.BeginTransactionAsync(cancellationToken);
        var locked=await db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM credit_applications WHERE "Id"={request.CreditApplicationId} FOR UPDATE""").SingleOrDefaultAsync(cancellationToken);
        if(locked==Guid.Empty)return new(BankApprovalDecisionStatus.Indeterminate,Provider,ReasonCode:EfBankManualReview.PendingReason);
        var response=await review.CurrentResponseAsync(request,cancellationToken,issueReference:true);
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
