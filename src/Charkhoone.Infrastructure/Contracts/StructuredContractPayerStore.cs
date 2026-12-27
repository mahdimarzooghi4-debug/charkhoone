using Charkhoone.Application.Contracts;
using Charkhoone.Domain.Finance;
using Charkhoone.Infrastructure.Partners;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Contracts;

/// <summary>Exact immutable selection and contractual collection basis only; never payment instructions or authority.</summary>
public static class StructuredContractPayerStore
{
    public sealed class SelectionRow
    {
        public Guid ApplicationId { get; set; }
        public Guid ApplicantUserId { get; set; }
        public Guid PlanVersionId { get; set; }
        public Guid PlanId { get; set; }
        public string PlanVersion { get; set; } = "";
        public Guid BankPartnerId { get; set; }
        public string BankId { get; set; } = "";
        public Guid BrokerageId { get; set; }
        public Guid RelationshipId { get; set; }
        public string Scope { get; set; } = "";
        public Guid? ConsentId { get; set; }
        public Guid? OrganizationId { get; set; }
        public Guid? AcceptanceId { get; set; }
        public int OrganizationShareBps { get; set; }
        public int TenantShareBps { get; set; }
        public string StructuredDetailsJson { get; set; } = "";
        public int TermMonths { get; set; }
    }

    // Only the already accepted canonical relationship/consent is used;
    // later revocations cannot rewrite accepted contractual identity.
    public static async Task<StructuredPropertyContractSelection?> ReadSelectionAsync(
        CharkhooneDbContext db,Guid applicationId,CancellationToken ct)
    {
        var row=await db.Database.SqlQuery<SelectionRow>($"""
            SELECT a."Id" AS "ApplicationId",a."ApplicantUserId",p."Id" AS "PlanVersionId",p."PlanId",p."Version" AS "PlanVersion",
              b."BankPartnerId",p."BankId",b."BrokerageId",b."RelationshipId",p."Scope",
              s."Id" AS "ConsentId",s."OrganizationId",s."AcceptanceId",
              coalesce(s."OrganizationShareBps",0) AS "OrganizationShareBps",
              coalesce(s."TenantShareBps",10000) AS "TenantShareBps",p."StructuredDetailsJson",p."TermMonths"
            FROM public.credit_applications a
            JOIN public.bank_loan_plan_versions p ON p."PlanId"=a."BankLoanPlanId" AND p."Version"=a."BankLoanPlanVersion"
            JOIN public.credit_application_brokerage_bindings b ON b."ApplicationId"=a."Id" AND b."PlanVersionId"=p."Id"
            JOIN public.bank_loan_plan_brokerage_bindings pb ON pb."PlanVersionId"=p."Id" AND pb."RelationshipId"=b."RelationshipId"
                AND pb."BankPartnerId"=b."BankPartnerId" AND pb."BrokerageId"=b."BrokerageId"
            JOIN public.central_bank_directory d ON d."Id"=b."BankPartnerId" AND d."BankId"=p."BankId"
            LEFT JOIN public.organization_case_plan_consents s ON s."ApplicationId"=a."Id" AND s."ApplicantUserId"=a."ApplicantUserId"
                AND s."PlanVersionId"=p."Id" AND s."WithdrawnAtUtc" IS NULL AND s."BoundAtUtc"=b."AcceptedAtUtc"
            WHERE a."Id"={applicationId} AND p."StructuredDetailsJson" IS NOT NULL AND p."TermMonths"=12
              AND ((p."Scope"='Organizational' AND s."Id" IS NOT NULL AND EXISTS(
                     SELECT 1 FROM public.organization_plan_acceptances x WHERE x."Id"=s."AcceptanceId" AND x."OrganizationId"=s."OrganizationId"
                        AND x."PlanVersionId"=p."Id" AND x."OrganizationShareBps"=s."OrganizationShareBps")
                    AND EXISTS(SELECT 1 FROM public.bank_loan_plan_organizations o WHERE o."PlanVersionId"=p."Id" AND o."OrganizationId"=s."OrganizationId"))
                OR (p."Scope"='Public' AND s."Id" IS NULL AND NOT EXISTS(
                    SELECT 1 FROM public.organization_case_plan_consents pending WHERE pending."ApplicationId"=a."Id" AND pending."WithdrawnAtUtc" IS NULL)))
            """).SingleOrDefaultAsync(ct);
        if(row is null)return null;
        var terms=BankPlanDraftDetails.Parse(row.StructuredDetailsJson);
        if(terms is null||terms.Scope!=row.Scope||terms.TermMonths!=row.TermMonths||terms.TermMonths!=12||
            (row.Scope=="Organizational"?(row.OrganizationId is not {} org||!terms.OrganizationIds.Contains(org)):terms.OrganizationIds.Length!=0))return null;
        var selected=new StructuredPropertyContractSelection(row.ApplicationId,row.ApplicantUserId,row.PlanVersionId,row.PlanId,row.PlanVersion,
            row.BankPartnerId,row.BankId,row.BrokerageId,row.RelationshipId,row.Scope,row.ConsentId,row.OrganizationId,row.AcceptanceId,
            row.OrganizationShareBps,row.TenantShareBps,terms.AnnualRatePercent,row.TermMonths);
        return StructuredContractPayerTermsPolicy.ValidSelection(selected)?selected:null;
    }

