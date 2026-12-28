using System.Globalization;
using Charkhoone.Application.Contracts;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Domain.Finance;
using Charkhoone.Infrastructure.Contracts;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Charkhoone.Infrastructure.Partners;

/// <summary>Conditional public plan selection and exact later eligibility checks; never executes a payment.</summary>
public static class StructuredPublicPlanPolicy
{
    public static bool SelectionReady(IConfiguration? config,IExternalPropertyContractEvidenceAdapter? adapter)=>
        Enabled(config)&&adapter is IStructuredPropertyContractEvidenceAdapter&&TrustedProvider(adapter.Provider);
    public static bool TrustedProvider(string? provider)=>!string.IsNullOrWhiteSpace(provider)&&provider==provider.Trim()&&
        !new[]{"unavailable","unconfigured","development-mock"}.Contains(provider,StringComparer.OrdinalIgnoreCase);
    public static bool Enabled(IConfiguration? c)=>
        c is not null&&c.GetValue<bool>("BankPlanAuthoring:StructuredPublicationEnabled")&&
        c.GetValue<bool>("BankPlanAuthoring:BrokerageBindingEnabled")&&
        c.GetValue<bool>("BankPlanAuthoring:StructuredPublicSelectionEnabled")&&
        c.GetValue<bool>("StructuredPropertyContract:PublicRegistrationEnabled");
    // Public catalog selection remains public-only. Organizational underwriting
    // starts from the independent explicit organization canonical consent path.
    public static BankPlanDraftDetails? Terms(BankLoanPlanVersionRow? plan)
        => plan?.Scope==BankLoanPlanScope.Public ? UnderwritingTerms(plan) : null;

    public static bool UnderwritingEnabled(IConfiguration? c,BankLoanPlanVersionRow plan)=>
        plan.Scope==BankLoanPlanScope.Public ? Enabled(c) :
        plan.Scope==BankLoanPlanScope.Organizational&&c is not null&&
        c.GetValue<bool>("BankPlanAuthoring:StructuredPublicationEnabled")&&
        c.GetValue<bool>("BankPlanAuthoring:BrokerageBindingEnabled")&&
        c.GetValue<bool>("BankPlanAuthoring:StructuredOrganizationalUnderwritingEnabled")&&
        c.GetValue<bool>("OrganizationPlanAcceptance:CanonicalSelectionEnabled")&&
        c.GetValue<bool>("StructuredPropertyContract:OrganizationRegistrationEnabled");

