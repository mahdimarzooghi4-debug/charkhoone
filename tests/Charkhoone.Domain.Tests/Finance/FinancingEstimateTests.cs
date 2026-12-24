using Charkhoone.Domain.Finance;
using Xunit;

namespace Charkhoone.Domain.Tests.Finance;

public sealed class FinancingEstimateTests
{
    [Fact]
    public void WholeRialScenarioSharesCreditAndConservationRules()
    {
        var x = FinancingEstimateCalculator.Calculate(5_000_000_000m, 200_000_000m, .03m, "C3", 23m);
        Assert.Equal(11_666_666_666m, x.FullDepositRial);
        Assert.Equal(6_666_666_666m, x.RentEquivalentRial);
        Assert.Equal(4_666_666_666m, x.EstimatedLoanRial);
        Assert.Equal(7_000_000_000m, x.TenantContributionRial);
        Assert.Equal(89_444_444m, x.MonthlyInterestRial);
        Assert.Equal(1_073_333_328m, x.TwelveMonthInterestRial);
        Assert.Equal(110_555_556m, x.MonthlyDifferenceRial);
        Assert.Equal(349_999_999m, x.OwnerGrossRial);
        Assert.Equal(1_749_999m, x.OwnerFeeRial);
        Assert.Equal(348_250_000m, x.OwnerNetRial);
        Assert.Equal(3_499_999_999m, x.MinimumGradeLoanRial);
        Assert.Equal(6_416_666_666m, x.MaximumGradeLoanRial);
    }
    [Fact]
    public void ConfiguredRatioAndInvalidInputs()
    {
        var x = FinancingEstimateCalculator.Calculate(100m, 10m, .05m, "A1", 100m);
        Assert.Equal(300m, x.FullDepositRial);
        Assert.Equal(165m, x.EstimatedLoanRial);
        Assert.Equal(135m, x.TenantContributionRial);
        Assert.Equal(13m, x.MonthlyInterestRial);
        Assert.Equal(-3m, x.MonthlyDifferenceRial);
        Assert.Throws<ArgumentOutOfRangeException>(()=>FinancingEstimateCalculator.Calculate(100,10,.05m,"XX",23));
        Assert.Throws<ArgumentOutOfRangeException>(()=>FinancingEstimateCalculator.Calculate(100,10,.05m,"A1",101));
        Assert.Throws<ArgumentException>(()=>FinancingEstimateCalculator.Calculate(100.5m,10,.05m,"C3",23));
    }
}
