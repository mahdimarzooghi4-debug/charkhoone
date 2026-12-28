namespace Charkhoone.Domain.Finance;

// Advisory calculation from an exact, validated plan version. All money is
// whole rial. An annual rate is divided by twelve regardless of plan duration.
// This type creates no approval, allocation, obligation or payment.
public static class BankPlanFinancialPolicy
{
    public sealed record Quote(decimal LoanRial,decimal ContributionRial,decimal MonthlyBankInterestRial,decimal TotalBankInterestRial);

    public static Quote? Estimate(decimal fullDepositRial,string grade,decimal minimumLoanRial,decimal maximumLoanRial,
        decimal annualRatePercent,int termMonths,IReadOnlySet<string> allowedGrades)
    {
        RialAmountPolicy.RequireWholeNonNegative(fullDepositRial,nameof(fullDepositRial));
        RialAmountPolicy.RequireWholeNonNegative(minimumLoanRial,nameof(minimumLoanRial));
        RialAmountPolicy.RequireWholeNonNegative(maximumLoanRial,nameof(maximumLoanRial));
        if(minimumLoanRial<=0||maximumLoanRial<minimumLoanRial||annualRatePercent is <0 or >100||
           termMonths is <1 or >BankLoanPlanVersion.MaximumTermMonths)throw new ArgumentOutOfRangeException(nameof(maximumLoanRial));
        if(!allowedGrades.Contains(grade))return null;
        var loan=Math.Min(CreditAllocationCalculator.CalculateMaximumLoan(fullDepositRial,grade),maximumLoanRial);
        if(loan<minimumLoanRial)return null;
        var monthly=MonthlyBankInterest(loan,annualRatePercent);
        return new(loan,CreditAllocationCalculator.CalculateTenantContribution(fullDepositRial,loan),monthly,monthly*termMonths);
    }
    public static decimal MonthlyBankInterest(decimal loanRial,decimal annualRatePercent)
    {
        RialAmountPolicy.RequireWholeNonNegative(loanRial,nameof(loanRial));
        if(annualRatePercent is <0 or >100)throw new ArgumentOutOfRangeException(nameof(annualRatePercent));
        return RialAmountPolicy.FloorToWholeRial(loanRial*annualRatePercent/100m/12m);
    }
    // Bank principal is deliberately excluded. The customer's contractual
    // gross monthly interest is unchanged; only the bank remittance is netted.
    public sealed record BankInterestShare(decimal GrossInterestRial,decimal CharKhooneShareRial,decimal BankNetInterestRial);
    public static BankInterestShare SplitBankInterest(decimal grossInterestRial,decimal contractualSharePercent)
    {
        RialAmountPolicy.RequireWholeNonNegative(grossInterestRial,nameof(grossInterestRial));
        if(grossInterestRial>1_000_000_000_000_000m)throw new ArgumentOutOfRangeException(nameof(grossInterestRial));
        if(contractualSharePercent is <0 or >100||decimal.Round(contractualSharePercent,4)!=contractualSharePercent)
            throw new ArgumentOutOfRangeException(nameof(contractualSharePercent));
        var share=RialAmountPolicy.FloorToWholeRial(grossInterestRial*contractualSharePercent/100m);
        return new(grossInterestRial,share,grossInterestRial-share);
    }
    public static (decimal OrganizationRial,decimal TenantRial) SplitMonthlyPayment(decimal totalMonthlyRial,int organizationShareBps)
    {
        RialAmountPolicy.RequireWholeNonNegative(totalMonthlyRial,nameof(totalMonthlyRial));
        if(organizationShareBps is <0 or >10000)throw new ArgumentOutOfRangeException(nameof(organizationShareBps));
        var organization=RialAmountPolicy.FloorToWholeRial(totalMonthlyRial*organizationShareBps/10000m);
        return (organization,totalMonthlyRial-organization);
    }
}
