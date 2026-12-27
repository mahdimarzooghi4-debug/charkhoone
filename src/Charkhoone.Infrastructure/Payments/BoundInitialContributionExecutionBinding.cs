using Charkhoone.Application.Payments;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Payments;

// Identity-only binding on every claim/reconciliation; recheck current case,
// exact paid membership and prior receipt only before first reservation.
public static class BoundInitialContributionExecutionBinding
{
    private sealed class Row
    {
        public Guid Id{get;set;}public Guid FundingAllocationId{get;set;}public Guid BankApprovalId{get;set;}public Guid ApplicationId{get;set;}
        public Guid ContractId{get;set;}public Guid BankPartnerId{get;set;}public Guid TenantUserId{get;set;}public Guid BrokerageId{get;set;}
        public Guid MembershipUsageId{get;set;}public Guid? SettlementPartyId{get;set;}public string Purpose{get;set;}="";
        public decimal AmountRial{get;set;}
    }
    private static Task<Row?> Read(CharkhooneDbContext db,Guid id,CancellationToken ct)=>db.Database.SqlQuery<Row>($"""
        SELECT "Id","FundingAllocationId","BankApprovalId","ApplicationId","ContractId","BankPartnerId","TenantUserId","BrokerageId","MembershipUsageId",
            "SettlementPartyId","Purpose","AmountRial" FROM public.bound_initial_contribution_requests WHERE "Id"={id}
        """).SingleOrDefaultAsync(ct);
    private static async Task<bool> Fenced(CharkhooneDbContext db,ApprovedPaymentIntent i,CancellationToken ct)
    {
        if(i.ContractId is not {} contract||i.Purpose is not (ApprovedPaymentPurpose.TenantContribution or ApprovedPaymentPurpose.BrokeragePlacement))return false;
        return await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM public.bound_initial_contribution_fence f WHERE f."ContractId"={contract} AND
                ({i.Purpose==ApprovedPaymentPurpose.TenantContribution} OR f."ApplicationStatus"='FundingPending')) AS "Value"
            """).SingleAsync(ct);
    }
    private static bool Exact(ApprovedPaymentIntent i,Row r)=>i.InstructionId==r.Id&&i.Purpose.ToString()==r.Purpose&&i.ContractId==r.ContractId&&
        i.AmountRial==r.AmountRial&&i.Currency=="IRR"&&i.ApprovalId!=r.Id&&i.ApprovalId!=r.BankApprovalId&&i.ApprovalId!=r.FundingAllocationId&&i.ApprovalId!=r.MembershipUsageId&&
        ((i.Purpose==ApprovedPaymentPurpose.TenantContribution&&i.Source.Kind==PaymentPartyKind.Tenant&&i.Source.PartyId==r.TenantUserId&&
           i.Destination.Kind==PaymentPartyKind.CharKhooneSettlement&&i.Mode==ProviderPaymentMode.GatewayCollection)
        ||(i.Purpose==ApprovedPaymentPurpose.BrokeragePlacement&&i.Source.Kind==PaymentPartyKind.CharKhooneSettlement&&i.Source.PartyId==r.SettlementPartyId&&
           i.Destination.Kind==PaymentPartyKind.Brokerage&&i.Destination.PartyId==r.BrokerageId&&i.Mode==ProviderPaymentMode.AuthorizedTransfer));
    public static async Task<bool> MatchesAsync(CharkhooneDbContext db,ApprovedPaymentIntent i,CancellationToken ct)
    {
        var row=await Read(db,i.InstructionId,ct);return row is not null?Exact(i,row):!await Fenced(db,i,ct);
    }
    public static async Task<bool> IsCurrentAsync(CharkhooneDbContext db,ApprovedPaymentIntent i,CancellationToken ct)
    {
        var row=await Read(db,i.InstructionId,ct);
        if(row is null)return !await Fenced(db,i,ct);
        if(db.Database.CurrentTransaction is null||!Exact(i,row))return false;
        if(await db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM credit_applications WHERE "Id"={row.ApplicationId} FOR UPDATE""").SingleOrDefaultAsync(ct)==Guid.Empty)return false;
        if(await db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM central_bank_directory WHERE "Id"={row.BankPartnerId} FOR UPDATE""").SingleOrDefaultAsync(ct)==Guid.Empty)return false;
        if(await db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM brokerage_partners WHERE "Id"={row.BrokerageId} AND "IsActive" FOR SHARE""").SingleOrDefaultAsync(ct)==Guid.Empty)return false;
        return await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM public.bound_initial_contribution_requests q WHERE q."Id"={row.Id}
                AND public.bound_initial_contribution_request_is_current(q)) AS "Value"
            """).SingleAsync(ct);
    }
}
