using System.Globalization;
using Charkhoone.Domain.CreditApplications;
using Charkhoone.Domain.Contracts;
using Charkhoone.Domain.Finance;
using Charkhoone.Infrastructure.CreditApplications;
using Charkhoone.Infrastructure.Partners;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Charkhoone.Infrastructure.Payments;

/// <summary>Exact signed approved case identity for membership preparation/usage and initial contribution semantic requests. Not money authority.</summary>
public static class BoundInitialContributionPolicy
{
    public static bool Enabled(IConfiguration? config)=>config is not null&&config.GetValue<bool>("BoundInitialContribution:Enabled")&&
        config.GetValue<bool>("BankPlanAuthoring:BrokerageBindingEnabled")&&config.GetValue<bool>("BankManualReview:BoundPlanReviewEnabled")&&
        config.GetValue<bool>("MembershipUsage:Enabled")&&config.GetValue<bool>("AdminCatalog:Enabled")&&EfBankManualReview.Enabled(config);
    public sealed record Case(CreditApplicationRow Application,LeaseContractRow Contract,FundingAllocationRow Allocation,
        BankApprovalRow Approval,BankLoanPlanVersionRow Plan,BankPlanBrokerageDestination Destination);
    public static async Task<Case?> ReadApprovedCaseAsync(CharkhooneDbContext db,IConfiguration? config,EfBankManualReview? review,
        Guid applicationId,Guid? tenant,CancellationToken ct)
    {
        if(!Enabled(config)||review is null||!review.OperationalDecisionsReady()||db.Database.CurrentTransaction is null||applicationId==Guid.Empty)return null;
        var applicationQuery=tenant is {} own
            ?db.CreditApplications.FromSqlInterpolated($"""SELECT * FROM credit_applications WHERE "Id"={applicationId} AND "ApplicantUserId"={own} FOR UPDATE""")
            :db.CreditApplications.FromSqlInterpolated($"""SELECT * FROM credit_applications WHERE "Id"={applicationId} FOR UPDATE""");
        var app=await applicationQuery.AsNoTracking().SingleOrDefaultAsync(ct);
        if(app is null||app.Status!=CreditApplicationStatus.FundingPending||app.BankLoanPlanId is null)return null;
        var allocation=await db.FundingAllocations.AsNoTracking().SingleOrDefaultAsync(f=>f.CreditApplicationId==app.Id,ct);
        if(allocation is null||allocation.BankApprovedLoanRial<=0||allocation.TenantContributionRial<=0||
            decimal.Truncate(allocation.TenantContributionRial)!=allocation.TenantContributionRial||
            decimal.Truncate(allocation.BankApprovedLoanRial)!=allocation.BankApprovedLoanRial||
            allocation.BankApprovedLoanRial+allocation.TenantContributionRial!=allocation.FullDepositEquivalentRial)return null;
        var contract=await db.LeaseContracts.AsNoTracking().SingleOrDefaultAsync(c=>c.Id==allocation.ContractId&&c.CreditApplicationId==app.Id&&
            c.TenantUserId==app.ApplicantUserId&&c.BankLoanPlanId==app.BankLoanPlanId&&c.BankLoanPlanVersion==app.BankLoanPlanVersion,ct);
        if(contract is null||contract.Status is not (LeaseContractStatus.Draft or LeaseContractStatus.AwaitingFunding))return null;
        var plan=await db.BankLoanPlanVersions.AsNoTracking().SingleOrDefaultAsync(p=>p.PlanId==app.BankLoanPlanId&&p.Version==app.BankLoanPlanVersion&&p.BankId==allocation.BankId,ct);
        var approval=await db.BankApprovals.AsNoTracking().SingleOrDefaultAsync(b=>b.CreditApplicationId==app.Id&&b.Provider==EfBankManualReview.ProviderName&&b.Status=="Approved",ct);
        var assessment=await db.CreditEligibilityAssessments.AsNoTracking().SingleOrDefaultAsync(a=>a.CreditApplicationId==app.Id,ct);
        var terms=await db.LeaseContractTerms.AsNoTracking().SingleOrDefaultAsync(t=>t.ContractId==contract.Id,ct);
        if(plan is null||approval is null||assessment is null||terms is null||allocation.BankLoanPlanId!=plan.PlanId||allocation.BankLoanPlanVersion!=plan.Version||
            approval.ApprovedLoanRial!=allocation.BankApprovedLoanRial||approval.MaximumEligibleLoanRial!=allocation.MaximumEligibleLoanRial||
            assessment.Status!="Valid"||assessment.MaximumEligibleLoanRial!=allocation.MaximumEligibleLoanRial||assessment.FullDepositEquivalentRial!=allocation.FullDepositEquivalentRial||
            allocation.BankApprovedLoanRial>allocation.MaximumEligibleLoanRial||terms.FullDepositEquivalentRial!=allocation.FullDepositEquivalentRial||
            string.IsNullOrWhiteSpace(assessment.ExternalSubGrade)||string.IsNullOrWhiteSpace(terms.SourceReference)||terms.TermMonths!=12||terms.Calendar!="Persian")return null;
        var intake=await CustomerIntakeSummary.ReadAsync(db,app.Id,ct);
        if(intake is null||intake.UserId!=app.ApplicantUserId||string.IsNullOrWhiteSpace(intake.BankConsentRevision)||
            intake.BankConsentRevision!=CustomerIntakeSummary.BankRevision(intake,app,assessment,terms,plan))return null;
        var published=await BankPlanBrokerageBinding.ReadPublishedAsync(db,plan.Id,ct);
        if(published is null||await db.Database.SqlQuery<Guid>($"""
            SELECT "Id" AS "Value" FROM central_bank_directory WHERE "Id"={published.BankPartnerId} AND "BankId"={plan.BankId} FOR UPDATE
            """).SingleOrDefaultAsync(ct)==Guid.Empty)return null;
        var bound=await BankPlanBrokerageBinding.ReadForFundingAsync(db,contract.Id,allocation.Id,ct);
        if(bound is null||bound.PlanVersionId!=plan.Id||bound.BankPartnerId!=published.BankPartnerId||bound.BrokerageId!=published.BrokerageId||
            bound.RelationshipId!=published.RelationshipId||!await review.CanSubmitForPlanAsync(plan,contract.Id,EfBankManualReview.ProviderName,ct)||
            !await review.MatchesAppliedBoundDecisionAsync(plan,approval,allocation,app,assessment,intake.BankConsentRevision,ct))return null;
        if(plan.StructuredDetailsJson is not null)
        {
            if(!StructuredPublicPlanPolicy.UnderwritingEnabled(config,plan))return null;
            var exact=await StructuredPublicPlanPolicy.ReadTrustedTermsAsync(db,plan,contract,ct);
            if(exact is null||!StructuredPublicPlanPolicy.MatchesEligibility(exact,assessment))return null;
            try {
                var min=decimal.Parse(exact.Plan.MinFinanceToman,CultureInfo.InvariantCulture)*10m;
                var interest=BankPlanFinancialPolicy.MonthlyBankInterest(allocation.BankApprovedLoanRial,decimal.Parse(exact.Plan.AnnualRatePercent,CultureInfo.InvariantCulture));
                if(allocation.BankApprovedLoanRial<min||exact.Schedule.Any(m=>m.BankInterestRial!=interest))return null;
            }catch(ArgumentException){return null;}catch(FormatException){return null;}catch(OverflowException){return null;}
        }
        else
        {
            if(plan.Scope!=BankLoanPlanScope.Public||plan.TermMonths!=12)return null;
            try{
                if(FullDepositCalculator.Calculate(terms.CashDepositRial,terms.MonthlyRentRial)!=allocation.FullDepositEquivalentRial||
                    CreditAllocationCalculator.CalculateMaximumLoan(terms.FullDepositEquivalentRial,assessment.ExternalSubGrade)!=allocation.MaximumEligibleLoanRial)return null;
            }catch(ArgumentException){return null;}
            var rows=await db.LeaseContractScheduleMonths.AsNoTracking().Where(m=>m.ContractId==contract.Id).OrderBy(m=>m.ContractMonthNumber).ToListAsync(ct);
            if(rows.Count!=12||rows.Select((m,i)=>m.ContractMonthNumber==i+1&&m.OwnerPaymentRial>=0&&m.BankInterestRial>=0&&
                decimal.Truncate(m.OwnerPaymentRial)==m.OwnerPaymentRial&&decimal.Truncate(m.BankInterestRial)==m.BankInterestRial&&
                (m.OwnerPaymentRial>0||m.BankInterestRial>0)&&(i==0||rows[i-1].DueAtUtc<m.DueAtUtc)).Any(valid=>!valid))return null;
        }
        if(!await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM public.bound_initial_contribution_cases x
                WHERE x."FundingAllocationId"={allocation.Id} AND x."BankApprovalId"={approval.Id} AND x."ApplicationId"={app.Id}
                  AND x."ContractId"={contract.Id} AND x."PlanVersionId"={plan.Id} AND x."TenantUserId"={app.ApplicantUserId}
                  AND x."BankPartnerId"={bound.BankPartnerId} AND x."BrokerageId"={bound.BrokerageId} AND x."RelationshipId"={bound.RelationshipId}
                  AND x."AmountRial"={allocation.TenantContributionRial}) AS "Value"
            """).SingleAsync(ct))return null;
        return new(app,contract,allocation,approval,plan,bound);
    }
    public static Task<bool> HasConfirmedMembershipReceiptAsync(CharkhooneDbContext db,Guid purchaseId,Guid tenant,CancellationToken ct)=>
        db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM public.bound_membership_confirmed_receipts r WHERE r."PurchaseId"={purchaseId} AND r."TenantUserId"={tenant}) AS "Value"
            """).SingleAsync(ct);
    public static async Task<Guid?> ValidMembershipUsageAsync(CharkhooneDbContext db,Case selected,CancellationToken ct)
    {
        if(!await EfMembershipUsageService.HasValidBindingAsync(db,selected.Allocation,selected.Application.ApplicantUserId,ct))return null;
        var usage=await db.Database.SqlQuery<Guid>($"""
            SELECT "MembershipUsageId" AS "Value" FROM public.bound_initial_contribution_membership
            WHERE "FundingAllocationId"={selected.Allocation.Id} AND "TenantUserId"={selected.Application.ApplicantUserId}
            """).SingleOrDefaultAsync(ct);
        return usage==Guid.Empty?null:usage;
    }
}
