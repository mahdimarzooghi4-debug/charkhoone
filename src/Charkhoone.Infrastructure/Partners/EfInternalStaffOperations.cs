using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Partners;

// Exact operation vocabulary: never infer a permission from a page, prefix or wildcard.
public static class InternalStaffOperation
{
    public const string CaseQueueRead = "cases.queue.read";
    public const string PaymentQueueRead = "payments.queue.read";
    public const string UserDirectoryRead = "users.directory.read";
    public const string UserCreate = "users.account.create";
    public const string CaseDetailRead = "cases.detail.read";
    public const string PaymentDetailRead = "payments.detail.read";
    public static bool IsKnown(string key) => key is CaseQueueRead or PaymentQueueRead or UserDirectoryRead or UserCreate or CaseDetailRead or PaymentDetailRead;
}

public sealed record InternalStaffOperationAdmission(Guid NominationId, long Revision);

public sealed class InternalStaffOperationRevision
{
    public string Capability { get; set; } = string.Empty;
    public long Revision { get; set; }
    public bool Allowed { get; set; }
    public Guid ChangedBy { get; set; }
    public DateTimeOffset ChangedAtUtc { get; set; }
}

internal sealed class StaffOperationTarget
{
    public Guid UserId { get; set; }
    public string Subject { get; set; } = string.Empty;
    public DateTimeOffset? CancelledAtUtc { get; set; }
}

public sealed class EfInternalStaffOperations(CharkhooneDbContext db)
{
    private Task<string?> LockUserAsync(Guid user, CancellationToken ct) =>
        db.Database.SqlQuery<string>(
            $"""SELECT "OidcSubject" AS "Value" FROM users WHERE "Id" = {user} FOR UPDATE""").SingleOrDefaultAsync(ct);

    private Task<StaffOperationTarget?> TargetAsync(Guid nomination, CancellationToken ct) =>
        db.Database.SqlQuery<StaffOperationTarget>(
            $"""SELECT "UserId", "Subject", "CancelledAtUtc" FROM internal_staff_nominations WHERE "Id" = {nomination}""")
            .SingleOrDefaultAsync(ct);

    private Task<InternalStaffOperationRevision?> LatestAsync(Guid nomination, string key, CancellationToken ct) =>
        db.Database.SqlQuery<InternalStaffOperationRevision>(
            $"""
            SELECT "Capability", "Revision", "Allowed", "ChangedBy", "ChangedAtUtc"
            FROM internal_staff_operation_revisions
            WHERE "NominationId" = {nomination} AND "Capability" = {key}
            ORDER BY "Revision" DESC LIMIT 1
            """).SingleOrDefaultAsync(ct);

    public async Task<IReadOnlyList<InternalStaffOperationRevision>?> ReadAsync(Guid nomination, CancellationToken ct)
    {
        if (await TargetAsync(nomination, ct) is null) return null;
        return await db.Database.SqlQuery<InternalStaffOperationRevision>(
            $"""
            SELECT DISTINCT ON ("Capability") "Capability", "Revision", "Allowed", "ChangedBy", "ChangedAtUtc"
            FROM internal_staff_operation_revisions WHERE "NominationId" = {nomination}
            ORDER BY "Capability", "Revision" DESC
            """).ToListAsync(ct);
    }

