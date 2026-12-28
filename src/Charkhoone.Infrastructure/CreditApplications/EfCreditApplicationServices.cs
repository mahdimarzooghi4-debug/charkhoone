using System.Text.Json;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Application.Contracts;
using Microsoft.Extensions.Configuration;
using Charkhoone.Domain.CreditApplications;
using Charkhoone.Domain.Finance;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Charkhoone.Infrastructure.Partners;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.CreditApplications;

public sealed class EfUserIdentityLookup(CharkhooneDbContext dbContext) : IUserIdentityLookup
{
    public Task<Guid?> FindInternalUserIdAsync(
        string oidcSubject,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(oidcSubject);

        return dbContext.Users
            .AsNoTracking()
            .Where(x => x.OidcSubject == oidcSubject)
            .Select(x => (Guid?)x.Id)
            .SingleOrDefaultAsync(cancellationToken);
    }
}

public sealed class EfCreditApplicationService(CharkhooneDbContext dbContext,IConfiguration? configuration=null,IExternalPropertyContractEvidenceAdapter? propertyAdapter=null,TimeProvider? clock=null) : ICreditApplicationService
{
    private const string AggregateType = "CreditApplication";
    private const string SubmissionReason = "Applicant submitted credit application.";

    public async Task<CreditApplicationView> CreateDraftAsync(
        Guid applicantUserId,
        DateTimeOffset occurredAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (applicantUserId == Guid.Empty)
        {
            throw new ArgumentException("Applicant user id is required.", nameof(applicantUserId));
        }

        var row = new CreditApplicationRow
        {
            Id = Guid.NewGuid(),
            ApplicantUserId = applicantUserId,
            Status = CreditApplicationStatus.Draft,
            CreatedAtUtc = occurredAtUtc,
            UpdatedAtUtc = occurredAtUtc,
        };

        dbContext.CreditApplications.Add(row);
        await dbContext.SaveChangesAsync(cancellationToken);

        return ToView(row);
    }

