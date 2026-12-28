using Charkhoone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Partners;

// Only active acceptances of the exact published assigned version make a plan
// selectable. Caller supplies independently verified beneficiary organization IDs.
// No authorization, payment, posting, or agreement is inferred from this read.
public static class OrganizationPlanAcceptance
{
    public sealed class Active
    {
        public Guid Id { get; set; }
        public Guid OrganizationId { get; set; }
        public Guid PlanVersionId { get; set; }
        public int OrganizationShareBps { get; set; }
        public DateTimeOffset AcceptedAtUtc { get; set; }
    }

    public static async Task<IReadOnlyList<Active>> ReadActiveAsync(CharkhooneDbContext db, Guid planVersionId,
        Guid[] eligibleOrganizationIds, CancellationToken ct, bool lockForConsent=false,Guid? rosterId=null,Guid? exactAcceptanceId=null,bool memberOnly=false)
    {
        if(planVersionId==Guid.Empty||eligibleOrganizationIds.Length==0)return [];
        if(lockForConsent&&db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Consent acceptance lock requires an existing transaction.");
        // The lock on the acceptance row serializes revocation against an exact
        // consent snapshot in the caller's transaction. Already bound obligations
        // must read their captured acceptance ID/share, not current active state.
        if(lockForConsent)
            return await db.Database.SqlQuery<Active>($"""
                SELECT a."Id",a."OrganizationId",a."PlanVersionId",a."OrganizationShareBps",a."AcceptedAtUtc"
                FROM organization_plan_acceptances a
                JOIN bank_loan_plan_organizations o ON o."OrganizationId"=a."OrganizationId" AND o."PlanVersionId"=a."PlanVersionId"
                JOIN bank_loan_plan_versions p ON p."Id"=a."PlanVersionId"
                WHERE a."PlanVersionId"={planVersionId} AND a."OrganizationId"=ANY({eligibleOrganizationIds})
                  AND (NOT {exactAcceptanceId.HasValue} OR a."Id"={exactAcceptanceId.GetValueOrDefault()})
                  AND ((NOT {memberOnly} AND a."RosterId" IS NULL) OR ({rosterId.HasValue} AND a."RosterId"={rosterId.GetValueOrDefault()}))
                  AND a."RevokedAtUtc" IS NULL AND p."Status"='Published' AND NOT p."CatalogOnly" AND p."Scope"='Organizational' AND p."StructuredDetailsJson" IS NOT NULL
                ORDER BY a."OrganizationId" FOR SHARE OF a,p
                """).ToListAsync(ct);
        return await db.Database.SqlQuery<Active>($"""
            SELECT a."Id",a."OrganizationId",a."PlanVersionId",a."OrganizationShareBps",a."AcceptedAtUtc"
            FROM organization_plan_acceptances a
            JOIN bank_loan_plan_organizations o ON o."OrganizationId"=a."OrganizationId" AND o."PlanVersionId"=a."PlanVersionId"
            JOIN bank_loan_plan_versions p ON p."Id"=a."PlanVersionId"
            WHERE a."PlanVersionId"={planVersionId} AND a."OrganizationId"=ANY({eligibleOrganizationIds})
              AND (NOT {exactAcceptanceId.HasValue} OR a."Id"={exactAcceptanceId.GetValueOrDefault()})
                  AND ((NOT {memberOnly} AND a."RosterId" IS NULL) OR ({rosterId.HasValue} AND a."RosterId"={rosterId.GetValueOrDefault()}))
                  AND a."RevokedAtUtc" IS NULL AND p."Status"='Published' AND NOT p."CatalogOnly" AND p."Scope"='Organizational' AND p."StructuredDetailsJson" IS NOT NULL
            ORDER BY a."OrganizationId"
            """).ToListAsync(ct);
    }
}