    public async Task<NominationOutcome> SetAsync(Guid nomination, string key, long expectedRevision,
        bool allowed, Guid actor, DateTimeOffset now, CancellationToken ct)
    {
        if (!InternalStaffOperation.IsKnown(key) || expectedRevision < 0 || expectedRevision == long.MaxValue)
            return NominationOutcome.Conflict;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var target = await TargetAsync(nomination, ct);
        if (target is null) return NominationOutcome.NotFound;
        var subject = await LockUserAsync(target.UserId, ct);
        target = await TargetAsync(nomination, ct);
        if (target is null || target.CancelledAtUtc is not null || string.IsNullOrWhiteSpace(subject) ||
            !string.Equals(subject, target.Subject, StringComparison.Ordinal)) return NominationOutcome.NotFound;
        if (target.UserId == actor) return NominationOutcome.Conflict;
        var latest = await LatestAsync(nomination, key, ct);
        var revision = latest?.Revision ?? 0;
        var current = latest?.Allowed ?? false;
        if (revision != expectedRevision)
            return latest is not null && revision == expectedRevision + 1 &&
                latest.ChangedBy == actor && current == allowed
                ? NominationOutcome.Existing : NominationOutcome.Conflict;
        if (current == allowed) return NominationOutcome.Existing;
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO internal_staff_operation_revisions
                ("NominationId", "Capability", "Revision", "Allowed", "ChangedBy", "ChangedAtUtc")
            VALUES ({nomination}, {key}, {revision + 1}, {allowed}, {actor}, {now})
            """, ct);
        db.AuditEvents.Add(new AuditEventRow
        {
            Id = Guid.NewGuid(), AggregateType = "InternalStaffOperationPermission", AggregateId = nomination,
            ActorId = $"user:{actor:D}", Action = allowed ? "internal_staff_operation_granted" : "internal_staff_operation_revoked",
            Reason = $"target:{target.UserId:D};capability:{key};revision:{revision + 1}", OccurredAtUtc = now
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return NominationOutcome.Created;
    }

    public async Task<IReadOnlyList<string>> ReadEffectiveKeysAsync(Guid actor, string subject, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!string.Equals(await LockUserAsync(actor, ct), subject, StringComparison.Ordinal)) return [];
        var nomination = await db.Database.SqlQuery<Guid>(
            $"""
            SELECT "Id" AS "Value" FROM internal_staff_nominations
            WHERE "UserId" = {actor} AND "Subject" = {subject} AND "CancelledAtUtc" IS NULL
            """).SingleOrDefaultAsync(ct);
        if (nomination == Guid.Empty) return [];
        var rows = await ReadAsync(nomination, ct);
        return (rows ?? []).Where(row => row.Allowed && InternalStaffOperation.IsKnown(row.Capability))
            .Select(row => row.Capability).ToArray();
    }

    // Snapshot admission for external read calls; never hold a DB lock over provider I/O.
    public async Task<InternalStaffOperationAdmission?> ReadAdmissionAsync(Guid actor, string subject, string key, CancellationToken ct)
    {
        if (!InternalStaffOperation.IsKnown(key)) return null;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!string.Equals(await LockUserAsync(actor, ct), subject, StringComparison.Ordinal)) return null;
        var nomination = await db.Database.SqlQuery<Guid>(
            $"""
            SELECT "Id" AS "Value" FROM internal_staff_nominations
            WHERE "UserId" = {actor} AND "Subject" = {subject} AND "CancelledAtUtc" IS NULL
            """).SingleOrDefaultAsync(ct);
        if (nomination == Guid.Empty) return null;
        var latest = await LatestAsync(nomination, key, ct);
        return latest?.Allowed == true ? new(nomination, latest.Revision) : null;
    }

    // Admission of one explicit provider write is serialized with grant revocation.
    // Once committed, this admission is not undone by a subsequent revocation.
    public async Task<Guid?> AdmitUserCreateAsync(Guid actor, string subject, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!string.Equals(await LockUserAsync(actor, ct), subject, StringComparison.Ordinal)) return null;
        var nomination = await db.Database.SqlQuery<Guid>(
            $"""
            SELECT "Id" AS "Value" FROM internal_staff_nominations
            WHERE "UserId" = {actor} AND "Subject" = {subject} AND "CancelledAtUtc" IS NULL
            """).SingleOrDefaultAsync(ct);
        if (nomination == Guid.Empty) return null;
        var latest = await LatestAsync(nomination, InternalStaffOperation.UserCreate, ct);
        if (latest?.Allowed != true) return null;
        var attempt = Guid.NewGuid();
        db.AuditEvents.Add(new AuditEventRow
        {
            Id = Guid.NewGuid(), AggregateType = "InternalStaffAccountCreate", AggregateId = attempt,
            ActorId = $"user:{actor:D}", Action = "internal_staff_account_create_admitted",
            Reason = $"nomination:{nomination:D};revision:{latest.Revision}", OccurredAtUtc = now
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return attempt;
    }

    public async Task RecordUserCreateOutcomeAsync(Guid attempt, Guid actor, string outcome, DateTimeOffset now, CancellationToken ct)
    {
        db.AuditEvents.Add(new AuditEventRow
        {
            Id = Guid.NewGuid(), AggregateType = "InternalStaffAccountCreate", AggregateId = attempt,
            ActorId = $"user:{actor:D}", Action = "internal_staff_account_create_result",
            Reason = outcome, OccurredAtUtc = now
        });
        await db.SaveChangesAsync(ct);
    }

    // Same user-row lock as nomination cancellation and permission mutations. The callback
    // must use the scoped read-only service; do not use this for external calls or writes.
    public async Task<T?> WithReadAccessAsync<T>(Guid actor, string subject, string key, Func<Task<T>> read,
        CancellationToken ct) where T : class
    {
        if (!InternalStaffOperation.IsKnown(key)) return null;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!string.Equals(await LockUserAsync(actor, ct), subject, StringComparison.Ordinal)) return null;
        var nomination = await db.Database.SqlQuery<Guid>(
            $"""
            SELECT "Id" AS "Value" FROM internal_staff_nominations
            WHERE "UserId" = {actor} AND "Subject" = {subject} AND "CancelledAtUtc" IS NULL
            """).SingleOrDefaultAsync(ct);
        if (nomination == Guid.Empty || (await LatestAsync(nomination, key, ct))?.Allowed != true) return null;
        var result = await read();
        await tx.CommitAsync(ct);
        return result;
    }
}
