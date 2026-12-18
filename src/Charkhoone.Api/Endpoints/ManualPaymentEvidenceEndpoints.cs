using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Charkhoone.Api.Security;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;

internal static class ManualPaymentEvidenceEndpoints
{
    internal static void Map(RouteGroupBuilder pilot)
    {
        var route = pilot.MapGroup("/manual-payments").RequireAuthorization(PlatformAdminRole.AuthorizationPolicy);
        route.MapGet("", ListAsync);
        route.MapPost("", SubmitAsync).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        route.MapGet("/{id:guid}/receipt", ReceiptAsync);
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record Request(Guid Id, string? PaymentType, string? TargetKind, Guid TargetId,
        Guid IssuerBankId, string? BankReference, string? AmountRial, string? PaidAtLocal,
        string? Method, string? Reason, string? ReceiptBase64);

    private static bool Enabled(IConfiguration configuration) => configuration.GetValue<bool>("ManualPaymentEvidence:Enabled");
    private static string Sha(byte[] value) => Convert.ToHexString(SHA256.HashData(value));
    private const int MaxReceiptBytes = 2 * 1024 * 1024;

    private static async Task<IResult> SubmitAsync(HttpRequest http, ClaimsPrincipal principal,
        CharkhooneDbContext db, IConfiguration config, TimeProvider time, CancellationToken ct)
    {
        if (!Enabled(config)) return Results.NotFound();
        if (principal.FindFirstValue("sub") is not { Length: > 0 and <= 200 } actor) return Results.Forbid();
        if (!http.HasJsonContentType() || http.ContentLength is not (> 0 and <= 2_900_000))
            return Results.BadRequest(new { code = "manual_payment_request_size_or_type" });
        Request? input;
        try { input = await http.ReadFromJsonAsync<Request>(ct); }
        catch (JsonException) { return Results.BadRequest(); }
        catch (BadHttpRequestException) { return Results.BadRequest(); }
        if (input is null || input.Id == Guid.Empty || input.TargetId == Guid.Empty || input.IssuerBankId == Guid.Empty ||
            input.PaymentType is not ("tenant" or "owner" or "partner") ||
            input.TargetKind is not ("case" or "banks" or "organizations" or "brokerages") ||
            (input.PaymentType == "partner") == (input.TargetKind == "case") ||
            input.Method is not ("transfer" or "paya" or "satna" or "cash") ||
            input.BankReference?.Trim() is not { Length: > 0 and <= 120 } reference ||
            reference.Any(char.IsControl) ||
            input.Reason?.Trim() is not { Length: > 0 and <= 1000 } reason ||
            input.AmountRial is null || !Regex.IsMatch(input.AmountRial, @"^[0-9]{1,20}(\.[0-9]{1,4})?$", RegexOptions.CultureInvariant) ||
            !decimal.TryParse(input.AmountRial, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) || amount <= 0 ||
            !DateTime.TryParseExact(input.PaidAtLocal, "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var paidLocal) || input.ReceiptBase64 is not { Length: > 0 and <= 2_796_204 })
            return Results.BadRequest(new { code = "manual_payment_evidence_invalid" });

        reference = string.Concat(reference.Select(c => c switch
        {
            >= '۰' and <= '۹' => (char)('0' + c - '۰'),
            >= '٠' and <= '٩' => (char)('0' + c - '٠'),
            _ => c
        })).ToUpperInvariant();
        if (!Regex.IsMatch(reference, @"^[A-Z0-9][A-Z0-9._/-]{0,119}$", RegexOptions.CultureInvariant))
            return Results.BadRequest(new { code = "manual_payment_reference_invalid" });
        var tehran = TimeZoneInfo.FindSystemTimeZoneById("Asia/Tehran");
        if (tehran.IsInvalidTime(paidLocal) || tehran.IsAmbiguousTime(paidLocal)) return Results.BadRequest();
        DateTimeOffset paid;
        try { paid = new DateTimeOffset(paidLocal, tehran.GetUtcOffset(paidLocal)).ToUniversalTime(); }
        catch (ArgumentException) { return Results.BadRequest(); }
        var now = time.GetUtcNow();
        if (paid > now) return Results.BadRequest(new { code = "manual_payment_future_date" });
        byte[] receipt;
        try { receipt = Convert.FromBase64String(input.ReceiptBase64); }
        catch (FormatException) { return Results.BadRequest(); }
        var mime = ReceiptMime(receipt);
        if (receipt.Length > MaxReceiptBytes || mime is null) return Results.BadRequest(new { code = "manual_payment_receipt_invalid" });

        var receiptHash = Sha(receipt);
        var hash = Sha(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            input.PaymentType, input.TargetKind, input.TargetId, input.IssuerBankId, reference,
            Amount = amount.ToString("G29", CultureInfo.InvariantCulture), paid, input.Method, reason, receiptHash
        })));
        Guid? caseId = input.TargetKind == "case" ? input.TargetId : null;
        Guid? bank = input.TargetKind == "banks" ? input.TargetId : null;
        Guid? organization = input.TargetKind == "organizations" ? input.TargetId : null;
        Guid? brokerage = input.TargetKind == "brokerages" ? input.TargetId : null;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var issuerExists = await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT 1 FROM central_bank_directory WHERE "Id" = {input.IssuerBankId}) AS "Value"
            """).SingleAsync(ct);
        var targetExists = input.TargetKind switch
        {
            "case" => await db.CreditApplications.AnyAsync(x => x.Id == input.TargetId, ct),
            "banks" => await db.Database.SqlQuery<bool>($"""SELECT EXISTS (SELECT 1 FROM central_bank_directory WHERE "Id" = {bank}) AS "Value" """).SingleAsync(ct),
            "organizations" => await db.Database.SqlQuery<bool>($"""SELECT EXISTS (SELECT 1 FROM central_organization_directory WHERE "Id" = {organization}) AS "Value" """).SingleAsync(ct),
            _ => await db.Database.SqlQuery<bool>($"""SELECT EXISTS (SELECT 1 FROM brokerage_partners WHERE "Id" = {brokerage}) AS "Value" """).SingleAsync(ct),
        };
        if (!issuerExists || !targetExists) return Results.NotFound(new { code = "manual_payment_target_missing" });
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO manual_payment_evidence ("Id","ActorSubject","PaymentType","CaseId","PartnerBankId",
                "PartnerOrganizationId","PartnerBrokerageId","IssuerBankId","BankReference","AmountRial","PaidAtUtc",
                "Method","Reason","ReceiptMime","Receipt","ReceiptSha256","PayloadHash","CreatedAtUtc")
            VALUES ({input.Id},{actor},{input.PaymentType},{caseId},{bank},{organization},{brokerage},{input.IssuerBankId},
                {reference},{amount},{paid},{input.Method},{reason},{mime},{receipt},{receiptHash},{hash},{now})
            ON CONFLICT DO NOTHING
            """, ct);
        var same = await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT 1 FROM manual_payment_evidence
                WHERE "Id" = {input.Id} AND "ActorSubject" = {actor} AND "PayloadHash" = {hash}) AS "Value"
            """).SingleAsync(ct);
        if (!same) return Results.Conflict(new { code = "manual_payment_duplicate_reference_or_request" });
        if (inserted == 1)
        {
            db.AuditEvents.Add(new AuditEventRow { Id = Guid.NewGuid(), AggregateId = input.Id, AggregateType = "ManualPaymentEvidence",
                ActorId = "oidc:" + actor, Action = "manual_payment_evidence_recorded",
                Reason = "Evidence recorded; not verified or posted.", OccurredAtUtc = now });
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return Results.Ok(new { input.Id, status = "PendingReconciliation" });
    }

    private static string? ReceiptMime(byte[] value)
    {
        ReadOnlySpan<byte> prefix = value;
        if (prefix.StartsWith("%PDF-"u8)) return "application/pdf";
        if (prefix.StartsWith(new byte[] { 137,80,78,71,13,10,26,10 })) return "image/png";
        if (prefix.StartsWith(new byte[] { 255,216,255 })) return "image/jpeg";
        return null;
    }

    public sealed class ListRow
    {
        public Guid Id { get; set; }
        public string PaymentType { get; set; } = "";
        public string TargetKind { get; set; } = "";
        public Guid TargetId { get; set; }
        public Guid IssuerBankId { get; set; }
        public string IssuerName { get; set; } = "";
        public string BankReference { get; set; } = "";
        public decimal AmountRial { get; set; }
        public DateTimeOffset PaidAtUtc { get; set; }
        public string Method { get; set; } = "";
        public string Reason { get; set; } = "";
        public string Status { get; set; } = "";
        public DateTimeOffset CreatedAtUtc { get; set; }
    }

    private static async Task<IResult> ListAsync(int? page, CharkhooneDbContext db, IConfiguration config, HttpContext http, CancellationToken ct)
    {
        if (!Enabled(config)) return Results.NotFound();
        http.Response.Headers["Cache-Control"] = "no-store";
        var current = page ?? 1;
        if (current < 1 || current > 10000) return Results.BadRequest();
        const int size = 25;
        var rows = await db.Database.SqlQuery<ListRow>($"""
            SELECT p."Id", p."PaymentType",
                CASE WHEN p."CaseId" IS NOT NULL THEN 'case' WHEN p."PartnerBankId" IS NOT NULL THEN 'banks'
                    WHEN p."PartnerOrganizationId" IS NOT NULL THEN 'organizations' ELSE 'brokerages' END AS "TargetKind",
                COALESCE(p."CaseId",p."PartnerBankId",p."PartnerOrganizationId",p."PartnerBrokerageId") AS "TargetId",
                p."IssuerBankId", b."Name" AS "IssuerName", p."BankReference", p."AmountRial", p."PaidAtUtc",
                p."Method", p."Reason", p."Status", p."CreatedAtUtc"
            FROM manual_payment_evidence p JOIN central_bank_directory b ON b."Id" = p."IssuerBankId"
            ORDER BY p."CreatedAtUtc" DESC, p."Id" DESC LIMIT {size + 1} OFFSET {(current - 1) * size}
            """).ToListAsync(ct);
        return Results.Ok(new { page = current, hasMore = rows.Count > size, items = rows.Take(size).Select(x => new
        {
            x.Id, x.PaymentType, x.TargetKind, x.TargetId, x.IssuerBankId, x.IssuerName, x.BankReference,
            amountRial = x.AmountRial.ToString(CultureInfo.InvariantCulture), x.PaidAtUtc, x.Method, x.Reason, x.Status, x.CreatedAtUtc
        }) });
    }

    public sealed class ReceiptRow
    {
        public string ReceiptMime { get; set; } = "";
        public byte[] Receipt { get; set; } = [];
    }
    private static async Task<IResult> ReceiptAsync(Guid id, CharkhooneDbContext db, IConfiguration config, HttpContext http, CancellationToken ct)
    {
        if (!Enabled(config)) return Results.NotFound();
        var row = await db.Database.SqlQuery<ReceiptRow>($"""
            SELECT "ReceiptMime","Receipt" FROM manual_payment_evidence WHERE "Id" = {id}
            """).SingleOrDefaultAsync(ct);
        http.Response.Headers["Cache-Control"] = "no-store";
        return row is null ? Results.NotFound() : Results.Ok(new { mime = row.ReceiptMime, contentBase64 = Convert.ToBase64String(row.Receipt) });
    }
}
