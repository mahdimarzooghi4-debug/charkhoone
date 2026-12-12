using Charkhoone.Domain.CreditApplications;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Contracts;

public enum KhodnevisCaseOutcome { Ok, NotFound, Conflict, InvalidInput }

public sealed record KhodnevisCaseView(string TrackingCode, string Status, string? Reason, DateTimeOffset? ReviewedAtUtc,
    string? OfficialInquiryUrl = null, bool? IndependentBindingReady = null, string? InquirySource = null, int? ReviewRevision = null);

public sealed record KhodnevisCaseResult(KhodnevisCaseOutcome Outcome, KhodnevisCaseView? Review = null);

public sealed class EfKhodnevisCaseReviewService(CharkhooneDbContext db)
{
    private const string Pending = "pending";
    private const string Valid = "valid";
    private const string Returned = "returned_for_correction";
    private const string Unavailable = "unavailable";
    private const string InquiryUrl = "https://khodnevis.mrud.ir/inquiry/?tracking_code=";

    public async Task<KhodnevisCaseResult> SubmitAsync(Guid caseId, Guid applicantId, string? rawCode, bool confirmed,
        DateTimeOffset now, CancellationToken ct)
    {
        if (!confirmed || KhodnevisApplicationClaims.NormalizeCode(rawCode) is not { } code)
            return new(KhodnevisCaseOutcome.InvalidInput);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var app = await LockCaseAsync(caseId, ct);
        if (app is null || app.ApplicantUserId != applicantId) return new(KhodnevisCaseOutcome.NotFound);
        var existing = await FindAsync(caseId, ct);
        if (existing is not null)
        {
            if (existing.Status != Returned)
                return existing.TrackingCode == code ? ToResult(existing) : new(KhodnevisCaseOutcome.Conflict);
            if (app.Status is CreditApplicationStatus.ApprovedFunded or CreditApplicationStatus.Rejected
                or CreditApplicationStatus.Withdrawn or CreditApplicationStatus.Expired
                || !MatchesPlan(app, existing, existing.BankId) || await ResolveBankAsync(app, ct) != existing.BankId)
                return new(KhodnevisCaseOutcome.Conflict);

            var revised = KhodnevisApplicationClaims.Fingerprint(code);
            if (await KhodnevisApplicationClaims.ConflictsAsync(db, caseId, revised, ct))
                return new(KhodnevisCaseOutcome.Conflict);
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"""
                UPDATE khodnevis_case_reviews
                SET "TrackingCode" = {code}, "Fingerprint" = {revised}, "Status" = 'pending',
                    "SubmittedAtUtc" = {now}, "ReviewedById" = NULL, "ReviewedAtUtc" = NULL,
                    "Reason" = NULL, "InquirySource" = NULL, "Revision" = "Revision" + 1
                WHERE "CreditApplicationId" = {caseId}
                """, ct);
            AddAudit(caseId, applicantId, "khodnevis_case_resubmitted", "Borrower resubmitted the returned case.", now);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new(KhodnevisCaseOutcome.Ok, new(code, Pending, null, null));
        }

        if (app.Status != CreditApplicationStatus.PropertyContractPending
            || app.BankLoanPlanId is not { } planId || app.BankLoanPlanVersion is not { } planVersion
            || await ResolveBankAsync(app, ct) is not { } bankId)
            return new(KhodnevisCaseOutcome.Conflict);