    public static BankPlanDraftDetails? UnderwritingTerms(BankLoanPlanVersionRow? plan)
    {
        if(plan is null||plan.CatalogOnly||plan.Scope is not (BankLoanPlanScope.Public or BankLoanPlanScope.Organizational)||plan.TermMonths!=BankLoanPlanVersion.RequiredTermMonths)return null;
        var terms=BankPlanDraftDetails.Parse(plan.StructuredDetailsJson);
        return terms is not null&&terms.Scope==plan.Scope.ToString()&&terms.TermMonths==plan.TermMonths&&
            terms.CanonicalJson()==plan.StructuredDetailsJson?terms:null;
    }
    private static bool ActiveDate(BankPlanDraftDetails terms,DateTimeOffset now)
    {
        var today=DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now,TimeZoneInfo.FindSystemTimeZoneById("Asia/Tehran")).DateTime);
        return DateOnly.TryParseExact(terms.StartsOn,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var start)&&
            DateOnly.TryParseExact(terms.EndsOn,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var end)&&today>=start&&today<=end;
    }
    public sealed class LiveChoiceRow
    {
        public Guid PlanVersionId {get;set;}
        public Guid BankPartnerId {get;set;}
        public Guid RelationshipId {get;set;}
        public Guid BrokerageId {get;set;}
        public string BrokerageName {get;set;}="";
    }
    public static async Task<(BankLoanPlanVersionRow Plan,StructuredPublicPlanTerms Terms)?> ActiveChoiceAsync(
        CharkhooneDbContext db,Guid planVersionId,DateTimeOffset now,bool lockSelection,CancellationToken ct,TimeProvider? clock=null)
    {
        if(lockSelection)
        {
            if(db.Database.CurrentTransaction is null)return null;
            if(await db.Database.SqlQuery<Guid>($"""
                SELECT d."Id" AS "Value" FROM public.bank_loan_plan_brokerage_bindings b
                JOIN public.central_bank_directory d ON d."Id"=b."BankPartnerId"
                JOIN public.bank_loan_plan_versions p ON p."Id"=b."PlanVersionId" AND p."BankId"=d."BankId"
                WHERE p."Id"={planVersionId} FOR UPDATE OF d
                """).SingleOrDefaultAsync(ct)==Guid.Empty)return null;
        }
        var choice=await db.Database.SqlQuery<LiveChoiceRow>($"""
            SELECT b."PlanVersionId",b."BankPartnerId",b."RelationshipId",b."BrokerageId",p."Name" AS "BrokerageName"
            FROM public.bank_loan_plan_brokerage_bindings b
            JOIN public.bank_loan_plan_versions v ON v."Id"=b."PlanVersionId" AND v."Status"='Published'
            JOIN public.central_bank_directory d ON d."Id"=b."BankPartnerId" AND d."BankId"=v."BankId"
            JOIN public.central_bank_brokerage_relationships r ON r."Id"=b."RelationshipId"
                AND r."BankPartnerId"=b."BankPartnerId" AND r."BrokerageId"=b."BrokerageId" AND r."RevokedAtUtc" IS NULL
            JOIN public.brokerage_partners p ON p."Id"=b."BrokerageId" AND p."IsActive"
            WHERE b."PlanVersionId"={planVersionId}
            """).SingleOrDefaultAsync(ct);
        if(choice is null||string.IsNullOrWhiteSpace(choice.BrokerageName))return null;
        if(lockSelection&&!await BankPlanBrokerageBinding.IsEligibleAsync(db,choice.BankPartnerId,choice.RelationshipId,ct))return null;
        var plan=await db.BankLoanPlanVersions.AsNoTracking().SingleOrDefaultAsync(p=>p.Id==planVersionId,ct);
        var terms=Terms(plan);
        if(plan is null||terms is null||plan.Status!=BankLoanPlanStatus.Published)return null;
        if(lockSelection)
        {
            var current=(clock??TimeProvider.System).GetUtcNow();
            if(current<now)return null;
            now=current;
        }
        if(!ActiveDate(terms,now)||await db.BankLoanPlanVersions.CountAsync(p=>p.PlanId==plan.PlanId&&p.Status==BankLoanPlanStatus.Published,ct)!=1)return null;
        return (plan,new StructuredPublicPlanTerms(choice.BrokerageName,terms.AnnualRatePercent,terms.MinFinanceToman,
            terms.MaxFinanceToman,terms.TotalResourcesToman,terms.StartsOn,terms.EndsOn,terms.Grades));
    }
    public static decimal? CappedEligibilityRial(BankPlanDraftDetails terms,decimal trustedDepositRial,string verifiedGrade)
    {
        if(trustedDepositRial<=0||trustedDepositRial!=decimal.Truncate(trustedDepositRial))return null;
        try
        {
            var minimum=decimal.Parse(terms.MinFinanceToman,CultureInfo.InvariantCulture)*10m;
            var maximum=decimal.Parse(terms.MaxFinanceToman,CultureInfo.InvariantCulture)*10m;
            if(!terms.Grades.Contains(verifiedGrade,StringComparer.Ordinal))return null;
            var cap=Math.Min(maximum,CreditAllocationCalculator.CalculateMaximumLoan(trustedDepositRial,verifiedGrade));
            return cap>=minimum?cap:null;
        }
        catch(ArgumentException){return null;}catch(FormatException){return null;}catch(OverflowException){return null;}
    }
    public sealed record TrustedPublicTerms(BankPlanDraftDetails Plan,LeaseContractRow Contract,LeaseContractTermsRow ContractTerms,
        IReadOnlyList<LeaseContractScheduleMonthSnapshot> Schedule,StructuredContractPayerTermsSnapshot PayerTerms);
    public static async Task<TrustedPublicTerms?> ReadTrustedTermsAsync(CharkhooneDbContext db,BankLoanPlanVersionRow plan,
        LeaseContractRow contract,CancellationToken ct)
    {
        var details=UnderwritingTerms(plan);if(details is null)return null;
        var row=await db.LeaseContractTerms.AsNoTracking().SingleOrDefaultAsync(t=>t.ContractId==contract.Id,ct);
        if(row is null||row.Calendar!="Persian"||row.TermMonths!=12||
            row.FullDepositEquivalentRial<=0||row.FullDepositEquivalentRial!=decimal.Truncate(row.FullDepositEquivalentRial)||
            string.IsNullOrWhiteSpace(row.SourceReference)||string.IsNullOrWhiteSpace(row.OwnerBeneficiaryId)||string.IsNullOrWhiteSpace(row.BankBeneficiaryId))return null;
        try{if(row.FullDepositEquivalentRial!=FullDepositCalculator.Calculate(row.CashDepositRial,row.MonthlyRentRial))return null;}
        catch(ArgumentException){return null;}catch(OverflowException){return null;}
        var schedule=await db.LeaseContractScheduleMonths.AsNoTracking().Where(m=>m.ContractId==contract.Id)
            .OrderBy(m=>m.ContractMonthNumber).Select(m=>new LeaseContractScheduleMonthSnapshot(m.ContractMonthNumber,m.DueAtUtc,m.OwnerPaymentRial,m.BankInterestRial)).ToListAsync(ct);
        if(schedule.Count!=12||schedule.Any(m=>m.OwnerPaymentRial<0||m.BankInterestRial<0||
            m.OwnerPaymentRial!=decimal.Truncate(m.OwnerPaymentRial)||m.BankInterestRial!=decimal.Truncate(m.BankInterestRial)))return null;
        var payer=await StructuredContractPayerStore.ReadAsync(db,contract,row.SourceReference,row.CapturedAtUtc,schedule,ct);
        if(payer is null||!TrustedProvider(payer.EvidenceProvider)||payer.Selection.Scope!=details.Scope||payer.Selection.PlanVersionId!=plan.Id||
            payer.Selection.AnnualRatePercent!=details.AnnualRatePercent)return null;
        var selected=payer.Selection;
        if(selected.Scope=="Public")
        {
            if(selected.ConsentId is not null||selected.OrganizationId is not null||selected.AcceptanceId is not null||
                selected.OrganizationShareBps!=0||selected.TenantShareBps!=10000)return null;
        }
        else if(selected.ConsentId is null||selected.AcceptanceId is null||selected.OrganizationId is not {} org||
            !details.OrganizationIds.Contains(org)||selected.OrganizationShareBps<0||selected.TenantShareBps<0||
            selected.OrganizationShareBps+selected.TenantShareBps!=10000)return null;
        return new(details,contract,row,schedule,payer);
    }
    public static bool MatchesEligibility(TrustedPublicTerms terms,CreditEligibilityAssessmentRow eligibility)
    {
        if(eligibility.Status!="Valid"||!TrustedProvider(eligibility.Provider)||string.IsNullOrWhiteSpace(eligibility.ExternalReference)||
           string.IsNullOrWhiteSpace(eligibility.ExternalSubGrade)||eligibility.FullDepositEquivalentRial!=terms.ContractTerms.FullDepositEquivalentRial||
           eligibility.MaximumEligibleLoanRial is not >0)return false;
        try{return eligibility.LoanRatio==CreditGradePolicy.GetLoanRatio(eligibility.ExternalSubGrade)&&
            CappedEligibilityRial(terms.Plan,eligibility.FullDepositEquivalentRial,eligibility.ExternalSubGrade)==eligibility.MaximumEligibleLoanRial;}
        catch(ArgumentException){return false;}
    }
    public static async Task<bool> ValidApprovedAmountAsync(CharkhooneDbContext db,BankLoanPlanVersionRow plan,LeaseContractRow contract,
        CreditEligibilityAssessmentRow eligibility,decimal approved,CancellationToken ct)
    {
        if(db.Database.CurrentTransaction is null||approved<=0||decimal.Truncate(approved)!=approved)return false;
        // Hold bank lock before checking historical committed allocation capacity.
        if(await db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM public.central_bank_directory WHERE "BankId"={plan.BankId} FOR UPDATE""").SingleOrDefaultAsync(ct)==Guid.Empty)return false;
        var trusted=await ReadTrustedTermsAsync(db,plan,contract,ct);
        if(trusted is null||!MatchesEligibility(trusted,eligibility))return false;
        // Never assume an allocation has been released, including retired plan versions.
        var allocations=db.FundingAllocations.Where(a=>a.BankId==plan.BankId&&a.BankLoanPlanId==plan.PlanId);
        if(await allocations.AnyAsync(a=>a.BankApprovedLoanRial<=0,ct))return false;
        var used=await allocations.SumAsync(a=>a.BankApprovedLoanRial,ct);
        return ValidApprovedScheduleAndCapacity(trusted.Plan,eligibility.MaximumEligibleLoanRial!.Value,approved,used,
            trusted.Schedule.Select(m=>m.BankInterestRial).ToArray());
    }

    public static bool ValidApprovedScheduleAndCapacity(BankPlanDraftDetails terms,decimal eligibleCap,decimal approved,
        decimal historicalAllocatedRial,IReadOnlyList<decimal> monthlyInterest)
    {
        if(approved<=0||decimal.Truncate(approved)!=approved||historicalAllocatedRial<0||decimal.Truncate(historicalAllocatedRial)!=historicalAllocatedRial||
            monthlyInterest.Count!=12||terms.TermMonths!=12)return false;
        try {
            var min=decimal.Parse(terms.MinFinanceToman,CultureInfo.InvariantCulture)*10m;
            var max=decimal.Parse(terms.MaxFinanceToman,CultureInfo.InvariantCulture)*10m;
            var total=decimal.Parse(terms.TotalResourcesToman,CultureInfo.InvariantCulture)*10m;
            var rate=decimal.Parse(terms.AnnualRatePercent,CultureInfo.InvariantCulture);
            if(approved<min||approved>eligibleCap||approved>max)return false;
            var interest=BankPlanFinancialPolicy.MonthlyBankInterest(approved,rate);
            return monthlyInterest.All(m=>m==interest)&&historicalAllocatedRial+approved<=total;
        }catch(ArgumentException){return false;}catch(FormatException){return false;}catch(OverflowException){return false;}
    }
}
