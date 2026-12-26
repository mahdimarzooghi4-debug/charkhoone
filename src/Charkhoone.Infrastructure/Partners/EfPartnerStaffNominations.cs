using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Partners;

public enum StaffNominationOutcome { Created, Existing, NotFound, Conflict }
public sealed class StaffNomination
{
    public Guid Id { get; set; }
    public Guid PartnerId { get; set; }
    public Guid UserId { get; set; }
    public DateTimeOffset NominatedAtUtc { get; set; }
    public DateTimeOffset? CancelledAtUtc { get; set; }
}
public sealed class ScopedStaffRow
{
    public Guid Id { get; set; }
    public string? DisplayName { get; set; }
    public DateTimeOffset NominatedAtUtc { get; set; }
}
public sealed record ScopedStaffWorkspace(Guid PartnerId, bool CanList, bool CanNominate, bool CanCancel,
    IReadOnlyList<ScopedStaffRow> Items, int Page, int PageSize, bool HasMore, bool NominationCandidatesAvailable);
public sealed record StaffNominationResult(StaffNominationOutcome Outcome, StaffNomination? Entry = null);

public sealed class EfPartnerStaffNominations(CharkhooneDbContext db)
{
    private Task<Guid> LockAsync(CentralPartnerKind kind, Guid partner, CancellationToken ct) =>
        db.Database.SqlQuery<Guid>(kind switch
        {
            CentralPartnerKind.Bank => $"""SELECT "Id" AS "Value" FROM central_bank_directory WHERE "Id" = {partner} FOR UPDATE""",
            CentralPartnerKind.Organization => $"""SELECT "Id" AS "Value" FROM central_organization_directory WHERE "Id" = {partner} FOR UPDATE""",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        }).SingleOrDefaultAsync(ct);

    private Task<StaffNomination?> FindAsync(CentralPartnerKind kind, Guid id, CancellationToken ct) =>
        db.Database.SqlQuery<StaffNomination>(kind switch
        {
            CentralPartnerKind.Bank => $"""SELECT "Id", "PartnerId", "UserId", "NominatedAtUtc", "CancelledAtUtc" FROM central_bank_staff_nominations WHERE "Id" = {id}""",
            CentralPartnerKind.Organization => $"""SELECT "Id", "PartnerId", "UserId", "NominatedAtUtc", "CancelledAtUtc" FROM central_organization_staff_nominations WHERE "Id" = {id}""",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        }).SingleOrDefaultAsync(ct);

    private Task<StaffNomination?> CurrentAsync(CentralPartnerKind kind, Guid partner, Guid target, CancellationToken ct) =>
        db.Database.SqlQuery<StaffNomination>(kind switch
        {
            CentralPartnerKind.Bank => $"""SELECT "Id", "PartnerId", "UserId", "NominatedAtUtc", "CancelledAtUtc" FROM central_bank_staff_nominations WHERE "PartnerId" = {partner} AND "UserId" = {target} AND "CancelledAtUtc" IS NULL""",
            CentralPartnerKind.Organization => $"""SELECT "Id", "PartnerId", "UserId", "NominatedAtUtc", "CancelledAtUtc" FROM central_organization_staff_nominations WHERE "PartnerId" = {partner} AND "UserId" = {target} AND "CancelledAtUtc" IS NULL""",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        }).SingleOrDefaultAsync(ct);

