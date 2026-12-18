using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Partners;

public enum InternalDirectory { Banks, Organizations, Brokerages }
public sealed record InternalDirectoryPermissionSet(bool CanReadBanks, bool CanReadOrganizations, bool CanReadBrokerages);
public sealed class InternalDirectoryGrant
{
    public Guid NominationId { get; set; }
    public Guid UserId { get; set; }
    public bool CanReadBanks { get; set; }
    public bool CanReadOrganizations { get; set; }
    public bool CanReadBrokerages { get; set; }
    public long Revision { get; set; }
    public DateTimeOffset AuthorizedAtUtc { get; set; }
    public DateTimeOffset? RevokedAtUtc { get; set; }
}
public sealed class InternalDirectoryItem
{
    public int PartnerCode { get; set; }
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
}
internal sealed class StaffPermissionTarget
{
    public Guid UserId { get; set; }
    public string Subject { get; set; } = string.Empty;
    public DateTimeOffset? CancelledAtUtc { get; set; }
}

public sealed class EfInternalStaffPermissions(CharkhooneDbContext db)
{
    private Task<string?> LockUserAsync(Guid user, CancellationToken ct) =>
        db.Database.SqlQuery<string>(
            $"""SELECT "OidcSubject" AS "Value" FROM users WHERE "Id" = {user} FOR UPDATE""").SingleOrDefaultAsync(ct);

    private Task<StaffPermissionTarget?> TargetAsync(Guid nomination, CancellationToken ct) =>
        db.Database.SqlQuery<StaffPermissionTarget>(
            $"""SELECT "UserId", "Subject", "CancelledAtUtc" FROM internal_staff_nominations WHERE "Id" = {nomination}""")
            .SingleOrDefaultAsync(ct);

    public Task<InternalDirectoryGrant?> ReadAsync(Guid nomination, CancellationToken ct) =>
        db.Database.SqlQuery<InternalDirectoryGrant>(
            $"""
            SELECT p."NominationId", n."UserId", p."CanReadBanks", p."CanReadOrganizations", p."CanReadBrokerages",
                   p."Revision", p."AuthorizedAtUtc", p."RevokedAtUtc"
            FROM internal_staff_directory_permissions p INNER JOIN internal_staff_nominations n ON n."Id" = p."NominationId"
            WHERE n."Id" = {nomination}
            """).SingleOrDefaultAsync(ct);

