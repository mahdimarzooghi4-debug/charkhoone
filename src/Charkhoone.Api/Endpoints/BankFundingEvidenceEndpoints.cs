using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;

// Bank's own funding receipt declaration. Never invokes a provider, acknowledges
// fund freeze, modifies an application, creates a payment, or posts a journal.
internal static class BankFundingEvidenceEndpoints
{
    private const int PageSize = 20;
    private const int MaxReceiptBytes = 2 * 1024 * 1024;

    internal static void MapBankFundingEvidenceEndpoints(this RouteGroupBuilder api)
    {
        var admin = api.MapGroup("/admin/banks/{partnerId:guid}/manager-nominations/{nominationId:guid}/funding-evidence-grant")
            .RequireAuthorization(PlatformAdminRole.AuthorizationPolicy)
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        admin.MapGet("", ReadGrant);
        admin.MapPut("", AuthorizeGrant);
        admin.MapPost("/revoke", RevokeGrant);
        var bank = api.MapGroup("/partners/banks/{partnerId:guid}/funding-evidence")
            .RequireAuthorization().RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        bank.MapGet("", Read);
        bank.MapGet("/export", ExportHistory);
        bank.MapPost("", Submit);
    }

    private static bool Enabled(IConfiguration c, string flag) =>
        c.GetValue<bool>("CentralPartnerDirectory:BanksEnabled") &&
        c.GetValue<bool>("CentralPartnerDirectory:ManagerNominationsEnabled") &&
        c.GetValue<bool>("ManualPaymentEvidence:Enabled") &&
        c.GetValue<bool>("BankManualFundingEvidence:" + flag);
    private static bool Runtime(IConfiguration c) => Enabled(c, "RuntimeEnabled") &&
        c.GetValue<bool>("BankReadSummary:RuntimeEnabled");

    private static Task<Guid?> Actor(ClaimsPrincipal p, IUserIdentityLookup users, CancellationToken ct) =>
        p.Identity?.IsAuthenticated == true && p.FindFirstValue("sub") is { Length: > 0 and <= 200 } subject
            ? users.FindInternalUserIdAsync(subject, ct) : Task.FromResult<Guid?>(null);

    private sealed record Manager(Guid UserId, string Subject, string Mobile);
    private static async Task<Manager?> ReadManager(ClaimsPrincipal p, IUserIdentityLookup users, CancellationToken ct)
    {
        if (!p.HasClaim("charkhoone_roles", "bank-staff") ||
            !string.Equals(p.FindFirstValue("phone_number_verified"), "true", StringComparison.OrdinalIgnoreCase) ||
            p.FindFirstValue("phone_number") is not { Length: 11 } mobile ||
            !mobile.StartsWith("09", StringComparison.Ordinal) || !mobile.All(char.IsAsciiDigit) ||
            p.FindFirstValue("sub") is not { Length: > 0 } subject ||
            !Guid.TryParseExact(subject, "D", out var key) || key == Guid.Empty || key.ToString("D") != subject ||
            await Actor(p, users, ct) is not { } user) return null;
        return new(user, subject, mobile);
    }

    public sealed class ScopeRow
    {
        public string BankId { get; set; } = "";
        public string BankName { get; set; } = "";
    }
    public sealed class GrantRow
    {
        public Guid NominationId { get; set; }
        public Guid UserId { get; set; }
        public string Subject { get; set; } = "";
        public string BankId { get; set; } = "";
        public DateTimeOffset AuthorizedAtUtc { get; set; }
        public DateTimeOffset? RevokedAtUtc { get; set; }
    }
    public sealed class TargetManager
    {
        public Guid UserId { get; set; }
        public string Subject { get; set; } = "";
        public string BankId { get; set; } = "";
    }
    public sealed class FundingChoice
    {
        public Guid AllocationId { get; set; }
        public Guid FreezeId { get; set; }
        public Guid CaseId { get; set; }
        public string PlanTitle { get; set; } = "";
        public string PlanVersion { get; set; } = "";
        public string ApprovalReference { get; set; } = "";
        public decimal AmountRial { get; set; }
        public DateTimeOffset RequestedAtUtc { get; set; }
    }
    public sealed class EvidenceRow
    {
        public Guid Id { get; set; }
        public string BankReference { get; set; } = "";
        public decimal AmountRial { get; set; }
        public DateTimeOffset PaidAtUtc { get; set; }
        public DateTimeOffset CreatedAtUtc { get; set; }
        public string Status { get; set; } = "";
    }

