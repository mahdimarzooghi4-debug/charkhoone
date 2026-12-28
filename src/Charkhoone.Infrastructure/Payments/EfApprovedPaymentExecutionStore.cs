using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Charkhoone.Application.Payments;
using Charkhoone.Domain.Payments;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Payments;

/// <summary>
/// A trusted, route-specific implementation must read the persisted canonical
/// obligation, immutable amount, actual payer/beneficiary account bindings,
/// exact current disbursement authority and source funds reservation in the
/// supplied transaction. It must also exclude overlapping legacy execution
/// (including differently keyed contract/payment/fund transactions). It cannot
/// use caller-supplied amounts, a document grant, a manual receipt, or names as
/// authorization. No production implementation is supplied by this slice.
/// </summary>
public interface IEfApprovedPaymentAuthority
{
    Task<ApprovedPaymentIntent?> ReadAuthorizedAsync(CharkhooneDbContext db, Guid canonicalInstructionId, CancellationToken ct);
}

/// <summary>
/// Route-specific accounting and canonical lifecycle transitions must use this
/// existing transaction and context, never a separate commit. Success returns
/// an actual new balanced journal entry in the existing journal tables; failure
/// returns no journal and must persist the actual canonical failure state.
/// Returning false rolls back all staged changes. No production implementation
/// or generic account mapping is supplied by this slice.
/// </summary>
public interface IEfApprovedPaymentFinalizer
{
    Task<ApprovedPaymentFinalization> FinalizeAsync(
        CharkhooneDbContext db, ApprovedPaymentIntent intent,
        PaymentExecutionEvidence evidence, DateTimeOffset now, CancellationToken ct);
}

public sealed record ApprovedPaymentFinalization(bool Applied, Guid? JournalEntryId);

