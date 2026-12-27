using Charkhoone.Application.Payments;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Payments;

// A semantic request proves exact canonical payer/month/amount only. A real
// separately trusted authority still establishes current execution permission,
// gateway mandate, verified payer and settlement accounts. No provider here.
public static class StructuredMonthlyCollectionExecutionBinding
{
    private static bool Monthly(ApprovedPaymentPurpose purpose)=>purpose is ApprovedPaymentPurpose.TenantMonthly or ApprovedPaymentPurpose.OrganizationShare;
    private static Task<bool> IsStructuredAsync(CharkhooneDbContext db,Guid contract,CancellationToken ct)=>
        db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM public.structured_collection_fenced_contracts WHERE "ContractId"={contract}) AS "Value"
            """).SingleAsync(ct);
    public sealed class RequestRow
    {
        public Guid Id{get;set;}public Guid ContractId{get;set;}public string Purpose{get;set;}="";
        public Guid PayerPartyId{get;set;}public decimal AmountRial{get;set;}
    }
    public static async Task<bool> MatchesAsync(CharkhooneDbContext db,ApprovedPaymentIntent i,CancellationToken ct)
    {
        var row=await db.Database.SqlQuery<RequestRow>($"""
            SELECT "Id","ContractId","Purpose","PayerPartyId","AmountRial" FROM public.structured_monthly_collection_requests WHERE "Id"={i.InstructionId}
            """).SingleOrDefaultAsync(ct);
        var structured=Monthly(i.Purpose)&&i.ContractId is {} contract&&await IsStructuredAsync(db,contract,ct);
        if(row is null)return !structured;
        return structured&&row.Id==i.InstructionId&&row.ContractId==i.ContractId&&row.Purpose==i.Purpose.ToString()&&
            row.PayerPartyId==i.Source.PartyId&&row.AmountRial==i.AmountRial&&i.ApprovalId!=row.Id;
    }
    // Re-check due/previous exact confirmed shares only before FIRST submission.
    // Already claimed payment recovery stays query-only and independently reconcilable.
    public static async Task<bool> IsCurrentAsync(CharkhooneDbContext db,ApprovedPaymentIntent i,DateTimeOffset now,CancellationToken ct)
    {
        if(!Monthly(i.Purpose)||i.ContractId is not {} contract||!await IsStructuredAsync(db,contract,ct))return true;
        return await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM public.structured_monthly_collection_read r WHERE r."RequestId"={i.InstructionId}
              AND r."ContractId"={contract} AND r."Purpose"={i.Purpose.ToString()} AND r."PayerPartyId"={i.Source.PartyId} AND r."AmountRial"={i.AmountRial}
              AND r."ContractStatus"='Active' AND r."DueAtUtc"<={now} AND r."RequestedAtUtc"<={now} AND r."PaidRial" IS NULL
              AND NOT EXISTS(SELECT 1 FROM public.structured_monthly_collection_read older WHERE older."ContractId"=r."ContractId"
                AND older."Purpose"=r."Purpose" AND older."ContractMonthNumber"<r."ContractMonthNumber" AND older."AmountRial">0 AND older."PaidRial" IS NULL)) AS "Value"
            """).SingleAsync(ct);
    }
}
