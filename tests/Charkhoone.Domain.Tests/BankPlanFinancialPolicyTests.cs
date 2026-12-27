using Charkhoone.Domain.Finance;
using Xunit;
namespace Charkhoone.Domain.Tests;
public sealed class BankPlanFinancialPolicyTests
{
    [Fact]
    public void CapAndGradeAndVariableTermUseAnnualRateNotTermAsDivisor()
    {
        var quote=BankPlanFinancialPolicy.Estimate(10_000_000_000m,"C3",500_000_000m,3_000_000_000m,23m,18,new HashSet<string>{"C3"});
        Assert.NotNull(quote);
        Assert.Equal(3_000_000_000m,quote.LoanRial);
        Assert.Equal(7_000_000_000m,quote.ContributionRial);
        Assert.Equal(57_500_000m,quote.MonthlyBankInterestRial);
        Assert.Equal(1_035_000_000m,quote.TotalBankInterestRial);
        Assert.Null(BankPlanFinancialPolicy.Estimate(10_000_000_000m,"C3",4_500_000_000m,5_000_000_000m,23m,18,new HashSet<string>{"C3"}));
        Assert.Null(BankPlanFinancialPolicy.Estimate(10_000_000_000m,"C3",500_000_000m,3_000_000_000m,23m,18,new HashSet<string>{"A1"}));
    }
    [Theory]
    [InlineData(0,0,10001)]
    [InlineData(10000,10001,0)]
    [InlineData(5000,5000,5001)]
    public void ExactSharesConserveWholeRial(int bps,int organization,int tenant)
    {
        var result=BankPlanFinancialPolicy.SplitMonthlyPayment(10001m,bps);
        Assert.Equal((decimal)organization,result.OrganizationRial);
        Assert.Equal((decimal)tenant,result.TenantRial);
    }
}
