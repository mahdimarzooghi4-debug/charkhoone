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
}
