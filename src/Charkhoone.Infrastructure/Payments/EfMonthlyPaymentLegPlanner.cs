using Charkhoone.Application.Payments;
using Charkhoone.Domain.Contracts;
using Charkhoone.Domain.CreditApplications;
using Charkhoone.Domain.Finance;
using Charkhoone.Domain.Payments;
using Charkhoone.Infrastructure.Partners;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Charkhoone.Infrastructure.Payments;

/// <summary>
/// A future trusted source must read a durable, scope-exact supplemental
/// contractual approval with explicit payer amounts/split, payee amounts,
/// settlement account assignment and funding topology. Existing rent or
/// bank terms, currently active organization acceptance, receipt, arbitrary
/// HTTP data, or matching by name cannot supply that approval. There is no
/// production implementation. Organizational flow additionally needs exact
/// immutable acceptance captured on the accepted contract, not yet available.
/// </summary>
public interface IEfMonthlyLegTermsAuthority
{
    Task<MonthlyLegApprovedTerms?> ReadApprovedTermsAsync(CharkhooneDbContext db,MonthlyLegBaseFacts facts,CancellationToken ct);
}

/// <summary>
/// Independently establishes the exact durable plan-wide collection-funded
/// reservation and leg allocations in the actual verified settlement account,
/// under the same caller transaction. A confirmed collection alone is not
/// proof of usable balance. No production implementation is supplied.
/// </summary>
public interface IEfMonthlyLegFundsAuthority
{
    Task<MonthlyLegFundsReservation?> ReadCurrentReservationAsync(
        CharkhooneDbContext db,MonthlyPaymentLegPlan plan,Guid payoutLegId,CancellationToken ct);
}

