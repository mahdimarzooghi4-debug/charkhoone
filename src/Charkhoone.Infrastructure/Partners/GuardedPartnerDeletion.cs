using Charkhoone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Partners;

public static class GuardedPartnerDeletion
{
    public static Task<string> DeleteAsync(CharkhooneDbContext db, string kind, Guid id, Guid actor, CancellationToken ct) =>
        db.Database.SqlQuery<string>(
            $"SELECT public.charkhoone_delete_unused_partner({kind},{id},{actor}) AS \"Value\"").SingleAsync(ct);

    // Registration and deletion are serialized per directory and UUID, not across the whole directory.
    public static async Task<bool> IsRetiredAsync(CharkhooneDbContext db, string kind, string aggregate, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({"partner-directory:" + kind + ":" + id.ToString("D")},0))", ct);
        return await db.AuditEvents.AnyAsync(row => row.AggregateType == aggregate && row.AggregateId == id &&
            row.Action == "partner_directory_deleted", ct);
    }
}
