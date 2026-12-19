using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Partners;

public sealed class CentralBankDirectoryEntry
{
    public Guid Id { get; set; }
    public int PartnerCode { get; set; }
    public string BankId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
}

public sealed class CentralOrganizationDirectoryEntry
{
    public Guid Id { get; set; }
    public int PartnerCode { get; set; }
    public string Name { get; set; } = string.Empty;
}

public enum PartnerDirectoryOutcome { Created, Existing, Conflict }
public sealed record PartnerDirectoryResult<T>(PartnerDirectoryOutcome Outcome, T? Entry = default);

public sealed class EfCentralPartnerDirectory(CharkhooneDbContext db)
{
    public async Task<IReadOnlyList<CentralBankDirectoryEntry>> ListBanksAsync(int offset, int limit, CancellationToken ct) =>
        await db.Database.SqlQuery<CentralBankDirectoryEntry>(
            $"""
            SELECT "Id", "BankId", "Name", "PartnerCode" FROM central_bank_directory
            ORDER BY "PartnerCode" LIMIT {limit} OFFSET {offset}
            """).ToListAsync(ct);

    public async Task<IReadOnlyList<CentralOrganizationDirectoryEntry>> ListOrganizationsAsync(int offset, int limit, CancellationToken ct) =>
        await db.Database.SqlQuery<CentralOrganizationDirectoryEntry>(
            $"""
            SELECT "Id", "Name", "PartnerCode" FROM central_organization_directory
            ORDER BY "PartnerCode" LIMIT {limit} OFFSET {offset}
            """).ToListAsync(ct);

    public Task<CentralBankDirectoryEntry?> ReadBankAsync(Guid id, CancellationToken ct) =>
        db.Database.SqlQuery<CentralBankDirectoryEntry>(
            $"""SELECT "Id","Name","BankId","PartnerCode" FROM central_bank_directory WHERE "Id" = {id}""").SingleOrDefaultAsync(ct);

    public Task<CentralOrganizationDirectoryEntry?> ReadOrganizationAsync(Guid id, CancellationToken ct) =>
        db.Database.SqlQuery<CentralOrganizationDirectoryEntry>(
            $"""SELECT "Id","Name","PartnerCode" FROM central_organization_directory WHERE "Id" = {id}""").SingleOrDefaultAsync(ct);

    public async Task<PartnerDirectoryResult<CentralBankDirectoryEntry>> RegisterBankAsync(Guid id, string bankId,
        string name, Guid actor, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await GuardedPartnerDeletion.IsRetiredAsync(db, "banks", "CentralBankDirectory", id, ct))
            return new(PartnerDirectoryOutcome.Conflict);
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO central_bank_directory ("Id", "BankId", "Name")
            VALUES ({id}, {bankId}, {name}) ON CONFLICT DO NOTHING
            """, ct);
        var entry = await db.Database.SqlQuery<CentralBankDirectoryEntry>(
            $"""
            SELECT "Id", "BankId", "Name", "PartnerCode" FROM central_bank_directory WHERE "Id" = {id} FOR UPDATE
            """).SingleOrDefaultAsync(ct);
        if (entry is null || !string.Equals(entry.BankId, bankId, StringComparison.Ordinal) ||
            !string.Equals(entry.Name, name, StringComparison.Ordinal))
            return new(PartnerDirectoryOutcome.Conflict);

        if (inserted == 1)
        {
            AddAudit("CentralBankDirectory", id, actor, "central_bank_registered", now);
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return new(inserted == 1 ? PartnerDirectoryOutcome.Created : PartnerDirectoryOutcome.Existing, entry);
    }

    public async Task<PartnerDirectoryResult<CentralOrganizationDirectoryEntry>> RegisterOrganizationAsync(Guid id,
        string name, Guid actor, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await GuardedPartnerDeletion.IsRetiredAsync(db, "organizations", "CentralOrganizationDirectory", id, ct))
            return new(PartnerDirectoryOutcome.Conflict);
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO central_organization_directory ("Id", "Name")
            VALUES ({id}, {name}) ON CONFLICT ("Id") DO NOTHING
            """, ct);
        var entry = await db.Database.SqlQuery<CentralOrganizationDirectoryEntry>(
            $"""
            SELECT "Id", "Name", "PartnerCode" FROM central_organization_directory WHERE "Id" = {id} FOR UPDATE
            """).SingleAsync(ct);
        if (!string.Equals(entry.Name, name, StringComparison.Ordinal))
            return new(PartnerDirectoryOutcome.Conflict);
        if (inserted == 1)
        {
            AddAudit("CentralOrganizationDirectory", id, actor, "central_organization_registered", now);
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return new(inserted == 1 ? PartnerDirectoryOutcome.Created : PartnerDirectoryOutcome.Existing, entry);
    }

    private void AddAudit(string aggregate, Guid id, Guid actor, string action, DateTimeOffset now) =>
        db.AuditEvents.Add(new AuditEventRow
        {
            Id = Guid.NewGuid(), AggregateType = aggregate, AggregateId = id,
            ActorId = $"user:{actor:D}", Action = action,
            Reason = "directory_registration_only", OccurredAtUtc = now
        });
}
