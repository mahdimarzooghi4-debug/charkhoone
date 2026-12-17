using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Partners;

public enum CentralPartnerKind { Bank, Organization }
public enum NominationOutcome { Created, Existing, NotFound, Conflict }
public sealed class ManagerNomination
{
    public Guid Id { get; set; }
    public Guid PartnerId { get; set; }
    public Guid UserId { get; set; }
    public DateTimeOffset NominatedAtUtc { get; set; }
    public DateTimeOffset? CancelledAtUtc { get; set; }
}
public sealed record NominationResult(NominationOutcome Outcome, ManagerNomination? Entry = null);

public sealed class EfPartnerManagerNominations(CharkhooneDbContext db)
{
    private Task<Guid> LockAsync(CentralPartnerKind kind, Guid partner, CancellationToken ct) =>
        db.Database.SqlQuery<Guid>(kind switch
        {
            CentralPartnerKind.Bank => $"""SELECT "Id" AS "Value" FROM central_bank_directory WHERE "Id" = {partner} FOR UPDATE""",
            CentralPartnerKind.Organization => $"""SELECT "Id" AS "Value" FROM central_organization_directory WHERE "Id" = {partner} FOR UPDATE""",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        }).SingleOrDefaultAsync(ct);

    private Task<ManagerNomination?> FindAsync(CentralPartnerKind kind, Guid id, CancellationToken ct) =>
        db.Database.SqlQuery<ManagerNomination>(kind switch
        {
            CentralPartnerKind.Bank => $"""SELECT "Id", "PartnerId", "UserId", "NominatedAtUtc", "CancelledAtUtc" FROM central_bank_manager_nominations WHERE "Id" = {id}""",
            CentralPartnerKind.Organization => $"""SELECT "Id", "PartnerId", "UserId", "NominatedAtUtc", "CancelledAtUtc" FROM central_organization_manager_nominations WHERE "Id" = {id}""",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        }).SingleOrDefaultAsync(ct);

    public Task<ManagerNomination?> CurrentAsync(CentralPartnerKind kind, Guid partner, CancellationToken ct) =>
        db.Database.SqlQuery<ManagerNomination>(kind switch
        {
            CentralPartnerKind.Bank => $"""SELECT "Id", "PartnerId", "UserId", "NominatedAtUtc", "CancelledAtUtc" FROM central_bank_manager_nominations WHERE "PartnerId" = {partner} AND "CancelledAtUtc" IS NULL""",
            CentralPartnerKind.Organization => $"""SELECT "Id", "PartnerId", "UserId", "NominatedAtUtc", "CancelledAtUtc" FROM central_organization_manager_nominations WHERE "PartnerId" = {partner} AND "CancelledAtUtc" IS NULL""",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        }).SingleOrDefaultAsync(ct);

    public async Task<NominationResult> NominateAsync(CentralPartnerKind kind, Guid partner, Guid id, Guid target,
        Guid actor, DateTimeOffset now, CancellationToken ct)
    {
        if (target == actor) return new(NominationOutcome.Conflict);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockAsync(kind, partner, ct) == Guid.Empty) return new(NominationOutcome.NotFound);
        var prior = await FindAsync(kind, id, ct);
        if (prior is not null)
            return prior.PartnerId == partner && prior.UserId == target && prior.CancelledAtUtc is null
                ? new(NominationOutcome.Existing, prior) : new(NominationOutcome.Conflict);
        if (!await db.Database.SqlQuery<bool>(
            $"""SELECT EXISTS (SELECT 1 FROM users WHERE "Id" = {target} AND length(trim("OidcSubject")) > 0) AS "Value" """).SingleAsync(ct))
            return new(NominationOutcome.NotFound);
        if (!await EfCentralAccountProvisioning.MatchesAppointmentScopeAsync(db, target,
            kind == CentralPartnerKind.Bank ? "bank-manager" : "organization-manager", partner, ct))
            return new(NominationOutcome.Conflict);
        if (await CurrentAsync(kind, partner, ct) is not null) return new(NominationOutcome.Conflict);
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync(kind switch
        {
            CentralPartnerKind.Bank => $"""INSERT INTO central_bank_manager_nominations ("Id", "PartnerId", "UserId", "NominatedBy", "NominatedAtUtc") VALUES ({id}, {partner}, {target}, {actor}, {now}) ON CONFLICT DO NOTHING""",
            CentralPartnerKind.Organization => $"""INSERT INTO central_organization_manager_nominations ("Id", "PartnerId", "UserId", "NominatedBy", "NominatedAtUtc") VALUES ({id}, {partner}, {target}, {actor}, {now}) ON CONFLICT DO NOTHING""",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        }, ct);
        if (inserted != 1) return new(NominationOutcome.Conflict);
        Audit(kind, id, partner, target, actor, "manager_nominated", now);
        await db.SaveChangesAsync(ct);
        var entry = await FindAsync(kind, id, ct);
        await tx.CommitAsync(ct);
        return new(NominationOutcome.Created, entry);
    }

    public async Task<NominationResult> CancelAsync(CentralPartnerKind kind, Guid partner, Guid id, Guid actor,
        DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockAsync(kind, partner, ct) == Guid.Empty) return new(NominationOutcome.NotFound);
        var prior = await FindAsync(kind, id, ct);
        if (prior is null || prior.PartnerId != partner) return new(NominationOutcome.NotFound);
        if (prior.CancelledAtUtc is not null) return new(NominationOutcome.Existing, prior);
        await db.Database.ExecuteSqlInterpolatedAsync(kind switch
        {
            CentralPartnerKind.Bank => $"""UPDATE central_bank_manager_nominations SET "CancelledBy" = {actor}, "CancelledAtUtc" = {now} WHERE "Id" = {id} AND "PartnerId" = {partner} AND "CancelledAtUtc" IS NULL""",
            CentralPartnerKind.Organization => $"""UPDATE central_organization_manager_nominations SET "CancelledBy" = {actor}, "CancelledAtUtc" = {now} WHERE "Id" = {id} AND "PartnerId" = {partner} AND "CancelledAtUtc" IS NULL""",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        }, ct);
        Audit(kind, id, partner, prior.UserId, actor, "manager_nomination_cancelled", now);
        await db.SaveChangesAsync(ct);
        var entry = await FindAsync(kind, id, ct);
        await tx.CommitAsync(ct);
        return new(NominationOutcome.Existing, entry);
    }

    private void Audit(CentralPartnerKind kind, Guid id, Guid partner, Guid target, Guid actor, string action, DateTimeOffset now) =>
        db.AuditEvents.Add(new AuditEventRow
        {
            Id = Guid.NewGuid(), AggregateType = kind == CentralPartnerKind.Bank ? "BankManagerNomination" : "OrganizationManagerNomination",
            AggregateId = id, ActorId = $"user:{actor:D}", Action = action,
            Reason = $"partner:{partner:D};target:{target:D}", OccurredAtUtc = now
        });
}