    public async Task<IReadOnlyList<StaffNomination>?> ListAsync(CentralPartnerKind kind, Guid partner, int offset,
        int limit, CancellationToken ct, StaffDelegationActor? delegated = null)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockAsync(kind, partner, ct) == Guid.Empty) return null;
        if (delegated is not null && !await EfPartnerStaffDelegations.AllowsAsync(db, kind, partner, delegated, StaffCapability.List, ct))
            return null;
        var rows = await db.Database.SqlQuery<StaffNomination>(kind switch
        {
            CentralPartnerKind.Bank => $"""SELECT "Id", "PartnerId", "UserId", "NominatedAtUtc", "CancelledAtUtc" FROM central_bank_staff_nominations WHERE "PartnerId" = {partner} AND "CancelledAtUtc" IS NULL ORDER BY "Id" LIMIT {limit} OFFSET {offset}""",
            CentralPartnerKind.Organization => $"""SELECT "Id", "PartnerId", "UserId", "NominatedAtUtc", "CancelledAtUtc" FROM central_organization_staff_nominations WHERE "PartnerId" = {partner} AND "CancelledAtUtc" IS NULL ORDER BY "Id" LIMIT {limit} OFFSET {offset}""",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        }).ToListAsync(ct);
        return rows;
    }

    // Delegated UX may reveal a name only for a nomination already scoped to
    // this exact partner, and only under independent list authority. The
    // original administrative and legacy appointment contract is unchanged.
    public async Task<ScopedStaffWorkspace?> WorkspaceAsync(CentralPartnerKind kind, Guid partner, int page,
        int size, StaffDelegationActor delegated, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockAsync(kind, partner, ct) == Guid.Empty) return null;
        var list = await EfPartnerStaffDelegations.AllowsAsync(db, kind, partner, delegated, StaffCapability.List, ct);
        var nominate = await EfPartnerStaffDelegations.AllowsAsync(db, kind, partner, delegated, StaffCapability.Nominate, ct);
        var cancel = await EfPartnerStaffDelegations.AllowsAsync(db, kind, partner, delegated, StaffCapability.Cancel, ct);
        if (!list && !nominate && !cancel) return null;
        // A missing provisioning record is NOT affirmative partner scope.
        // The current central_account_provisioning category constraint does
        // not support 'partner-staff'. Therefore no safe new candidate
        // directory exists; do not broaden to arbitrary legacy identities.
        List<ScopedStaffRow> rows = [];
        if (list)
        {
            var offset = (page - 1) * size;
            var limit = size + 1;
            rows = await db.Database.SqlQuery<ScopedStaffRow>(kind switch
            {
                CentralPartnerKind.Bank => $"""SELECT n."Id", CASE WHEN EXISTS (SELECT 1 FROM central_account_provisioning p WHERE p."Subject"::text = u."OidcSubject" AND p."State" = 'created' AND p."ActivationState" = 'activated' AND p."Category" = 'partner-staff' AND p."BankId" = {partner} AND p."OrganizationId" IS NULL AND p."BrokerageId" IS NULL) AND NOT EXISTS (SELECT 1 FROM central_account_provisioning x WHERE x."Subject"::text = u."OidcSubject" AND (x."State" <> 'created' OR x."ActivationState" <> 'activated' OR x."Category" <> 'partner-staff' OR COALESCE(x."BankId",x."OrganizationId",x."BrokerageId") IS DISTINCT FROM {partner})) THEN u."PreferredName" ELSE NULL END AS "DisplayName", n."NominatedAtUtc" FROM central_bank_staff_nominations n INNER JOIN users u ON n."UserId" = u."Id" WHERE n."PartnerId" = {partner} AND n."CancelledAtUtc" IS NULL ORDER BY n."Id" LIMIT {limit} OFFSET {offset}""",
                CentralPartnerKind.Organization => $"""SELECT n."Id", CASE WHEN EXISTS (SELECT 1 FROM central_account_provisioning p WHERE p."Subject"::text = u."OidcSubject" AND p."State" = 'created' AND p."ActivationState" = 'activated' AND p."Category" = 'partner-staff' AND p."OrganizationId" = {partner} AND p."BankId" IS NULL AND p."BrokerageId" IS NULL) AND NOT EXISTS (SELECT 1 FROM central_account_provisioning x WHERE x."Subject"::text = u."OidcSubject" AND (x."State" <> 'created' OR x."ActivationState" <> 'activated' OR x."Category" <> 'partner-staff' OR COALESCE(x."BankId",x."OrganizationId",x."BrokerageId") IS DISTINCT FROM {partner})) THEN u."PreferredName" ELSE NULL END AS "DisplayName", n."NominatedAtUtc" FROM central_organization_staff_nominations n INNER JOIN users u ON n."UserId" = u."Id" WHERE n."PartnerId" = {partner} AND n."CancelledAtUtc" IS NULL ORDER BY n."Id" LIMIT {limit} OFFSET {offset}""",
                _ => throw new ArgumentOutOfRangeException(nameof(kind))
            }).ToListAsync(ct);
            foreach (var row in rows) row.DisplayName = SafeDisplayName(row.DisplayName);
        }
        // DisplayName is the persisted profile name, not a verified legal name.
        // No username, phone, subject, or raw user ID is projected.
        return new(partner, list, nominate, cancel, rows.Take(size).ToArray(), page, size, rows.Count > size, false);
    }

    private static string? SafeDisplayName(string? value)
    {
        var clean = value?.Trim();
        if (string.IsNullOrEmpty(clean) || clean.Length > 120 ||
            !System.Text.RegularExpressions.Regex.IsMatch(clean, @"^\p{L}[\p{L}\p{M} .‌'-]{1,119}$") ||
            Guid.TryParse(clean, out _) || System.Text.RegularExpressions.Regex.IsMatch(clean, @"\b(?:[a-fA-F0-9]{32}|[a-fA-F0-9]{64})\b")) return null;
        return clean;
    }

    private Task<bool> HasPositiveStaffScopeAsync(CentralPartnerKind kind, Guid partner, Guid target, CancellationToken ct) =>
        db.Database.SqlQuery<bool>(kind switch
        {
            CentralPartnerKind.Bank => $"""SELECT EXISTS (SELECT 1 FROM central_account_provisioning p JOIN users u ON p."Subject"::text = u."OidcSubject" WHERE u."Id" = {target} AND p."Category" = 'partner-staff' AND p."State" = 'created' AND p."ActivationState" = 'activated' AND p."BankId" = {partner} AND p."OrganizationId" IS NULL AND p."BrokerageId" IS NULL) AS "Value" """,
            CentralPartnerKind.Organization => $"""SELECT EXISTS (SELECT 1 FROM central_account_provisioning p JOIN users u ON p."Subject"::text = u."OidcSubject" WHERE u."Id" = {target} AND p."Category" = 'partner-staff' AND p."State" = 'created' AND p."ActivationState" = 'activated' AND p."OrganizationId" = {partner} AND p."BankId" IS NULL AND p."BrokerageId" IS NULL) AS "Value" """,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        }).SingleAsync(ct);

    public async Task<StaffNominationResult> NominateAsync(CentralPartnerKind kind, Guid partner, Guid id, Guid target,
        Guid actor, DateTimeOffset now, CancellationToken ct, StaffDelegationActor? delegated = null)
    {
        if (target == actor) return new(StaffNominationOutcome.Conflict);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockAsync(kind, partner, ct) == Guid.Empty) return new(StaffNominationOutcome.NotFound);
        if (delegated is not null && (delegated.UserId != actor ||
            !await EfPartnerStaffDelegations.AllowsAsync(db, kind, partner, delegated, StaffCapability.Nominate, ct)))
            return new(StaffNominationOutcome.NotFound);
        // Unlike central-admin legacy nomination, delegated nomination needs
        // affirmative prepared, activated and exact partner-staff scope.
        // Current schema cannot produce that category: deny without a write.
        if (delegated is not null && !await HasPositiveStaffScopeAsync(kind, partner, target, ct))
            return new(StaffNominationOutcome.Conflict);
        var prior = await FindAsync(kind, id, ct);
        if (prior is not null)
            return prior.PartnerId == partner && prior.UserId == target && prior.CancelledAtUtc is null
                ? new(StaffNominationOutcome.Existing, prior) : new(StaffNominationOutcome.Conflict);
        if (!await db.Database.SqlQuery<bool>(
            $"""SELECT EXISTS (SELECT 1 FROM users WHERE "Id" = {target} AND length(trim("OidcSubject")) > 0) AS "Value" """).SingleAsync(ct))
            return new(StaffNominationOutcome.NotFound);
        if (!await EfCentralAccountProvisioning.MatchesAppointmentScopeAsync(db, target, "partner-staff", partner, ct))
            return new(StaffNominationOutcome.Conflict);
        if (await CurrentAsync(kind, partner, target, ct) is not null) return new(StaffNominationOutcome.Conflict);
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync(kind switch
        {
            CentralPartnerKind.Bank => $"""INSERT INTO central_bank_staff_nominations ("Id", "PartnerId", "UserId", "NominatedBy", "NominatedAtUtc") VALUES ({id}, {partner}, {target}, {actor}, {now}) ON CONFLICT DO NOTHING""",
            CentralPartnerKind.Organization => $"""INSERT INTO central_organization_staff_nominations ("Id", "PartnerId", "UserId", "NominatedBy", "NominatedAtUtc") VALUES ({id}, {partner}, {target}, {actor}, {now}) ON CONFLICT DO NOTHING""",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        }, ct);
        if (inserted != 1) return new(StaffNominationOutcome.Conflict);
        Audit(kind, id, partner, target, actor, "staff_nominated", now);
        await db.SaveChangesAsync(ct);
        var entry = await FindAsync(kind, id, ct);
        await tx.CommitAsync(ct);
        return new(StaffNominationOutcome.Created, entry);
    }

    public async Task<StaffNominationResult> CancelAsync(CentralPartnerKind kind, Guid partner, Guid id, Guid actor,
        DateTimeOffset now, CancellationToken ct, StaffDelegationActor? delegated = null)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockAsync(kind, partner, ct) == Guid.Empty) return new(StaffNominationOutcome.NotFound);
        if (delegated is not null && (delegated.UserId != actor ||
            !await EfPartnerStaffDelegations.AllowsAsync(db, kind, partner, delegated, StaffCapability.Cancel, ct)))
            return new(StaffNominationOutcome.NotFound);
        var prior = await FindAsync(kind, id, ct);
        if (prior is null || prior.PartnerId != partner || (delegated is not null && prior.UserId == actor)) return new(StaffNominationOutcome.NotFound);
        if (prior.CancelledAtUtc is not null) return new(StaffNominationOutcome.Existing, prior);
        await db.Database.ExecuteSqlInterpolatedAsync(kind switch
        {
            CentralPartnerKind.Bank => $"""UPDATE central_bank_staff_nominations SET "CancelledBy" = {actor}, "CancelledAtUtc" = {now} WHERE "Id" = {id} AND "PartnerId" = {partner} AND "CancelledAtUtc" IS NULL""",
            CentralPartnerKind.Organization => $"""UPDATE central_organization_staff_nominations SET "CancelledBy" = {actor}, "CancelledAtUtc" = {now} WHERE "Id" = {id} AND "PartnerId" = {partner} AND "CancelledAtUtc" IS NULL""",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        }, ct);
        Audit(kind, id, partner, prior.UserId, actor, "staff_nomination_cancelled", now);
        await db.SaveChangesAsync(ct);
        var entry = await FindAsync(kind, id, ct);
        await tx.CommitAsync(ct);
        return new(StaffNominationOutcome.Existing, entry);
    }

    private void Audit(CentralPartnerKind kind, Guid id, Guid partner, Guid target, Guid actor, string action, DateTimeOffset now) =>
        db.AuditEvents.Add(new AuditEventRow
        {
            Id = Guid.NewGuid(), AggregateType = kind == CentralPartnerKind.Bank ? "BankStaffNomination" : "OrganizationStaffNomination",
            AggregateId = id, ActorId = $"user:{actor:D}", Action = action,
            Reason = $"partner:{partner:D};target:{target:D}", OccurredAtUtc = now
        });
}
