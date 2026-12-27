using Charkhoone.Domain.Contracts;
using Charkhoone.Domain.CreditApplications;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Charkhoone.Infrastructure.Partners;

namespace Charkhoone.Infrastructure.Payments;

public enum MembershipUsageOutcome { Used, Existing, NotFound, NotReady, NotActive, OverCap, Exhausted, Conflict }
public sealed record MembershipUsageResult(MembershipUsageOutcome Outcome,Guid? UsageId=null,int? RemainingUses=null);

public sealed class EfMembershipUsageService(CharkhooneDbContext db,IConfiguration? config=null,EfBankManualReview? review=null)
{
    public sealed class Usage
    {
        public Guid Id {get;set;}
        public Guid PurchaseId {get;set;}
        public Guid ApplicationId {get;set;}
        public Guid ContractId {get;set;}
        public Guid AllocationId {get;set;}
        public Guid TenantUserId {get;set;}
        public int Slot {get;set;}
        public decimal ApprovedLoanRial {get;set;}
    }
    public sealed class Purchase
    {
        public Guid Id {get;set;}
        public int Uses {get;set;}
        public decimal CapRial {get;set;}
    }

    // Shared transaction lock with the refund writer and activation gate. No mutable
    // membership counter, no UPDATE grant on immutable purchase/ledger tables.
    internal static async Task LockPurchaseAsync(CharkhooneDbContext db,Guid purchaseId,CancellationToken ct)
    {
        var key=$"membership-use:{purchaseId:D}";
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key},0))",ct);
    }

    private static Task<Purchase?> ActivePurchaseAsync(CharkhooneDbContext db,Guid purchaseId,Guid tenantId,CancellationToken ct)=>
        db.Database.SqlQuery<Purchase>($"""
            SELECT p."Id",p."Uses",p."CapRial" FROM membership_purchase_snapshots p
            WHERE p."Id"={purchaseId} AND p."TenantUserId"={tenantId} AND p."FeeRial">0 AND EXISTS (
                SELECT 1 FROM journal_entries j
                WHERE j."ReferenceType"='MembershipRevenueReceipt' AND j."ReferenceId"=p."Id"
                  AND j."ReversalOfJournalEntryId" IS NULL
                  AND NOT EXISTS (SELECT 1 FROM journal_entries r WHERE r."ReversalOfJournalEntryId"=j."Id")
                  AND EXISTS (SELECT 1 FROM journal_lines l JOIN ledger_accounts a ON a."Id"=l."LedgerAccountId"
                    WHERE l."JournalEntryId"=j."Id" AND a."Code"='platform-revenue-membership' AND a."Currency"='IRR'
                      AND l."DebitRial"=0 AND l."CreditRial"=p."FeeRial")
                  AND EXISTS (SELECT 1 FROM journal_lines l JOIN ledger_accounts a ON a."Id"=l."LedgerAccountId"
                    WHERE l."JournalEntryId"=j."Id" AND a."Code"='platform-revenue-receipts-clearing' AND a."Currency"='IRR'
                      AND l."DebitRial"=p."FeeRial" AND l."CreditRial"=0)
                  AND (SELECT count(*) FROM journal_lines l WHERE l."JournalEntryId"=j."Id")=2)
            """).SingleOrDefaultAsync(ct);

    private static Task<Usage?> FindUsageAsync(CharkhooneDbContext db,Guid applicationId,CancellationToken ct)=>
        db.Database.SqlQuery<Usage>($"""
            SELECT "Id","PurchaseId","ApplicationId","ContractId","AllocationId","TenantUserId","Slot","ApprovedLoanRial"
            FROM membership_usages WHERE "ApplicationId"={applicationId}
            """).SingleOrDefaultAsync(ct);

    public async Task<MembershipUsageResult> UseAsync(Guid tenantId,Guid purchaseId,Guid applicationId,DateTimeOffset now,CancellationToken ct=default,bool allowBoundCase=false)
    {
        if(tenantId==Guid.Empty||purchaseId==Guid.Empty||applicationId==Guid.Empty)return new(MembershipUsageOutcome.NotFound);
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var app=await db.CreditApplications.FromSqlInterpolated($"SELECT * FROM credit_applications WHERE \"Id\"={applicationId} FOR UPDATE").AsNoTracking().SingleOrDefaultAsync(ct);
        if(app is null||app.ApplicantUserId!=tenantId)return new(MembershipUsageOutcome.NotFound);
        var bound=app.Status==CreditApplicationStatus.FundingPending&&allowBoundCase
            ?await BoundInitialContributionPolicy.ReadApprovedCaseAsync(db,config,review,app.Id,tenantId,ct):null;
        if(app.Status==CreditApplicationStatus.FundingPending&&bound is null)return new(MembershipUsageOutcome.NotReady);
        await LockPurchaseAsync(db,purchaseId,ct);
        var belongs=await db.Database.SqlQuery<int>($"""SELECT 1 AS "Value" FROM membership_purchase_snapshots WHERE "Id"={purchaseId} AND "TenantUserId"={tenantId}""").SingleOrDefaultAsync(ct);
        if(belongs!=1)return new(MembershipUsageOutcome.NotFound);
        var purchase=await ActivePurchaseAsync(db,purchaseId,tenantId,ct);
        if(purchase is null||bound is not null&&!await BoundInitialContributionPolicy.HasConfirmedMembershipReceiptAsync(db,purchaseId,tenantId,ct))
            return new(MembershipUsageOutcome.NotActive);
        var existing=await FindUsageAsync(db,applicationId,ct);
        var used=await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM membership_usages WHERE "PurchaseId"={purchaseId}""").SingleAsync(ct);
        if(existing is not null)
            return existing.PurchaseId==purchaseId&&existing.TenantUserId==tenantId
                ?new(MembershipUsageOutcome.Existing,existing.Id,Math.Max(0,purchase.Uses-used)):new(MembershipUsageOutcome.Conflict);

        var allocation=await db.FundingAllocations.AsNoTracking().SingleOrDefaultAsync(x=>x.CreditApplicationId==applicationId,ct);
        if((app.Status!=CreditApplicationStatus.ApprovedFunded&&bound is null)||allocation is null||allocation.BankApprovedLoanRial<=0||
            decimal.Truncate(allocation.BankApprovedLoanRial)!=allocation.BankApprovedLoanRial)return new(MembershipUsageOutcome.NotReady);
        var contract=await db.LeaseContracts.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==allocation.ContractId,ct);
        if(contract is null||contract.TenantUserId!=tenantId||contract.CreditApplicationId!=applicationId||
            contract.Status is not (LeaseContractStatus.Draft or LeaseContractStatus.AwaitingFunding or LeaseContractStatus.AwaitingCompletion))
            return new(MembershipUsageOutcome.NotReady);
        var principal=await db.FrozenPrincipals.AsNoTracking().SingleOrDefaultAsync(x=>x.ContractId==contract.Id,ct);
        var freeze=await db.FundPrincipalFreezes.AsNoTracking().SingleOrDefaultAsync(x=>x.FundingAllocationId==allocation.Id,ct);
        var approval=await db.BankApprovals.AsNoTracking().SingleOrDefaultAsync(x=>x.CreditApplicationId==applicationId,ct);
        if(bound is null&&(principal is null||freeze is null||approval is null||approval.Status!="Approved"||
            approval.ApprovedLoanRial!=allocation.BankApprovedLoanRial||string.IsNullOrWhiteSpace(approval.ExternalReference)||
            principal.AmountRial!=allocation.BankApprovedLoanRial||principal.BankId!=allocation.BankId||
            string.IsNullOrWhiteSpace(principal.FundReference)||freeze.Status!="Confirmed"||
            freeze.FundReference!=principal.FundReference||string.IsNullOrWhiteSpace(freeze.ExternalReference)))
            return new(MembershipUsageOutcome.NotReady);
        if(bound is not null&&(bound.Allocation.Id!=allocation.Id||bound.Contract.Id!=contract.Id))return new(MembershipUsageOutcome.NotReady);
        if(allocation.BankApprovedLoanRial>purchase.CapRial)return new(MembershipUsageOutcome.OverCap);
        if(used>=purchase.Uses)return new(MembershipUsageOutcome.Exhausted);
        var usageId=Guid.NewGuid();
        var count=await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO membership_usages ("Id","PurchaseId","ApplicationId","ContractId","AllocationId","TenantUserId","Slot","ApprovedLoanRial","UsedAtUtc")
            VALUES ({usageId},{purchaseId},{applicationId},{contract.Id},{allocation.Id},{tenantId},{used+1},{allocation.BankApprovedLoanRial},{now})
            ON CONFLICT DO NOTHING
            """,ct);
        if(count!=1)return new(MembershipUsageOutcome.Conflict);
        db.AuditEvents.Add(new AuditEventRow {Id=Guid.NewGuid(),AggregateId=applicationId,AggregateType="CreditApplication",
            ActorId=$"user:{tenantId:D}",Action="membership_usage_recorded",Reason=$"purchase:{purchaseId:D};usage:{usageId:D}",OccurredAtUtc=now});
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(MembershipUsageOutcome.Used,usageId,purchase.Uses-used-1);
    }

    // Called within the funding/activation transaction only after explicit feature opt-in.
    internal static async Task<bool> HasValidBindingAsync(CharkhooneDbContext db,FundingAllocationRow allocation,Guid tenantId,CancellationToken ct)
    {
        var usage=await FindUsageAsync(db,allocation.CreditApplicationId,ct);
        if(usage is null||usage.TenantUserId!=tenantId||usage.AllocationId!=allocation.Id||
            usage.ContractId!=allocation.ContractId||usage.ApprovedLoanRial!=allocation.BankApprovedLoanRial)return false;
        await LockPurchaseAsync(db,usage.PurchaseId,ct);
        var purchase=await ActivePurchaseAsync(db,usage.PurchaseId,tenantId,ct);
        return purchase is not null&&usage.Slot<=purchase.Uses&&usage.ApprovedLoanRial<=purchase.CapRial;
    }
}
