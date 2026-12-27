using Charkhoone.Domain.CreditApplications;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Partners;

public enum BankReadCapability { Summary, RequestReferences }
public sealed record BankAccessibleEntry(Guid PartnerId, string BankId, string BankName);
public sealed record BankRequestReadRow(Guid ApplicationId, Guid PlanId, string Version, string PlanTitle,
    string Status, DateTimeOffset CreatedAtUtc);
public sealed record BankRequestReadPage(Guid PartnerId, string BankId, string BankName, int Page, int PageSize,
    bool HasMore, IReadOnlyList<BankRequestReadRow> Items);

public sealed record BankApplicationCount(string Status, long Count);
public sealed record BankPlanReadRow(Guid PlanId, string Version, string Title, string Scope, string Status,
    string InterestTerms, int TermMonths, IReadOnlyList<BankApplicationCount> Applications);
public sealed record BankReadPage(Guid PartnerId, string BankId, string BankName, int Page, int PageSize,
    bool HasMore, IReadOnlyList<BankPlanReadRow> Items);
public sealed class BankReadGrant
{
    public Guid NominationId { get; set; }
    public string Capability { get; set; } = "";
    public Guid UserId { get; set; }
    public string BankId { get; set; } = "";
    public DateTimeOffset AuthorizedAtUtc { get; set; }
    public DateTimeOffset? RevokedAtUtc { get; set; }
}
internal sealed class BankSummaryTarget
{
    public Guid UserId { get; set; }
    public string Subject { get; set; } = "";
    public string BankId { get; set; } = "";
}
internal sealed class BankSummaryScope
{
    public string BankId { get; set; } = "";
    public string BankName { get; set; } = "";
}

