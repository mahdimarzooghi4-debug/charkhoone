using System.Security.Cryptography;
using System.Text;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Contracts;

internal static class KhodnevisApplicationClaims
{
    internal static async Task<bool> TryClaimAsync(
        CharkhooneDbContext db, Guid applicationId, string fingerprint, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("A verified claim must be made inside its case transaction.");

        // PostgreSQL arbitrates both unique keys; the following READ COMMITTED query
        // recognizes a same-application retry without disclosing any other application.
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO khodnevis_application_claims ("Fingerprint", "CreditApplicationId")
            VALUES ({fingerprint}, {applicationId}) ON CONFLICT DO NOTHING
            """, ct);
        return inserted == 1 || await HasMatchingClaimAsync(db, applicationId, fingerprint, ct);
    }

    internal static Task<bool> HasMatchingClaimAsync(
        CharkhooneDbContext db, Guid applicationId, string fingerprint, CancellationToken ct) =>
        db.Database.SqlQuery<bool>(
            $"""
            SELECT EXISTS (
                SELECT 1 FROM khodnevis_application_claims
                WHERE "Fingerprint" = {fingerprint} AND "CreditApplicationId" = {applicationId}
            ) AS "Value"
            """).SingleAsync(ct);

    internal static Task<bool> ConflictsAsync(
        CharkhooneDbContext db, Guid applicationId, string fingerprint, CancellationToken ct) =>
        db.Database.SqlQuery<bool>(
            $"""
            SELECT EXISTS (
                SELECT 1 FROM khodnevis_application_claims
                WHERE ("Fingerprint" = {fingerprint} OR "CreditApplicationId" = {applicationId})
                    AND NOT ("Fingerprint" = {fingerprint} AND "CreditApplicationId" = {applicationId})
            ) AS "Value"
            """).SingleAsync(ct);

    internal static bool TryFingerprintCode(string? code, out string? fingerprint)
    {
        fingerprint = NormalizeCode(code) is { } canonical ? Fingerprint(canonical) : null;
        return fingerprint is not null;
    }

    internal static string Fingerprint(string canonical) =>
        Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(canonical)));

    internal static string? NormalizeCode(string? code)
    {
        var trimmed = code?.Trim();
        if (trimmed is not { Length: 13 }) return null;

        Span<char> canonical = stackalloc char[13];
        for (var index = 0; index < canonical.Length; index++)
        {
            var digit = trimmed[index];
            canonical[index] = digit switch
            {
                >= '0' and <= '9' => digit,
                >= '\u06f0' and <= '\u06f9' => (char)('0' + digit - '\u06f0'),
                >= '\u0660' and <= '\u0669' => (char)('0' + digit - '\u0660'),
                _ => '\0',
            };
            if (canonical[index] == '\0') return null;
        }
        return new string(canonical);
    }
}