/// <summary>
/// Durable reservation and evidence reconciliation, independent of provider
/// transport. The immutable snapshot is not another instruction or ledger:
/// it binds exactly one authorized canonical instruction to exactly one existing
/// external_transactions row. A transaction-scoped lock protects new and
/// existing claims across processes. The canonical authority must additionally
/// serialize and exclude overlapping legacy financial flows. Not registered for
/// execution until a real authority, finalizer, provider and worker are reviewed.
/// </summary>
public sealed class EfApprovedPaymentExecutionStore(
    IDbContextFactory<CharkhooneDbContext> factory,
    IEfApprovedPaymentAuthority authority,
    IEfApprovedPaymentFinalizer finalizer,
    TimeProvider clock) : IApprovedPaymentExecutionStore
{
    private const string Aggregate = "ApprovedPaymentIntent";
    private const string Operation = "approved_payment_execution";
    private const string ReconciledEvent = "approved-payment.reconciled.v1";
    private const string FailedEvent = "approved-payment.failed.v1";

    public static string JournalKey(Guid instructionId) =>
        ApprovedPaymentRouting.IdempotencyKey(instructionId) + ":journal";

    public async Task<PaymentExecutionClaim> ClaimAsync(
        Guid instructionId, string configuredProvider, IReadOnlySet<ProviderPaymentMode> supportedModes, CancellationToken ct)
    {
        if (instructionId == Guid.Empty || string.IsNullOrWhiteSpace(configuredProvider) || supportedModes.Count == 0)
            return Missing();
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var key = ApprovedPaymentRouting.IdempotencyKey(instructionId);
        await LockAsync(db, key, ct);
        var approved = await authority.ReadAuthorizedAsync(db, instructionId, ct);
        if (approved is null || approved.InstructionId != instructionId ||
            !ApprovedPaymentRouting.IsValid(approved) || approved.Provider != configuredProvider ||
            !supportedModes.Contains(approved.Mode) || db.ChangeTracker.HasChanges())
            return Missing();
        if (!await BrokerageRevenueBinding.MatchesAsync(db,approved,ct)||!await MatchesCanonicalProfitRequestAsync(db, approved, ct) ||
            !await StructuredMonthlyCollectionExecutionBinding.MatchesAsync(db, approved, ct) ||
            !await BankFundingRequestExecutionBinding.MatchesAsync(db, approved, ct) ||
            !await StructuredMonthlyPayoutExecutionBinding.MatchesAsync(db, approved, ct) ||
            !await BoundInitialContributionExecutionBinding.MatchesAsync(db, approved, ct)) return Missing();

        var existing = await ReadSnapshotAsync(db, instructionId, ct);
        if (existing is not null)
        {
            var external = await ReadExternalAsync(db, existing.ExternalTransactionId, ct);
            if (!Matches(existing, approved, external, key)) return Missing();
            if (existing.FinalizedOutcome is not null)
            {
                var terminal = await ReadTerminalAsync(db, existing, approved, external!, ct);
                return terminal is null ? Missing() : new(PaymentExecutionClaimKind.Terminal, approved, terminal);
            }
            if (external!.Status is not (ExternalTransactionStatus.Pending or ExternalTransactionStatus.Unknown))
                return Missing();
            // The very first claim was durably reserved before the caller could
            // submit. Even after a crash before submission, retry is query only.
            return new(PaymentExecutionClaimKind.QueryExisting, approved);
        }

        // A pre-submission report remains eligible only while the original
        // confirmed historical movement snapshot still matches. This is not a
        // provider balance reservation. Recovery/confirmation of a previously
        // claimed payment must remain query-only even after a later reversal.
        if (approved.Purpose == ApprovedPaymentPurpose.BrokerageMonthlyProfitReturn &&
            !await HasCurrentProfitResourceSnapshotAsync(db, approved, ct)) return Missing();
        if (!await StructuredMonthlyCollectionExecutionBinding.IsCurrentAsync(db, approved, clock.GetUtcNow(), ct) ||
            !await BankFundingRequestExecutionBinding.IsCurrentAsync(db, approved, ct) ||
            !await StructuredMonthlyPayoutExecutionBinding.IsCurrentAsync(db, approved, clock.GetUtcNow(), ct) ||
            !await BoundInitialContributionExecutionBinding.IsCurrentAsync(db, approved, ct)) return Missing();

        // Defensive same-id block; the authority also excludes any differently
        // keyed/aggregated older transaction for this exact financial leg.
        var journalKey=JournalKey(instructionId);
        if (await db.ExternalTransactions.AsNoTracking().AnyAsync(
                x => x.AggregateId == instructionId || x.IdempotencyKey == key, ct) ||
            await db.JournalEntries.AsNoTracking().AnyAsync(x => x.ReferenceId == instructionId || x.IdempotencyKey == journalKey, ct))
            return Missing();

        var now = clock.GetUtcNow();
        var tx = new ExternalTransactionRow
        {
            Id = Guid.NewGuid(), Provider = approved.Provider, OperationType = Operation,
            AggregateType = Aggregate, AggregateId = instructionId, Status = ExternalTransactionStatus.Pending,
            AmountRial = approved.AmountRial, Currency = approved.Currency, IdempotencyKey = key,
            CreatedAtUtc = now, UpdatedAtUtc = now,
        };
        db.ExternalTransactions.Add(tx);
        await db.SaveChangesAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO public.approved_payment_execution_claims
                ("InstructionId","ExternalTransactionId","ApprovalId","ContractId","Purpose","SourceKind","SourcePartyId",
                 "SourceAccountBindingId","DestinationKind","DestinationPartyId","DestinationAccountBindingId","AmountRial","Currency","Provider","Mode","CreatedAtUtc")
            VALUES ({instructionId},{tx.Id},{approved.ApprovalId},{approved.ContractId},{approved.Purpose.ToString()},
                    {approved.Source.Kind.ToString()},{approved.Source.PartyId},{approved.Source.VerifiedAccountBindingId},
                    {approved.Destination.Kind.ToString()},{approved.Destination.PartyId},{approved.Destination.VerifiedAccountBindingId},
                    {approved.AmountRial},{approved.Currency},{approved.Provider},{approved.Mode.ToString()},{now})
            """, ct);
        await transaction.CommitAsync(ct);
        return new(PaymentExecutionClaimKind.FirstSubmission, approved);
    }

    public async Task<bool> RecordAsync(ApprovedPaymentIntent expected, PaymentExecutionEvidence evidence, CancellationToken ct)
    {
        if (!ApprovedPaymentRouting.IsValid(expected) || evidence.InstructionId != expected.InstructionId ||
            evidence.Provider != expected.Provider ||
            evidence.IdempotencyKey != ApprovedPaymentRouting.IdempotencyKey(expected.InstructionId) ||
            !Enum.IsDefined(evidence.Status) ||
            evidence.ExternalReference is { Length: > 256 } ||
            (evidence.Status is ProviderExecutionStatus.Confirmed or ProviderExecutionStatus.DefinitiveFailure &&
                string.IsNullOrWhiteSpace(evidence.ExternalReference)))
            return false;

        await using var db = await factory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(db, evidence.IdempotencyKey, ct);
        var approved = await authority.ReadAuthorizedAsync(db, expected.InstructionId, ct);
        if (approved != expected || db.ChangeTracker.HasChanges() ||
            !await BrokerageRevenueBinding.MatchesAsync(db,expected,ct)||!await MatchesCanonicalProfitRequestAsync(db, expected, ct) ||
            !await StructuredMonthlyCollectionExecutionBinding.MatchesAsync(db, expected, ct) ||
            !await BankFundingRequestExecutionBinding.MatchesAsync(db, expected, ct) ||
            !await StructuredMonthlyPayoutExecutionBinding.MatchesAsync(db, expected, ct) ||
            !await BoundInitialContributionExecutionBinding.MatchesAsync(db, expected, ct)) return false;
        var snapshot = await ReadSnapshotAsync(db, expected.InstructionId, ct);
        if (snapshot is null) return false;
        var external = await ReadExternalAsync(db, snapshot.ExternalTransactionId, ct);
        if (!Matches(snapshot, expected, external, evidence.IdempotencyKey)) return false;
        // An external reference identifies one provider transaction. A different
        // reference for the same key is ambiguous and must not overwrite it.
        if (external!.ExternalReference is not null && evidence.ExternalReference is not null &&
            external.ExternalReference != evidence.ExternalReference) return false;
        if (snapshot.FinalizedOutcome is not null)
        {
            var terminal = await ReadTerminalAsync(db, snapshot, expected, external, ct);
            return evidence.ExternalReference == external.ExternalReference &&
                ((terminal == PaymentExecutionOutcome.Reconciled && evidence.Status == ProviderExecutionStatus.Confirmed) ||
                 (terminal == PaymentExecutionOutcome.Failed && evidence.Status == ProviderExecutionStatus.DefinitiveFailure));
        }
        if (external.Status is not (ExternalTransactionStatus.Pending or ExternalTransactionStatus.Unknown)) return false;

        if (!string.IsNullOrWhiteSpace(evidence.ExternalReference))
        {
            // A provider confirmation reference must not identify a different
            // canonical approved execution, even when its idempotency key is
            // different. Serialize cross-instruction checks before any posting.
            // Do not infer identity or alter historical legacy operation refs.
            await LockAsync(db, ProviderReferenceLockKey(evidence.Provider,evidence.ExternalReference), ct);
            if (await db.ExternalTransactions.AsNoTracking().AnyAsync(x=>x.Id!=external.Id&&
                x.AggregateType==Aggregate&&x.OperationType==Operation&&x.Provider==evidence.Provider&&
                x.ExternalReference==evidence.ExternalReference,ct)) return false;
        }

        var now = clock.GetUtcNow();
        if (now < external.UpdatedAtUtc) now = external.UpdatedAtUtc;
        if (evidence.Status is ProviderExecutionStatus.Pending or ProviderExecutionStatus.Indeterminate)
        {
            external.Status = evidence.Status == ProviderExecutionStatus.Pending ? ExternalTransactionStatus.Pending : ExternalTransactionStatus.Unknown;
            external.ExternalReference ??= evidence.ExternalReference;
            external.ReasonCode = "approved_payment_result_unconfirmed";
            external.UpdatedAtUtc = now;
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return true;
        }

        var confirmed = evidence.Status == ProviderExecutionStatus.Confirmed;
        // This is the single transactional handoff to canonical accounting and
        // lifecycle. There is deliberately no substitute account or fake
        // posting if the route-specific finalizer is missing/unready.
        var previousStatus=external.Status;
        var previousReference=external.ExternalReference;
        var posted = await finalizer.FinalizeAsync(db, expected, evidence, now, ct);
        if (!posted.Applied || confirmed != posted.JournalEntryId.HasValue || external.Status!=previousStatus ||
            external.ExternalReference!=previousReference || !Matches(snapshot,expected,external,evidence.IdempotencyKey))
            return false;
        await db.SaveChangesAsync(ct);
        if (confirmed && (!await JournalMatchesAsync(db, expected, posted.JournalEntryId!.Value, ct)||
            !await BankInterestRetention.PostAsync(db,expected,posted.JournalEntryId!.Value,now,ct)))
            return false;

        var eventId = Guid.NewGuid();
        var eventType = confirmed ? ReconciledEvent : FailedEvent;
        db.OutboxMessages.Add(new OutboxMessageRow
        {
            Id = eventId, Type = eventType, OccurredAtUtc = now,
            // Projection consumers still need their own scoped authorization.
            // Account binding ids and credentials never leave this store.
            PayloadJson = JsonSerializer.Serialize(new
            {
                instructionId = expected.InstructionId, contractId = expected.ContractId,
                externalTransactionId = external.Id, purpose = expected.Purpose.ToString(),
                amountRial = expected.AmountRial, currency = expected.Currency,
                sourceKind = expected.Source.Kind.ToString(), sourcePartyId = expected.Source.PartyId,
                destinationKind = expected.Destination.Kind.ToString(), destinationPartyId = expected.Destination.PartyId,
                journalEntryId = posted.JournalEntryId,
            }),
        });
        external.Status = confirmed ? ExternalTransactionStatus.Succeeded : ExternalTransactionStatus.Failed;
        external.ExternalReference = evidence.ExternalReference;
        external.ReasonCode = confirmed ? null : "approved_payment_provider_definitive_failure";
        external.UpdatedAtUtc = now;
        await db.SaveChangesAsync(ct);
        var outcome = confirmed ? "Reconciled" : "Failed";
        var changed = await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE public.approved_payment_execution_claims
              SET "FinalizedOutcome"={outcome},"JournalEntryId"={posted.JournalEntryId},"OutboxMessageId"={eventId},"FinalizedAtUtc"={now}
              WHERE "InstructionId"={expected.InstructionId} AND "FinalizedOutcome" IS NULL
            """, ct);
        if (changed != 1) return false;
        await transaction.CommitAsync(ct);
        return true;
    }

    // A report and its semantic request are not disbursement authorization.
    // Even an intent returned by a future, independently trusted authority must
    // match the immutable aggregate request, not a fictional lease contract.
    // Conversely the same canonical ID cannot be executed as another purpose.
    // The DB trigger/FK independently guard this relationship at insertion.
    private static async Task<bool> MatchesCanonicalProfitRequestAsync(
        CharkhooneDbContext db, ApprovedPaymentIntent intent, CancellationToken ct)
    {
        var rows=await db.Database.SqlQuery<CanonicalProfitRequestRow>($"""
            SELECT q."Id",q."ReportId",q."BrokerageId",p."ProfitRial"
            FROM public.brokerage_monthly_profit_payment_requests q
            JOIN public.brokerage_monthly_profit_reports p ON p."Id"=q."ReportId" AND p."BrokerageId"=q."BrokerageId"
            WHERE q."Id"={intent.InstructionId}
            """).ToListAsync(ct);
        if(intent.Purpose!=ApprovedPaymentPurpose.BrokerageMonthlyProfitReturn)return rows.Count==0;
        return rows.Count==1 && rows[0].Id==intent.InstructionId && rows[0].BrokerageId==intent.Source.PartyId &&
            rows[0].ProfitRial==intent.AmountRial && intent.ContractId is null &&
            intent.ApprovalId!=rows[0].Id && intent.ApprovalId!=rows[0].ReportId;
    }

    private static Task<bool> HasCurrentProfitResourceSnapshotAsync(
        CharkhooneDbContext db, ApprovedPaymentIntent intent, CancellationToken ct) =>
        db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM public.brokerage_monthly_profit_payment_requests q
              JOIN public.brokerage_current_profit_resource_snapshots p ON p."ReportId"=q."ReportId" AND p."BrokerageId"=q."BrokerageId"
              WHERE q."Id"={intent.InstructionId} AND q."BrokerageId"={intent.Source.PartyId}) AS "Value"
            """).SingleAsync(ct);

    private static string ProviderReferenceLockKey(string provider,string reference) =>
        "ck-approved-provider-ref-"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{provider.Length}:{provider}{reference.Length}:{reference}"))).ToLowerInvariant();

    public sealed class CanonicalProfitRequestRow
    {
        public Guid Id {get;set;}
        public Guid ReportId {get;set;}
        public Guid BrokerageId {get;set;}
        public decimal ProfitRial {get;set;}
    }

    private static PaymentExecutionClaim Missing() => new(PaymentExecutionClaimKind.MissingOrUnauthorized, null);

    private static Task LockAsync(CharkhooneDbContext db, string key, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key},0::bigint))", ct);

    private static Task<ExecutionSnapshot?> ReadSnapshotAsync(CharkhooneDbContext db, Guid id, CancellationToken ct) =>
        db.Database.SqlQuery<ExecutionSnapshot>($"""
            SELECT "InstructionId","ExternalTransactionId","ApprovalId","ContractId","Purpose","SourceKind","SourcePartyId",
                   "SourceAccountBindingId","DestinationKind","DestinationPartyId","DestinationAccountBindingId","AmountRial","Currency",
                   "Provider","Mode","FinalizedOutcome","JournalEntryId","OutboxMessageId","FinalizedAtUtc"
              FROM public.approved_payment_execution_claims WHERE "InstructionId"={id}
            """).SingleOrDefaultAsync(ct);

    private static Task<ExternalTransactionRow?> ReadExternalAsync(CharkhooneDbContext db, Guid id, CancellationToken ct) =>
        db.ExternalTransactions.FromSqlInterpolated(
            $"""SELECT * FROM public.external_transactions WHERE "Id"={id} FOR UPDATE""").SingleOrDefaultAsync(ct);

    private static bool Matches(ExecutionSnapshot s, ApprovedPaymentIntent i, ExternalTransactionRow? e, string key) =>
        s.InstructionId == i.InstructionId && s.ApprovalId == i.ApprovalId && s.ContractId == i.ContractId &&
        s.Purpose == i.Purpose.ToString() && s.SourceKind == i.Source.Kind.ToString() &&
        s.SourcePartyId == i.Source.PartyId && s.SourceAccountBindingId == i.Source.VerifiedAccountBindingId &&
        s.DestinationKind == i.Destination.Kind.ToString() && s.DestinationPartyId == i.Destination.PartyId &&
        s.DestinationAccountBindingId == i.Destination.VerifiedAccountBindingId && s.AmountRial == i.AmountRial &&
        s.Currency == i.Currency && s.Provider == i.Provider && s.Mode == i.Mode.ToString() &&
        e is not null && e.Id == s.ExternalTransactionId && e.AggregateType == Aggregate &&
        e.OperationType == Operation && e.AggregateId == i.InstructionId && e.IdempotencyKey == key &&
        e.AmountRial == i.AmountRial && e.Currency == i.Currency && e.Provider == i.Provider;

    private static async Task<PaymentExecutionOutcome?> ReadTerminalAsync(
        CharkhooneDbContext db, ExecutionSnapshot snapshot, ApprovedPaymentIntent intent, ExternalTransactionRow external, CancellationToken ct)
    {
        if (snapshot.FinalizedAtUtc is null || snapshot.OutboxMessageId is null ||
            string.IsNullOrWhiteSpace(external.ExternalReference)) return null;
        var confirmed = snapshot.FinalizedOutcome == "Reconciled";
        var failed = snapshot.FinalizedOutcome == "Failed";
        if (!confirmed && !failed) return null;
        if (confirmed && (external.Status != ExternalTransactionStatus.Succeeded || snapshot.JournalEntryId is null ||
                !await JournalMatchesAsync(db, intent, snapshot.JournalEntryId.Value, ct)||
            !await BankInterestRetention.MatchesTerminalAsync(db,intent,snapshot.JournalEntryId.Value,ct))) return null;
        if (failed && (external.Status != ExternalTransactionStatus.Failed || snapshot.JournalEntryId is not null)) return null;
        var outbox = await db.OutboxMessages.AsNoTracking().SingleOrDefaultAsync(x => x.Id == snapshot.OutboxMessageId.Value, ct);
        if (outbox is null || outbox.Type != (confirmed ? ReconciledEvent : FailedEvent)) return null;
        using var payload = JsonDocument.Parse(outbox.PayloadJson);
        if (payload.RootElement.ValueKind!=JsonValueKind.Object || !payload.RootElement.TryGetProperty("instructionId", out var id) ||
            id.ValueKind != JsonValueKind.String || !id.TryGetGuid(out var actual) ||
            actual != intent.InstructionId || !payload.RootElement.TryGetProperty("externalTransactionId", out var externalId) ||
            externalId.ValueKind != JsonValueKind.String || !externalId.TryGetGuid(out var externalActual) || externalActual != external.Id)
            return null;
        return confirmed ? PaymentExecutionOutcome.Reconciled : PaymentExecutionOutcome.Failed;
    }

    private static async Task<bool> JournalMatchesAsync(CharkhooneDbContext db, ApprovedPaymentIntent intent, Guid journalId, CancellationToken ct)
    {
        var entry = await db.JournalEntries.AsNoTracking().SingleOrDefaultAsync(x => x.Id == journalId, ct);
        if (entry is null || entry.ReferenceId != intent.InstructionId || entry.ReferenceType != Aggregate ||
            entry.IdempotencyKey != JournalKey(intent.InstructionId) || entry.ReversalOfJournalEntryId is not null)
            return false;
        var lines = await db.JournalLines.AsNoTracking().Where(x => x.JournalEntryId == journalId).ToListAsync(ct);
        if (lines.Count < 2 || lines.Select(x => x.LedgerAccountId).Distinct().Count() < 2 ||
            lines.Sum(x => x.DebitRial) != intent.AmountRial || lines.Sum(x => x.CreditRial) != intent.AmountRial)
            return false;
        // A route-specific finalizer maps each ledger account and funding source;
        // this check verifies the accounting total, currency, and identity only.
        var ids = lines.Select(x => x.LedgerAccountId).Distinct().ToArray();
        return await db.LedgerAccounts.AsNoTracking().CountAsync(x => ids.Contains(x.Id) && x.Currency == intent.Currency, ct) == ids.Length
            &&await BrokerageRevenueBinding.JournalMatchesAsync(db,intent,journalId,ct);
    }

    public sealed class ExecutionSnapshot
    {
        public Guid InstructionId { get; set; }
        public Guid ExternalTransactionId { get; set; }
        public Guid ApprovalId { get; set; }
        public Guid? ContractId { get; set; }
        public string Purpose { get; set; } = "";
        public string SourceKind { get; set; } = "";
        public Guid SourcePartyId { get; set; }
        public Guid SourceAccountBindingId { get; set; }
        public string DestinationKind { get; set; } = "";
        public Guid DestinationPartyId { get; set; }
        public Guid DestinationAccountBindingId { get; set; }
        public decimal AmountRial { get; set; }
        public string Currency { get; set; } = "";
        public string Provider { get; set; } = "";
        public string Mode { get; set; } = "";
        public string? FinalizedOutcome { get; set; }
        public Guid? JournalEntryId { get; set; }
        public Guid? OutboxMessageId { get; set; }
        public DateTimeOffset? FinalizedAtUtc { get; set; }
    }
}
