using Charkhoone.Infrastructure.Partners;
using Charkhoone.Domain.Finance;
using Xunit;

namespace Charkhoone.Infrastructure.Tests.Partners;
public sealed class StructuredPublicPlanPolicyTests
{
    private static BankPlanDraftDetails Plan=>new("Public",12,"12","10000000","50000000","100000000",
        "2026-01-01","2027-01-01",new[]{"A1","C3"},Array.Empty<Guid>());

    [Fact]
    public void ActualGradeAndTrustedDepositCannotExceedPlanMaximumOrFallBelowMinimum()
    {
        Assert.Equal(500000000m,StructuredPublicPlanPolicy.CappedEligibilityRial(Plan,1000000000m,"A1"));
        Assert.Equal(400000000m,StructuredPublicPlanPolicy.CappedEligibilityRial(Plan,1000000000m,"C3"));
        Assert.Null(StructuredPublicPlanPolicy.CappedEligibilityRial(Plan,1000000000m,"B1"));
        Assert.Null(StructuredPublicPlanPolicy.CappedEligibilityRial(Plan,100000000m,"A1"));
        Assert.Null(StructuredPublicPlanPolicy.CappedEligibilityRial(Plan,1000000000m,"unknown"));
    }

    [Fact]
    public void SignedAmountRequiresAllTwelveExactMonthlyInterestsAndConservativeCapacity()
    {
        const decimal approved=300000000m,cap=500000000m;
        var schedule=Enumerable.Repeat(BankPlanFinancialPolicy.MonthlyBankInterest(approved,12m),12).ToArray();
        Assert.True(StructuredPublicPlanPolicy.ValidApprovedScheduleAndCapacity(Plan,cap,approved,700000000m,schedule));
        Assert.False(StructuredPublicPlanPolicy.ValidApprovedScheduleAndCapacity(Plan,cap,approved,700000001m,schedule));
        Assert.False(StructuredPublicPlanPolicy.ValidApprovedScheduleAndCapacity(Plan,cap,approved,-1m,schedule));
        Assert.False(StructuredPublicPlanPolicy.ValidApprovedScheduleAndCapacity(Plan,cap-250000000m,approved,0m,schedule));
        Assert.False(StructuredPublicPlanPolicy.ValidApprovedScheduleAndCapacity(Plan,cap,99000000m,0m,schedule));
        Assert.False(StructuredPublicPlanPolicy.ValidApprovedScheduleAndCapacity(Plan,cap,approved,0m,schedule.Take(11).ToArray()));
        schedule[11]++;
        Assert.False(StructuredPublicPlanPolicy.ValidApprovedScheduleAndCapacity(Plan,cap,approved,0m,schedule));
    }
}
