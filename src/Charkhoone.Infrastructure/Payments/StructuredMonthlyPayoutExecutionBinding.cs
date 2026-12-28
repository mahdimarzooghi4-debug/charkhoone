using Charkhoone.Application.Payments;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Payments;

// Canonical destination/amount proof only; separate trusted approval, available
// funds reservation and verified source/destination account remain necessary.
public static class StructuredMonthlyPayoutExecutionBinding
{
    private static bool Payout(ApprovedPaymentPurpose p)=>p is ApprovedPaymentPurpose.OwnerPayout or ApprovedPaymentPurpose.BankRemittance;
    private static Task<bool> IsStructuredAsync(CharkhooneDbContext db,Guid contract,CancellationToken ct)=>
        db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM public.structured_collection_fenced_contracts WHERE "ContractId"={contract}) AS "Value"
            """).SingleAsync(ct);
    public sealed class RequestRow
    {
        public Guid Id{get;set;}public Guid ContractId{get;set;}public string Purpose{get;set;}="";
        public Guid PayeePartyId{get;set;}public decimal AmountRial{get;set;}
    }
    public static async Task<bool> MatchesAsync(CharkhooneDbContext db,ApprovedPaymentIntent i,CancellationToken ct)
    {
        var row=await db.Database.SqlQuery<RequestRow>($"""
            SELECT "Id","ContractId","Purpose","PayeePartyId","AmountRial" FROM public.structured_monthly_payout_requests WHERE "Id"={i.InstructionId}
            """).SingleOrDefaultAsync(ct);
        if(await BankInterestRetention.IsBoundAsync(db,i,ct)&&await BankInterestRetention.QuoteAsync(db,i,ct) is null)return false;
        var structured=Payout(i.Purpose)&&i.ContractId is {} contract&&await IsStructuredAsync(db,contract,ct);
        return row is null?!structured:structured&&ApprovedPaymentRouting.IsValid(i)&&row.Id==i.InstructionId&&row.ContractId==i.ContractId&&
            row.Purpose==i.Purpose.ToString()&&row.PayeePartyId==i.Destination.PartyId&&row.AmountRial==i.AmountRial&&i.ApprovalId!=row.Id;
    }
    public static async Task<bool> IsCurrentAsync(CharkhooneDbContext db,ApprovedPaymentIntent i,DateTimeOffset now,CancellationToken ct)
    {
        if(await BankInterestRetention.IsBoundAsync(db,i,ct)&&!await BankInterestRetention.CanClaimAsync(db,i,ct))return false;
        if(!Payout(i.Purpose)||i.ContractId is not {} contract||!await IsStructuredAsync(db,contract,ct))return true;
        return await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM public.structured_monthly_payout_read WHERE "ContractId"={contract} AND "RequestId"={i.InstructionId}
              AND "Purpose"={i.Purpose.ToString()} AND "PayeePartyId"={i.Destination.PartyId} AND "AmountRial"={i.AmountRial}
              AND "ContractStatus"='Active' AND "DueAtUtc"<={now} AND "RequestedAtUtc"<={now} AND "PaidRial" IS NULL) AS "Value"
            """).SingleAsync(ct);
    }
}
