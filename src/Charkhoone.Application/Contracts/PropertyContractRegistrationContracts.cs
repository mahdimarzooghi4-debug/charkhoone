using Charkhoone.Domain.Contracts;
using Charkhoone.Domain.CreditApplications;

namespace Charkhoone.Application.Contracts;

public enum ExternalPropertyContractEvidenceStatus
{
    Confirmed,
    NeedsDocuments,
    Indeterminate,
}

public sealed record ExternalPropertyContractEvidenceRequest(
    Guid VerificationRequestId,
    Guid CreditApplicationId,
    Guid ApplicantUserId,
    Guid BankLoanPlanId,
    string BankLoanPlanVersion,
    string? VerifiedNationalId = null,
    StructuredPropertyContractSelection? StructuredSelection = null);

public sealed record ExternalPropertyContractEvidenceResponse(
    ExternalPropertyContractEvidenceStatus Status,
    string Provider,
    Guid? OwnerUserId = null,
    Guid? PropertyId = null,
    int? PersianStartYear = null,
    int? PersianStartMonth = null,
    int? PersianStartDay = null,
    decimal? CashDepositRial = null,
    decimal? MonthlyRentRial = null,
    string? OwnerBeneficiaryId = null,
    string? BankBeneficiaryId = null,
    IReadOnlyList<LeaseContractScheduleMonthInput>? ScheduleMonths = null,
    string? ExternalReference = null,
    string? ReasonCode = null,
    StructuredPropertyContractPayerEvidence? StructuredPayerEvidence = null);

public interface IExternalPropertyContractEvidenceAdapter
{
    string Provider { get; }

    Task<ExternalPropertyContractEvidenceResponse> CheckAsync(
        ExternalPropertyContractEvidenceRequest request,
        CancellationToken cancellationToken = default);
}

// Implement only by a reviewed authoritative adapter able to attest the exact
// selected plan and signed contractual debtor amount for each due date.
// Legacy development/unavailable adapters deliberately do not implement this.
public interface IStructuredPropertyContractEvidenceAdapter : IExternalPropertyContractEvidenceAdapter
{
}

public enum ReconcilePropertyContractOutcome
{
    Registered,
    AlreadyRegistered,
    NeedsDocuments,
    Indeterminate,
    NotFound,
    Conflict,
    InvalidState,
}

public sealed record PropertyContractRegistrationView(
    Guid CreditApplicationId,
    CreditApplicationStatus ApplicationStatus,
    Guid ContractId,
    LeaseContractStatus ContractStatus,
    Guid TenantUserId,
    Guid OwnerUserId,
    Guid PropertyId,
    Guid BankLoanPlanId,
    string BankLoanPlanVersion,
    decimal FullDepositEquivalentRial,
    string SourceReference,
    DateTimeOffset UpdatedAtUtc);

public sealed record ReconcilePropertyContractResult(
    ReconcilePropertyContractOutcome Outcome,
    PropertyContractRegistrationView? Registration);

public interface IPropertyContractRegistrationService
{
    Task<ReconcilePropertyContractResult> ReconcileAsync(
        Guid applicationId,
        Guid applicantUserId,
        DateTimeOffset occurredAtUtc,
        CancellationToken cancellationToken = default,
        string? verifiedNationalId = null);
}
