using Charkhoone.Application.CreditApplications;
using Charkhoone.Application.Contracts;
using Charkhoone.Infrastructure.Partners;
using Microsoft.Extensions.Configuration;
using Charkhoone.Domain.CreditApplications;
using Charkhoone.Domain.Finance;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.CreditApplications;

public sealed class EfBankLoanPlanReadService(CharkhooneDbContext dbContext,IConfiguration? configuration=null,IExternalPropertyContractEvidenceAdapter? propertyAdapter=null,TimeProvider? clock=null)
    : IBankLoanPlanReadService
{
    private const int PlanLimit = 100;

    public async Task<ListBankLoanPlansResult> ListAvailableAsync(
        Guid applicationId,
        Guid applicantUserId,
        CancellationToken cancellationToken = default)
        => await ListAvailableAsync(applicationId,applicantUserId,cancellationToken,false);

    public async Task<ListBankLoanPlansResult> ListAvailableAsync(Guid applicationId,Guid applicantUserId,
        CancellationToken cancellationToken,bool includeStructuredPublic)
    {
        if (applicationId == Guid.Empty)
        {
            throw new ArgumentException("Credit application id is required.", nameof(applicationId));
        }

        if (applicantUserId == Guid.Empty)
        {
            throw new ArgumentException("Applicant user id is required.", nameof(applicantUserId));
        }

        var application = await dbContext.CreditApplications
            .AsNoTracking()
            .Where(x => x.Id == applicationId && x.ApplicantUserId == applicantUserId)
            .Select(x => new { x.Id, x.Status })
            .SingleOrDefaultAsync(cancellationToken);

        if (application is null)
        {
            return new ListBankLoanPlansResult(
                ListBankLoanPlansOutcome.NotFound,
                applicationId,
                null,
                []);
        }

        if (application.Status != CreditApplicationStatus.PlanSelectionPending)
        {
            return new ListBankLoanPlansResult(
                ListBankLoanPlansOutcome.InvalidState,
                application.Id,
                application.Status,
                []);
        }

        var plans = (await ReadPublishedPublicAsync(dbContext, cancellationToken)).ToList();
        if(includeStructuredPublic&&StructuredPublicPlanPolicy.SelectionReady(configuration,propertyAdapter)&&
           !await dbContext.Database.SqlQuery<bool>($"""
             SELECT EXISTS(SELECT 1 FROM public.organization_case_plan_consents WHERE "ApplicationId"={applicationId} AND "WithdrawnAtUtc" IS NULL) AS "Value"
             """).SingleAsync(cancellationToken))
        {
            var ids=await dbContext.BankLoanPlanVersions.AsNoTracking().Where(p=>p.StructuredDetailsJson!=null&&
                p.Scope==BankLoanPlanScope.Public&&p.Status==BankLoanPlanStatus.Published&&p.TermMonths==12)
                .OrderBy(p=>p.Title).ThenBy(p=>p.Id).Select(p=>p.Id).Take(PlanLimit).ToListAsync(cancellationToken);
            foreach(var id in ids)
            {
                if(plans.Count>=PlanLimit)break;
                var choice=await StructuredPublicPlanPolicy.ActiveChoiceAsync(dbContext,id,(clock??TimeProvider.System).GetUtcNow(),false,cancellationToken);
                if(choice is { } c)plans.Add(new(c.Plan.PlanId,c.Plan.Version,c.Plan.BankId,c.Plan.Title,c.Plan.InterestTerms,c.Plan.TermMonths,c.Terms));
            }
        }

        return new ListBankLoanPlansResult(
            ListBankLoanPlansOutcome.Available,
            application.Id,
            application.Status,
            plans);
    }

    // Published public plans are browsable without advancing a credit application.
    public static async Task<IReadOnlyList<BankLoanPlanListItem>> ReadPublishedPublicAsync(
        CharkhooneDbContext dbContext, CancellationToken cancellationToken = default)
        => await dbContext.BankLoanPlanVersions
            .AsNoTracking()
            .Where(x =>
                x.StructuredDetailsJson == null
                && x.Status == BankLoanPlanStatus.Published
                && x.Scope == BankLoanPlanScope.Public
                && x.TermMonths == BankLoanPlanVersion.RequiredTermMonths)
            .OrderBy(x => x.Title)
            .ThenBy(x => x.BankId)
            .ThenBy(x => x.PlanId)
            .ThenBy(x => x.Version)
            .Take(PlanLimit)
            .Select(x => new BankLoanPlanListItem(
                x.PlanId,
                x.Version,
                x.BankId,
                x.Title,
                x.InterestTerms,
                x.TermMonths))
            .ToListAsync(cancellationToken);
}
