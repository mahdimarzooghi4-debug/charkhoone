using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Partners;

public enum StaffNominationOutcome { Created, Existing, NotFound, Conflict }
public sealed class StaffNomination
{
    public Guid Id { get; set; }
    public Guid PartnerId { get; set; }
    public Guid UserId { get; set; }
    public DateTimeOffset NominatedAtUtc { get; set; }
    public DateTimeOffset? CancelledAtUtc { get; set; }
}
public sealed class ScopedStaffRow
{
    public Guid Id { get; set; }
    public string? DisplayName { get; set; }
    public DateTimeOffset NominatedAtUtc { get; set; }
}
public sealed class ScopedStaffCandidate { public Guid Id {get;set;} public string? DisplayName {get;set;} public string MobileSuffix {get;set;}=""; }
public sealed record ScopedStaffWorkspace(Guid PartnerId, bool CanList, bool CanNominate, bool CanCancel,
    IReadOnlyList<ScopedStaffRow> Items, int Page, int PageSize, bool HasMore, bool NominationCandidatesAvailable, bool CanPrepareAccounts=false, IReadOnlyList<ScopedStaffCandidate>? Candidates=null);
public sealed record StaffNominationResult(StaffNominationOutcome Outcome, StaffNomination? Entry = null);

public sealed class EfPartnerStaffNominations(CharkhooneDbContext db)
{
    private Task<Guid> LockAsync(CentralPartnerKind kind, Guid partner, CancellationToken ct) =>
        db.Database.SqlQuery<Guid>(kind switch
        {
            CentralPartnerKind.Bank => $"""SELECT "Id" AS "Value" FROM central_bank_directory WHERE "Id" = {partner} FOR UPDATE""",
            CentralPartnerKind.Organization => $"""SELECT "Id" AS "Value" FROM central_organization_directory WHERE "Id" = {partner} FOR UPDATE""",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        }).SingleOrDefaultAsync(ct);

    private Task<StaffNomination?> FindAsync(CentralPartnerKind kind, Guid id, CancellationToken ct) =>
        db.Database.SqlQuery<StaffNomination>(kind switch
        {
            CentralPartnerKind.Bank => $"""SELECT "Id", "PartnerId", "UserId", "NominatedAtUtc", "CancelledAtUtc" FROM central_bank_staff_nominations WHERE "Id" = {id}""",
            CentralPartnerKind.Organization => $"""SELECT "Id", "PartnerId", "UserId", "NominatedAtUtc", "CancelledAtUtc" FROM central_organization_staff_nominations WHERE "Id" = {id}""",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        }).SingleOrDefaultAsync(ct);

    private Task<StaffNomination?> CurrentAsync(CentralPartnerKind kind, Guid partner, Guid target, CancellationToken ct) =>
        db.Database.SqlQuery<StaffNomination>(kind switch
        {
            CentralPartnerKind.Bank => $"""SELECT "Id", "PartnerId", "UserId", "NominatedAtUtc", "CancelledAtUtc" FROM central_bank_staff_nominations WHERE "PartnerId" = {partner} AND "UserId" = {target} AND "CancelledAtUtc" IS NULL""",
            CentralPartnerKind.Organization => $"""SELECT "Id", "PartnerId", "UserId", "NominatedAtUtc", "CancelledAtUtc" FROM central_organization_staff_nominations WHERE "PartnerId" = {partner} AND "UserId" = {target} AND "CancelledAtUtc" IS NULL""",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        }).SingleOrDefaultAsync(ct);