        var fingerprint = KhodnevisApplicationClaims.Fingerprint(code);
        if (await KhodnevisApplicationClaims.ConflictsAsync(db, caseId, fingerprint, ct))
            return new(KhodnevisCaseOutcome.Conflict);
        // No global reservation here. Someone with an unverified PDF/code cannot lock out the rightful claimant.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO khodnevis_case_reviews
                ("CreditApplicationId", "TrackingCode", "Fingerprint", "BankId", "PlanId", "PlanVersion", "SubmittedAtUtc")
            VALUES ({caseId}, {code}, {fingerprint}, {bankId}, {planId}, {planVersion}, {now})
            """, ct);
        AddAudit(caseId, applicantId, "khodnevis_code_submitted_unverified", "Borrower confirmed code for manual review.", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(KhodnevisCaseOutcome.Ok, new(code, Pending, null, null));
    }

    public async Task<KhodnevisCaseResult> ReadOwnAsync(Guid caseId, Guid applicantId, CancellationToken ct)
    {
        if (!await db.CreditApplications.AsNoTracking().AnyAsync(x => x.Id == caseId && x.ApplicantUserId == applicantId, ct))
            return new(KhodnevisCaseOutcome.NotFound);
        return await FindAsync(caseId, ct) is { } record ? ToResult(record) : new(KhodnevisCaseOutcome.NotFound);
    }

    public async Task<KhodnevisCaseResult> AssignAsync(Guid caseId, string bankId, Guid supervisorId, Guid analystId,
        DateTimeOffset now, CancellationToken ct)
    {
        if (supervisorId == analystId) return new(KhodnevisCaseOutcome.InvalidInput);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var app = await LockCaseAsync(caseId, ct);
        var review = await FindAsync(caseId, ct);
        if (app is null || review is null || !MatchesPlan(app, review, bankId)
            || await ResolveBankAsync(app, ct) != bankId)
            return new(KhodnevisCaseOutcome.NotFound);
        // No applicant (nor the assigning supervisor) may attest their own financing case.
        if (app.ApplicantUserId == analystId || app.ApplicantUserId == supervisorId
            || !await db.Users.AnyAsync(x => x.Id == analystId, ct))
            return new(KhodnevisCaseOutcome.Conflict);
        if (review.AssignedAnalystId is not null)
            return new(review.AssignedAnalystId == analystId ? KhodnevisCaseOutcome.Ok : KhodnevisCaseOutcome.Conflict);
        if (review.Status != Pending) return new(KhodnevisCaseOutcome.Conflict);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE khodnevis_case_reviews
            SET "AssignedAnalystId" = {analystId}, "AssignedById" = {supervisorId}, "AssignedAtUtc" = {now}
            WHERE "CreditApplicationId" = {caseId}
            """, ct);
        AddAudit(caseId, supervisorId, "khodnevis_case_assigned", "Bank supervisor assigned one allowed analyst.", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(KhodnevisCaseOutcome.Ok);
    }

    public async Task<KhodnevisCaseResult> ReadAssignedAsync(Guid caseId, string bankId, Guid analystId,
        CancellationToken ct)
    {
        var app = await db.CreditApplications.AsNoTracking().SingleOrDefaultAsync(x => x.Id == caseId, ct);
        var review = await FindAsync(caseId, ct);
        return app is not null && review is not null && review.AssignedAnalystId == analystId && MatchesPlan(app, review, bankId)
            && await ResolveBankAsync(app, ct) == bankId
            ? await ToAssignedResultAsync(caseId, review, ct) : new(KhodnevisCaseOutcome.NotFound);
    }

    public async Task<KhodnevisCaseResult> RecordAsync(Guid caseId, string bankId, Guid analystId, string? rawCode,
        bool checkedOfficialInquiry, string? source, string? decision, string? reason, int expectedRevision, DateTimeOffset now, CancellationToken ct)
    {
        if (!checkedOfficialInquiry || expectedRevision < 1 || KhodnevisApplicationClaims.NormalizeCode(rawCode) is not { } code
            || source is not ("registry_web" or "bank_connected")
            || !IsDecisionAllowed(decision, reason))
            return new(KhodnevisCaseOutcome.InvalidInput);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var app = await LockCaseAsync(caseId, ct);
        var review = await FindAsync(caseId, ct);
        if (app is null || review is null || review.AssignedAnalystId != analystId || !MatchesPlan(app, review, bankId)
            || await ResolveBankAsync(app, ct) != bankId)
            return new(KhodnevisCaseOutcome.NotFound);
        if (review.Revision != expectedRevision || review.TrackingCode != code
            || review.Fingerprint != KhodnevisApplicationClaims.Fingerprint(code))
            return new(KhodnevisCaseOutcome.Conflict);
        if (review.Status == decision && review.Reason == reason && review.InquirySource == source) return await ToAssignedResultAsync(caseId, review, ct);
        if (review.Status is Valid or Returned) return new(KhodnevisCaseOutcome.Conflict);

        // A public valid/invalid lookup does not prove which parties own the code.
        // Never create a claim from this human result; the independent trusted flow owns claims.
        if (decision == Valid && await KhodnevisApplicationClaims.ConflictsAsync(db, caseId, review.Fingerprint, ct))
            return new(KhodnevisCaseOutcome.Conflict);

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE khodnevis_case_reviews
            SET "Status" = {decision}, "Reason" = {reason}, "InquirySource" = {source}, "ReviewedById" = {analystId}, "ReviewedAtUtc" = {now}
            WHERE "CreditApplicationId" = {caseId}
            """, ct);
        AddAudit(caseId, analystId, $"khodnevis_manual_review_{decision}",
            source + ": " + (reason ?? "code_validity_only"), now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(KhodnevisCaseOutcome.Ok, new(code, decision!, reason, now, InquiryUrl + code,
            await KhodnevisApplicationClaims.HasMatchingClaimAsync(db, caseId, review.Fingerprint, ct), source, review.Revision));
    }

    internal static Task<bool> IsFundingAllowedAsync(CharkhooneDbContext db, CreditApplicationRow application,
        CancellationToken ct) =>
        db.Database.SqlQuery<bool>(
            $"""
            SELECT NOT EXISTS (
                SELECT 1 FROM khodnevis_case_reviews r
                WHERE r."CreditApplicationId" = {application.Id}
                    AND (
                        r."Status" <> 'valid' OR r."PlanId" IS DISTINCT FROM {application.BankLoanPlanId}
                        OR r."PlanVersion" IS DISTINCT FROM {application.BankLoanPlanVersion}
                        OR NOT EXISTS (
                            SELECT 1 FROM bank_loan_plan_versions p
                            WHERE p."PlanId" = r."PlanId" AND p."Version" = r."PlanVersion" AND p."BankId" = r."BankId"
                        )
                        OR NOT EXISTS (
                            SELECT 1 FROM khodnevis_application_claims c
                            WHERE c."CreditApplicationId" = r."CreditApplicationId" AND c."Fingerprint" = r."Fingerprint"
                        )
                    )
            ) AS "Value"
            """).SingleAsync(ct);

    private Task<CreditApplicationRow?> LockCaseAsync(Guid id, CancellationToken ct) =>
        db.CreditApplications.FromSqlInterpolated($"SELECT * FROM credit_applications WHERE \"Id\" = {id} FOR UPDATE")
            .SingleOrDefaultAsync(ct);

    private Task<string?> ResolveBankAsync(CreditApplicationRow app, CancellationToken ct) =>
        db.BankLoanPlanVersions.AsNoTracking()
            .Where(x => x.PlanId == app.BankLoanPlanId && x.Version == app.BankLoanPlanVersion)
            .Select(x => x.BankId).SingleOrDefaultAsync(ct);

    private Task<ReviewRow?> FindAsync(Guid id, CancellationToken ct) =>
        db.Database.SqlQuery<ReviewRow>(
            $"""
            SELECT "TrackingCode", "Fingerprint", "BankId", "PlanId", "PlanVersion",
                   "Status", "AssignedAnalystId", "ReviewedAtUtc", "Reason", "InquirySource", "Revision"
            FROM khodnevis_case_reviews WHERE "CreditApplicationId" = {id}
            """).SingleOrDefaultAsync(ct);

    private static bool MatchesPlan(CreditApplicationRow app, ReviewRow review, string bankId) =>
        review.BankId == bankId && review.PlanId == app.BankLoanPlanId && review.PlanVersion == app.BankLoanPlanVersion;

    private static bool IsDecisionAllowed(string? decision, string? reason) => (decision, reason) switch
    {
        (Valid, null) => true,
        (Returned, "registry_not_found" or "record_mismatch") => true,
        (Unavailable, "registry_unavailable" or "inquiry_inconclusive") => true,
        _ => false,
    };

    private static KhodnevisCaseResult ToResult(ReviewRow row) =>
        new(KhodnevisCaseOutcome.Ok, new(row.TrackingCode, row.Status, row.Reason, row.ReviewedAtUtc));

    private async Task<KhodnevisCaseResult> ToAssignedResultAsync(Guid caseId, ReviewRow row, CancellationToken ct) =>
        new(KhodnevisCaseOutcome.Ok, new(row.TrackingCode, row.Status, row.Reason, row.ReviewedAtUtc,
            InquiryUrl + row.TrackingCode,
            await KhodnevisApplicationClaims.HasMatchingClaimAsync(db, caseId, row.Fingerprint, ct), row.InquirySource, row.Revision));

    private void AddAudit(Guid id, Guid actor, string action, string reason, DateTimeOffset now) =>
        db.AuditEvents.Add(new AuditEventRow
        {
            Id = Guid.NewGuid(), AggregateType = "CreditApplication", AggregateId = id,
            ActorId = $"user:{actor:D}", Action = action, Reason = reason, OccurredAtUtc = now,
        });

    private sealed class ReviewRow
    {
        public string TrackingCode { get; set; } = "";
        public string Fingerprint { get; set; } = "";
        public string BankId { get; set; } = "";
        public Guid PlanId { get; set; }
        public string PlanVersion { get; set; } = "";
        public string Status { get; set; } = "";
        public Guid? AssignedAnalystId { get; set; }
        public DateTimeOffset? ReviewedAtUtc { get; set; }
        public string? Reason { get; set; }
        public string? InquirySource { get; set; }
        public int Revision { get; set; }
    }
}
