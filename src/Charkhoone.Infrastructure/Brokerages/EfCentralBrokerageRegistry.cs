using Charkhoone.Infrastructure.Partners;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Brokerages;

public sealed class CentralBrokerageEntry
{
    public int PartnerCode { get; set; }
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; }
}

public enum CentralBrokerageRegistrationOutcome { Created, Existing, Conflict }
public sealed record CentralBrokerageRegistrationResult(CentralBrokerageRegistrationOutcome Outcome, CentralBrokerageEntry? Entry = null);

public enum CentralBrokerageMembershipOutcome { Created, Existing, NotFound, Conflict }
public sealed record CentralBrokerageMembershipResult(CentralBrokerageMembershipOutcome Outcome, BrokerageStaffEntry? Entry = null);

public enum InitialActivationOutcome { Applied, Existing, NotFound, Conflict }

public sealed class InitialActivationRecord
{
    public Guid UserId { get; set; }
    public string Subject { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
}

public sealed record CentralBrokeragePeoplePage(CentralBrokerageEntry Partner, IReadOnlyList<BrokerageStaffEntry> Items,
    Guid? ActivationUserId, string? ActivationState);

public sealed class EfCentralBrokerageRegistry(CharkhooneDbContext db)
{
    public async Task<IReadOnlyList<CentralBrokerageEntry>> ListAsync(int offset, int limit, CancellationToken ct) =>
        await db.Database.SqlQuery<CentralBrokerageEntry>(
            $"""
            SELECT "Id", "Name", "IsActive", "PartnerCode" FROM brokerage_partners
            ORDER BY "PartnerCode" LIMIT {limit} OFFSET {offset}
            """).ToListAsync(ct);

    public async Task<CentralBrokeragePeoplePage?> ReadPeopleAsync(Guid brokerage, int offset, int limit, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var partner = await LockPartnerAsync(brokerage, ct);
        if (partner is null) return null;
        var rows = await db.Database.SqlQuery<BrokerageStaffEntry>(
            $"""
            SELECT s."UserId", u."PreferredName" AS "Name", s."Role", s."IsActive"
            FROM brokerage_staff s INNER JOIN users u ON u."Id" = s."UserId"
            WHERE s."BrokerageId" = {brokerage} ORDER BY s."UserId" LIMIT {limit} OFFSET {offset}
            """).ToListAsync(ct);
        var activation = await ReadInitialActivationAsync(brokerage, ct);
        return new(partner, rows, activation?.UserId, activation?.State);
    }

    public async Task<CentralBrokerageRegistrationResult> RegisterAsync(Guid id, string name, Guid actor,
        DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await GuardedPartnerDeletion.IsRetiredAsync(db, "brokerages", "BrokeragePartner", id, ct))
            return new(CentralBrokerageRegistrationOutcome.Conflict);
        // Existing primary key is the retry boundary. No update, activation, or name-based identity matching.
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO brokerage_partners ("Id", "Name", "IsActive")
            VALUES ({id}, {name}, false)
            ON CONFLICT ("Id") DO NOTHING
            """, ct);

        var entry = await db.Database.SqlQuery<CentralBrokerageEntry>(
            $"""
            SELECT "Id", "Name", "IsActive", "PartnerCode" FROM brokerage_partners WHERE "Id" = {id} FOR UPDATE
            """).SingleAsync(ct);

        if (!string.Equals(entry.Name, name, StringComparison.Ordinal))
            return new(CentralBrokerageRegistrationOutcome.Conflict);

        if (inserted == 1)
        {
            db.AuditEvents.Add(new AuditEventRow
            {
                Id = Guid.NewGuid(), AggregateType = "BrokeragePartner", AggregateId = id,
                ActorId = $"user:{actor:D}", Action = "brokerage_registered",
                Reason = "registered_inactive", OccurredAtUtc = now
            });
            await db.SaveChangesAsync(ct);
        }

        await tx.CommitAsync(ct);
        return new(inserted == 1 ? CentralBrokerageRegistrationOutcome.Created : CentralBrokerageRegistrationOutcome.Existing, entry);
    }

    public async Task<CentralBrokerageMembershipResult> PrepareMembershipAsync(Guid brokerage, Guid target,
        Guid actor, bool initialManager, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Share the lock order with the existing delegated staff service.
        var partner = await db.Database.SqlQuery<CentralBrokerageEntry>(
            $"""
            SELECT "Id", "Name", "IsActive", "PartnerCode" FROM brokerage_partners
            WHERE "Id" = {brokerage} FOR UPDATE
            """).SingleOrDefaultAsync(ct);
        if (partner is null)
            return new(CentralBrokerageMembershipOutcome.NotFound);

        // Only a pre-existing, mapped internal identity may be referenced.
        var exists = await db.Database.SqlQuery<bool>(
            $"""
            SELECT EXISTS (SELECT 1 FROM users WHERE "Id" = {target}
                AND length(trim("OidcSubject")) > 0) AS "Value"
            """).SingleAsync(ct);
        if (!exists) return new(CentralBrokerageMembershipOutcome.NotFound);
        if (!await EfCentralAccountProvisioning.MatchesAppointmentScopeAsync(db, target,
            initialManager ? "brokerage-manager" : "partner-staff", brokerage, ct))
            return new(CentralBrokerageMembershipOutcome.Conflict);

        var existing = await db.Database.SqlQuery<BrokerageStaffEntry>(
            $"""
            SELECT s."UserId", u."PreferredName" AS "Name", s."Role", s."IsActive"
            FROM brokerage_staff s INNER JOIN users u ON u."Id" = s."UserId"
            WHERE s."BrokerageId" = {brokerage} AND s."UserId" = {target}
            """).SingleOrDefaultAsync(ct);
        if (existing is not null)
        {
            // A replay cannot restore or overwrite an evolved membership.
            if (!existing.IsActive && existing.Role == (initialManager ? "manager" : null))
                return new(CentralBrokerageMembershipOutcome.Existing, existing);
            return new(CentralBrokerageMembershipOutcome.Conflict);
        }

        if (initialManager)
        {
            // Initial preparation is not replacement or activation of an existing manager.
            if (partner.IsActive || await db.Database.SqlQuery<bool>(
                $"""
                SELECT EXISTS (SELECT 1 FROM brokerage_staff
                    WHERE "BrokerageId" = {brokerage} AND "Role" = 'manager') AS "Value"
                """).SingleAsync(ct))
                return new(CentralBrokerageMembershipOutcome.Conflict);
        }

        string? role = initialManager ? "manager" : null;
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO brokerage_staff ("BrokerageId", "UserId", "Role", "IsActive", "UpdatedAtUtc")
            VALUES ({brokerage}, {target}, {role}, false, {now})
            """, ct);

