using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Partners;

public sealed record StaffDelegationActor(Guid UserId, string Subject, string? VerifiedMobile = null);
public enum StaffCapability { List, Nominate, Cancel }
public sealed record StaffPermissionSet(bool CanList, bool CanNominate, bool CanCancel);
public sealed class StaffDelegationEntry
{
    public Guid NominationId { get; set; }
    public Guid UserId { get; set; }
    public bool CanList { get; set; }
    public bool CanNominate { get; set; }
    public bool CanCancel { get; set; }
    public DateTimeOffset AuthorizedAtUtc { get; set; }
    public DateTimeOffset? RevokedAtUtc { get; set; }
}
internal sealed class StaffDelegationTarget
{
    public Guid UserId { get; set; }
    public string Subject { get; set; } = string.Empty;
}

public sealed class EfPartnerStaffDelegations(CharkhooneDbContext db)
{
    private Task<Guid> LockAsync(CentralPartnerKind kind, Guid partner, CancellationToken ct) =>
        db.Database.SqlQuery<Guid>(kind switch
        {
            CentralPartnerKind.Bank => $"""SELECT "Id" AS "Value" FROM central_bank_directory WHERE "Id" = {partner} FOR UPDATE""",
            CentralPartnerKind.Organization => $"""SELECT "Id" AS "Value" FROM central_organization_directory WHERE "Id" = {partner} FOR UPDATE""",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        }).SingleOrDefaultAsync(ct);

    private Task<StaffDelegationTarget?> TargetAsync(CentralPartnerKind kind, Guid partner, Guid nomination, CancellationToken ct) =>
        db.Database.SqlQuery<StaffDelegationTarget>(kind switch
        {
            CentralPartnerKind.Bank => $"""SELECT n."UserId", u."OidcSubject" AS "Subject" FROM central_bank_manager_nominations n INNER JOIN users u ON u."Id" = n."UserId" WHERE n."Id" = {nomination} AND n."PartnerId" = {partner} AND n."CancelledAtUtc" IS NULL""",
            CentralPartnerKind.Organization => $"""SELECT n."UserId", u."OidcSubject" AS "Subject" FROM central_organization_manager_nominations n INNER JOIN users u ON u."Id" = n."UserId" WHERE n."Id" = {nomination} AND n."PartnerId" = {partner} AND n."CancelledAtUtc" IS NULL""",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        }).SingleOrDefaultAsync(ct);

    public Task<StaffDelegationEntry?> ReadAsync(CentralPartnerKind kind, Guid partner, Guid nomination, CancellationToken ct) =>
        db.Database.SqlQuery<StaffDelegationEntry>(kind switch
        {
            CentralPartnerKind.Bank => $"""SELECT d."NominationId", n."UserId", d."CanList", d."CanNominate", d."CanCancel", d."AuthorizedAtUtc", d."RevokedAtUtc" FROM central_bank_staff_delegations d INNER JOIN central_bank_manager_nominations n ON n."Id" = d."NominationId" WHERE n."PartnerId" = {partner} AND n."Id" = {nomination}""",
            CentralPartnerKind.Organization => $"""SELECT d."NominationId", n."UserId", d."CanList", d."CanNominate", d."CanCancel", d."AuthorizedAtUtc", d."RevokedAtUtc" FROM central_organization_staff_delegations d INNER JOIN central_organization_manager_nominations n ON n."Id" = d."NominationId" WHERE n."PartnerId" = {partner} AND n."Id" = {nomination}""",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        }).SingleOrDefaultAsync(ct);

    public async Task<NominationOutcome> AuthorizeAsync(CentralPartnerKind kind, Guid partner, Guid nomination,
        StaffPermissionSet permissions, Guid actor, DateTimeOffset now, CancellationToken ct)
    {
        if (!permissions.CanList && !permissions.CanNominate && !permissions.CanCancel) return NominationOutcome.Conflict;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockAsync(kind, partner, ct) == Guid.Empty) return NominationOutcome.NotFound;
        var target = await TargetAsync(kind, partner, nomination, ct);
        if (target is null) return NominationOutcome.NotFound;
        if (target.UserId == actor || string.IsNullOrWhiteSpace(target.Subject)) return NominationOutcome.Conflict;
        var existing = await ReadAsync(kind, partner, nomination, ct);
        if (existing is not null)
        {
            // An exact replay is not a new grant; the original subject binding is immutable.
            return existing.RevokedAtUtc is null && existing.CanList == permissions.CanList &&
                existing.CanNominate == permissions.CanNominate && existing.CanCancel == permissions.CanCancel
                ? NominationOutcome.Existing : NominationOutcome.Conflict;
        }
        await db.Database.ExecuteSqlInterpolatedAsync(kind switch
        {
            CentralPartnerKind.Bank => $"""INSERT INTO central_bank_staff_delegations ("NominationId", "Subject", "CanList", "CanNominate", "CanCancel", "AuthorizedBy", "AuthorizedAtUtc") VALUES ({nomination}, {target.Subject}, {permissions.CanList}, {permissions.CanNominate}, {permissions.CanCancel}, {actor}, {now})""",
            CentralPartnerKind.Organization => $"""INSERT INTO central_organization_staff_delegations ("NominationId", "Subject", "CanList", "CanNominate", "CanCancel", "AuthorizedBy", "AuthorizedAtUtc") VALUES ({nomination}, {target.Subject}, {permissions.CanList}, {permissions.CanNominate}, {permissions.CanCancel}, {actor}, {now})""",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        }, ct);
        Audit(kind, nomination, partner, actor, "staff_delegation_authorized", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return NominationOutcome.Created;
    }

