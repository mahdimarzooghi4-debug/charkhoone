using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Charkhoone.Application.Payments;

// This is deliberately one narrow, explicitly approved funding topology,
// not the general CharKhoone pricing formula. The actual contract snapshot
// does not currently state tenant collection, organization share amount or
// brokerage placement. Collection-only plans cannot be inferred by adding
// legacy owner/bank obligations; they require a separate exact approval.
public enum MonthlyLegFundingModel { CollectionOnlyV1=1 }
public enum MonthlyLegPlanOutcome { Blocked, UnsupportedTerms, Conflict, Prepared, Existing }

public sealed record MonthlyLegOrganizationAcceptance(Guid AcceptanceId,Guid OrganizationId,Guid PlanVersionId,int ShareBps);

// Exact facts independently read from the immutable contract, accepted
// bank-plan brokerage destination and existing monthly obligation/snapshot.
public sealed record MonthlyLegBaseFacts(
    Guid ObligationId, Guid ContractId, Guid PlanVersionId, Guid RelationshipId, Guid BankPartnerId, Guid BrokerageId,
    Guid TenantPartyId, Guid OwnerPartyId, bool OrganizationalPlan, int Month, DateTimeOffset DueAtUtc,
    DateTimeOffset TermsCapturedAtUtc, string TermsSourceReference, string OwnerBeneficiaryReference, string BankBeneficiaryReference,
    decimal OwnerPaymentRial,decimal BankInterestRial,Guid? LegacyOwnerInstructionId,Guid? LegacyBankInstructionId);

// A trusted authority must read this explicit approved amount/source
// extension from persisted evidence, not infer any missing amount or accept
// an HTTP body. Organizational cases require a separately captured immutable
// acceptance on the exact contract; a currently active acceptance is not it.
public sealed record MonthlyLegApprovedTerms(
    Guid ApprovalId,Guid ObligationId,Guid ContractId,Guid PlanVersionId,Guid RelationshipId,Guid BankPartnerId,Guid BrokerageId,
    Guid TenantPartyId,Guid OwnerPartyId,Guid SettlementPartyId, int Month,DateTimeOffset DueAtUtc,
    DateTimeOffset TermsCapturedAtUtc,string TermsSourceReference,string OwnerBeneficiaryReference,string BankBeneficiaryReference,
    MonthlyLegFundingModel FundingModel,MonthlyLegOrganizationAcceptance? Organization,
    decimal CollectionTotalRial,decimal TenantCollectionRial,decimal OrganizationCollectionRial,
    decimal OwnerPayoutRial,decimal BankRemittanceRial,decimal BrokeragePlacementRial);

public sealed record MonthlyPaymentLeg(
    Guid LegId,ApprovedPaymentPurpose Purpose,PaymentPartyKind SourceKind,Guid SourcePartyId,
    PaymentPartyKind DestinationKind,Guid DestinationPartyId,ProviderPaymentMode Mode,decimal AmountRial,Guid? LegacyInstructionId);

public sealed record MonthlyPaymentLegPlan(
    Guid PlanId,string PolicyVersion,string TermsFingerprint,MonthlyLegBaseFacts Facts,MonthlyLegApprovedTerms Approval,
    IReadOnlyList<MonthlyPaymentLeg> Legs);

public sealed record MonthlyLegPlanResult(MonthlyLegPlanOutcome Outcome, MonthlyPaymentLegPlan? Plan=null);

// The reservation is a current, independently persisted funds hold from
// the actual verified settlement account, with a plan-wide allocation over
// all payout legs. Merely confirming a collection does not prove usable
// balance (the gateway and payout account may differ). No frozen principal,
// other contract balance or unverified brokerage proceeds count in this slice.
public sealed record MonthlyLegReservedAmount(Guid LegId,decimal AmountRial);
public sealed record MonthlyLegFundsReservation(
    Guid ReservationId,Guid PlanId,Guid SettlementPartyId,Guid SourceAccountBindingId,
    decimal ConfirmedPlanCollectionRial,decimal ReservedTotalRial,decimal AvailableBalanceAtReservationRial,
    Guid RequestedPayoutLegId,decimal UnconsumedForRequestedLegRial,IReadOnlyList<Guid> SourceCollectionLegIds,IReadOnlyList<MonthlyLegReservedAmount> PayoutAllocations);