    public static async Task<bool> IsStructuredAsync(CharkhooneDbContext db,LeaseContractRow contract,CancellationToken ct)
        =>contract.BankLoanPlanId is {} plan&&await db.BankLoanPlanVersions.AsNoTracking().AnyAsync(
            p=>p.PlanId==plan&&p.Version==contract.BankLoanPlanVersion&&p.StructuredDetailsJson!=null,ct);

    public static async Task<StructuredPropertyContractSelection?> ReadSelectionForContractAsync(
        CharkhooneDbContext db,LeaseContractRow contract,CancellationToken ct)
    {
        if(contract.CreditApplicationId is not {} app)return null;
        var selected=await ReadSelectionAsync(db,app,ct);
        return selected is not null&&contract.TenantUserId==selected.ApplicantUserId&&contract.BankLoanPlanId==selected.PlanId&&
            contract.BankLoanPlanVersion==selected.PlanVersion?selected:null;
    }

    public static async Task InsertAsync(CharkhooneDbContext db,Guid contractId,StructuredContractPayerTermsSnapshot payer,
        string sourceReference,DateTimeOffset now,CancellationToken ct)
    {
        if(db.Database.CurrentTransaction is null)throw new InvalidOperationException("Structured payer terms require an existing contract terms transaction.");
        var s=payer.Selection;
        var count=await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO public.structured_contract_payer_terms
            ("ContractId","ApplicationId","ApplicantUserId","PlanVersionId","PlanId","PlanVersion","BankPartnerId","BankId","BrokerageId","RelationshipId",
             "Scope","ConsentId","OrganizationId","AcceptanceId","OrganizationShareBps","TenantShareBps","AnnualRatePercent","SourceReference","PayerTermsReference","EvidenceProvider","CapturedAtUtc")
            VALUES({contractId},{s.ApplicationId},{s.ApplicantUserId},{s.PlanVersionId},{s.PlanId},{s.PlanVersion},{s.BankPartnerId},{s.BankId},{s.BrokerageId},{s.RelationshipId},
             {s.Scope},{s.ConsentId},{s.OrganizationId},{s.AcceptanceId},{s.OrganizationShareBps},{s.TenantShareBps},{s.AnnualRatePercent},{sourceReference},{payer.PayerTermsReference},{payer.EvidenceProvider},{now})
            """,ct);
        if(count!=1)throw new InvalidOperationException("Structured payer terms insert failed.");
        foreach(var m in payer.Months)
        {
            count=await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO public.structured_contract_payer_months
                  ("ContractId","ContractMonthNumber","DueAtUtc","TenantMonthlyPaymentRial","OrganizationPaymentRial","TenantPaymentRial","OrganizationShareBps")
                VALUES({contractId},{m.ContractMonthNumber},{m.DueAtUtc},{m.TenantMonthlyPaymentRial},{m.OrganizationPaymentRial},{m.TenantPaymentRial},{s.OrganizationShareBps})
                """,ct);
            if(count!=1)throw new InvalidOperationException("Structured payer month insert failed.");
        }
    }

    public sealed class HeaderRow
    {
        public Guid ApplicationId { get; set; }
        public Guid ApplicantUserId { get; set; }
        public Guid PlanVersionId { get; set; }
        public Guid PlanId { get; set; }
        public string PlanVersion { get; set; } = "";
        public Guid BankPartnerId { get; set; }
        public string BankId { get; set; } = "";
        public Guid BrokerageId { get; set; }
        public Guid RelationshipId { get; set; }
        public string Scope { get; set; } = "";
        public Guid? ConsentId { get; set; }
        public Guid? OrganizationId { get; set; }
        public Guid? AcceptanceId { get; set; }
        public int OrganizationShareBps { get; set; }
        public int TenantShareBps { get; set; }
        public string AnnualRatePercent { get; set; } = "";
        public string SourceReference { get; set; } = "";
        public string PayerTermsReference { get; set; } = "";
        public string EvidenceProvider { get; set; } = "";
        public DateTimeOffset CapturedAtUtc { get; set; }
    }
    public sealed class MonthRow
    {
        public int ContractMonthNumber { get; set; }
        public DateTimeOffset DueAtUtc { get; set; }
        public decimal TenantMonthlyPaymentRial { get; set; }
        public decimal OrganizationPaymentRial { get; set; }
        public decimal TenantPaymentRial { get; set; }
        public int OrganizationShareBps { get; set; }
    }

    public static async Task<StructuredContractPayerTermsSnapshot?> ReadAsync(CharkhooneDbContext db,
        LeaseContractRow contract,string sourceReference,DateTimeOffset capturedAtUtc,
        IReadOnlyList<LeaseContractScheduleMonthSnapshot> schedule,CancellationToken ct)
    {
        var expected=await ReadSelectionForContractAsync(db,contract,ct);
        if(expected is null)return null;
        var h=await db.Database.SqlQuery<HeaderRow>($"""
            SELECT "ApplicationId","ApplicantUserId","PlanVersionId","PlanId","PlanVersion","BankPartnerId","BankId","BrokerageId","RelationshipId",
              "Scope","ConsentId","OrganizationId","AcceptanceId","OrganizationShareBps","TenantShareBps","AnnualRatePercent",
              "SourceReference","PayerTermsReference","EvidenceProvider","CapturedAtUtc"
            FROM public.structured_contract_payer_terms WHERE "ContractId"={contract.Id}
            """).SingleOrDefaultAsync(ct);
        if(h is null||h.SourceReference!=sourceReference||h.CapturedAtUtc!=capturedAtUtc)return null;
        var actual=new StructuredPropertyContractSelection(h.ApplicationId,h.ApplicantUserId,h.PlanVersionId,h.PlanId,h.PlanVersion,h.BankPartnerId,
            h.BankId,h.BrokerageId,h.RelationshipId,h.Scope,h.ConsentId,h.OrganizationId,h.AcceptanceId,h.OrganizationShareBps,h.TenantShareBps,h.AnnualRatePercent,12);
        if(actual!=expected)return null;
        var rows=await db.Database.SqlQuery<MonthRow>($"""
            SELECT "ContractMonthNumber","DueAtUtc","TenantMonthlyPaymentRial","OrganizationPaymentRial","TenantPaymentRial","OrganizationShareBps"
            FROM public.structured_contract_payer_months WHERE "ContractId"={contract.Id} ORDER BY "ContractMonthNumber"
            """).ToListAsync(ct);
        var recomputed=StructuredContractPayerTermsPolicy.Capture(new(actual,h.PayerTermsReference,h.EvidenceProvider,
            rows.Select(m=>new StructuredTenantMonthlyPaymentInput(m.ContractMonthNumber,m.DueAtUtc,m.TenantMonthlyPaymentRial)).ToArray()),
            schedule.Select(m=>new LeaseContractScheduleMonthInput(m.ContractMonthNumber,m.DueAtUtc,m.OwnerPaymentRial,m.BankInterestRial)).ToArray());
        if(recomputed is null||rows.Any(m=>m.OrganizationShareBps!=actual.OrganizationShareBps)||
            !rows.Select(m=>new StructuredContractPayerMonthSnapshot(m.ContractMonthNumber,m.DueAtUtc,m.TenantMonthlyPaymentRial,m.OrganizationPaymentRial,m.TenantPaymentRial))
                .SequenceEqual(recomputed.Months))return null;
        return recomputed;
    }
}
