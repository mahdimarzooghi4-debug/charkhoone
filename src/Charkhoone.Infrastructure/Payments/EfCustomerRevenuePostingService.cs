using System.Text.Json;
using Charkhoone.Domain.Finance;
using Charkhoone.Domain.Payments;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Payments;

// Trusted backend boundary. No public payment confirmation or simulated receipt endpoint.
public sealed class EfCustomerRevenuePostingService(CharkhooneDbContext db)
{
    public const string MembershipReceiptOperation = "platform_membership_fee_receipt";
    public const string MembershipAggregate = "MembershipPurchase";
    public const string OwnerReceiptOperation = "platform_owner_fee_receipt";
    public const string OwnerAggregate = "LeaseContract";
    private const decimal OwnerFeeRate = FinancingEstimateCalculator.OwnerServiceFeeRate;

    public sealed class Purchase
    {
        public Guid Id {get;set;}
        public Guid TenantUserId {get;set;}
        public Guid PlanId {get;set;}
        public int PlanRevision {get;set;}
        public string Name {get;set;}="";
        public int Uses {get;set;}
        public decimal CapRial {get;set;}
        public decimal FeeRial {get;set;}
        public DateTimeOffset CapturedAtUtc {get;set;}
    }

    // The caller must bind the tenant to an authenticated, authorized purchase flow.
    // This captures price and entitlements; it does not grant paid membership.
    public async Task<Purchase?> CapturePurchaseAsync(Guid purchaseId,Guid tenantId,Guid planId,int revision,
        DateTimeOffset now,CancellationToken ct=default)
    {
        if(purchaseId==Guid.Empty||tenantId==Guid.Empty||planId==Guid.Empty||revision<1)return null;
        // The exact bound membership preparation path holds the signed case
        // and bank locks for the complete semantic purchase snapshot.
        await using var tx=db.Database.CurrentTransaction is null?await db.Database.BeginTransactionAsync(ct):null;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO membership_purchase_snapshots ("Id","TenantUserId","PlanId","PlanRevision","Name","Uses","CapRial","FeeRial","CapturedAtUtc")
            SELECT {purchaseId},{tenantId},"Id","Revision","Name","Uses","CapRial","FeeRial",{now}
            FROM membership_plan_catalog WHERE "Id"={planId} AND "Revision"={revision} AND "Status"='Published'
            AND EXISTS (SELECT 1 FROM users WHERE "Id"={tenantId})
            ON CONFLICT ("Id") DO NOTHING
            """,ct);
        var purchase=await ReadPurchaseAsync(purchaseId,ct);
        if(purchase is null||purchase.TenantUserId!=tenantId||purchase.PlanId!=planId||purchase.PlanRevision!=revision)return null;
        if(tx is not null)await tx.CommitAsync(ct);
        return purchase;
    }

    public async Task<PartnerRevenuePostingResult> PostMembershipAsync(Guid receiptId,Guid purchaseId,Guid tenantId,
        DateTimeOffset now,CancellationToken ct=default)
    {
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var receipt=await ReadReceiptAsync(receiptId,MembershipReceiptOperation,MembershipAggregate,purchaseId,now,ct);
        var purchase=await ReadPurchaseAsync(purchaseId,ct);
        if(receipt is null||purchase is null||tenantId!=purchase.TenantUserId||purchase.FeeRial<=0||
            receipt.AmountRial!=purchase.FeeRial||receipt.CreatedAtUtc<purchase.CapturedAtUtc)return Invalid();
        var snapshot=JsonSerializer.Serialize(new {ReceiptId=receipt.Id,purchase.Id,purchase.TenantUserId,
            purchase.PlanId,purchase.PlanRevision,purchase.Name,purchase.FeeRial,purchase.Uses,purchase.CapRial,
            receipt.Provider,receipt.ExternalReference});
        return await PlatformRevenueJournal.PostAsync(db,receipt,"MembershipRevenueReceipt",purchase.Id,
            "platform-revenue-membership","Membership fee revenue",snapshot,purchase.FeeRial,now,tx,ct);
    }

    // Eligible gross receipt and actual withheld/paid fee must come from the trusted owner
    // settlement adapter. Never derive this fee from a loan principal or a tenant payment.
    public async Task<PartnerRevenuePostingResult> PostOwnerAsync(Guid receiptId,Guid contractId,Guid ownerId,
        decimal eligibleGrossRial,DateTimeOffset now,CancellationToken ct=default)
    {
        if(eligibleGrossRial<=0||eligibleGrossRial>1000000000000000m||
            decimal.Truncate(eligibleGrossRial)!=eligibleGrossRial)return Invalid();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var receipt=await ReadReceiptAsync(receiptId,OwnerReceiptOperation,OwnerAggregate,contractId,now,ct);
        var owner=await db.LeaseContracts.AsNoTracking().Where(x=>x.Id==contractId).Select(x=>x.OwnerUserId).SingleOrDefaultAsync(ct);
        var expected=RialAmountPolicy.FloorToWholeRial(eligibleGrossRial*OwnerFeeRate);
        if(receipt is null||ownerId==Guid.Empty||owner!=ownerId||expected<=0||receipt.AmountRial!=expected)return Invalid();
        var snapshot=JsonSerializer.Serialize(new {ReceiptId=receipt.Id,ContractId=contractId,OwnerId=ownerId,
            EligibleGrossRial=eligibleGrossRial,RatePercent=OwnerFeeRate*100m,FeeRial=expected,receipt.Provider,receipt.ExternalReference});
        return await PlatformRevenueJournal.PostAsync(db,receipt,"OwnerRevenueReceipt",receipt.Id,
            "platform-revenue-owner-fee","Owner service fee revenue",snapshot,expected,now,tx,ct);
    }

    private Task<Purchase?> ReadPurchaseAsync(Guid purchaseId,CancellationToken ct)=>
        db.Database.SqlQuery<Purchase>($"""
            SELECT "Id","TenantUserId","PlanId","PlanRevision","Name","Uses","CapRial","FeeRial","CapturedAtUtc"
            FROM membership_purchase_snapshots WHERE "Id"={purchaseId}
            """).SingleOrDefaultAsync(ct);

    private async Task<ExternalTransactionRow?> ReadReceiptAsync(Guid id,string operation,string aggregate,Guid aggregateId,
        DateTimeOffset now,CancellationToken ct)
    {
        if(id==Guid.Empty||aggregateId==Guid.Empty)return null;
        var receipt=await db.ExternalTransactions.FromSqlInterpolated(
            $"SELECT * FROM external_transactions WHERE \"Id\"={id} FOR UPDATE").AsNoTracking().SingleOrDefaultAsync(ct);
        return receipt is not null && receipt.Status==ExternalTransactionStatus.Succeeded &&
            receipt.OperationType==operation && receipt.AggregateType==aggregate && receipt.AggregateId==aggregateId &&
            receipt.Currency=="IRR" && !string.IsNullOrWhiteSpace(receipt.Provider) &&
            !string.IsNullOrWhiteSpace(receipt.ExternalReference) && receipt.UpdatedAtUtc<=now ? receipt:null;
    }

    private static PartnerRevenuePostingResult Invalid()=>new(PartnerRevenuePostingOutcome.InvalidEvidence);
}
