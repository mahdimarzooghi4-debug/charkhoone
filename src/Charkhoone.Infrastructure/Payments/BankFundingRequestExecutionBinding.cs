using Charkhoone.Application.Payments;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Payments;

// Never authorizes an execution: only exact immutable semantic request matching
// and current relational readiness. The real payment authority must separately
// authenticate signed current review/consent, mandate, accounts and actual funds.
public static class BankFundingRequestExecutionBinding
{
    private sealed class Binding
    {
        public Guid Id { get; set; }
        public Guid BankApprovalId { get; set; }
        public Guid FundingAllocationId { get; set; }
        public Guid ContractId { get; set; }
        public Guid CreditApplicationId { get; set; }
        public Guid BankPartnerId { get; set; }
        public Guid BrokerageId { get; set; }
        public decimal AmountRial { get; set; }
    }

    private static Task<Binding?> Read(CharkhooneDbContext db, Guid id, CancellationToken ct) =>
        db.Database.SqlQuery<Binding>($"""
            SELECT "Id","BankApprovalId","FundingAllocationId","ContractId","CreditApplicationId","BankPartnerId","BrokerageId","AmountRial"
            FROM public.bank_funding_payment_requests WHERE "Id"={id}
            """).SingleOrDefaultAsync(ct);

    private static async Task<bool> IsBoundContract(CharkhooneDbContext db, Guid? contract, CancellationToken ct)
    {
        if (contract is null) return false;
        return await db.Database.SqlQuery<bool>($"""
            SELECT (
                EXISTS(SELECT 1 FROM lease_contracts c JOIN credit_application_brokerage_bindings b ON b."ApplicationId"=c."CreditApplicationId" WHERE c."Id"={contract.Value})
                OR EXISTS(SELECT 1 FROM lease_contracts c JOIN bank_loan_plan_versions v ON v."PlanId"=c."BankLoanPlanId" AND v."Version"=c."BankLoanPlanVersion"
                    JOIN bank_loan_plan_brokerage_bindings b ON b."PlanVersionId"=v."Id" WHERE c."Id"={contract.Value})
                OR EXISTS(SELECT 1 FROM lease_contracts c JOIN credit_applications a ON a."Id"=c."CreditApplicationId"
                    JOIN bank_loan_plan_versions v ON v."PlanId"=a."BankLoanPlanId" AND v."Version"=a."BankLoanPlanVersion"
                    JOIN bank_loan_plan_brokerage_bindings b ON b."PlanVersionId"=v."Id" WHERE c."Id"={contract.Value})
            ) AS "Value"
            """).SingleAsync(ct);
    }

    private static bool Exact(ApprovedPaymentIntent i, Binding b) =>
        i.Purpose == ApprovedPaymentPurpose.BankFunding && i.ContractId == b.ContractId && i.Source.Kind == PaymentPartyKind.Bank
        && i.Source.PartyId == b.BankPartnerId && i.Destination.Kind == PaymentPartyKind.Brokerage && i.Destination.PartyId == b.BrokerageId
        && i.AmountRial == b.AmountRial && i.Currency == "IRR" && i.Mode == ProviderPaymentMode.AuthorizedTransfer
        && i.ApprovalId != b.Id && i.ApprovalId != b.BankApprovalId && i.ApprovalId != b.FundingAllocationId;

    // Immutable identity applies on first claim, query retry and finalization.
    // Previously shipped unbound routes remain unchanged; a bound case never
    // falls back to those routes even when its accepted proof is missing.
    public static async Task<bool> MatchesAsync(CharkhooneDbContext db, ApprovedPaymentIntent intent, CancellationToken ct)
    {
        var binding = await Read(db, intent.InstructionId, ct);
        if (binding is not null) return Exact(intent, binding);
        return intent.Purpose != ApprovedPaymentPurpose.BankFunding || !await IsBoundContract(db, intent.ContractId, ct);
    }

    // Call before first reservation, not before querying an already-reserved
    // provider attempt. Cooperate with application -> bank -> brokerage locks.
    public static async Task<bool> IsCurrentAsync(CharkhooneDbContext db, ApprovedPaymentIntent intent, CancellationToken ct)
    {
        var binding = await Read(db, intent.InstructionId, ct);
        if (binding is null) return await MatchesAsync(db, intent, ct);
        if (db.Database.CurrentTransaction is null || !Exact(intent, binding)) return false;
        if (await db.Database.SqlQuery<Guid>($"""
            SELECT "Id" AS "Value" FROM credit_applications WHERE "Id"={binding.CreditApplicationId} FOR UPDATE
            """).SingleOrDefaultAsync(ct) == Guid.Empty) return false;
        if (await db.Database.SqlQuery<Guid>($"""
            SELECT "Id" AS "Value" FROM central_bank_directory WHERE "Id"={binding.BankPartnerId} FOR UPDATE
            """).SingleOrDefaultAsync(ct) == Guid.Empty) return false;
        if (await db.Database.SqlQuery<Guid>($"""
            SELECT "Id" AS "Value" FROM brokerage_partners WHERE "Id"={binding.BrokerageId} AND "IsActive" FOR SHARE
            """).SingleOrDefaultAsync(ct) == Guid.Empty) return false;
        return await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM public.bank_funding_payment_requests q WHERE q."Id"={binding.Id}
                AND public.bank_funding_request_is_current(q)) AS "Value"
            """).SingleAsync(ct);
    }
}
