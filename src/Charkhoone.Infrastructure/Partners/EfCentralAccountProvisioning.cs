using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Partners;

public sealed class CentralAccountProvisioningEntry
{
    public Guid Id { get; set; }
    public string Category { get; set; } = "";
    public Guid? BankId { get; set; }
    public Guid? OrganizationId { get; set; }
    public Guid? BrokerageId { get; set; }
    public Guid ActorId { get; set; }
    public string PayloadHash { get; set; } = "";
    public string State { get; set; } = "";
    public Guid? Subject { get; set; }
}

public sealed class EfCentralAccountProvisioning(CharkhooneDbContext db)
{
    public Task<CentralAccountProvisioningEntry?> ReadAsync(Guid id, CancellationToken ct) =>
        db.Database.SqlQuery<CentralAccountProvisioningEntry>(
            $"""SELECT "Id","Category","BankId","OrganizationId","BrokerageId","ActorId","PayloadHash","State","Subject" FROM central_account_provisioning WHERE "Id" = {id}""")
            .SingleOrDefaultAsync(ct);

    public async Task<(string Outcome, CentralAccountProvisioningEntry? Entry)> AdmitAsync(
        Guid id, string category, Guid? partner, Guid actor, string hash, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        Guid? bank = category == "bank-manager" ? partner : null;
        Guid? organization = category == "organization-manager" ? partner : null;
        Guid? brokerage = category == "brokerage-manager" ? partner : null;
        // Exact registered entity, never a name match. FK constraints preserve scope.
        var exists = category switch
        {
            "internal-staff" => partner is null,
            "bank-manager" => await db.Database.SqlQuery<bool>($"""SELECT EXISTS (SELECT 1 FROM central_bank_directory WHERE "Id" = {bank}) AS "Value" """).SingleAsync(ct),
            "organization-manager" => await db.Database.SqlQuery<bool>($"""SELECT EXISTS (SELECT 1 FROM central_organization_directory WHERE "Id" = {organization}) AS "Value" """).SingleAsync(ct),
            "brokerage-manager" => await db.Database.SqlQuery<bool>($"""SELECT EXISTS (SELECT 1 FROM brokerage_partners WHERE "Id" = {brokerage}) AS "Value" """).SingleAsync(ct),
            _ => false
        };
        if (!exists) return ("missing", null);
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO central_account_provisioning ("Id","Category","BankId","OrganizationId","BrokerageId","ActorId","PayloadHash","State","RequestedAtUtc")
            VALUES ({id},{category},{bank},{organization},{brokerage},{actor},{hash},'pending',{now})
            ON CONFLICT ("Id") DO NOTHING
            """, ct);
        var row = await ReadAsync(id, ct);
        if (row is null || row.ActorId != actor || row.Category != category || row.BankId != bank ||
            row.OrganizationId != organization || row.BrokerageId != brokerage || row.PayloadHash != hash)
            return ("conflict", null);
        if (inserted == 1)
        {
            Audit(id, actor, "central_account_provisioning_admitted", category, now);
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return (inserted == 1 ? "admitted" : "existing", row);
    }

    public async Task CompleteAsync(Guid id, Guid actor, string state, Guid? subject, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var changed = await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE central_account_provisioning SET "State" = {state}, "Subject" = {subject}, "CompletedAtUtc" = {now}
            WHERE "Id" = {id} AND "ActorId" = {actor} AND "State" = 'pending'
            """, ct);
        if (changed != 1) throw new InvalidOperationException("Provisioning completion not recorded.");
        Audit(id, actor, "central_account_provisioning_completed", state, now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public Task<bool> IsProvisionedSubjectAsync(Guid subject, CancellationToken ct) =>
        db.Database.SqlQuery<bool>($"""SELECT EXISTS (SELECT 1 FROM central_account_provisioning WHERE "Subject" = {subject}) AS "Value" """).SingleAsync(ct);

    private void Audit(Guid id, Guid actor, string action, string reason, DateTimeOffset now) =>
        db.AuditEvents.Add(new AuditEventRow { Id = Guid.NewGuid(), AggregateType = "CentralAccountProvisioning",
            AggregateId = id, ActorId = $"user:{actor:D}", Action = action, Reason = reason, OccurredAtUtc = now });
}