    private static Task<Guid> LockBank(CharkhooneDbContext db, Guid partner, CancellationToken ct) =>
        db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM central_bank_directory WHERE "Id" = {partner} FOR UPDATE""").SingleOrDefaultAsync(ct);

    private static Task<GrantRow?> Grant(CharkhooneDbContext db, Guid partner, Guid nomination, CancellationToken ct) =>
        db.Database.SqlQuery<GrantRow>($"""
            SELECT g."NominationId", n."UserId", g."Subject", g."BankId", g."AuthorizedAtUtc", g."RevokedAtUtc"
            FROM central_bank_funding_evidence_grants g
            JOIN central_bank_manager_nominations n ON n."Id" = g."NominationId"
            WHERE n."PartnerId" = {partner} AND n."Id" = {nomination}
            """).SingleOrDefaultAsync(ct);

    private static Task<TargetManager?> Target(CharkhooneDbContext db, Guid partner, Guid nomination, CancellationToken ct) =>
        db.Database.SqlQuery<TargetManager>($"""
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

    private static async Task<IResult> ReadGrant(Guid partnerId, Guid nominationId, ClaimsPrincipal principal,
        IUserIdentityLookup users, CharkhooneDbContext db, IConfiguration config, HttpContext http, CancellationToken ct)
    {
        http.Response.Headers["Cache-Control"] = "no-store";
        if (!Enabled(config, "GrantAdministrationEnabled")) return Results.NotFound();
        if (await Actor(principal, users, ct) is null) return Results.Forbid();
        if (partnerId == Guid.Empty || nominationId == Guid.Empty) return Results.BadRequest();
        var grant = await Grant(db, partnerId, nominationId, ct);
        return grant is null ? Results.NotFound() : Results.Ok(new { grant.NominationId, grant.UserId, grant.BankId, grant.AuthorizedAtUtc, grant.RevokedAtUtc });
    }
    private static Task<IResult> AuthorizeGrant(Guid partnerId, Guid nominationId, HttpRequest http, ClaimsPrincipal principal,
        IUserIdentityLookup users, CharkhooneDbContext db, IConfiguration config, TimeProvider time, CancellationToken ct) =>
        MutateGrant(partnerId, nominationId, false, http, principal, users, db, config, time, ct);
    private static Task<IResult> RevokeGrant(Guid partnerId, Guid nominationId, HttpRequest http, ClaimsPrincipal principal,
        IUserIdentityLookup users, CharkhooneDbContext db, IConfiguration config, TimeProvider time, CancellationToken ct) =>
        MutateGrant(partnerId, nominationId, true, http, principal, users, db, config, time, ct);

