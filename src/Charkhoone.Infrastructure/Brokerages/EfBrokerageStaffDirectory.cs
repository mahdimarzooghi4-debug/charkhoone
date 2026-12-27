using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Charkhoone.Infrastructure.Partners;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Brokerages;

public sealed class BrokerageStaffEntry
{
    public Guid UserId { get; set; }
    public string? Name { get; set; }
    public string? Role { get; set; }
    public bool IsActive { get; set; }
}

public enum BrokerageStaffOutcome { Updated, NotFound, Invalid }
public sealed record BrokerageStaffResult(BrokerageStaffOutcome Outcome, BrokerageStaffEntry? Entry = null);

public sealed class EfBrokerageStaffDirectory(CharkhooneDbContext db)
{
    public async Task<IReadOnlyList<BrokerageStaffEntry>?> ListAsync(
        Guid brokerage, Guid manager, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await LockAndAuthorizeAsync(brokerage, manager, ct)) return null;
        return await db.Database.SqlQuery<BrokerageStaffEntry>(
            $"""
            SELECT s."UserId", COALESCE(u."PreferredName", (
                SELECT p."StaffDisplayName" FROM central_account_provisioning p
                WHERE p."Subject"::text=u."OidcSubject" AND p."Category"='brokerage-staff'
                    AND p."BrokerageId"=s."BrokerageId" AND p."State"='created' AND p."ActivationState"='activated'
                    AND NOT EXISTS(SELECT 1 FROM central_account_provisioning q WHERE q."Subject"=p."Subject" AND q."Id"<>p."Id")
                )) AS "Name", s."Role", s."IsActive"
            FROM brokerage_staff s INNER JOIN users u ON u."Id" = s."UserId"
            WHERE s."BrokerageId" = {brokerage}
            ORDER BY u."PreferredName", s."UserId"
            """).ToListAsync(ct);
    }

    public async Task<BrokerageStaffResult> UpdateAsync(Guid brokerage, Guid manager, Guid target,
        string? role, bool active, DateTimeOffset now, CancellationToken ct, StaffDelegationActor? scopedActor=null)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await LockAndAuthorizeAsync(brokerage, manager, ct)) return new(BrokerageStaffOutcome.NotFound);
        if (target == manager || target == Guid.Empty || (active && role is not ("viewer" or "operations")) ||
            (!active && role is not null))
            return new(BrokerageStaffOutcome.Invalid);

        var staff = await db.Database.SqlQuery<BrokerageStaffEntry>(
            $"""
            SELECT s."UserId", COALESCE(u."PreferredName", (
                SELECT p."StaffDisplayName" FROM central_account_provisioning p
                WHERE p."Subject"::text=u."OidcSubject" AND p."Category"='brokerage-staff'
                    AND p."BrokerageId"=s."BrokerageId" AND p."State"='created' AND p."ActivationState"='activated'
                    AND NOT EXISTS(SELECT 1 FROM central_account_provisioning q WHERE q."Subject"=p."Subject" AND q."Id"<>p."Id")
                )) AS "Name", s."Role", s."IsActive"
            FROM brokerage_staff s INNER JOIN users u ON u."Id" = s."UserId"
            WHERE s."BrokerageId" = {brokerage} AND s."UserId" = {target}
            """).SingleOrDefaultAsync(ct);
        // Only separately pre-cleared identities may be enrolled; no blind OIDC or tenant creation.
        if (staff is null || staff.Role == "manager") return new(BrokerageStaffOutcome.NotFound);
        // New brokerage employee accounts cannot inherit the legacy preclear path
        // for role writes. Require the exact currently verified manager authority.
        var scoped=await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM central_account_provisioning p JOIN users u ON u."OidcSubject"=p."Subject"::text
                WHERE u."Id"={target} AND p."Category"='brokerage-staff') AS "Value"
            """).SingleAsync(ct);
        if(scoped&&(scopedActor is null||scopedActor.UserId!=manager||
            !await new EfCentralAccountProvisioning(db).AllowsStaffProvisioningAsync("brokerage-staff",brokerage,scopedActor,scopedActor.VerifiedMobile,ct)||
            !await EfCentralAccountProvisioning.MatchesAppointmentScopeAsync(db,target,"brokerage-staff",brokerage,ct)))return new(BrokerageStaffOutcome.NotFound);
        var selectedRole = active ? role : staff.Role;
        if (staff.Role == selectedRole && staff.IsActive == active) return new(BrokerageStaffOutcome.Updated, staff);

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE brokerage_staff SET "Role" = {selectedRole}, "IsActive" = {active}, "UpdatedAtUtc" = {now}
            WHERE "BrokerageId" = {brokerage} AND "UserId" = {target}
            """, ct);
        db.AuditEvents.Add(new AuditEventRow
        {
            Id = Guid.NewGuid(), AggregateType = "BrokerageStaff", AggregateId = brokerage,
            ActorId = $"user:{manager:D}", Action = active ? "brokerage_staff_role_assigned" : "brokerage_staff_deactivated",
            Reason = $"target:{target:D};previousRole:{staff.Role ?? "none"};newRole:{selectedRole ?? "none"}",
            OccurredAtUtc = now,
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        staff.Role = selectedRole;
        staff.IsActive = active;
        return new(BrokerageStaffOutcome.Updated, staff);
    }

    private async Task<bool> LockAndAuthorizeAsync(Guid brokerage, Guid manager, CancellationToken ct)
    {
        // Cooperative provisioning also locks this row. App policy never grants manager role.
        var locked = await db.Database.SqlQuery<Guid>(
            $"""
            SELECT "Id" AS "Value" FROM brokerage_partners
            WHERE "Id" = {brokerage} AND "IsActive" FOR UPDATE
            """).SingleOrDefaultAsync(ct);
        if (locked == Guid.Empty) return false;
        return await db.Database.SqlQuery<bool>(
            $"""
            SELECT EXISTS (
                SELECT 1 FROM brokerage_staff WHERE "BrokerageId" = {brokerage}
                AND "UserId" = {manager} AND "Role" = 'manager' AND "IsActive"
            ) AS "Value"
            """).SingleAsync(ct);
    }
}
