using Charkhoone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Payments;

// Payment-backed status is derived from immutable purchase and ledger artifacts.
// No independent mutable "active" flag can diverge from confirmed payment or refund.
public sealed class EfMembershipReadService(CharkhooneDbContext db)
{
    public sealed class PublishedPlan
    {
        public Guid Id {get;set;}
        public int Revision {get;set;}
        public string Name {get;set;}="";
        public int Uses {get;set;}
        public string CapRial {get;set;}="";
        public string FeeRial {get;set;}="";
    }

    public sealed class PurchaseStatus
    {
        public Guid Id {get;set;}
        public Guid PlanId {get;set;}
        public int PlanRevision {get;set;}
        public string Name {get;set;}="";
        public int Uses {get;set;}
        public string CapRial {get;set;}="";
        public string FeeRial {get;set;}="";
        public DateTimeOffset CapturedAtUtc {get;set;}
        public int UsedCount {get;set;}
        public int RemainingUses {get;set;}
        public string Status {get;set;}="";
        public DateTimeOffset? PaidAtUtc {get;set;}
    }

    public Task<List<PublishedPlan>> PublishedAsync(int page,CancellationToken ct)=>
        db.Database.SqlQuery<PublishedPlan>($"""
            SELECT "Id","Revision","Name","Uses","CapRial"::text AS "CapRial","FeeRial"::text AS "FeeRial"
            FROM membership_plan_catalog WHERE "Status"='Published'
            ORDER BY "Name","Id" LIMIT 26 OFFSET {(page-1)*25}
            """).ToListAsync(ct);

    public Task<List<PurchaseStatus>> PurchasesAsync(Guid tenantId,int page,CancellationToken ct)=>
        db.Database.SqlQuery<PurchaseStatus>($"""
            SELECT p."Id",p."PlanId",p."PlanRevision",p."Name",p."Uses",
                p."CapRial"::text AS "CapRial",p."FeeRial"::text AS "FeeRial",p."CapturedAtUtc",
                CASE WHEN paid."Id" IS NULL AND p."FeeRial"=0 THEN 'RequiresActivation'
                     WHEN paid."Id" IS NULL THEN 'AwaitingPayment'
                     WHEN EXISTS (SELECT 1 FROM journal_entries r WHERE r."ReversalOfJournalEntryId"=paid."Id")
                       THEN 'Refunded'
                     ELSE 'Active' END AS "Status",
                stats.used AS "UsedCount",
                CASE WHEN paid."Id" IS NULL OR EXISTS (SELECT 1 FROM journal_entries r WHERE r."ReversalOfJournalEntryId"=paid."Id") THEN 0
                     ELSE greatest(0,p."Uses"-stats.used) END AS "RemainingUses",
                paid."PostedAtUtc" AS "PaidAtUtc"
            FROM membership_purchase_snapshots p
            LEFT JOIN LATERAL (
                SELECT j."Id",j."PostedAtUtc" FROM journal_entries j
                WHERE j."ReferenceType"='MembershipRevenueReceipt' AND j."ReferenceId"=p."Id"
                  AND j."ReversalOfJournalEntryId" IS NULL AND p."FeeRial">0
                  AND EXISTS (SELECT 1 FROM journal_lines l JOIN ledger_accounts a ON a."Id"=l."LedgerAccountId"
                    WHERE l."JournalEntryId"=j."Id" AND a."Code"='platform-revenue-membership' AND a."Currency"='IRR'
                      AND l."DebitRial"=0 AND l."CreditRial"=p."FeeRial")
                  AND EXISTS (SELECT 1 FROM journal_lines l JOIN ledger_accounts a ON a."Id"=l."LedgerAccountId"
                    WHERE l."JournalEntryId"=j."Id" AND a."Code"='platform-revenue-receipts-clearing' AND a."Currency"='IRR'
                      AND l."DebitRial"=p."FeeRial" AND l."CreditRial"=0)
                  AND (SELECT count(*) FROM journal_lines l WHERE l."JournalEntryId"=j."Id")=2
            ) paid ON true
            CROSS JOIN LATERAL (SELECT count(*)::int AS used FROM membership_usages u WHERE u."PurchaseId"=p."Id") stats
            WHERE p."TenantUserId"={tenantId}
            ORDER BY p."CapturedAtUtc" DESC,p."Id" LIMIT 26 OFFSET {(page-1)*25}
            """).ToListAsync(ct);
}