    public async Task<NominationOutcome> AuthorizeAsync(Guid nomination, InternalDirectoryPermissionSet permissions,
        Guid actor, DateTimeOffset now, CancellationToken ct)
    {
        if (!permissions.CanReadBanks && !permissions.CanReadOrganizations && !permissions.CanReadBrokerages)
            return NominationOutcome.Conflict;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var target = await TargetAsync(nomination, ct);
        if (target is null) return NominationOutcome.NotFound;
        var subject = await LockUserAsync(target.UserId, ct);
        target = await TargetAsync(nomination, ct);
        if (target is null || target.CancelledAtUtc is not null || string.IsNullOrWhiteSpace(subject) ||
            !string.Equals(subject, target.Subject, StringComparison.Ordinal)) return NominationOutcome.NotFound;
        if (target.UserId == actor) return NominationOutcome.Conflict;
        var existing = await ReadAsync(nomination, ct);
        if (existing is not null)
            return existing.RevokedAtUtc is null && existing.Revision == 1 &&
                existing.CanReadBanks == permissions.CanReadBanks &&
                existing.CanReadOrganizations == permissions.CanReadOrganizations &&
                existing.CanReadBrokerages == permissions.CanReadBrokerages
                ? NominationOutcome.Existing : NominationOutcome.Conflict;
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO internal_staff_directory_permissions ("NominationId", "CanReadBanks", "CanReadOrganizations",
                "CanReadBrokerages", "AuthorizedBy", "AuthorizedAtUtc")
            VALUES ({nomination}, {permissions.CanReadBanks}, {permissions.CanReadOrganizations},
                {permissions.CanReadBrokerages}, {actor}, {now})
            """, ct);
        Audit(nomination, actor, target.UserId, "internal_directory_permission_authorized", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return NominationOutcome.Created;
    }

    // Change only a live grant; use the same user lock as authorization, revocation and runtime reads.
    public async Task<NominationOutcome> ChangeAsync(Guid nomination, long expectedRevision,
        InternalDirectoryPermissionSet permissions, Guid actor, DateTimeOffset now, CancellationToken ct)
    {
        if (expectedRevision < 1 || expectedRevision == long.MaxValue ||
            (!permissions.CanReadBanks && !permissions.CanReadOrganizations && !permissions.CanReadBrokerages))
            return NominationOutcome.Conflict;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var target = await TargetAsync(nomination, ct);
        if (target is null) return NominationOutcome.NotFound;
        var subject = await LockUserAsync(target.UserId, ct);
        target = await TargetAsync(nomination, ct);
        if (target is null || target.CancelledAtUtc is not null || string.IsNullOrWhiteSpace(subject) ||
            !string.Equals(subject, target.Subject, StringComparison.Ordinal)) return NominationOutcome.NotFound;
        if (target.UserId == actor) return NominationOutcome.Conflict;
        var current = await ReadAsync(nomination, ct);
        if (current is null) return NominationOutcome.NotFound;
        if (current.RevokedAtUtc is not null) return NominationOutcome.Conflict;
        var same = current.CanReadBanks == permissions.CanReadBanks &&
            current.CanReadOrganizations == permissions.CanReadOrganizations &&
            current.CanReadBrokerages == permissions.CanReadBrokerages;
        if (current.Revision != expectedRevision)
        {
            // An exact retry is acknowledged only while its resulting revision is still current.
            if (!same || current.Revision != expectedRevision + 1) return NominationOutcome.Conflict;
            var replay = await db.Database.SqlQuery<bool>(
                $"""
                SELECT EXISTS (SELECT 1 FROM internal_staff_directory_permission_changes
                    WHERE "NominationId" = {nomination} AND "Revision" = {current.Revision}
                    AND "ChangedBy" = {actor} AND "NewCanReadBanks" = {permissions.CanReadBanks}
                    AND "NewCanReadOrganizations" = {permissions.CanReadOrganizations}
                    AND "NewCanReadBrokerages" = {permissions.CanReadBrokerages}) AS "Value"
                """).SingleAsync(ct);
            return replay ? NominationOutcome.Existing : NominationOutcome.Conflict;
        }
        if (same) return NominationOutcome.Existing;
        var revision = expectedRevision + 1;
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO internal_staff_directory_permission_changes ("NominationId", "Revision",
                "OldCanReadBanks", "OldCanReadOrganizations", "OldCanReadBrokerages",
                "NewCanReadBanks", "NewCanReadOrganizations", "NewCanReadBrokerages", "ChangedBy", "ChangedAtUtc")
            VALUES ({nomination}, {revision}, {current.CanReadBanks}, {current.CanReadOrganizations}, {current.CanReadBrokerages},
                {permissions.CanReadBanks}, {permissions.CanReadOrganizations}, {permissions.CanReadBrokerages}, {actor}, {now})
            """, ct);
        var updated = await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE internal_staff_directory_permissions SET "Revision" = {revision},
                "CanReadBanks" = {permissions.CanReadBanks}, "CanReadOrganizations" = {permissions.CanReadOrganizations},
                "CanReadBrokerages" = {permissions.CanReadBrokerages}
            WHERE "NominationId" = {nomination} AND "Revision" = {expectedRevision} AND "RevokedAtUtc" IS NULL
            """, ct);
        if (updated != 1) return NominationOutcome.Conflict;
        Audit(nomination, actor, target.UserId, "internal_directory_permission_changed", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return NominationOutcome.Created;
    }

    public async Task<NominationOutcome> RevokeAsync(Guid nomination, Guid actor, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var target = await TargetAsync(nomination, ct);
        if (target is null || await LockUserAsync(target.UserId, ct) is null) return NominationOutcome.NotFound;
        var existing = await ReadAsync(nomination, ct);
        if (existing is null) return NominationOutcome.NotFound;
        if (existing.RevokedAtUtc is not null) return NominationOutcome.Existing;
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""UPDATE internal_staff_directory_permissions SET "RevokedBy" = {actor}, "RevokedAtUtc" = {now} WHERE "NominationId" = {nomination} AND "RevokedAtUtc" IS NULL""", ct);
        Audit(nomination, actor, target.UserId, "internal_directory_permission_revoked", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return NominationOutcome.Existing;
    }

    public async Task<IReadOnlyList<InternalDirectoryItem>?> ListAsync(InternalDirectory directory, Guid actor,
        string subject, int offset, int limit, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var actualSubject = await LockUserAsync(actor, ct);
        if (!string.Equals(actualSubject, subject, StringComparison.Ordinal)) return null;
        var grant = await ReadEffectiveGrantAsync(actor, subject, ct);
        if (grant is null || !(directory switch
        {
            InternalDirectory.Banks => grant.CanReadBanks,
            InternalDirectory.Organizations => grant.CanReadOrganizations,
            InternalDirectory.Brokerages => grant.CanReadBrokerages,
            _ => false
        })) return null;
        // The authorization and data read share the same lock as nomination cancellation and grant revocation.
        return await db.Database.SqlQuery<InternalDirectoryItem>(directory switch
        {
            InternalDirectory.Banks => $"""SELECT "Id", "Name", "PartnerCode" FROM central_bank_directory ORDER BY "PartnerCode" LIMIT {limit} OFFSET {offset}""",
            InternalDirectory.Organizations => $"""SELECT "Id", "Name", "PartnerCode" FROM central_organization_directory ORDER BY "PartnerCode" LIMIT {limit} OFFSET {offset}""",
            InternalDirectory.Brokerages => $"""SELECT "Id", "Name", "PartnerCode" FROM brokerage_partners ORDER BY "PartnerCode" LIMIT {limit} OFFSET {offset}""",
            _ => throw new ArgumentOutOfRangeException(nameof(directory))
        }).ToListAsync(ct);
    }

    private async Task<InternalDirectoryGrant?> ReadEffectiveGrantAsync(Guid actor, string subject, CancellationToken ct)
    {
        return await db.Database.SqlQuery<InternalDirectoryGrant>(
            $"""
            SELECT p."NominationId", n."UserId", p."CanReadBanks", p."CanReadOrganizations", p."CanReadBrokerages",
                   p."Revision", p."AuthorizedAtUtc", p."RevokedAtUtc"
            FROM internal_staff_directory_permissions p INNER JOIN internal_staff_nominations n ON n."Id" = p."NominationId"
            WHERE n."UserId" = {actor} AND n."Subject" = {subject} AND n."CancelledAtUtc" IS NULL AND p."RevokedAtUtc" IS NULL
            """).SingleOrDefaultAsync(ct);
    }

    public async Task<InternalDirectoryPermissionSet?> ReadEffectiveAsync(Guid actor, string subject, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var actualSubject = await LockUserAsync(actor, ct);
        if (!string.Equals(actualSubject, subject, StringComparison.Ordinal)) return null;
        var grant = await ReadEffectiveGrantAsync(actor, subject, ct);
        return grant is null ? null : new(grant.CanReadBanks, grant.CanReadOrganizations, grant.CanReadBrokerages);
    }

    private void Audit(Guid nomination, Guid actor, Guid target, string action, DateTimeOffset now) =>
        db.AuditEvents.Add(new AuditEventRow
        {
            Id = Guid.NewGuid(), AggregateType = "InternalStaffDirectoryPermission", AggregateId = nomination,
            ActorId = $"user:{actor:D}", Action = action, Reason = $"target:{target:D}", OccurredAtUtc = now
        });
}