// A separate central grant, never derived from staff-nomination capabilities.
public sealed class EfBankReadSummary(CharkhooneDbContext db)
{
    private Task<Guid> LockBank(Guid partner, CancellationToken ct) =>
        db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM central_bank_directory WHERE "Id" = {partner} FOR UPDATE""").SingleOrDefaultAsync(ct);

    private static string CapabilityKey(BankReadCapability capability) => capability switch
    {
        BankReadCapability.Summary => "summary",
        BankReadCapability.RequestReferences => "request-references",
        _ => throw new ArgumentOutOfRangeException(nameof(capability))
    };

    public Task<BankReadGrant?> ReadGrantAsync(Guid partner, Guid nomination, BankReadCapability capability, CancellationToken ct) =>
        db.Database.SqlQuery<BankReadGrant>($"""
            SELECT g."NominationId", g."Capability", n."UserId", g."BankId", g."AuthorizedAtUtc", g."RevokedAtUtc"
            FROM central_bank_read_summary_grants g
            JOIN central_bank_manager_nominations n ON n."Id" = g."NominationId"
            WHERE n."PartnerId" = {partner} AND n."Id" = {nomination} AND g."Capability" = {CapabilityKey(capability)}
            """).SingleOrDefaultAsync(ct);

    public async Task<NominationOutcome> AuthorizeAsync(Guid partner, Guid nomination, BankReadCapability capability, Guid actor, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockBank(partner, ct) == Guid.Empty) return NominationOutcome.NotFound;
        var target = await db.Database.SqlQuery<BankSummaryTarget>($"""
            SELECT n."UserId", u."OidcSubject" AS "Subject", b."BankId"
            FROM central_bank_manager_nominations n
            JOIN users u ON u."Id" = n."UserId"
            JOIN central_bank_directory b ON b."Id" = n."PartnerId"
            WHERE n."PartnerId" = {partner} AND n."Id" = {nomination} AND n."CancelledAtUtc" IS NULL
                AND EXISTS (SELECT 1 FROM central_account_provisioning p
                    WHERE p."Subject"::text = u."OidcSubject" AND p."Category" = 'bank-manager'
                    AND p."BankId" = b."Id" AND p."State" = 'created' AND p."ActivationState" = 'activated')
                AND NOT EXISTS (SELECT 1 FROM central_account_provisioning x WHERE x."Subject"::text = u."OidcSubject"
                    AND (x."State" <> 'created' OR x."ActivationState" <> 'activated'
                    OR x."Category" <> 'bank-manager' OR x."BankId" IS DISTINCT FROM b."Id"))
            """).SingleOrDefaultAsync(ct);
        if (target is null) return NominationOutcome.NotFound;
        if (target.UserId == actor || string.IsNullOrWhiteSpace(target.Subject) || string.IsNullOrWhiteSpace(target.BankId))
            return NominationOutcome.Conflict;
        var existing = await ReadGrantAsync(partner, nomination, capability, ct);
        if (existing is not null)
        {
            // An exact retry cannot silently rebind a changed user or bank.
            var same = await db.Database.SqlQuery<int>($"""
                SELECT 1 AS "Value" FROM central_bank_read_summary_grants
                WHERE "NominationId" = {nomination} AND "Capability" = {CapabilityKey(capability)} AND "RevokedAtUtc" IS NULL
                AND "Subject" = {target.Subject} AND "BankId" = {target.BankId}
                """).SingleOrDefaultAsync(ct);
            return same == 1 ? NominationOutcome.Existing : NominationOutcome.Conflict;
        }
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO central_bank_read_summary_grants ("NominationId", "Capability", "Subject", "BankId", "AuthorizedBy", "AuthorizedAtUtc")
            VALUES ({nomination}, {CapabilityKey(capability)}, {target.Subject}, {target.BankId}, {actor}, {now})
            """, ct);
        Audit(partner, nomination, actor, capability == BankReadCapability.Summary ? "bank_read_summary_authorized" : "bank_request_references_authorized", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return NominationOutcome.Created;
    }

    public async Task<NominationOutcome> RevokeAsync(Guid partner, Guid nomination, BankReadCapability capability, Guid actor, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockBank(partner, ct) == Guid.Empty) return NominationOutcome.NotFound;
        var existing = await ReadGrantAsync(partner, nomination, capability, ct);
        if (existing is null) return NominationOutcome.NotFound;
        if (existing.RevokedAtUtc is not null) return NominationOutcome.Existing;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE central_bank_read_summary_grants SET "RevokedBy" = {actor}, "RevokedAtUtc" = {now}
            WHERE "NominationId" = {nomination} AND "Capability" = {CapabilityKey(capability)} AND "RevokedAtUtc" IS NULL
            """, ct);
        Audit(partner, nomination, actor, capability == BankReadCapability.Summary ? "bank_read_summary_revoked" : "bank_request_references_revoked", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return NominationOutcome.Existing;
    }

    // Must be called while holding the shared bank lock. No historic or inferred
    // appointment: the currently activated, exact central manager provisioning
    // record and canonical registry-backed phone claim must also match.
    private Task<BankSummaryScope?> ScopeAsync(Guid partner, Guid user, string subject, string phone,
        BankReadCapability capability, CancellationToken ct) =>
        db.Database.SqlQuery<BankSummaryScope>($"""
            SELECT b."BankId", b."Name" AS "BankName"
            FROM central_bank_directory b
            JOIN central_bank_manager_nominations n ON n."PartnerId" = b."Id"
            JOIN central_bank_read_summary_grants g ON g."NominationId" = n."Id"
            JOIN users u ON u."Id" = n."UserId"
            WHERE b."Id" = {partner} AND n."UserId" = {user} AND n."CancelledAtUtc" IS NULL
                AND g."Capability" = {CapabilityKey(capability)} AND g."RevokedAtUtc" IS NULL AND g."BankId" = b."BankId"
                AND g."Subject" = {subject} AND u."OidcSubject" = {subject}
                AND EXISTS (SELECT 1 FROM central_account_provisioning p
                    WHERE p."Subject"::text = u."OidcSubject" AND p."Category" = 'bank-manager'
                    AND p."BankId" = b."Id" AND p."State" = 'created' AND p."ActivationState" = 'activated'
                    AND p."ExpectedMobile" = {phone})
                AND NOT EXISTS (SELECT 1 FROM central_account_provisioning x WHERE x."Subject"::text = u."OidcSubject"
                    AND (x."State" <> 'created' OR x."ActivationState" <> 'activated'
                    OR x."Category" <> 'bank-manager' OR x."BankId" IS DISTINCT FROM b."Id"))
            """).SingleOrDefaultAsync(ct);

    public async Task<BankReadPage?> ReadAsync(Guid partner, Guid user, string subject, string phone,
        int page, int size, CancellationToken ct, bool exportSnapshot=false)
    {
        // Export also pins all plan and aggregate reads to the same snapshot.
        await using var tx = await db.Database.BeginTransactionAsync(exportSnapshot?System.Data.IsolationLevel.RepeatableRead:System.Data.IsolationLevel.ReadCommitted,ct);
        if (await LockBank(partner, ct) == Guid.Empty) return null;
        var scope = await ScopeAsync(partner, user, subject, phone, BankReadCapability.Summary, ct);
        if (scope is null) return null;

        var plans = await db.BankLoanPlanVersions.AsNoTracking()
            .Where(p => p.BankId == scope.BankId)
            .OrderBy(p => p.PlanId).ThenBy(p => p.Version)
            .Skip((page - 1) * size).Take(size + 1).ToListAsync(ct);
        var items = new List<BankPlanReadRow>(size);
        foreach (var plan in plans.Take(size))
        {
            // PlanId alone is NOT a bank association. An exact persisted version
            // belongs to this BankId; unresolved or different versions are excluded.
            var counts = await db.CreditApplications.AsNoTracking()
                .Where(a => a.BankLoanPlanId == plan.PlanId && a.BankLoanPlanVersion == plan.Version &&
                    db.BankLoanPlanVersions.Any(p => p.BankId == scope.BankId &&
                        p.PlanId == a.BankLoanPlanId && p.Version == a.BankLoanPlanVersion))
                .GroupBy(a => a.Status).Select(g => new { Status = g.Key, Count = g.LongCount() })
                .ToListAsync(ct);
            items.Add(new(plan.PlanId, plan.Version, plan.Title, plan.Scope.ToString(), plan.Status.ToString(),
                plan.InterestTerms, plan.TermMonths,
                counts.OrderBy(c => c.Status).Select(c => new BankApplicationCount(c.Status.ToString(), c.Count)).ToList()));
        }
        await tx.CommitAsync(ct);
        return new(partner, scope.BankId, scope.BankName, page, size, plans.Count > size, items);
    }

    public async Task<IReadOnlyList<BankAccessibleEntry>> ReadAccessibleAsync(Guid user, string subject, string phone, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Discover only candidates through an explicit summary grant bound to
        // this actor; never query a directory-wide list. Central provisioning has
        // a unique created subject, hence at most one bank can be valid.
        var candidates = await db.Database.SqlQuery<Guid>($"""
            SELECT n."PartnerId" AS "Value" FROM central_bank_manager_nominations n
            JOIN central_bank_read_summary_grants g ON g."NominationId" = n."Id"
            JOIN central_account_provisioning p ON p."BankId" = n."PartnerId" AND p."Subject"::text = {subject}
            WHERE n."UserId" = {user} AND n."CancelledAtUtc" IS NULL AND g."Capability" = 'summary'
                AND g."Subject" = {subject} AND g."RevokedAtUtc" IS NULL AND p."Category" = 'bank-manager'
                AND p."State" = 'created' AND p."ActivationState" = 'activated'
            LIMIT 2
            """).ToListAsync(ct);
        if (candidates.Count != 1) return [];
        var partner = candidates[0];
        if (await LockBank(partner, ct) == Guid.Empty) return [];
        var scope = await ScopeAsync(partner, user, subject, phone, BankReadCapability.Summary, ct);
        if (scope is null) return [];
        await tx.CommitAsync(ct);
        return [new(partner, scope.BankId, scope.BankName)];
    }

    public async Task<BankRequestReadPage?> ReadRequestsAsync(Guid partner, Guid user, string subject, string phone,
        int page, int size, CancellationToken ct, bool exportSnapshot=false)
    {
        await using var tx = await db.Database.BeginTransactionAsync(exportSnapshot?System.Data.IsolationLevel.RepeatableRead:System.Data.IsolationLevel.ReadCommitted,ct);
        if (await LockBank(partner, ct) == Guid.Empty) return null;
        if (await ScopeAsync(partner, user, subject, phone, BankReadCapability.Summary, ct) is null) return null;
        var scope = await ScopeAsync(partner, user, subject, phone, BankReadCapability.RequestReferences, ct);
        if (scope is null) return null;
        // Only these persisted states have reached the bank phase. No early
        // application, rejection or indeterminate state is attributed to a bank.
        var rows = await (from a in db.CreditApplications.AsNoTracking()
                          from p in db.BankLoanPlanVersions.AsNoTracking()
                          where a.BankLoanPlanId == p.PlanId && a.BankLoanPlanVersion == p.Version && p.BankId == scope.BankId
                             && (a.Status == CreditApplicationStatus.BankApprovalPending ||
                                 a.Status == CreditApplicationStatus.FundingPending ||
                                 a.Status == CreditApplicationStatus.ApprovedFunded)
                          orderby a.CreatedAtUtc descending, a.Id
                          select new { ApplicationId = a.Id, p.PlanId, p.Version, p.Title, a.Status, a.CreatedAtUtc })
            .Skip((page - 1) * size).Take(size + 1).ToListAsync(ct);
        var items = rows.Take(size).Select(a => new BankRequestReadRow(a.ApplicationId, a.PlanId,
            a.Version, a.Title, a.Status.ToString(), a.CreatedAtUtc)).ToList();
        await tx.CommitAsync(ct);
        return new(partner, scope.BankId, scope.BankName, page, size, rows.Count > size, items);
    }

    private void Audit(Guid partner, Guid nomination, Guid actor, string action, DateTimeOffset now) =>
        db.AuditEvents.Add(new AuditEventRow
        {
            Id = Guid.NewGuid(), AggregateType = "BankReadSummaryGrant", AggregateId = nomination,
            ActorId = $"user:{actor:D}", Action = action, Reason = $"partner:{partner:D}", OccurredAtUtc = now
        });
}