    public Task<SubmitCreditApplicationResult> SubmitAsync(Guid applicationId,Guid applicantUserId,DateTimeOffset occurredAtUtc,CancellationToken cancellationToken=default)
        => SubmitCoreAsync(applicationId,applicantUserId,null,occurredAtUtc,cancellationToken);
    public Task<SubmitCreditApplicationResult> SubmitConfirmedIntakeAsync(Guid applicationId,Guid applicantUserId,Guid summaryRevision,DateTimeOffset occurredAtUtc,CancellationToken cancellationToken=default)
        => SubmitCoreAsync(applicationId,applicantUserId,summaryRevision,occurredAtUtc,cancellationToken);
    private async Task<SubmitCreditApplicationResult> SubmitCoreAsync(Guid applicationId,Guid applicantUserId,Guid? summaryRevision,DateTimeOffset occurredAtUtc,CancellationToken cancellationToken)
    {
        if (applicationId == Guid.Empty)
        {
            throw new ArgumentException("Credit application id is required.", nameof(applicationId));
        }

        if (applicantUserId == Guid.Empty)
        {
            throw new ArgumentException("Applicant user id is required.", nameof(applicantUserId));
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var row = await dbContext.CreditApplications
            .FromSqlInterpolated($"SELECT * FROM credit_applications WHERE \"Id\" = {applicationId} AND \"ApplicantUserId\" = {applicantUserId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);

        if (row is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new SubmitCreditApplicationResult(SubmitCreditApplicationOutcome.NotFound, null);
        }

        var intake=await CustomerIntakeSummary.ReadAsync(dbContext,applicationId,cancellationToken);
        if ((intake is null && summaryRevision is not null) ||
            (intake is not null && (intake.UserId!=applicantUserId || summaryRevision!=intake.Revision)))
        {
            await transaction.RollbackAsync(cancellationToken);
            return new SubmitCreditApplicationResult(SubmitCreditApplicationOutcome.InvalidState,ToView(row));
        }

        if (row.Status == CreditApplicationStatus.IdentityPending)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new SubmitCreditApplicationResult(
                SubmitCreditApplicationOutcome.AlreadySubmitted,
                ToView(row));
        }

        if (row.Status != CreditApplicationStatus.Draft)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new SubmitCreditApplicationResult(
                SubmitCreditApplicationOutcome.InvalidState,
                ToView(row));
        }

        var workflow = new CreditApplicationWorkflow();
        var actorId = applicantUserId.ToString("D");
        var transition = workflow.MoveTo(
            CreditApplicationStatus.IdentityPending,
            actorId,
            SubmissionReason,
            occurredAtUtc);

        row.Status = transition.To;
        row.UpdatedAtUtc = occurredAtUtc;

        dbContext.WorkflowTransitions.Add(new WorkflowTransitionRow
        {
            Id = Guid.NewGuid(),
            AggregateType = AggregateType,
            AggregateId = row.Id,
            FromStatus = transition.From.ToString(),
            ToStatus = transition.To.ToString(),
            ActorId = transition.ActorId,
            Reason = transition.Reason,
            OccurredAtUtc = transition.OccurredAtUtc,
        });

        dbContext.AuditEvents.Add(new AuditEventRow
        {
            Id = Guid.NewGuid(),
            AggregateType = AggregateType,
            AggregateId = row.Id,
            ActorId = actorId,
            Action = "credit_application_submitted",
            Reason = SubmissionReason,
            OccurredAtUtc = occurredAtUtc,
        });

        dbContext.OutboxMessages.Add(new OutboxMessageRow
        {
            Id = Guid.NewGuid(),
            OccurredAtUtc = occurredAtUtc,
            Type = "credit-application.submitted.v1",
            PayloadJson = JsonSerializer.Serialize(new
            {
                applicationId = row.Id,
                applicantUserId = row.ApplicantUserId,
                fromStatus = transition.From.ToString(),
                toStatus = transition.To.ToString(),
                occurredAtUtc,
            }),
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new SubmitCreditApplicationResult(
            SubmitCreditApplicationOutcome.Submitted,
            ToView(row));
    }

    public async Task<SelectBankLoanPlanResult> SelectBankLoanPlanAsync(
        Guid applicationId,
        Guid applicantUserId,
        Guid planId,
        string planVersion,
        DateTimeOffset occurredAtUtc,
        CancellationToken cancellationToken = default)
        => await SelectBankLoanPlanAsync(applicationId,applicantUserId,planId,planVersion,occurredAtUtc,cancellationToken,false);

    public async Task<SelectBankLoanPlanResult> SelectBankLoanPlanAsync(Guid applicationId,Guid applicantUserId,
        Guid planId,string planVersion,DateTimeOffset occurredAtUtc,CancellationToken cancellationToken,bool confirmStructuredPlan)
    {
        if (applicationId == Guid.Empty)
        {
            throw new ArgumentException("Credit application id is required.", nameof(applicationId));
        }

        if (applicantUserId == Guid.Empty)
        {
            throw new ArgumentException("Applicant user id is required.", nameof(applicantUserId));
        }

        if (planId == Guid.Empty)
        {
            throw new ArgumentException("Bank loan plan id is required.", nameof(planId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(planVersion);
        var normalizedVersion = planVersion.Trim();

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var application = await dbContext.CreditApplications
            .FromSqlInterpolated($"SELECT * FROM credit_applications WHERE \"Id\" = {applicationId} AND \"ApplicantUserId\" = {applicantUserId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);

        if (application is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new SelectBankLoanPlanResult(SelectBankLoanPlanOutcome.NotFound, null);
        }

        if (application.BankLoanPlanId is not null || !string.IsNullOrWhiteSpace(application.BankLoanPlanVersion))
        {
            if (application.BankLoanPlanId != planId
                || !string.Equals(application.BankLoanPlanVersion, normalizedVersion, StringComparison.Ordinal))
            {
                await transaction.RollbackAsync(cancellationToken);
                return new SelectBankLoanPlanResult(SelectBankLoanPlanOutcome.Conflict, null);
            }

            var selectedPlan = await dbContext.BankLoanPlanVersions
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    x => x.PlanId == planId && x.Version == normalizedVersion,
                    cancellationToken);

            if (selectedPlan is null ||
                (selectedPlan.StructuredDetailsJson is not null&&(!confirmStructuredPlan||!StructuredPublicPlanPolicy.SelectionReady(configuration,propertyAdapter)||
                 StructuredPublicPlanPolicy.Terms(selectedPlan) is null||await BankPlanBrokerageBinding.ReadPublishedAsync(dbContext,selectedPlan.Id,cancellationToken) is null))||
                application.Status == CreditApplicationStatus.PlanSelectionPending ||
                !await BankPlanBrokerageBinding.MatchesAcceptedSelectionAsync(dbContext, application.Id, selectedPlan.Id, cancellationToken))
            {
                await transaction.RollbackAsync(cancellationToken);
                return new SelectBankLoanPlanResult(SelectBankLoanPlanOutcome.InvalidState, null);
            }

            await transaction.RollbackAsync(cancellationToken);
            return new SelectBankLoanPlanResult(
                SelectBankLoanPlanOutcome.AlreadySelected,
                ToSelectionView(application, selectedPlan));
        }

        if (application.Status != CreditApplicationStatus.PlanSelectionPending)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new SelectBankLoanPlanResult(SelectBankLoanPlanOutcome.InvalidState, null);
        }

        // A pending organizational consent is a separate immutable case request,
        // not a public plan selection. Require explicit owner withdrawal first.
        if (await dbContext.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM public.organization_case_plan_consents
              WHERE "ApplicationId"={application.Id} AND "WithdrawnAtUtc" IS NULL) AS "Value"
            """).SingleAsync(cancellationToken))
        {
            await transaction.RollbackAsync(cancellationToken);
            return new SelectBankLoanPlanResult(SelectBankLoanPlanOutcome.Conflict, null);
        }

        var plan = await dbContext.BankLoanPlanVersions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.PlanId == planId && x.Version == normalizedVersion,
                cancellationToken);

        if (plan is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new SelectBankLoanPlanResult(SelectBankLoanPlanOutcome.PlanNotFound, null);
        }

        if (plan.CatalogOnly || plan.Status != BankLoanPlanStatus.Published
            || plan.Scope != BankLoanPlanScope.Public
            || plan.TermMonths != BankLoanPlanVersion.RequiredTermMonths)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new SelectBankLoanPlanResult(SelectBankLoanPlanOutcome.PlanUnavailable, null);
        }

        var structured=plan.StructuredDetailsJson is not null;
        if(structured)
        {
            if(!confirmStructuredPlan||!StructuredPublicPlanPolicy.SelectionReady(configuration,propertyAdapter)||
              await dbContext.LeaseContracts.AnyAsync(c=>c.CreditApplicationId==application.Id,cancellationToken)||
              await StructuredPublicPlanPolicy.ActiveChoiceAsync(dbContext,plan.Id,(clock??TimeProvider.System).GetUtcNow(),true,cancellationToken,clock) is null)
                return new SelectBankLoanPlanResult(SelectBankLoanPlanOutcome.PlanUnavailable,null);
        }
        var actorId = applicantUserId.ToString("D");
        var reason = structured ? "Applicant conditionally selected exact public structured plan; eligibility is not yet evaluated."
            : "Applicant selected an exact published public bank-loan plan version.";
        var workflow = CreditApplicationWorkflow.Restore(application.Status);
        var transition = workflow.MoveTo(
            CreditApplicationStatus.PropertyContractPending,
            actorId,
            reason,
            occurredAtUtc);

        application.BankLoanPlanId = plan.PlanId;
        application.BankLoanPlanVersion = plan.Version;
        application.Status = transition.To;
        application.UpdatedAtUtc = occurredAtUtc;

        dbContext.WorkflowTransitions.Add(new WorkflowTransitionRow
        {
            Id = Guid.NewGuid(),
            AggregateType = AggregateType,
            AggregateId = application.Id,
            FromStatus = transition.From.ToString(),
            ToStatus = transition.To.ToString(),
            ActorId = transition.ActorId,
            Reason = transition.Reason,
            OccurredAtUtc = transition.OccurredAtUtc,
        });

        dbContext.AuditEvents.Add(new AuditEventRow
        {
            Id = Guid.NewGuid(),
            AggregateType = AggregateType,
            AggregateId = application.Id,
            ActorId = actorId,
            Action = "bank_loan_plan_selected",
            Reason = reason,
            OccurredAtUtc = occurredAtUtc,
        });

        dbContext.OutboxMessages.Add(new OutboxMessageRow
        {
            Id = Guid.NewGuid(),
            OccurredAtUtc = occurredAtUtc,
            Type = structured ? "credit-application.public-structured-plan-bound.v1" : "credit-application.bank-loan-plan-selected.v1",
            PayloadJson = JsonSerializer.Serialize(new
            {
                applicationId = application.Id,
                applicantUserId = application.ApplicantUserId,
                planId = plan.PlanId,
                planVersion = plan.Version,
                bankId = plan.BankId,
                scope = plan.Scope.ToString(),
                termMonths = plan.TermMonths,
                fromStatus = transition.From.ToString(),
                toStatus = transition.To.ToString(),
                occurredAtUtc,
            }),
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        if (!await BankPlanBrokerageBinding.CaptureSelectionAsync(dbContext, application.Id, plan.Id, occurredAtUtc, cancellationToken))
        {
            await transaction.RollbackAsync(cancellationToken);
            return new SelectBankLoanPlanResult(SelectBankLoanPlanOutcome.PlanUnavailable, null);
        }
        await transaction.CommitAsync(cancellationToken);

        return new SelectBankLoanPlanResult(
            SelectBankLoanPlanOutcome.Selected,
            ToSelectionView(application, plan));
    }

    private static BankLoanPlanSelectionView ToSelectionView(
        CreditApplicationRow application,
        BankLoanPlanVersionRow plan) =>
        new(
            application.Id,
            application.Status,
            plan.PlanId,
            plan.Version,
            plan.BankId,
            plan.Title,
            application.UpdatedAtUtc);

    private static CreditApplicationView ToView(CreditApplicationRow row) =>
        new(row.Id, row.Status, row.CreatedAtUtc, row.UpdatedAtUtc);
}
