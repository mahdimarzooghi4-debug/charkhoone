using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Brokerages;

public sealed class CentralBrokerageEntry
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; }
}

public enum CentralBrokerageRegistrationOutcome { Created, Existing, Conflict }
public sealed record CentralBrokerageRegistrationResult(CentralBrokerageRegistrationOutcome Outcome, CentralBrokerageEntry? Entry = null);

public enum CentralBrokerageMembershipOutcome { Created, Existing, NotFound, Conflict }
public sealed record CentralBrokerageMembershipResult(CentralBrokerageMembershipOutcome Outcome, BrokerageStaffEntry? Entry = null);

public sealed class EfCentralBrokerageRegistry(CharkhooneDbContext db)
{
    public async Task<IReadOnlyList<CentralBrokerageEntry>> ListAsync(int offset, int limit, CancellationToken ct) =>
        await db.Database.SqlQuery<CentralBrokerageEntry>(
            $"""
            SELECT "Id", "Name", "IsActive" FROM brokerage_partners
            ORDER BY "Id" LIMIT {limit} OFFSET {offset}
            """).ToListAsync(ct);

    public async Task<CentralBrokerageRegistrationResult> RegisterAsync(Guid id, string name, Guid actor,
        DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Existing primary key is the retry boundary. No update, activation, or name-based identity matching.
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO brokerage_partners ("Id", "Name", "IsActive")
            VALUES ({id}, {name}, false)
            ON CONFLICT ("Id") DO NOTHING
            """, ct);

        var entry = await db.Database.SqlQuery<CentralBrokerageEntry>(
            $"""
            SELECT "Id", "Name", "IsActive" FROM brokerage_partners WHERE "Id" = {id} FOR UPDATE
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
            SELECT "Id", "Name", "IsActive" FROM brokerage_partners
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

    public async Task<bool> RevokeManagerAsync(Guid brokerage, Guid target, Guid actor,
        DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var partner = await db.Database.SqlQuery<CentralBrokerageEntry>(
            $"""
            SELECT "Id", "Name", "IsActive" FROM brokerage_partners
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
        if (!membership.IsActive) return true;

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
            SELECT "Id", "Name", "IsActive" FROM brokerage_partners
            WHERE "Id" = {brokerage} FOR UPDATE
            """).SingleOrDefaultAsync(ct);
        if (partner is null) return false;
        if (!partner.IsActive) return true;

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