        db.AuditEvents.Add(new AuditEventRow
        {
            Id = Guid.NewGuid(), AggregateType = "BrokerageStaff", AggregateId = brokerage,
            ActorId = $"user:{actor:D}",
            Action = initialManager ? "brokerage_initial_manager_prepared" : "brokerage_staff_precleared",
            Reason = $"target:{target:D};inactive:true", OccurredAtUtc = now
        });
        await db.SaveChangesAsync(ct);
        var entry = await db.Database.SqlQuery<BrokerageStaffEntry>(
            $"""
            SELECT s."UserId", u."PreferredName" AS "Name", s."Role", s."IsActive"
            FROM brokerage_staff s INNER JOIN users u ON u."Id" = s."UserId"
            WHERE s."BrokerageId" = {brokerage} AND s."UserId" = {target}
            """).SingleAsync(ct);
        await tx.CommitAsync(ct);
        return new(CentralBrokerageMembershipOutcome.Created, entry);
    }

    // Observational read only. The result is not an activation authorization.
    public Task<string?> FindPreparedManagerSubjectAsync(Guid brokerage, Guid target, CancellationToken ct) =>
        db.Database.SqlQuery<string>(
            $"""
            SELECT u."OidcSubject" AS "Value" FROM brokerage_staff s
            INNER JOIN brokerage_partners p ON p."Id" = s."BrokerageId"
            INNER JOIN users u ON u."Id" = s."UserId"
            WHERE s."BrokerageId" = {brokerage} AND s."UserId" = {target}
                AND s."Role" = 'manager' AND NOT s."IsActive" AND NOT p."IsActive"
            """).SingleOrDefaultAsync(ct);

    private Task<CentralBrokerageEntry?> LockPartnerAsync(Guid brokerage, CancellationToken ct) =>
        db.Database.SqlQuery<CentralBrokerageEntry>(
            $"""
            SELECT "Id", "Name", "IsActive", "PartnerCode" FROM brokerage_partners WHERE "Id" = {brokerage} FOR UPDATE
            """).SingleOrDefaultAsync(ct);

    private Task<InitialActivationRecord?> ReadInitialActivationAsync(Guid brokerage, CancellationToken ct) =>
        db.Database.SqlQuery<InitialActivationRecord>(
            $"""
            SELECT "UserId", "Subject", "State" FROM brokerage_initial_activations WHERE "BrokerageId" = {brokerage}
            """).SingleOrDefaultAsync(ct);

    private Task<bool> IsInitialActivationEligibleAsync(Guid brokerage, Guid target, string subject, CancellationToken ct) =>
        db.Database.SqlQuery<bool>(
            $"""
            SELECT (
                EXISTS (SELECT 1 FROM brokerage_staff s INNER JOIN users u ON u."Id" = s."UserId"
                    WHERE s."BrokerageId" = {brokerage} AND s."UserId" = {target}
                      AND s."Role" = 'manager' AND NOT s."IsActive" AND u."OidcSubject" = {subject})
                AND NOT EXISTS (SELECT 1 FROM brokerage_staff WHERE "BrokerageId" = {brokerage}
                    AND ("IsActive" OR ("Role" = 'manager' AND "UserId" <> {target})))
                AND EXISTS (SELECT 1 FROM audit_events WHERE "AggregateType" = 'BrokeragePartner'
                    AND "AggregateId" = {brokerage} AND "Action" = 'brokerage_registered')
                AND EXISTS (SELECT 1 FROM audit_events WHERE "AggregateType" = 'BrokerageStaff'
                    AND "AggregateId" = {brokerage} AND "Action" = 'brokerage_initial_manager_prepared'
                    AND "Reason" = {($"target:{target:D};inactive:true")})
                AND NOT EXISTS (SELECT 1 FROM audit_events WHERE "AggregateId" = {brokerage}
                    AND (("AggregateType" = 'BrokeragePartner' AND "Action" = 'brokerage_suspended')
                      OR ("AggregateType" = 'BrokerageStaff' AND "Action" = 'brokerage_manager_revoked')))
            ) AS "Value"
            """).SingleAsync(ct);

    public async Task<InitialActivationOutcome> AuthorizeInitialActivationAsync(Guid brokerage, Guid target, Guid actor,
        DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var partner = await LockPartnerAsync(brokerage, ct);
        if (partner is null) return InitialActivationOutcome.NotFound;
        var prior = await ReadInitialActivationAsync(brokerage, ct);
        if (partner.IsActive || (prior is not null && prior.State != "pending"))
            return InitialActivationOutcome.Conflict;
        var subject = await FindPreparedManagerSubjectAsync(brokerage, target, ct);
        if (subject is null) return InitialActivationOutcome.NotFound;
        if (target == actor || !Guid.TryParseExact(subject, "D", out var id) || id == Guid.Empty ||
            !await IsInitialActivationEligibleAsync(brokerage, target, subject, ct))
            return InitialActivationOutcome.Conflict;
        if (prior is not null)
            return prior.State == "pending" && prior.UserId == target && prior.Subject == subject
                ? InitialActivationOutcome.Existing : InitialActivationOutcome.Conflict;

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO brokerage_initial_activations ("BrokerageId", "UserId", "Subject", "AuthorizedBy", "AuthorizedAtUtc", "State")
            VALUES ({brokerage}, {target}, {subject}, {actor}, {now}, 'pending')
            """, ct);
        AddInitialActivationAudit(brokerage, actor, target, "brokerage_initial_activation_authorized", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return InitialActivationOutcome.Applied;
    }

    public Task<List<Guid>> ListPendingInitialActivationAsync(Guid target, string subject, CancellationToken ct) =>
        db.Database.SqlQuery<Guid>($"""
            SELECT a."BrokerageId" AS "Value" FROM brokerage_initial_activations a
            JOIN brokerage_staff s ON s."BrokerageId"=a."BrokerageId" AND s."UserId"=a."UserId"
            JOIN brokerage_partners p ON p."Id"=a."BrokerageId"
            JOIN users u ON u."Id"=s."UserId"
            WHERE a."UserId"={target} AND a."Subject"={subject} AND u."OidcSubject"={subject}
                AND a."State"='pending' AND s."Role"='manager' AND NOT s."IsActive" AND NOT p."IsActive"
            ORDER BY a."BrokerageId" LIMIT 2
            """).ToListAsync(ct);

    public async Task<bool> HasPendingInitialActivationAsync(Guid brokerage, Guid target, string subject, CancellationToken ct) =>
        await db.Database.SqlQuery<bool>(
            $"""
            SELECT EXISTS (SELECT 1 FROM brokerage_initial_activations
                WHERE "BrokerageId" = {brokerage} AND "UserId" = {target}
                AND "Subject" = {subject} AND "State" = 'pending') AS "Value"
            """).SingleAsync(ct);

    // Only the endpoint's verified target and fresh read-only provider checks can reach this command.
    public async Task<InitialActivationOutcome> ConfirmInitialActivationAsync(Guid brokerage, Guid target, string subject,
        DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var partner = await LockPartnerAsync(brokerage, ct);
        var pending = await ReadInitialActivationAsync(brokerage, ct);
        if (partner is null || pending is null || pending.UserId != target || pending.Subject != subject)
            return InitialActivationOutcome.NotFound;
        if (partner.IsActive || pending.State != "pending" ||
            !await IsInitialActivationEligibleAsync(brokerage, target, subject, ct))
            return InitialActivationOutcome.Conflict;

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE brokerage_staff SET "IsActive" = true, "UpdatedAtUtc" = {now}
              WHERE "BrokerageId" = {brokerage} AND "UserId" = {target} AND "Role" = 'manager';
            UPDATE brokerage_partners SET "IsActive" = true WHERE "Id" = {brokerage};
            UPDATE brokerage_initial_activations SET "State" = 'consumed', "ResolvedAtUtc" = {now}
              WHERE "BrokerageId" = {brokerage} AND "State" = 'pending';
            """, ct);
        AddInitialActivationAudit(brokerage, target, target, "brokerage_initial_activation_confirmed", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return InitialActivationOutcome.Applied;
    }

    private void AddInitialActivationAudit(Guid brokerage, Guid actor, Guid target, string action, DateTimeOffset now) =>
        db.AuditEvents.Add(new AuditEventRow
        {
            Id = Guid.NewGuid(), AggregateType = "BrokeragePartner", AggregateId = brokerage,
            ActorId = $"user:{actor:D}", Action = action, Reason = $"target:{target:D}", OccurredAtUtc = now
        });

    private async Task CancelPendingActivationAsync(Guid brokerage, Guid? target, Guid actor, DateTimeOffset now, CancellationToken ct)
    {
        var pending = await ReadInitialActivationAsync(brokerage, ct);
        if (pending is null || pending.State != "pending" || (target.HasValue && pending.UserId != target.Value))
            return;
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE brokerage_initial_activations SET "State" = 'cancelled', "ResolvedAtUtc" = {now}
            WHERE "BrokerageId" = {brokerage} AND "State" = 'pending'
            """, ct);
        AddInitialActivationAudit(brokerage, actor, pending.UserId, "brokerage_initial_activation_cancelled", now);
    }

    public async Task<bool> RevokeManagerAsync(Guid brokerage, Guid target, Guid actor,
        DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var partner = await db.Database.SqlQuery<CentralBrokerageEntry>(
            $"""
            SELECT "Id", "Name", "IsActive", "PartnerCode" FROM brokerage_partners
            WHERE "Id" = {brokerage} FOR UPDATE
            """).SingleOrDefaultAsync(ct);
        if (partner is null) return false;

        var membership = await db.Database.SqlQuery<BrokerageStaffEntry>(
            $"""
            SELECT s."UserId", u."PreferredName" AS "Name", s."Role", s."IsActive"
            FROM brokerage_staff s INNER JOIN users u ON u."Id" = s."UserId"
            WHERE s."BrokerageId" = {brokerage} AND s."UserId" = {target} AND s."Role" = 'manager'
            """).SingleOrDefaultAsync(ct);
        if (membership is null) return false;
        await CancelPendingActivationAsync(brokerage, target, actor, now, ct);
        if (!membership.IsActive)
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return true;
        }

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE brokerage_staff SET "IsActive" = false, "UpdatedAtUtc" = {now}
            WHERE "BrokerageId" = {brokerage} AND "UserId" = {target} AND "Role" = 'manager'
            """, ct);
        db.AuditEvents.Add(new AuditEventRow
        {
            Id = Guid.NewGuid(), AggregateType = "BrokerageStaff", AggregateId = brokerage,
            ActorId = $"user:{actor:D}", Action = "brokerage_manager_revoked",
            Reason = $"target:{target:D};inactive:true", OccurredAtUtc = now
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<bool> SuspendAsync(Guid brokerage, Guid actor, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var partner = await db.Database.SqlQuery<CentralBrokerageEntry>(
            $"""
            SELECT "Id", "Name", "IsActive", "PartnerCode" FROM brokerage_partners
            WHERE "Id" = {brokerage} FOR UPDATE
            """).SingleOrDefaultAsync(ct);
        if (partner is null) return false;
        await CancelPendingActivationAsync(brokerage, null, actor, now, ct);
        if (!partner.IsActive)
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return true;
        }

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE brokerage_partners SET "IsActive" = false WHERE "Id" = {brokerage}
            """, ct);
        db.AuditEvents.Add(new AuditEventRow
        {
            Id = Guid.NewGuid(), AggregateType = "BrokeragePartner", AggregateId = brokerage,
            ActorId = $"user:{actor:D}", Action = "brokerage_suspended",
            Reason = "delegated_access_disabled", OccurredAtUtc = now
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }
}
