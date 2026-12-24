namespace Charkhoone.Domain.Finance;

// A read-only scenario, never a credit result, approved loan, posting, or settlement.
public static class FinancingEstimateCalculator
{
    public const decimal OwnerServiceFeeRate = 0.005m;

    public static decimal FullDeposit(decimal cashRial, decimal rentRial, decimal ratio)
    {
        RialAmountPolicy.RequireWholeNonNegative(cashRial, nameof(cashRial));
        RialAmountPolicy.RequireWholeNonNegative(rentRial, nameof(rentRial));
        if (ratio is < 0.000001m or > 1m) throw new ArgumentOutOfRangeException(nameof(ratio));
        return RialAmountPolicy.FloorToWholeRial(cashRial + rentRial / ratio);
    }

    public static FinancingEstimate Calculate(decimal cashRial, decimal rentRial, decimal conversionRatio,
        string reportedGrade, decimal annualInterestPercent)
    {
        if (annualInterestPercent is < 0m or > 100m) throw new ArgumentOutOfRangeException(nameof(annualInterestPercent));
        var full = FullDeposit(cashRial, rentRial, conversionRatio);
        var gradeRatio = CreditGradePolicy.GetLoanRatio(reportedGrade);
        var loan = CreditAllocationCalculator.CalculateMaximumLoan(full, reportedGrade);
        var contribution = CreditAllocationCalculator.CalculateTenantContribution(full, loan);
        var monthly = RialAmountPolicy.FloorToWholeRial(loan * annualInterestPercent / 100m / BankLoanPlanVersion.RequiredTermMonths);
        var gross = RialAmountPolicy.FloorToWholeRial(full * conversionRatio);
        var fee = RialAmountPolicy.FloorToWholeRial(gross * OwnerServiceFeeRate);
        return new FinancingEstimate(full - cashRial, full, gradeRatio, loan,
            CreditAllocationCalculator.CalculateMaximumLoan(full, "E1"), CreditAllocationCalculator.CalculateMaximumLoan(full, "A1"),
            contribution, monthly, monthly * BankLoanPlanVersion.RequiredTermMonths,
            rentRial - monthly, gross, fee, gross - fee);
    }
}

public sealed record FinancingEstimate(decimal RentEquivalentRial, decimal FullDepositRial,
    decimal GradeRatio, decimal EstimatedLoanRial, decimal MinimumGradeLoanRial, decimal MaximumGradeLoanRial,
    decimal TenantContributionRial, decimal MonthlyInterestRial, decimal TwelveMonthInterestRial,
    decimal MonthlyDifferenceRial, decimal OwnerGrossRial, decimal OwnerFeeRial, decimal OwnerNetRial);