    public async Task<IReadOnlyList<StaffNomination>?> ListAsync(CentralPartnerKind kind, Guid partner, int offset,
        int limit, CancellationToken ct, StaffDelegationActor? delegated = null)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockAsync(kind, partner, ct) == Guid.Empty) return null;
        if (delegated is not null && !await EfPartnerStaffDelegations.AllowsAsync(db, kind, partner, delegated, StaffCapability.List, ct))
            return null;
        var rows = await db.Database.SqlQuery<StaffNomination>(kind switch
        {
            CentralPartnerKind.Bank => $"""SELECT "Id", "PartnerId", "UserId", "NominatedAtUtc", "CancelledAtUtc" FROM central_bank_staff_nominations WHERE "PartnerId" = {partner} AND "CancelledAtUtc" IS NULL ORDER BY "Id" LIMIT {limit} OFFSET {offset}""",
            CentralPartnerKind.Organization => $"""SELECT "Id", "PartnerId", "UserId", "NominatedAtUtc", "CancelledAtUtc" FROM central_organization_staff_nominations WHERE "PartnerId" = {partner} AND "CancelledAtUtc" IS NULL ORDER BY "Id" LIMIT {limit} OFFSET {offset}""",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        }).ToListAsync(ct);
        return rows;
    }

    // Delegated UX may reveal a name only for a nomination already scoped to
    // this exact partner, and only under independent list authority. The
    // original administrative and legacy appointment contract is unchanged.
    public async Task<ScopedStaffWorkspace?> WorkspaceAsync(CentralPartnerKind kind, Guid partner, int page,
        int size, StaffDelegationActor delegated, CancellationToken ct, bool provisioningEnabled=false)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockAsync(kind, partner, ct) == Guid.Empty) return null;
        var list = await EfPartnerStaffDelegations.AllowsAsync(db, kind, partner, delegated, StaffCapability.List, ct);
        var nominate = await EfPartnerStaffDelegations.AllowsAsync(db, kind, partner, delegated, StaffCapability.Nominate, ct);
        var cancel = await EfPartnerStaffDelegations.AllowsAsync(db, kind, partner, delegated, StaffCapability.Cancel, ct);
        if (!list && !nominate && !cancel) return null;
        var category=kind==CentralPartnerKind.Bank?"bank-staff":"organization-staff";
        bool canPrepare=provisioningEnabled&&nominate&&await new EfCentralAccountProvisioning(db).AllowsStaffProvisioningAsync(category,partner,delegated,delegated.VerifiedMobile,ct);
        List<ScopedStaffRow> rows = [];
        if (list)
        {
            var offset = (page - 1) * size;
            var limit = size + 1;
            rows = await db.Database.SqlQuery<ScopedStaffRow>(kind switch
            {
                CentralPartnerKind.Bank => $"""SELECT n."Id", CASE WHEN EXISTS (SELECT 1 FROM central_account_provisioning p WHERE p."Subject"::text = u."OidcSubject" AND p."State" = 'created' AND p."ActivationState" = 'activated' AND p."Category" = 'bank-staff' AND p."BankId" = {partner} AND p."OrganizationId" IS NULL AND p."BrokerageId" IS NULL) AND NOT EXISTS (SELECT 1 FROM central_account_provisioning x WHERE x."Subject"::text = u."OidcSubject" AND (x."State" <> 'created' OR x."ActivationState" <> 'activated' OR x."Category" <> 'bank-staff' OR COALESCE(x."BankId",x."OrganizationId",x."BrokerageId") IS DISTINCT FROM {partner})) THEN (SELECT p."StaffDisplayName" FROM central_account_provisioning p WHERE p."Subject"::text=u."OidcSubject" AND p."State"='created') ELSE NULL END AS "DisplayName", n."NominatedAtUtc" FROM central_bank_staff_nominations n INNER JOIN users u ON n."UserId" = u."Id" WHERE n."PartnerId" = {partner} AND n."CancelledAtUtc" IS NULL ORDER BY n."Id" LIMIT {limit} OFFSET {offset}""",
                CentralPartnerKind.Organization => $"""SELECT n."Id", CASE WHEN EXISTS (SELECT 1 FROM central_account_provisioning p WHERE p."Subject"::text = u."OidcSubject" AND p."State" = 'created' AND p."ActivationState" = 'activated' AND p."Category" = 'organization-staff' AND p."OrganizationId" = {partner} AND p."BankId" IS NULL AND p."BrokerageId" IS NULL) AND NOT EXISTS (SELECT 1 FROM central_account_provisioning x WHERE x."Subject"::text = u."OidcSubject" AND (x."State" <> 'created' OR x."ActivationState" <> 'activated' OR x."Category" <> 'organization-staff' OR COALESCE(x."BankId",x."OrganizationId",x."BrokerageId") IS DISTINCT FROM {partner})) THEN (SELECT p."StaffDisplayName" FROM central_account_provisioning p WHERE p."Subject"::text=u."OidcSubject" AND p."State"='created') ELSE NULL END AS "DisplayName", n."NominatedAtUtc" FROM central_organization_staff_nominations n INNER JOIN users u ON n."UserId" = u."Id" WHERE n."PartnerId" = {partner} AND n."CancelledAtUtc" IS NULL ORDER BY n."Id" LIMIT {limit} OFFSET {offset}""",
                _ => throw new ArgumentOutOfRangeException(nameof(kind))
            }).ToListAsync(ct);
            foreach (var row in rows) row.DisplayName = SafeDisplayName(row.DisplayName);
        }
        List<ScopedStaffCandidate> candidates=[];
        if(canPrepare)
        {
            FormattableString query=kind==CentralPartnerKind.Bank
                ? (FormattableString)$"""
                    SELECT p."Id",p."StaffDisplayName" AS "DisplayName",right(p."ExpectedMobile",4) AS "MobileSuffix"
                    FROM central_account_provisioning p JOIN users u ON u."OidcSubject"=p."Subject"::text
                    WHERE p."Category"='bank-staff' AND p."BankId"={partner} AND p."OrganizationId" IS NULL AND p."BrokerageId" IS NULL
                    AND p."State"='created' AND p."ActivationState"='activated' AND u."Id"<>{delegated.UserId}
                    AND NOT EXISTS(SELECT 1 FROM central_account_provisioning x WHERE x."Subject"=p."Subject" AND x."Id"<>p."Id")
                    AND NOT EXISTS(SELECT 1 FROM central_bank_staff_nominations n WHERE n."PartnerId"={partner} AND n."UserId"=u."Id" AND n."CancelledAtUtc" IS NULL)
                    ORDER BY p."StaffDisplayName",p."Id" LIMIT 100
                    """
                : (FormattableString)$"""
                    SELECT p."Id",p."StaffDisplayName" AS "DisplayName",right(p."ExpectedMobile",4) AS "MobileSuffix"
                    FROM central_account_provisioning p JOIN users u ON u."OidcSubject"=p."Subject"::text
                    WHERE p."Category"='organization-staff' AND p."OrganizationId"={partner} AND p."BankId" IS NULL AND p."BrokerageId" IS NULL
                    AND p."State"='created' AND p."ActivationState"='activated' AND u."Id"<>{delegated.UserId}
                    AND NOT EXISTS(SELECT 1 FROM central_account_provisioning x WHERE x."Subject"=p."Subject" AND x."Id"<>p."Id")
                    AND NOT EXISTS(SELECT 1 FROM central_organization_staff_nominations n WHERE n."PartnerId"={partner} AND n."UserId"=u."Id" AND n."CancelledAtUtc" IS NULL)
                    ORDER BY p."StaffDisplayName",p."Id" LIMIT 100
                    """;
            candidates=(await db.Database.SqlQuery<ScopedStaffCandidate>(query).ToListAsync(ct))
                .Where(c=>SafeDisplayName(c.DisplayName) is not null&&c.MobileSuffix.Length==4&&c.MobileSuffix.All(char.IsAsciiDigit))
                .GroupBy(c=>(c.DisplayName,c.MobileSuffix)).Where(g=>g.Count()==1).Select(g=>g.Single()).Take(25).ToList();
        }
        // Ready candidates are exact admitted and activated, bound accounts. No
        // raw user ID, full mobile, username, or role is projected for discovery.
        return new(partner,list,nominate,cancel,rows.Take(size).ToArray(),page,size,rows.Count>size,candidates.Count>0,canPrepare,candidates);
    }

    private static string? SafeDisplayName(string? value)
    {
        var clean = value?.Trim();
        if (string.IsNullOrEmpty(clean) || clean.Length > 120 ||
            !System.Text.RegularExpressions.Regex.IsMatch(clean, @"^\p{L}[\p{L}\p{M} .‌'-]{1,119}$") ||
            Guid.TryParse(clean, out _) || System.Text.RegularExpressions.Regex.IsMatch(clean, @"\b(?:[a-fA-F0-9]{32}|[a-fA-F0-9]{64})\b")) return null;
        return clean;
    }

    private Task<bool> HasPositiveStaffScopeAsync(CentralPartnerKind kind, Guid partner, Guid target, CancellationToken ct) =>
        db.Database.SqlQuery<bool>(kind switch
        {
            CentralPartnerKind.Bank => $"""SELECT EXISTS (SELECT 1 FROM central_account_provisioning p JOIN users u ON p."Subject"::text = u."OidcSubject" WHERE u."Id" = {target} AND p."Category" = 'bank-staff' AND p."State" = 'created' AND p."ActivationState" = 'activated' AND p."BankId" = {partner} AND p."OrganizationId" IS NULL AND p."BrokerageId" IS NULL) AS "Value" """,
            CentralPartnerKind.Organization => $"""SELECT EXISTS (SELECT 1 FROM central_account_provisioning p JOIN users u ON p."Subject"::text = u."OidcSubject" WHERE u."Id" = {target} AND p."Category" = 'organization-staff' AND p."State" = 'created' AND p."ActivationState" = 'activated' AND p."OrganizationId" = {partner} AND p."BankId" IS NULL AND p."BrokerageId" IS NULL) AS "Value" """,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        }).SingleAsync(ct);

    public async Task<StaffNominationResult> NominateAsync(CentralPartnerKind kind, Guid partner, Guid id, Guid target,
        Guid actor, DateTimeOffset now, CancellationToken ct, StaffDelegationActor? delegated = null, Guid? candidateProvisioningId=null,bool provisioningEnabled=false)
    {
        if (target == actor) return new(StaffNominationOutcome.Conflict);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockAsync(kind, partner, ct) == Guid.Empty) return new(StaffNominationOutcome.NotFound);
        if (delegated is not null && (delegated.UserId != actor ||
            !await EfPartnerStaffDelegations.AllowsAsync(db, kind, partner, delegated, StaffCapability.Nominate, ct)))
            return new(StaffNominationOutcome.NotFound);
        var category=kind==CentralPartnerKind.Bank?"bank-staff":"organization-staff";
        if(delegated is not null){
            if(!provisioningEnabled||!await new EfCentralAccountProvisioning(db).AllowsStaffProvisioningAsync(category,partner,delegated,delegated.VerifiedMobile,ct))return new(StaffNominationOutcome.Conflict);
            if(candidateProvisioningId is {} candidate){
                var ready=await new EfCentralAccountProvisioning(db).ReadAsync(candidate,ct);
                if(ready is null||ready.Category!=category||ready.State!="created"||ready.ActivationState!="activated"||ready.Subject is not {} subject||
                   (kind==CentralPartnerKind.Bank?ready.BankId!=partner||ready.OrganizationId is not null:ready.OrganizationId!=partner||ready.BankId is not null)||ready.BrokerageId is not null)return new(StaffNominationOutcome.Conflict);
                target=await db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM users WHERE "OidcSubject"={subject.ToString("D")}""").SingleOrDefaultAsync(ct);
            }
            if(target==Guid.Empty||target==actor||!await HasPositiveStaffScopeAsync(kind,partner,target,ct))return new(StaffNominationOutcome.Conflict);
        }
        var prior = await FindAsync(kind, id, ct);
        if (prior is not null)
            return prior.PartnerId == partner && prior.UserId == target && prior.CancelledAtUtc is null
                ? new(StaffNominationOutcome.Existing, prior) : new(StaffNominationOutcome.Conflict);
        if (!await db.Database.SqlQuery<bool>(
            $"""SELECT EXISTS (SELECT 1 FROM users WHERE "Id" = {target} AND length(trim("OidcSubject")) > 0) AS "Value" """).SingleAsync(ct))
            return new(StaffNominationOutcome.NotFound);
        if (!await EfCentralAccountProvisioning.MatchesAppointmentScopeAsync(db, target, category, partner, ct))
            return new(StaffNominationOutcome.Conflict);
        if (await CurrentAsync(kind, partner, target, ct) is not null) return new(StaffNominationOutcome.Conflict);
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync(kind switch
        {
            CentralPartnerKind.Bank => $"""INSERT INTO central_bank_staff_nominations ("Id", "PartnerId", "UserId", "NominatedBy", "NominatedAtUtc") VALUES ({id}, {partner}, {target}, {actor}, {now}) ON CONFLICT DO NOTHING""",
            CentralPartnerKind.Organization => $"""INSERT INTO central_organization_staff_nominations ("Id", "PartnerId", "UserId", "NominatedBy", "NominatedAtUtc") VALUES ({id}, {partner}, {target}, {actor}, {now}) ON CONFLICT DO NOTHING""",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        }, ct);
        if (inserted != 1) return new(StaffNominationOutcome.Conflict);
        Audit(kind, id, partner, target, actor, "staff_nominated", now);
        await db.SaveChangesAsync(ct);
        var entry = await FindAsync(kind, id, ct);
        await tx.CommitAsync(ct);
        return new(StaffNominationOutcome.Created, entry);
    }

    public async Task<StaffNominationResult> CancelAsync(CentralPartnerKind kind, Guid partner, Guid id, Guid actor,
        DateTimeOffset now, CancellationToken ct, StaffDelegationActor? delegated = null)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockAsync(kind, partner, ct) == Guid.Empty) return new(StaffNominationOutcome.NotFound);
        if (delegated is not null && (delegated.UserId != actor ||
            !await EfPartnerStaffDelegations.AllowsAsync(db, kind, partner, delegated, StaffCapability.Cancel, ct)))
            return new(StaffNominationOutcome.NotFound);
        var prior = await FindAsync(kind, id, ct);
        if (prior is null || prior.PartnerId != partner || (delegated is not null && prior.UserId == actor)) return new(StaffNominationOutcome.NotFound);
        if (prior.CancelledAtUtc is not null) return new(StaffNominationOutcome.Existing, prior);
        await db.Database.ExecuteSqlInterpolatedAsync(kind switch
        {
            CentralPartnerKind.Bank => $"""UPDATE central_bank_staff_nominations SET "CancelledBy" = {actor}, "CancelledAtUtc" = {now} WHERE "Id" = {id} AND "PartnerId" = {partner} AND "CancelledAtUtc" IS NULL""",
            CentralPartnerKind.Organization => $"""UPDATE central_organization_staff_nominations SET "CancelledBy" = {actor}, "CancelledAtUtc" = {now} WHERE "Id" = {id} AND "PartnerId" = {partner} AND "CancelledAtUtc" IS NULL""",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        }, ct);
        Audit(kind, id, partner, prior.UserId, actor, "staff_nomination_cancelled", now);
        await db.SaveChangesAsync(ct);
        var entry = await FindAsync(kind, id, ct);
        await tx.CommitAsync(ct);
        return new(StaffNominationOutcome.Existing, entry);
    }

    private void Audit(CentralPartnerKind kind, Guid id, Guid partner, Guid target, Guid actor, string action, DateTimeOffset now) =>
        db.AuditEvents.Add(new AuditEventRow
        {
            Id = Guid.NewGuid(), AggregateType = kind == CentralPartnerKind.Bank ? "BankStaffNomination" : "OrganizationStaffNomination",
            AggregateId = id, ActorId = $"user:{actor:D}", Action = action,
            Reason = $"partner:{partner:D};target:{target:D}", OccurredAtUtc = now
        });
}