    private static async Task<IResult> MutateGrant(Guid partner, Guid nomination, bool revoke, HttpRequest http, ClaimsPrincipal principal,
        IUserIdentityLookup users, CharkhooneDbContext db, IConfiguration config, TimeProvider time, CancellationToken ct)
    {
        if (!Enabled(config, "GrantAdministrationEnabled")) return Results.NotFound();
        if (await Actor(principal, users, ct) is not { } actor) return Results.Forbid();
        if (partner == Guid.Empty || nomination == Guid.Empty ||
            http.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody != false) return Results.BadRequest();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockBank(db, partner, ct) == Guid.Empty) return Results.NotFound();
        var existing = await Grant(db, partner, nomination, ct);
        var now = time.GetUtcNow();
        if (revoke)
        {
            if (existing is null) return Results.NotFound();
            if (existing.RevokedAtUtc is not null) return Results.NoContent();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE central_bank_funding_evidence_grants SET "RevokedBy"={actor}, "RevokedAtUtc"={now}
                WHERE "NominationId"={nomination} AND "RevokedAtUtc" IS NULL
                """, ct);
        }
        else
        {
            var target = await Target(db, partner, nomination, ct);
            if (target is null) return Results.NotFound();
            if (target.UserId == actor || string.IsNullOrWhiteSpace(target.Subject) || string.IsNullOrWhiteSpace(target.BankId)) return Results.Conflict();
            if (existing is not null)
                return existing.RevokedAtUtc is null && existing.UserId == target.UserId &&
                    existing.Subject == target.Subject && existing.BankId == target.BankId
                    ? Results.NoContent() : Results.Conflict();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO central_bank_funding_evidence_grants ("NominationId","Subject","BankId","AuthorizedBy","AuthorizedAtUtc")
                VALUES ({nomination},{target.Subject},{target.BankId},{actor},{now})
                """, ct);
        }
        db.AuditEvents.Add(new AuditEventRow { Id = Guid.NewGuid(), AggregateId = nomination,
            AggregateType = "BankFundingEvidenceGrant", ActorId = "user:" + actor.ToString("D"),
            Action = revoke ? "bank_funding_evidence_revoked" : "bank_funding_evidence_authorized",
            Reason = "partner:" + partner.ToString("D"), OccurredAtUtc = now });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    // Shared bank row lock serializes scope with bank cancellation and revocations.
    // Summary and manual evidence are separate active grants, both identity-bound.
    private static Task<ScopeRow?> Scope(CharkhooneDbContext db, Guid partner, Manager m, CancellationToken ct) =>
        db.Database.SqlQuery<ScopeRow>($"""
            SELECT b."BankId", b."Name" AS "BankName"
            FROM central_bank_directory b
            JOIN central_bank_manager_nominations n ON n."PartnerId" = b."Id"
            JOIN central_bank_funding_evidence_grants g ON g."NominationId" = n."Id"
            JOIN central_bank_read_summary_grants s ON s."NominationId" = n."Id" AND s."Capability" = 'summary'
            JOIN users u ON u."Id" = n."UserId"
            WHERE b."Id" = {partner} AND n."UserId" = {m.UserId} AND n."CancelledAtUtc" IS NULL
                AND g."RevokedAtUtc" IS NULL AND s."RevokedAtUtc" IS NULL
                AND g."BankId" = b."BankId" AND s."BankId" = b."BankId"
                AND g."Subject" = {m.Subject} AND s."Subject" = {m.Subject} AND u."OidcSubject" = {m.Subject}
                AND EXISTS (SELECT 1 FROM central_account_provisioning p
                    WHERE p."Subject"::text = u."OidcSubject" AND p."Category" = 'bank-manager'
                    AND p."BankId" = b."Id" AND p."State" = 'created' AND p."ActivationState" = 'activated'
                    AND p."ExpectedMobile" = {m.Mobile})
                AND NOT EXISTS (SELECT 1 FROM central_account_provisioning x WHERE x."Subject"::text = u."OidcSubject"
                    AND (x."State" <> 'created' OR x."ActivationState" <> 'activated'
                    OR x."Category" <> 'bank-manager' OR x."BankId" IS DISTINCT FROM b."Id"))
            """).SingleOrDefaultAsync(ct);

    // Every candidate is a persisted bank approval + exact plan version,
    // matching allocation, contract and already-started indeterminate freeze.
    // A selected plan, proposal, legacy mapping or owner payment is not a target.
    private static Task<List<FundingChoice>> Choices(CharkhooneDbContext db, string bank, Guid? allocation,
        Guid? freeze, int offset, int size, CancellationToken ct) =>
        db.Database.SqlQuery<FundingChoice>($"""
            SELECT f."Id" AS "AllocationId", z."Id" AS "FreezeId", a."Id" AS "CaseId",
                p."Title" AS "PlanTitle", p."Version" AS "PlanVersion",
                b."ExternalReference" AS "ApprovalReference", f."BankApprovedLoanRial" AS "AmountRial", z."CreatedAtUtc" AS "RequestedAtUtc"
            FROM funding_allocations f
            JOIN credit_applications a ON a."Id" = f."CreditApplicationId"
            JOIN lease_contracts c ON c."Id" = f."ContractId" AND c."CreditApplicationId" = a."Id"
                AND c."TenantUserId" = a."ApplicantUserId"
            JOIN bank_loan_plan_versions p ON p."PlanId" = a."BankLoanPlanId" AND p."Version" = a."BankLoanPlanVersion"
                AND p."PlanId" = f."BankLoanPlanId" AND p."Version" = f."BankLoanPlanVersion"
                AND p."PlanId" = c."BankLoanPlanId" AND p."Version" = c."BankLoanPlanVersion"
            JOIN bank_approvals b ON b."CreditApplicationId" = a."Id"
            JOIN fund_principal_freezes z ON z."FundingAllocationId" = f."Id"
            WHERE f."BankId" = {bank} AND p."BankId" = {bank}
                AND a."Status" IN ('FundingPending','ExternalCheckIndeterminate')
                AND c."Status" IN ('Draft','AwaitingFunding')
                AND b."Status" = 'Approved' AND length(btrim(coalesce(b."ExternalReference",''))) > 0
                AND NOT EXISTS (SELECT 1 FROM bank_approvals b2 JOIN funding_allocations f2 ON f2."CreditApplicationId" = b2."CreditApplicationId"
                    WHERE f2."BankId" = f."BankId" AND b2."Id" <> b."Id" AND b2."ExternalReference" = b."ExternalReference")
                AND b."ApprovedLoanRial" = f."BankApprovedLoanRial"
                AND b."MaximumEligibleLoanRial" = f."MaximumEligibleLoanRial"
                AND f."BankApprovedLoanRial" > 0 AND f."BankApprovedLoanRial" = trunc(f."BankApprovedLoanRial")
                AND f."BankApprovedLoanRial" <= f."MaximumEligibleLoanRial"
                AND f."TenantContributionRial" >= 0
                AND f."BankApprovedLoanRial" + f."TenantContributionRial" = f."FullDepositEquivalentRial"
                AND z."Status" = 'Indeterminate'
                AND length(btrim(coalesce(z."FundReference",''))) = 0
                AND NOT EXISTS (SELECT 1 FROM frozen_principals x WHERE x."ContractId" = c."Id")
                AND NOT EXISTS (SELECT 1 FROM manual_payment_evidence e WHERE e."BankFundingAllocationId" = f."Id")
                AND (CAST({allocation} AS uuid) IS NULL OR f."Id" = {allocation})
                AND (CAST({freeze} AS uuid) IS NULL OR z."Id" = {freeze})
            ORDER BY z."CreatedAtUtc" DESC, f."Id" LIMIT {size} OFFSET {offset}
            """).ToListAsync(ct);
    private static string Money(decimal v) => v.ToString("G29", CultureInfo.InvariantCulture);

    private static async Task<IResult> Read(Guid partnerId, int? targetPage, int? historyPage, ClaimsPrincipal principal,
        IUserIdentityLookup users, CharkhooneDbContext db, IConfiguration config, HttpContext http, CancellationToken ct)
    {
        http.Response.Headers["Cache-Control"] = "no-store";
        if (!Runtime(config)) return Results.NotFound();
        if (await ReadManager(principal, users, ct) is not { } manager) return Results.Forbid();
        var tp = targetPage ?? 1; var hp = historyPage ?? 1;
        if (partnerId == Guid.Empty || tp is < 1 or > 10000 || hp is < 1 or > 10000) return Results.BadRequest();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockBank(db, partnerId, ct) == Guid.Empty || await Scope(db, partnerId, manager, ct) is not { } scope)
            return Results.NotFound();
        var choices = await Choices(db, scope.BankId, null, null, (tp - 1) * PageSize, PageSize + 1, ct);
        var history = await db.Database.SqlQuery<EvidenceRow>($"""
            SELECT e."Id", e."BankReference", e."AmountRial", e."PaidAtUtc", e."CreatedAtUtc", e."Status"
            FROM manual_payment_evidence e JOIN funding_allocations f ON f."Id" = e."BankFundingAllocationId"
            JOIN fund_principal_freezes z ON z."Id" = e."BankFundingFreezeId" AND z."FundingAllocationId" = f."Id"
            WHERE e."PaymentType" = 'bank-funding' AND e."IssuerBankId" = {partnerId}
                AND f."BankId" = {scope.BankId} AND f."CreditApplicationId" = e."CaseId"
            ORDER BY e."CreatedAtUtc" DESC, e."Id" LIMIT {PageSize + 1} OFFSET {(hp - 1) * PageSize}
            """).ToListAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { partnerId, bankName = scope.BankName,
            targetPage = tp, historyPage = hp, pageSize = PageSize,
            targetsHasMore = choices.Count > PageSize, historyHasMore = history.Count > PageSize,
            targets = choices.Take(PageSize).Select(x => new { x.AllocationId, x.FreezeId, x.PlanTitle,
                x.PlanVersion, x.ApprovalReference, amountRial = Money(x.AmountRial), x.RequestedAtUtc }),
            items = history.Take(PageSize).Select(x => new { x.Id, x.BankReference,
                amountRial = Money(x.AmountRial), x.PaidAtUtc, x.CreatedAtUtc, x.Status })
        });
    }

    private static async Task<IResult> ExportHistory(Guid partnerId, ClaimsPrincipal principal,
        IUserIdentityLookup users, CharkhooneDbContext db, IConfiguration config, HttpContext http, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "private, no-store";
        if (!Runtime(config)) return Results.NotFound();
        if (await ReadManager(principal, users, ct) is not { } manager) return Results.Forbid();
        if (partnerId==Guid.Empty) return Results.BadRequest();
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        if (await LockBank(db, partnerId, ct)==Guid.Empty || await Scope(db, partnerId, manager, ct) is not { } scope)
            return Results.NotFound();
        var rows=await db.Database.SqlQuery<EvidenceRow>($"""
            SELECT e."Id", e."BankReference", e."AmountRial", e."PaidAtUtc", e."CreatedAtUtc", e."Status"
            FROM manual_payment_evidence e JOIN funding_allocations f ON f."Id" = e."BankFundingAllocationId"
            JOIN fund_principal_freezes z ON z."Id" = e."BankFundingFreezeId" AND z."FundingAllocationId" = f."Id"
            WHERE e."PaymentType" = 'bank-funding' AND e."IssuerBankId" = {partnerId}
                AND f."BankId" = {scope.BankId} AND f."CreditApplicationId" = e."CaseId"
            ORDER BY e."CreatedAtUtc" DESC, e."Id" LIMIT 10001
            """).ToListAsync(ct);
        if(rows.Count>10000)return Results.Conflict();
        await tx.CommitAsync(ct);
        return Results.Ok(new { scopeId=partnerId, report="bank-funding", rows=rows.Select(r=>new[]{
            r.BankReference.Length>4?"••••"+r.BankReference[^4..]:"••••", Money(r.AmountRial), r.PaidAtUtc.ToString("O"), r.CreatedAtUtc.ToString("O"), r.Status}) });
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record Request(Guid Id, Guid AllocationId, Guid FreezeId, string? BankReference,
        string? AmountRial, string? PaidAtLocal, string? Method, string? Reason, string? ReceiptBase64);
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private static string? ReceiptMime(byte[] value)
    {
        ReadOnlySpan<byte> prefix = value;
        if (prefix.StartsWith("%PDF-"u8)) return "application/pdf";
        if (prefix.StartsWith(new byte[] { 137,80,78,71,13,10,26,10 })) return "image/png";
        if (prefix.StartsWith(new byte[] { 255,216,255 })) return "image/jpeg";
        return null;
    }
    private static async Task<IResult> Submit(Guid partnerId, HttpRequest http, ClaimsPrincipal principal,
        IUserIdentityLookup users, CharkhooneDbContext db, IConfiguration config, TimeProvider time, CancellationToken ct)
    {
        http.HttpContext.Response.Headers["Cache-Control"] = "no-store";
        if (!Runtime(config)) return Results.NotFound();
        if (await ReadManager(principal, users, ct) is not { } manager) return Results.Forbid();
        if (partnerId == Guid.Empty || !http.HasJsonContentType() || http.ContentLength is not (> 0 and <= 2_900_000))
            return Results.BadRequest();
        Request? input;
        try { input = await http.ReadFromJsonAsync<Request>(ct); }
        catch (JsonException) { return Results.BadRequest(); }
        catch (BadHttpRequestException) { return Results.BadRequest(); }
        if (input is null || input.Id == Guid.Empty || input.AllocationId == Guid.Empty || input.FreezeId == Guid.Empty ||
            input.BankReference?.Trim() is not { Length: > 0 and <= 120 } reference || reference.Any(char.IsControl) ||
            input.Method is not ("transfer" or "paya" or "satna") || input.Reason?.Trim() is not { Length: > 0 and <= 1000 } reason ||
            input.AmountRial is null || !Regex.IsMatch(input.AmountRial, @"^[0-9]{1,20}$", RegexOptions.CultureInvariant) ||
            !decimal.TryParse(input.AmountRial, NumberStyles.None, CultureInfo.InvariantCulture, out var amount) || amount <= 0 ||
            !DateTime.TryParseExact(input.PaidAtLocal, "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var paidLocal) ||
            input.ReceiptBase64 is not { Length: > 0 and <= 2_796_204 }) return Results.BadRequest();
        reference = string.Concat(reference.Select(c => c switch {
            >= '۰' and <= '۹' => (char)('0' + c - '۰'),
            >= '٠' and <= '٩' => (char)('0' + c - '٠'),
            _ => c
        })).ToUpperInvariant();
        if (!Regex.IsMatch(reference, @"^[A-Z0-9][A-Z0-9._/-]{0,119}$", RegexOptions.CultureInvariant)) return Results.BadRequest();
        var tehran = TimeZoneInfo.FindSystemTimeZoneById("Asia/Tehran");
        if (tehran.IsInvalidTime(paidLocal) || tehran.IsAmbiguousTime(paidLocal)) return Results.BadRequest();
        DateTimeOffset paid;
        try { paid = new DateTimeOffset(paidLocal, tehran.GetUtcOffset(paidLocal)).ToUniversalTime(); }
        catch (ArgumentException) { return Results.BadRequest(); }
        var now = time.GetUtcNow();
        if (paid > now) return Results.BadRequest();
        byte[] receipt;
        try { receipt = Convert.FromBase64String(input.ReceiptBase64); }
        catch (FormatException) { return Results.BadRequest(); }
        var mime = ReceiptMime(receipt);
        if (receipt.Length > MaxReceiptBytes || mime is null) return Results.BadRequest();
        var digest = Hash(receipt);
        var payloadHash = Hash(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new {
            paymentType = "bank-funding", partnerId, input.AllocationId, input.FreezeId, reference,
            Amount = Money(amount), paid, input.Method, reason, receiptHash = digest
        })));
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Precheck authorization without locking: never let an arbitrary signed
        // bank-staff caller acquire locks on another bank's application.
        if (await Scope(db, partnerId, manager, ct) is not { } preliminary)
            return Results.NotFound();
        // Global funding/manual decision order is application -> bank. Only lock
        // the exact persisted matching allocation and freeze, within this bank.
        var locked = await db.Database.SqlQuery<Guid>($"""
            SELECT a."Id" AS "Value" FROM credit_applications a
            JOIN funding_allocations f ON f."CreditApplicationId" = a."Id"
            JOIN fund_principal_freezes z ON z."FundingAllocationId" = f."Id"
            JOIN central_bank_directory b ON b."BankId" = f."BankId"
            WHERE f."Id" = {input.AllocationId} AND z."Id" = {input.FreezeId}
              AND b."Id" = {partnerId} AND f."BankId" = {preliminary.BankId}
            FOR UPDATE OF a
            """).SingleOrDefaultAsync(ct);
        if (locked == Guid.Empty || await LockBank(db, partnerId, ct) == Guid.Empty ||
            await Scope(db, partnerId, manager, ct) is not { } scope || scope.BankId != preliminary.BankId)
            return Results.NotFound();

        // A byte-identical retry remains readable after the actual external fund
        // workflow progresses, but never after revocation or a changed bank binding.
        var same = await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT 1 FROM manual_payment_evidence e
                JOIN funding_allocations f ON f."Id" = e."BankFundingAllocationId"
                JOIN fund_principal_freezes z ON z."Id" = e."BankFundingFreezeId" AND z."FundingAllocationId" = f."Id"
                WHERE e."Id" = {input.Id} AND e."PaymentType" = 'bank-funding'
                    AND e."IssuerBankId" = {partnerId} AND e."ActorSubject" = {manager.Subject}
                    AND f."BankId" = {scope.BankId} AND f."CreditApplicationId" = e."CaseId" AND e."CaseId" = {locked}
                    AND e."BankFundingAllocationId" = {input.AllocationId} AND e."BankFundingFreezeId" = {input.FreezeId}
                    AND e."PayloadHash" = {payloadHash}) AS "Value"
            """).SingleAsync(ct);
        if (same) return Results.Ok(new { input.Id, status = "PendingReconciliation" });

        // Another valid evidence for this allocation is conflicting, not a
        // second payment. Foreign identifiers are rejected before this check.
        var already = await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT 1 FROM manual_payment_evidence WHERE "BankFundingAllocationId" = {input.AllocationId}) AS "Value"
            """).SingleAsync(ct);
        if (already) return Results.Conflict();
        var choice = (await Choices(db, scope.BankId, input.AllocationId, input.FreezeId, 0, 1, ct)).SingleOrDefault();
        if (choice is null || choice.CaseId != locked) return Results.NotFound();
        if (amount != choice.AmountRial) return Results.BadRequest();
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO manual_payment_evidence ("Id","ActorSubject","PaymentType","CaseId","IssuerBankId",
                "BankFundingAllocationId","BankFundingFreezeId","BankReference","AmountRial","PaidAtUtc",
                "Method","Reason","ReceiptMime","Receipt","ReceiptSha256","PayloadHash","CreatedAtUtc")
            VALUES ({input.Id},{manager.Subject},'bank-funding',{choice.CaseId},{partnerId},
                {choice.AllocationId},{choice.FreezeId},{reference},{amount},{paid},
                {input.Method},{reason},{mime},{receipt},{digest},{payloadHash},{now})
            ON CONFLICT DO NOTHING
            """, ct);
        if (inserted != 1) return Results.Conflict();
        db.AuditEvents.Add(new AuditEventRow { Id = Guid.NewGuid(), AggregateId = input.Id, AggregateType = "ManualPaymentEvidence",
            ActorId = "oidc:" + manager.Subject, Action = "manual_bank_funding_evidence_recorded",
            Reason = "Bank funding receipt declared; not verified, frozen or posted.", OccurredAtUtc = now });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { input.Id, status = "PendingReconciliation" });
    }
}