public sealed record MonthlyLegConfirmedCollection(Guid LegId,decimal AmountRial,Guid ExternalTransactionId,Guid JournalEntryId);
public sealed record MonthlyPayoutFundingCandidate(
    Guid PlanId,Guid LegId,Guid ReservationId,Guid SourceAccountBindingId,decimal AmountRial);

public static class MonthlyPaymentLegPolicy
{
    public const string Version="monthly-collection-only-v1";

    public static MonthlyPaymentLegPlan? Build(MonthlyLegBaseFacts facts,MonthlyLegApprovedTerms? approval)
    {
        if(approval is null || approval.ApprovalId==Guid.Empty || approval.SettlementPartyId==Guid.Empty ||
            facts.ObligationId==Guid.Empty || facts.ContractId==Guid.Empty || facts.PlanVersionId==Guid.Empty ||
            facts.RelationshipId==Guid.Empty || facts.BankPartnerId==Guid.Empty || facts.BrokerageId==Guid.Empty ||
            facts.TenantPartyId==Guid.Empty || facts.OwnerPartyId==Guid.Empty || facts.TenantPartyId==facts.OwnerPartyId ||
            facts.Month is <1 or >12 || string.IsNullOrWhiteSpace(facts.TermsSourceReference) ||
            string.IsNullOrWhiteSpace(facts.OwnerBeneficiaryReference) || string.IsNullOrWhiteSpace(facts.BankBeneficiaryReference) ||
            approval.ObligationId!=facts.ObligationId || approval.ContractId!=facts.ContractId ||
            approval.PlanVersionId!=facts.PlanVersionId || approval.RelationshipId!=facts.RelationshipId ||
            approval.BankPartnerId!=facts.BankPartnerId || approval.BrokerageId!=facts.BrokerageId ||
            approval.TenantPartyId!=facts.TenantPartyId || approval.OwnerPartyId!=facts.OwnerPartyId ||
            approval.SettlementPartyId==facts.TenantPartyId || approval.SettlementPartyId==facts.OwnerPartyId ||
            approval.SettlementPartyId==facts.BankPartnerId || approval.SettlementPartyId==facts.BrokerageId ||
            approval.Month!=facts.Month || approval.DueAtUtc!=facts.DueAtUtc || approval.TermsCapturedAtUtc!=facts.TermsCapturedAtUtc ||
            approval.TermsSourceReference!=facts.TermsSourceReference || approval.OwnerBeneficiaryReference!=facts.OwnerBeneficiaryReference ||
            approval.BankBeneficiaryReference!=facts.BankBeneficiaryReference || approval.FundingModel!=MonthlyLegFundingModel.CollectionOnlyV1 ||
            approval.OwnerPayoutRial!=facts.OwnerPaymentRial || approval.BankRemittanceRial!=facts.BankInterestRial ||
            !Whole(facts.OwnerPaymentRial) || !Whole(facts.BankInterestRial) ||
            (facts.OwnerPaymentRial==0&&facts.BankInterestRial==0) ||
            (facts.OwnerPaymentRial>0)!=facts.LegacyOwnerInstructionId.HasValue || facts.LegacyOwnerInstructionId==Guid.Empty ||
            (facts.BankInterestRial>0)!=facts.LegacyBankInstructionId.HasValue || facts.LegacyBankInstructionId==Guid.Empty ||
            (facts.LegacyOwnerInstructionId.HasValue && facts.LegacyOwnerInstructionId==facts.LegacyBankInstructionId) ||
            approval.CollectionTotalRial<=0 || !Whole(approval.CollectionTotalRial) ||
            !Whole(approval.TenantCollectionRial) || !Whole(approval.OrganizationCollectionRial) ||
            !Whole(approval.OwnerPayoutRial)||!Whole(approval.BankRemittanceRial)||!Whole(approval.BrokeragePlacementRial))
            return null;

        var total=new BigInteger(approval.CollectionTotalRial);
        // No arithmetic is a substitute for trusted amount inputs. These are
        // conservation checks of the explicitly approved collection-only
        // topology, not a formula for the user's general business model.
        if(total!=new BigInteger(approval.TenantCollectionRial)+new BigInteger(approval.OrganizationCollectionRial) ||
            total!=new BigInteger(approval.OwnerPayoutRial)+new BigInteger(approval.BankRemittanceRial)+new BigInteger(approval.BrokeragePlacementRial))
            return null;
        if(facts.OrganizationalPlan)
        {
            var org=approval.Organization;
            if(org is null || org.AcceptanceId==Guid.Empty || org.OrganizationId==Guid.Empty ||
                org.PlanVersionId!=facts.PlanVersionId || org.OrganizationId==approval.SettlementPartyId || org.ShareBps is <0 or >10000 ||
                new BigInteger(approval.OrganizationCollectionRial)*10000!=total*org.ShareBps)
                return null; // No rounding rule has been approved.
        }
        else if(approval.Organization is not null || approval.OrganizationCollectionRial!=0) return null;

        // Distinct immutable canonical ID per obligation/version/purpose, not
        // an id derived from a mutable amount or the legacy instruction key.
        var planId=StableId(facts.ObligationId,"plan");
        var legs=new List<MonthlyPaymentLeg>(5);
        void Add(ApprovedPaymentPurpose purpose,PaymentPartyKind sourceKind,Guid source,
            PaymentPartyKind destinationKind,Guid destination,ProviderPaymentMode mode,decimal amount,Guid? legacy=null)
        {
            if(amount==0)return;
            legs.Add(new(StableId(facts.ObligationId,purpose.ToString()),purpose,sourceKind,source,destinationKind,destination,mode,amount,legacy));
        }
        Add(ApprovedPaymentPurpose.TenantMonthly,PaymentPartyKind.Tenant,facts.TenantPartyId,PaymentPartyKind.CharKhooneSettlement,
            approval.SettlementPartyId,ProviderPaymentMode.GatewayCollection,approval.TenantCollectionRial);
        if(approval.Organization is { } o)
            Add(ApprovedPaymentPurpose.OrganizationShare,PaymentPartyKind.Organization,o.OrganizationId,PaymentPartyKind.CharKhooneSettlement,
                approval.SettlementPartyId,ProviderPaymentMode.GatewayCollection,approval.OrganizationCollectionRial);
        Add(ApprovedPaymentPurpose.OwnerPayout,PaymentPartyKind.CharKhooneSettlement,approval.SettlementPartyId,
            PaymentPartyKind.Owner,facts.OwnerPartyId,ProviderPaymentMode.AuthorizedTransfer,approval.OwnerPayoutRial,facts.LegacyOwnerInstructionId);
        Add(ApprovedPaymentPurpose.BankRemittance,PaymentPartyKind.CharKhooneSettlement,approval.SettlementPartyId,
            PaymentPartyKind.Bank,facts.BankPartnerId,ProviderPaymentMode.AuthorizedTransfer,approval.BankRemittanceRial,facts.LegacyBankInstructionId);
        Add(ApprovedPaymentPurpose.BrokeragePlacement,PaymentPartyKind.CharKhooneSettlement,approval.SettlementPartyId,
            PaymentPartyKind.Brokerage,facts.BrokerageId,ProviderPaymentMode.AuthorizedTransfer,approval.BrokeragePlacementRial);
        if(planId==Guid.Empty||legs.Any(x=>x.LegId==Guid.Empty||x.LegId==planId||x.LegId==facts.ObligationId || x.LegId==facts.LegacyOwnerInstructionId || x.LegId==facts.LegacyBankInstructionId) ||
            legs.Select(x=>x.LegId).Distinct().Count()!=legs.Count)return null;
        // Exact captured terms and approval fingerprint (not exposed to a panel).
        // Normalize UTC timestamps for deterministic replay.
        var f=facts with{DueAtUtc=facts.DueAtUtc.ToUniversalTime(),TermsCapturedAtUtc=facts.TermsCapturedAtUtc.ToUniversalTime(),
            OwnerPaymentRial=CanonicalWhole(facts.OwnerPaymentRial),BankInterestRial=CanonicalWhole(facts.BankInterestRial)};
        var a=approval with{DueAtUtc=approval.DueAtUtc.ToUniversalTime(),TermsCapturedAtUtc=approval.TermsCapturedAtUtc.ToUniversalTime(),
            CollectionTotalRial=CanonicalWhole(approval.CollectionTotalRial),TenantCollectionRial=CanonicalWhole(approval.TenantCollectionRial),
            OrganizationCollectionRial=CanonicalWhole(approval.OrganizationCollectionRial),OwnerPayoutRial=CanonicalWhole(approval.OwnerPayoutRial),
            BankRemittanceRial=CanonicalWhole(approval.BankRemittanceRial),BrokeragePlacementRial=CanonicalWhole(approval.BrokeragePlacementRial)};
        var encoded=JsonSerializer.SerializeToUtf8Bytes(new{version=Version,facts=f,approval=a});
        string fingerprint;try{fingerprint=Convert.ToHexString(SHA256.HashData(encoded)).ToLowerInvariant();}
        finally{CryptographicOperations.ZeroMemory(encoded);}
        return new(planId,Version,fingerprint,f,a,legs);
    }