    public async Task<NominationOutcome> RevokeAsync(CentralPartnerKind kind, Guid partner, Guid nomination,
        Guid actor, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockAsync(kind, partner, ct) == Guid.Empty) return NominationOutcome.NotFound;
        var existing = await ReadAsync(kind, partner, nomination, ct);
        if (existing is null) return NominationOutcome.NotFound;
        if (existing.RevokedAtUtc is not null) return NominationOutcome.Existing;
        await db.Database.ExecuteSqlInterpolatedAsync(kind switch
        {
            CentralPartnerKind.Bank => $"""UPDATE central_bank_staff_delegations SET "RevokedBy" = {actor}, "RevokedAtUtc" = {now} WHERE "NominationId" = {nomination} AND "RevokedAtUtc" IS NULL""",
            CentralPartnerKind.Organization => $"""UPDATE central_organization_staff_delegations SET "RevokedBy" = {actor}, "RevokedAtUtc" = {now} WHERE "NominationId" = {nomination} AND "RevokedAtUtc" IS NULL""",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        }, ct);
        Audit(kind, nomination, partner, actor, "staff_delegation_revoked", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return NominationOutcome.Existing;
    }

    // Called only inside the staff service transaction after the shared partner lock.
    internal static async Task<bool> AllowsAsync(CharkhooneDbContext db, CentralPartnerKind kind, Guid partner,
        StaffDelegationActor actor, StaffCapability capability, CancellationToken ct)
    {
        var grants = await db.Database.SqlQuery<StaffDelegationEntry>(kind switch
        {
            CentralPartnerKind.Bank => $"""SELECT d."NominationId", n."UserId", d."CanList", d."CanNominate", d."CanCancel", d."AuthorizedAtUtc", d."RevokedAtUtc" FROM central_bank_staff_delegations d INNER JOIN central_bank_manager_nominations n ON n."Id" = d."NominationId" INNER JOIN users u ON u."Id" = n."UserId" WHERE n."PartnerId" = {partner} AND n."UserId" = {actor.UserId} AND n."CancelledAtUtc" IS NULL AND d."RevokedAtUtc" IS NULL AND d."Subject" = {actor.Subject} AND u."OidcSubject" = {actor.Subject}""",
            CentralPartnerKind.Organization => $"""SELECT d."NominationId", n."UserId", d."CanList", d."CanNominate", d."CanCancel", d."AuthorizedAtUtc", d."RevokedAtUtc" FROM central_organization_staff_delegations d INNER JOIN central_organization_manager_nominations n ON n."Id" = d."NominationId" INNER JOIN users u ON u."Id" = n."UserId" WHERE n."PartnerId" = {partner} AND n."UserId" = {actor.UserId} AND n."CancelledAtUtc" IS NULL AND d."RevokedAtUtc" IS NULL AND d."Subject" = {actor.Subject} AND u."OidcSubject" = {actor.Subject}""",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        }).SingleOrDefaultAsync(ct);
        return grants is not null && (capability switch
        {
            StaffCapability.List => grants.CanList,
            StaffCapability.Nominate => grants.CanNominate,
            StaffCapability.Cancel => grants.CanCancel,
            _ => false
        });
    }

    private void Audit(CentralPartnerKind kind, Guid nomination, Guid partner, Guid actor, string action, DateTimeOffset now) =>
        db.AuditEvents.Add(new AuditEventRow
        {
            Id = Guid.NewGuid(), AggregateType = kind == CentralPartnerKind.Bank ? "BankStaffDelegation" : "OrganizationStaffDelegation",
            AggregateId = nomination, ActorId = $"user:{actor:D}", Action = action,
            Reason = $"partner:{partner:D}", OccurredAtUtc = now
        });
}
