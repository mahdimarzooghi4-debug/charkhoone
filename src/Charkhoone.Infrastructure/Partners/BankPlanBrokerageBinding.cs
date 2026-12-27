using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Partners;

public sealed class BankPlanBrokerageChoice
{
    public Guid RelationshipId {get;set;}
    public Guid BrokerageId {get;set;}
    public string Name {get;set;}="";
}

public sealed class BankPlanBrokerageAdminChoice
{
    public Guid RelationshipId {get;set;}
    public Guid BrokerageId {get;set;}
    public string Name {get;set;}="";
    public bool BrokerageActive {get;set;}
}

public sealed class BankPlanBrokerageDestination
{
    public Guid PlanVersionId {get;set;}
    public Guid RelationshipId {get;set;}
    public Guid BankPartnerId {get;set;}
    public Guid BrokerageId {get;set;}
}

public sealed class BankBrokerageRelationship
{
    public Guid Id {get;set;}
    public Guid BankPartnerId {get;set;}
    public Guid BrokerageId {get;set;}
    public DateTimeOffset? RevokedAtUtc {get;set;}
}

// This relationship authorizes naming an exact brokerage in a plan, never opening
// a financial account, approving a transfer or attesting to a provider credential.
public static class BankPlanBrokerageBinding
{
    private static Task<Guid> LockBank(CharkhooneDbContext db,Guid bank,CancellationToken ct)=>
        db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM central_bank_directory WHERE "Id"={bank} FOR UPDATE""").SingleOrDefaultAsync(ct);

    public static async Task<NominationOutcome> AuthorizeAsync(CharkhooneDbContext db,Guid bank,Guid relationship,Guid brokerage,Guid actor,DateTimeOffset now,CancellationToken ct)
    {
        if(bank==Guid.Empty||relationship==Guid.Empty||brokerage==Guid.Empty||actor==Guid.Empty)return NominationOutcome.Conflict;
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(await LockBank(db,bank,ct)==Guid.Empty)return NominationOutcome.NotFound;
        if(await db.Database.SqlQuery<Guid>($"""
            SELECT "Id" AS "Value" FROM brokerage_partners WHERE "Id"={brokerage} AND "IsActive" FOR SHARE
            """).SingleOrDefaultAsync(ct)==Guid.Empty)return NominationOutcome.NotFound;
        var existing=await db.Database.SqlQuery<BankBrokerageRelationship>($"""
            SELECT "Id","BankPartnerId","BrokerageId","RevokedAtUtc" FROM central_bank_brokerage_relationships WHERE "Id"={relationship}
            """).SingleOrDefaultAsync(ct);
        if(existing is not null)return existing.BankPartnerId==bank&&existing.BrokerageId==brokerage&&existing.RevokedAtUtc is null
            ?NominationOutcome.Existing:NominationOutcome.Conflict;
        var activeCount=await db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM central_bank_brokerage_relationships WHERE "BankPartnerId"={bank} AND "RevokedAtUtc" IS NULL
            """).SingleAsync(ct);
        if(activeCount>=500)return NominationOutcome.Conflict;
        var inserted=await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO central_bank_brokerage_relationships ("Id","BankPartnerId","BrokerageId","AuthorizedBy","AuthorizedAtUtc")
            SELECT {relationship},{bank},p."Id",{actor},{now} FROM brokerage_partners p WHERE p."Id"={brokerage} AND p."IsActive"
            ON CONFLICT DO NOTHING
            """,ct);
        if(inserted!=1)return NominationOutcome.Conflict;
        Audit(db,relationship,bank,brokerage,actor,"bank_plan_brokerage_relationship_authorized",now);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return NominationOutcome.Created;
    }

    public static async Task<NominationOutcome> RevokeAsync(CharkhooneDbContext db,Guid bank,Guid relationship,Guid actor,DateTimeOffset now,CancellationToken ct)
    {
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(await LockBank(db,bank,ct)==Guid.Empty)return NominationOutcome.NotFound;
        var existing=await db.Database.SqlQuery<BankBrokerageRelationship>($"""
            SELECT "Id","BankPartnerId","BrokerageId","RevokedAtUtc" FROM central_bank_brokerage_relationships WHERE "Id"={relationship} AND "BankPartnerId"={bank}
            """).SingleOrDefaultAsync(ct);
        if(existing is null)return NominationOutcome.NotFound;
        if(existing.RevokedAtUtc is not null)return NominationOutcome.Existing;
        var updated=await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE central_bank_brokerage_relationships SET "RevokedBy"={actor},"RevokedAtUtc"={now} WHERE "Id"={relationship}
              AND "BankPartnerId"={bank} AND "RevokedAtUtc" IS NULL
            """,ct);
        if(updated!=1)return NominationOutcome.Conflict;
        Audit(db,relationship,bank,existing.BrokerageId,actor,"bank_plan_brokerage_relationship_revoked",now);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return NominationOutcome.Existing;
    }

    public static async Task<IReadOnlyList<BankPlanBrokerageChoice>> ChoicesAsync(CharkhooneDbContext db,Guid bank,CancellationToken ct)=>
        await db.Database.SqlQuery<BankPlanBrokerageChoice>($"""
            SELECT r."Id" AS "RelationshipId",r."BrokerageId",p."Name" FROM central_bank_brokerage_relationships r
            JOIN brokerage_partners p ON p."Id"=r."BrokerageId" AND p."IsActive"
            WHERE r."BankPartnerId"={bank} AND r."RevokedAtUtc" IS NULL ORDER BY p."Name",p."Id" LIMIT 500
            """).ToListAsync(ct);
    public static async Task<IReadOnlyList<BankPlanBrokerageAdminChoice>> AdminChoicesAsync(CharkhooneDbContext db,Guid bank,CancellationToken ct)=>
        await db.Database.SqlQuery<BankPlanBrokerageAdminChoice>($"""
            SELECT r."Id" AS "RelationshipId",r."BrokerageId",p."Name",p."IsActive" AS "BrokerageActive"
            FROM central_bank_brokerage_relationships r JOIN brokerage_partners p ON p."Id"=r."BrokerageId"
            WHERE r."BankPartnerId"={bank} AND r."RevokedAtUtc" IS NULL ORDER BY p."Name",p."Id" LIMIT 500
            """).ToListAsync(ct);
    internal static async Task<bool> IsEligibleAsync(CharkhooneDbContext db,Guid bank,Guid relationship,CancellationToken ct)=>
        await db.Database.SqlQuery<Guid>($"""
            SELECT p."Id" AS "Value" FROM central_bank_brokerage_relationships r
            JOIN brokerage_partners p ON p."Id"=r."BrokerageId" AND p."IsActive"
            WHERE r."BankPartnerId"={bank} AND r."Id"={relationship} AND r."RevokedAtUtc" IS NULL FOR SHARE OF p
            """).SingleOrDefaultAsync(ct)!=Guid.Empty;

    internal static Task<BankPlanBrokerageDestination?> ReadPublishedAsync(CharkhooneDbContext db,Guid version,CancellationToken ct)=>
        db.Database.SqlQuery<BankPlanBrokerageDestination>($"""
            SELECT "PlanVersionId","RelationshipId","BankPartnerId","BrokerageId"
            FROM bank_loan_plan_brokerage_bindings WHERE "PlanVersionId"={version}
            """).SingleOrDefaultAsync(ct);

    // Caller owns the bank lock and the exact plan publication transaction; this
    // final insert rechecks the bank, active relationship and current brokerage.
    internal static async Task<bool> PublishAsync(CharkhooneDbContext db,Guid planVersion,Guid bank,Guid relationship,DateTimeOffset now,CancellationToken ct)
    {
        var count=await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO bank_loan_plan_brokerage_bindings ("PlanVersionId","RelationshipId","BankPartnerId","BrokerageId","BoundAtUtc")
            SELECT v."Id",r."Id",r."BankPartnerId",r."BrokerageId",{now}
            FROM bank_loan_plan_versions v JOIN central_bank_directory d ON d."BankId"=v."BankId"
            JOIN central_bank_brokerage_relationships r ON r."BankPartnerId"=d."Id"
            JOIN brokerage_partners p ON p."Id"=r."BrokerageId" AND p."IsActive"
            WHERE v."Id"={planVersion} AND d."Id"={bank} AND r."Id"={relationship}
              AND v."Status"='Published' AND r."RevokedAtUtc" IS NULL
            """,ct);
        return count==1;
    }

    // Only the existing applicant-owned selection transaction can capture a
    // binding, never a later payment request. Legacy plans stay readable and no
    // account is backfilled. A revoked relationship does not permit new selection.
    public static async Task<bool> CaptureSelectionAsync(CharkhooneDbContext db,Guid application,Guid planVersion,DateTimeOffset now,CancellationToken ct)
    {
        var published=await ReadPublishedAsync(db,planVersion,ct);
        if(published is null)return true;
        if(await LockBank(db,published.BankPartnerId,ct)==Guid.Empty||
            !await IsEligibleAsync(db,published.BankPartnerId,published.RelationshipId,ct))return false;
        var count=await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO credit_application_brokerage_bindings ("ApplicationId","PlanVersionId","RelationshipId","BankPartnerId","BrokerageId","AcceptedAtUtc")
            SELECT a."Id",v."Id",b."RelationshipId",b."BankPartnerId",b."BrokerageId",{now}
            FROM credit_applications a
            JOIN bank_loan_plan_versions v ON v."PlanId"=a."BankLoanPlanId" AND v."Version"=a."BankLoanPlanVersion"
            JOIN bank_loan_plan_brokerage_bindings b ON b."PlanVersionId"=v."Id"
            JOIN central_bank_directory d ON d."Id"=b."BankPartnerId" AND d."BankId"=v."BankId"
            JOIN central_bank_brokerage_relationships r ON r."Id"=b."RelationshipId" AND r."RevokedAtUtc" IS NULL
            JOIN brokerage_partners p ON p."Id"=b."BrokerageId" AND p."IsActive"
            WHERE a."Id"={application} AND v."Id"={planVersion} AND v."Status"='Published'
            ON CONFLICT DO NOTHING
            """,ct);
        return count==1;
    }

    public static async Task<bool> MatchesAcceptedSelectionAsync(CharkhooneDbContext db,Guid application,Guid planVersion,CancellationToken ct)
    {
        if(await ReadPublishedAsync(db,planVersion,ct) is null)return true;
        return await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM credit_application_brokerage_bindings b
            WHERE b."ApplicationId"={application} AND b."PlanVersionId"={planVersion}) AS "Value"
            """).SingleAsync(ct);
    }

    // Historical identity, anchored to application's immutable choice and exact
    // contract version. A missing/mismatched binding cannot infer by bank name.
    public static Task<BankPlanBrokerageDestination?> ReadForContractAsync(CharkhooneDbContext db,Guid contract,CancellationToken ct)=>
        db.Database.SqlQuery<BankPlanBrokerageDestination>($"""
            SELECT b."PlanVersionId",b."RelationshipId",b."BankPartnerId",b."BrokerageId"
            FROM lease_contracts c JOIN credit_applications a ON a."Id"=c."CreditApplicationId" AND a."ApplicantUserId"=c."TenantUserId"
            JOIN credit_application_brokerage_bindings b ON b."ApplicationId"=a."Id"
            JOIN bank_loan_plan_versions v ON v."Id"=b."PlanVersionId" AND v."PlanId"=a."BankLoanPlanId" AND v."Version"=a."BankLoanPlanVersion"
                AND v."PlanId"=c."BankLoanPlanId" AND v."Version"=c."BankLoanPlanVersion"
            JOIN central_bank_directory d ON d."Id"=b."BankPartnerId" AND d."BankId"=v."BankId"
            WHERE c."Id"={contract}
            """).SingleOrDefaultAsync(ct);

    // A transfer authority must also verify current relationship, exact existing
    // allocation and independently verified settlement account/provider reference.
    // This method asserts only destination membership; never authorizes payment.
    public static Task<BankPlanBrokerageDestination?> ReadForFundingAsync(CharkhooneDbContext db,Guid contract,Guid allocation,CancellationToken ct)=>
        db.Database.SqlQuery<BankPlanBrokerageDestination>($"""
            SELECT b."PlanVersionId",b."RelationshipId",b."BankPartnerId",b."BrokerageId"
            FROM lease_contracts c JOIN credit_applications a ON a."Id"=c."CreditApplicationId" AND a."ApplicantUserId"=c."TenantUserId"
            JOIN credit_application_brokerage_bindings b ON b."ApplicationId"=a."Id"
            JOIN bank_loan_plan_versions v ON v."Id"=b."PlanVersionId" AND v."PlanId"=a."BankLoanPlanId" AND v."Version"=a."BankLoanPlanVersion"
                AND v."PlanId"=c."BankLoanPlanId" AND v."Version"=c."BankLoanPlanVersion"
            JOIN central_bank_directory d ON d."Id"=b."BankPartnerId" AND d."BankId"=v."BankId"
            JOIN funding_allocations f ON f."Id"={allocation} AND f."ContractId"=c."Id" AND f."CreditApplicationId"=a."Id"
                AND f."BankLoanPlanId"=v."PlanId" AND f."BankLoanPlanVersion"=v."Version" AND f."BankId"=v."BankId"
            JOIN central_bank_brokerage_relationships r ON r."Id"=b."RelationshipId" AND r."RevokedAtUtc" IS NULL
            JOIN brokerage_partners p ON p."Id"=b."BrokerageId" AND p."IsActive"
            WHERE c."Id"={contract}
            """).SingleOrDefaultAsync(ct);

    private static void Audit(CharkhooneDbContext db,Guid relationship,Guid bank,Guid brokerage,Guid actor,string action,DateTimeOffset now)=>
        db.AuditEvents.Add(new AuditEventRow {Id=Guid.NewGuid(),AggregateId=relationship,AggregateType="BankPlanBrokerageRelationship",
            ActorId=$"user:{actor:D}",Action=action,Reason=$"bank:{bank:D};brokerage:{brokerage:D}",OccurredAtUtc=now});
}