    /// <summary>
    /// Pure readiness policy for the explicit collection-only plan. Authority
    /// must independently read each confirmed collection from existing provider
    /// reconciliation + posted journal, and a current available-balance
    /// reservation allocated once across all exact payout legs. It does not
    /// create a reservation, disburse or mark any obligation paid.
    /// </summary>
    public static MonthlyPayoutFundingCandidate? PayoutCandidate(
        MonthlyPaymentLegPlan plan,Guid payoutLegId,IReadOnlyList<MonthlyLegConfirmedCollection> confirmed,
        MonthlyLegFundsReservation? reservation)
    {
        var rebuilt=Build(plan.Facts,plan.Approval);
        if(rebuilt is null || rebuilt.PlanId!=plan.PlanId || rebuilt.PolicyVersion!=plan.PolicyVersion ||
            rebuilt.TermsFingerprint!=plan.TermsFingerprint || !rebuilt.Legs.SequenceEqual(plan.Legs) || reservation is null ||
            reservation.ReservationId==Guid.Empty || reservation.SourceAccountBindingId==Guid.Empty ||
            reservation.PlanId!=plan.PlanId || reservation.SettlementPartyId!=plan.Approval.SettlementPartyId ||
            reservation.ConfirmedPlanCollectionRial!=plan.Approval.CollectionTotalRial ||
            reservation.ReservedTotalRial!=plan.Approval.CollectionTotalRial ||
            !Whole(reservation.AvailableBalanceAtReservationRial) ||
            reservation.AvailableBalanceAtReservationRial<reservation.ReservedTotalRial)return null;
        var collections=plan.Legs.Where(x=>x.Mode==ProviderPaymentMode.GatewayCollection).ToArray();
        var payouts=plan.Legs.Where(x=>x.Mode==ProviderPaymentMode.AuthorizedTransfer).ToArray();
        var payout=payouts.SingleOrDefault(x=>x.LegId==payoutLegId);
        if(payout is null || reservation.RequestedPayoutLegId!=payoutLegId || reservation.UnconsumedForRequestedLegRial!=payout.AmountRial ||
            confirmed.Count!=collections.Length ||
            confirmed.Any(x=>x.ExternalTransactionId==Guid.Empty||x.JournalEntryId==Guid.Empty) ||
            confirmed.Select(x=>x.LegId).Distinct().Count()!=confirmed.Count ||
            confirmed.Select(x=>x.ExternalTransactionId).Distinct().Count()!=confirmed.Count ||
            confirmed.Select(x=>x.JournalEntryId).Distinct().Count()!=confirmed.Count ||
            collections.Any(x=>!confirmed.Any(c=>c.LegId==x.LegId&&c.AmountRial==x.AmountRial)) ||
            reservation.SourceCollectionLegIds.Count!=collections.Length ||
            !reservation.SourceCollectionLegIds.ToHashSet().SetEquals(collections.Select(x=>x.LegId)) ||
            reservation.PayoutAllocations.Count!=payouts.Length ||
            reservation.PayoutAllocations.Select(x=>x.LegId).Distinct().Count()!=payouts.Length ||
            payouts.Any(x=>!reservation.PayoutAllocations.Any(p=>p.LegId==x.LegId&&p.AmountRial==x.AmountRial)))
            return null;
        return new(plan.PlanId,payout.LegId,reservation.ReservationId,reservation.SourceAccountBindingId,payout.AmountRial);
    }

    private static bool Whole(decimal value)=>value>=0&&value==decimal.Truncate(value);
    private static decimal CanonicalWhole(decimal value)=>(decimal)new BigInteger(value);
    private static Guid StableId(Guid obligation,string part)
    {
        var digest=SHA256.HashData(Encoding.ASCII.GetBytes("charkhoone:"+Version+":"+obligation.ToString("D")+":"+part));
        // Deterministic SHA-256-derived opaque UUID; no random replacement key.
        return new Guid(digest.AsSpan(0,16));
    }
}