/// <summary>
/// Default-off immutable candidate planning, not an execution adapter. This
/// does not change legacy instructions/obligations or post money. The old
/// monthly worker is not switched to these legs. Real execution authority must
/// separately fence legacy reconciliation, enforce available balance and
/// provider mandate, verify account bindings and use a route-specific finalizer.
/// </summary>
public sealed class EfMonthlyPaymentLegPlanner(
    IDbContextFactory<CharkhooneDbContext> factory,
    IEfMonthlyLegTermsAuthority termsAuthority,
    IEfMonthlyLegFundsAuthority fundsAuthority,
    IConfiguration config,
    TimeProvider clock)
{
    public const string EnabledSetting="ApprovedPayments:MonthlyLegPlanningEnabled";

    public async Task<MonthlyLegPlanResult> PrepareAsync(Guid obligationId,CancellationToken ct=default)
    {
        if(obligationId==Guid.Empty||!config.GetValue<bool>(EnabledSetting))return new(MonthlyLegPlanOutcome.Blocked);
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var candidate=await BuildCandidateAsync(db,obligationId,ct);
        if(candidate.Plan is not { } plan)return candidate;

        var stored=await ReadStoredPlanAsync(db,obligationId,ct);
        if(stored is not null)
            return await MatchesAsync(db,stored,plan,ct)?new(MonthlyLegPlanOutcome.Existing,plan):new(MonthlyLegPlanOutcome.Conflict);

        var f=plan.Facts;var a=plan.Approval;var now=clock.GetUtcNow();
        var count=await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO public.monthly_payment_leg_plans
                ("Id","ObligationId","ContractId","ContractMonthNumber","DueAtUtc","PolicyVersion","TermsFingerprint","ApprovalId",
                 "PlanVersionId","RelationshipId","BankPartnerId","BrokerageId","TenantPartyId","OwnerPartyId","SettlementPartyId",
                 "OrganizationAcceptanceId","OrganizationPartyId","OrganizationShareBps","CollectionTotalRial","TenantCollectionRial",
                 "OrganizationCollectionRial","OwnerPayoutRial","BankRemittanceRial","BrokeragePlacementRial",
                 "LegacyOwnerInstructionId","LegacyBankInstructionId","CreatedAtUtc")
            VALUES({plan.PlanId},{f.ObligationId},{f.ContractId},{f.Month},{f.DueAtUtc},{plan.PolicyVersion},{plan.TermsFingerprint},{a.ApprovalId},
                   {f.PlanVersionId},{f.RelationshipId},{f.BankPartnerId},{f.BrokerageId},{f.TenantPartyId},{f.OwnerPartyId},{a.SettlementPartyId},
                   {a.Organization?.AcceptanceId},{a.Organization?.OrganizationId},{a.Organization?.ShareBps},{a.CollectionTotalRial},{a.TenantCollectionRial},
                   {a.OrganizationCollectionRial},{a.OwnerPayoutRial},{a.BankRemittanceRial},{a.BrokeragePlacementRial},
                   {f.LegacyOwnerInstructionId},{f.LegacyBankInstructionId},{now})
            ON CONFLICT DO NOTHING
            """,ct);
        if(count!=1)return new(MonthlyLegPlanOutcome.Conflict);
        foreach(var l in plan.Legs)
        {
            var inserted=await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO public.monthly_payment_legs ("Id","PlanId","Purpose","SourceKind","SourcePartyId","DestinationKind",
                    "DestinationPartyId","Mode","AmountRial","LegacyInstructionId")
                VALUES({l.LegId},{plan.PlanId},{l.Purpose.ToString()},{l.SourceKind.ToString()},{l.SourcePartyId},
                       {l.DestinationKind.ToString()},{l.DestinationPartyId},{l.Mode.ToString()},{l.AmountRial},{l.LegacyInstructionId})
                ON CONFLICT DO NOTHING
                """,ct);
            if(inserted!=1)return new(MonthlyLegPlanOutcome.Conflict);
        }
        // No payment/outbox event, ledger write, external transaction, status
        // change, obligation close or legacy adapter invocation occurs here.
        db.AuditEvents.Add(new AuditEventRow{
            Id=Guid.NewGuid(),AggregateType="MonthlyPaymentLegPlan",AggregateId=plan.PlanId,
            ActorId="system:monthly-payment-leg-planner",Action="monthly_payment_leg_plan_prepared",
            Reason=$"Immutable collection-only candidate for contract:{f.ContractId:D}; obligation:{f.ObligationId:D}; no execution authorization",
            OccurredAtUtc=now,
        });
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
        return new(MonthlyLegPlanOutcome.Prepared,plan);
    }

    /// <summary>
    /// Read-only initial payout funding candidate. It deliberately does not
    /// return ApprovedPaymentIntent or allow a provider call. It proves exact
    /// currently present confirmed collection rows in existing transaction/
    /// journal/outbox tables plus a trusted full plan funds reservation.
    /// Must be called under the future canonical authority transaction; legacy
    /// cutover fencing and provider/verified payout account authorization are
    /// still mandatory. Historical execution recovery is a separate concern.
    /// </summary>
    public async Task<MonthlyPayoutFundingCandidate?> ReadPayoutFundingCandidateAsync(
        CharkhooneDbContext db,Guid obligationId,Guid payoutLegId,CancellationToken ct=default)
    {
        if(obligationId==Guid.Empty||payoutLegId==Guid.Empty||db.Database.CurrentTransaction is null||
            !config.GetValue<bool>(EnabledSetting)||db.ChangeTracker.HasChanges())return null;
        var candidate=await BuildCandidateAsync(db,obligationId,ct);
        if(candidate.Plan is not { } plan)return null;
        var stored=await ReadStoredPlanAsync(db,obligationId,ct);
        if(stored is null||!await MatchesAsync(db,stored,plan,ct))return null;
        var target=plan.Legs.SingleOrDefault(x=>x.LegId==payoutLegId&&x.Mode==ProviderPaymentMode.AuthorizedTransfer);
        if(target is null||await db.ExternalTransactions.AsNoTracking().AnyAsync(x=>x.AggregateId==payoutLegId,ct)||
            await db.JournalEntries.AsNoTracking().AnyAsync(x=>x.ReferenceId==payoutLegId,ct))return null;

        var collections=await ReadConfirmedCollectionsAsync(db,plan,ct);
        if(collections is null)return null;
        var reservation=await fundsAuthority.ReadCurrentReservationAsync(db,plan,payoutLegId,ct);
        if(db.ChangeTracker.HasChanges())return null;
        return MonthlyPaymentLegPolicy.PayoutCandidate(plan,payoutLegId,collections,reservation);
    }

    private async Task<MonthlyLegPlanResult> BuildCandidateAsync(CharkhooneDbContext db,Guid obligationId,CancellationToken ct)
    {
        if(db.Database.CurrentTransaction is null)return new(MonthlyLegPlanOutcome.Blocked);
        // Existing monthly obligation lock serializes preparation, not the
        // entire legacy provider state machine. This candidate stays
        // non-executable until a separate reviewed legacy cutover fence exists.
        var obligation=await db.MonthlyObligations.FromSqlInterpolated(
            $"""SELECT * FROM public.monthly_obligations WHERE "Id"={obligationId} FOR UPDATE""").AsNoTracking().SingleOrDefaultAsync(ct);
        if(obligation is null||obligation.Status!=MonthlyObligationStatus.Open||obligation.ContractMonthNumber is <1 or >12)
            return new(MonthlyLegPlanOutcome.Blocked);
        var contract=await db.LeaseContracts.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==obligation.ContractId,ct);
        if(contract is null||contract.Status!=LeaseContractStatus.Active)return new(MonthlyLegPlanOutcome.Blocked);
        var destination=await BankPlanBrokerageBinding.ReadForContractAsync(db,contract.Id,ct);
        if(destination is null)return new(MonthlyLegPlanOutcome.UnsupportedTerms); // no guessed brokerage/bank party
        var version=await db.BankLoanPlanVersions.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==destination.PlanVersionId,ct);
        // Accepted organizational plan acceptance is not yet immutably captured
        // on the contract. An active acceptance is not enough. Keep actual
        // persistence closed for organizational cases, while the pure policy
        // can validate an exact future captured acceptance and no-rounding split.
        if(version is null||version.Scope!=BankLoanPlanScope.Public||version.TermMonths!=12)
            return new(MonthlyLegPlanOutcome.UnsupportedTerms);
        var terms=await db.LeaseContractTerms.AsNoTracking().SingleOrDefaultAsync(x=>x.ContractId==contract.Id,ct);
        var schedule=await db.LeaseContractScheduleMonths.AsNoTracking().Where(x=>x.ContractId==contract.Id)
            .OrderBy(x=>x.ContractMonthNumber).ToListAsync(ct);
        if(terms is null||terms.Calendar!="Persian"||terms.TermMonths!=12||terms.FullDepositEquivalentRial<=0||
            string.IsNullOrWhiteSpace(terms.SourceReference)||string.IsNullOrWhiteSpace(terms.OwnerBeneficiaryId)||
            string.IsNullOrWhiteSpace(terms.BankBeneficiaryId)||schedule.Count!=12)
            return new(MonthlyLegPlanOutcome.UnsupportedTerms);
        for(var i=0;i<schedule.Count;i++){
            var month=schedule[i];
            if(month.ContractMonthNumber!=i+1||month.OwnerPaymentRial<0||month.BankInterestRial<0||
                month.OwnerPaymentRial!=decimal.Truncate(month.OwnerPaymentRial)||month.BankInterestRial!=decimal.Truncate(month.BankInterestRial)||
                (month.OwnerPaymentRial==0&&month.BankInterestRial==0)||(i>0&&schedule[i-1].DueAtUtc>=month.DueAtUtc))
                return new(MonthlyLegPlanOutcome.Conflict);
        }
        var exact=schedule[obligation.ContractMonthNumber-1];
        if(exact.DueAtUtc!=obligation.DueAtUtc)return new(MonthlyLegPlanOutcome.Conflict);
        var instructions=await db.PaymentInstructions.AsNoTracking().Where(x=>x.ObligationId==obligation.Id).ToListAsync(ct);
        var components=await db.MonthlyObligationComponents.AsNoTracking().Where(x=>x.MonthlyObligationId==obligation.Id).ToListAsync(ct);
        var expectedCount=(exact.OwnerPaymentRial>0?1:0)+(exact.BankInterestRial>0?1:0);
        if(instructions.Count!=expectedCount||components.Count!=expectedCount||
            instructions.Any(x=>x.Status!=PaymentInstructionStatus.Created))
            return new(MonthlyLegPlanOutcome.Conflict);
        Guid? Component(MonthlyObligationComponentKind kind,decimal amount,string beneficiary)
        {
            if(amount==0)return null;
            var component=components.SingleOrDefault(x=>x.Kind==kind);
            var row=component is null?null:instructions.SingleOrDefault(x=>x.Id==component.PaymentInstructionId);
            var key=$"monthly-obligation:{contract.Id:D}:{obligation.ContractMonthNumber}:{kind}:v1".ToLowerInvariant();
            return row is not null&&row.DueAtUtc==exact.DueAtUtc&&row.BeneficiaryId==beneficiary.Trim()&&
                row.AmountRial==amount&&row.IdempotencyKey==key?row.Id:null;
        }
        var owner=Component(MonthlyObligationComponentKind.OwnerPayment,exact.OwnerPaymentRial,terms.OwnerBeneficiaryId);
        var bank=Component(MonthlyObligationComponentKind.BankInterest,exact.BankInterestRial,terms.BankBeneficiaryId);
        if((exact.OwnerPaymentRial>0)!=owner.HasValue||(exact.BankInterestRial>0)!=bank.HasValue)
            return new(MonthlyLegPlanOutcome.Conflict);
        var oldIds=instructions.Select(x=>x.Id).Append(obligation.Id).ToArray();
        // Reject even an unresolved older attempt/journal; do not infer from a
        // receipt or reuse a legacy component key. Real cutover must also
        // serialize with legacy worker entry points.
        if(await db.ExternalTransactions.AsNoTracking().AnyAsync(x=>oldIds.Contains(x.AggregateId),ct)||
            await db.JournalEntries.AsNoTracking().AnyAsync(x=>oldIds.Contains(x.ReferenceId),ct))
            return new(MonthlyLegPlanOutcome.Conflict);

        var facts=new MonthlyLegBaseFacts(obligation.Id,contract.Id,destination.PlanVersionId,destination.RelationshipId,
            destination.BankPartnerId,destination.BrokerageId,contract.TenantUserId,contract.OwnerUserId,false,
            obligation.ContractMonthNumber,obligation.DueAtUtc,terms.CapturedAtUtc,terms.SourceReference,
            terms.OwnerBeneficiaryId,terms.BankBeneficiaryId,exact.OwnerPaymentRial,exact.BankInterestRial,owner,bank);
        var approval=await termsAuthority.ReadApprovedTermsAsync(db,facts,ct);
        if(db.ChangeTracker.HasChanges())return new(MonthlyLegPlanOutcome.Blocked);
        var plan=MonthlyPaymentLegPolicy.Build(facts,approval);
        return plan is null?new(MonthlyLegPlanOutcome.UnsupportedTerms):new(MonthlyLegPlanOutcome.Prepared,plan);
    }

    private static Task<PlanRow?> ReadStoredPlanAsync(CharkhooneDbContext db,Guid id,CancellationToken ct)=>
        db.Database.SqlQuery<PlanRow>($"""
            SELECT "Id","ObligationId","ContractId","PolicyVersion","TermsFingerprint","ApprovalId","CollectionTotalRial"
              FROM public.monthly_payment_leg_plans WHERE "ObligationId"={id}
            """).SingleOrDefaultAsync(ct);

    private static async Task<bool> MatchesAsync(CharkhooneDbContext db,PlanRow row,MonthlyPaymentLegPlan plan,CancellationToken ct)
    {
        if(row.Id!=plan.PlanId||row.ObligationId!=plan.Facts.ObligationId||row.ContractId!=plan.Facts.ContractId||
            row.PolicyVersion!=plan.PolicyVersion||row.TermsFingerprint!=plan.TermsFingerprint||
            row.ApprovalId!=plan.Approval.ApprovalId||row.CollectionTotalRial!=plan.Approval.CollectionTotalRial)return false;
        var legs=await db.Database.SqlQuery<LegRow>($"""
            SELECT "Id","Purpose","SourceKind","SourcePartyId","DestinationKind","DestinationPartyId","Mode","AmountRial","LegacyInstructionId"
              FROM public.monthly_payment_legs WHERE "PlanId"={plan.PlanId}
            """).ToListAsync(ct);
        return legs.Count==plan.Legs.Count&&plan.Legs.All(l=>legs.Any(r=>r.Id==l.LegId&&r.Purpose==l.Purpose.ToString()&&
            r.SourceKind==l.SourceKind.ToString()&&r.SourcePartyId==l.SourcePartyId&&r.DestinationKind==l.DestinationKind.ToString()&&
            r.DestinationPartyId==l.DestinationPartyId&&r.Mode==l.Mode.ToString()&&r.AmountRial==l.AmountRial&&r.LegacyInstructionId==l.LegacyInstructionId));
    }

    private static async Task<MonthlyLegConfirmedCollection[]?> ReadConfirmedCollectionsAsync(
        CharkhooneDbContext db,MonthlyPaymentLegPlan plan,CancellationToken ct)
    {
        var rows=await db.Database.SqlQuery<CollectionRow>($"""
            SELECT l."Id" AS "LegId",e."Id" AS "ExternalTransactionId",j."Id" AS "JournalEntryId",l."AmountRial",
                e."IdempotencyKey" AS "ProviderKey",j."IdempotencyKey" AS "JournalKey",
                totals."DebitTotal",totals."CreditTotal",totals."LineCount",totals."AccountCount",totals."IrrLineCount"
            FROM public.monthly_payment_legs l
            JOIN public.approved_payment_execution_claims c ON c."InstructionId"=l."Id" AND c."FinalizedOutcome"='Reconciled'
            JOIN public.external_transactions e ON e."Id"=c."ExternalTransactionId" AND e."Status"='Succeeded'
            JOIN public.journal_entries j ON j."Id"=c."JournalEntryId" AND j."ReferenceId"=l."Id" AND j."ReferenceType"='ApprovedPaymentIntent'
            JOIN public.outbox_messages o ON o."Id"=c."OutboxMessageId" AND o."Type"='approved-payment.reconciled.v1'
            JOIN LATERAL (
                SELECT COALESCE(sum(jl."DebitRial"),0) AS "DebitTotal",COALESCE(sum(jl."CreditRial"),0) AS "CreditTotal",
                       count(*)::int AS "LineCount",count(DISTINCT jl."LedgerAccountId")::int AS "AccountCount",
                       count(*) FILTER(WHERE la."Currency"='IRR')::int AS "IrrLineCount"
                FROM public.journal_lines jl JOIN public.ledger_accounts la ON la."Id"=jl."LedgerAccountId" WHERE jl."JournalEntryId"=j."Id"
            ) totals ON true
            WHERE l."PlanId"={plan.PlanId} AND l."Mode"='GatewayCollection'
                AND c."ContractId"={plan.Facts.ContractId} AND c."Purpose"=l."Purpose" AND c."Mode"=l."Mode"
                AND c."SourceKind"=l."SourceKind" AND c."SourcePartyId"=l."SourcePartyId" AND c."DestinationKind"=l."DestinationKind"
                AND c."DestinationPartyId"=l."DestinationPartyId" AND c."AmountRial"=l."AmountRial" AND c."Currency"='IRR'
                AND e."AggregateType"='ApprovedPaymentIntent' AND e."OperationType"='approved_payment_execution' AND e."AggregateId"=l."Id"
                AND e."AmountRial"=l."AmountRial" AND e."Currency"='IRR' AND e."Provider"=c."Provider"
                AND e."ExternalReference" IS NOT NULL AND btrim(e."ExternalReference")<>''
                AND j."ReversalOfJournalEntryId" IS NULL AND NOT EXISTS(SELECT 1 FROM public.journal_entries r WHERE r."ReversalOfJournalEntryId"=j."Id")
                AND o."PayloadJson"->>'instructionId'=l."Id"::text AND o."PayloadJson"->>'externalTransactionId'=e."Id"::text
            FOR SHARE OF c,e
            """).ToListAsync(ct);
        var expected=plan.Legs.Where(x=>x.Mode==ProviderPaymentMode.GatewayCollection).ToArray();
        if(rows.Count!=expected.Length||rows.Any(r=>!expected.Any(l=>l.LegId==r.LegId&&l.AmountRial==r.AmountRial)||
            r.ProviderKey!=ApprovedPaymentRouting.IdempotencyKey(r.LegId)||r.JournalKey!=EfApprovedPaymentExecutionStore.JournalKey(r.LegId)||
            r.AmountRial!=r.DebitTotal||r.AmountRial!=r.CreditTotal||r.LineCount<2||r.AccountCount<2||r.IrrLineCount!=r.LineCount))
            return null;
        return rows.Select(r=>new MonthlyLegConfirmedCollection(r.LegId,r.AmountRial,r.ExternalTransactionId,r.JournalEntryId)).ToArray();
    }

    public sealed class PlanRow
    {
        public Guid Id {get;set;}public Guid ObligationId {get;set;}public Guid ContractId {get;set;}
        public string PolicyVersion {get;set;}="";public string TermsFingerprint {get;set;}="";public Guid ApprovalId {get;set;}
        public decimal CollectionTotalRial {get;set;}
    }
    public sealed class LegRow
    {
        public Guid Id {get;set;}public string Purpose {get;set;}="";public string SourceKind {get;set;}="";public Guid SourcePartyId {get;set;}
        public string DestinationKind {get;set;}="";public Guid DestinationPartyId {get;set;}public string Mode {get;set;}="";
        public decimal AmountRial {get;set;}public Guid? LegacyInstructionId {get;set;}
    }
    public sealed class CollectionRow
    {
        public Guid LegId {get;set;}public Guid ExternalTransactionId {get;set;}public Guid JournalEntryId {get;set;}
        public decimal AmountRial {get;set;}public string ProviderKey {get;set;}="";public string JournalKey {get;set;}="";
        public decimal DebitTotal {get;set;}public decimal CreditTotal {get;set;}public int LineCount {get;set;}
        public int AccountCount {get;set;}public int IrrLineCount {get;set;}
    }
}
