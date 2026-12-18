using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Partners;

public sealed class InternalStaffEntry
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public DateTimeOffset NominatedAtUtc { get; set; }
    public DateTimeOffset? CancelledAtUtc { get; set; }
}
public sealed record InternalStaffResult(NominationOutcome Outcome, InternalStaffEntry? Entry = null);

public sealed class EfInternalStaffRegistry(CharkhooneDbContext db)
{
    public Task<Guid> FindIdentityAsync(string subject, CancellationToken ct) =>
        db.Database.SqlQuery<Guid>(
            $"""SELECT "Id" AS "Value" FROM users WHERE "OidcSubject" = {subject}""").SingleOrDefaultAsync(ct);

    // Reuses the existing unique subject boundary used by self-registration.
    public async Task<Guid> BindIdentityAsync(string subject, Guid actor, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync(
            $"""INSERT INTO users ("Id", "OidcSubject", "CreatedAtUtc") VALUES ({Guid.NewGuid()}, {subject}, {now}) ON CONFLICT ("OidcSubject") DO NOTHING""", ct);
        var id = await FindIdentityAsync(subject, ct);
        if (id == Guid.Empty) throw new InvalidOperationException("Internal identity binding not found.");
        if (inserted == 1)
        {
            Audit("InternalIdentity", id, actor, "internal_identity_bound", "exact_provider_subject", now);
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return id;
    }

    private Task<string?> LockUserAsync(Guid user, CancellationToken ct) =>
        db.Database.SqlQuery<string>(
            $"""SELECT "OidcSubject" AS "Value" FROM users WHERE "Id" = {user} FOR UPDATE""").SingleOrDefaultAsync(ct);

    private Task<InternalStaffEntry?> ReadAsync(Guid id, CancellationToken ct) =>
        db.Database.SqlQuery<InternalStaffEntry>(
            $"""SELECT "Id", "UserId", "NominatedAtUtc", "CancelledAtUtc" FROM internal_staff_nominations WHERE "Id" = {id}""").SingleOrDefaultAsync(ct);

    public async Task<IReadOnlyList<InternalStaffEntry>> ListAsync(int offset, int limit, CancellationToken ct) =>
        await db.Database.SqlQuery<InternalStaffEntry>(
            $"""SELECT "Id", "UserId", "NominatedAtUtc", "CancelledAtUtc" FROM internal_staff_nominations WHERE "CancelledAtUtc" IS NULL ORDER BY "Id" LIMIT {limit} OFFSET {offset}""").ToListAsync(ct);

    public async Task<InternalStaffResult> NominateAsync(Guid id, Guid target, Guid actor, DateTimeOffset now, CancellationToken ct)
    {
        if (target == actor) return new(NominationOutcome.Conflict);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var subject = await LockUserAsync(target, ct);
        if (string.IsNullOrWhiteSpace(subject)) return new(NominationOutcome.NotFound);
        if (!await EfCentralAccountProvisioning.MatchesAppointmentScopeAsync(db, target, "internal-staff", null, ct))
            return new(NominationOutcome.Conflict);
        var prior = await ReadAsync(id, ct);
        if (prior is not null)
            return prior.UserId == target && prior.CancelledAtUtc is null
                ? new(NominationOutcome.Existing, prior) : new(NominationOutcome.Conflict);
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync(
            $"""INSERT INTO internal_staff_nominations ("Id", "UserId", "Subject", "NominatedBy", "NominatedAtUtc") VALUES ({id}, {target}, {subject}, {actor}, {now}) ON CONFLICT DO NOTHING""", ct);
        if (inserted != 1) return new(NominationOutcome.Conflict);
        Audit("InternalStaffNomination", id, actor, "internal_staff_nominated", $"target:{target:D}", now);
        await db.SaveChangesAsync(ct);
        var entry = await ReadAsync(id, ct);
        await tx.CommitAsync(ct);
        return new(NominationOutcome.Created, entry);
    }

    public async Task<InternalStaffResult> CancelAsync(Guid id, Guid actor, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var prior = await ReadAsync(id, ct);
        if (prior is null) return new(NominationOutcome.NotFound);
        if (await LockUserAsync(prior.UserId, ct) is null) return new(NominationOutcome.NotFound);
        prior = await ReadAsync(id, ct);
        if (prior is null) return new(NominationOutcome.NotFound);
        if (prior.CancelledAtUtc is not null) return new(NominationOutcome.Existing, prior);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""UPDATE internal_staff_nominations SET "CancelledBy" = {actor}, "CancelledAtUtc" = {now} WHERE "Id" = {id} AND "CancelledAtUtc" IS NULL""", ct);
        Audit("InternalStaffNomination", id, actor, "internal_staff_nomination_cancelled", $"target:{prior.UserId:D}", now);
        await db.SaveChangesAsync(ct);
        var entry = await ReadAsync(id, ct);
        await tx.CommitAsync(ct);
        return new(NominationOutcome.Existing, entry);
    }

    private void Audit(string aggregate, Guid id, Guid actor, string action, string reason, DateTimeOffset now) =>
        db.AuditEvents.Add(new AuditEventRow
        {
            Id = Guid.NewGuid(), AggregateType = aggregate, AggregateId = id,
            ActorId = $"user:{actor:D}", Action = action, Reason = reason, OccurredAtUtc = now
        });
}
