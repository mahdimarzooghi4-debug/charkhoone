using Charkhoone.Application.Payments;
using Charkhoone.Domain.CreditApplications;
using Charkhoone.Domain.Payments;
using Charkhoone.Infrastructure.Partners;
using Charkhoone.Infrastructure.Payments;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

// Called with a real exact signed manual approval and accepted brokerage in
// BankManualReviewIntegrationTests. No live provider: the existing synthetic
// verified authority/finalizer exercises the actual durable execution store.
internal static class BoundInitialContributionIntegrationProof
{
    internal static async Task AssertAsync(string connectionString,IConfiguration config,TimeProvider clock,
        Guid application,Guid tenant,Guid admin,Guid brokerage)
    {
        const string feature="BoundInitialContribution:Enabled";
        var oldFeature=config[feature];var oldCatalog=config["AdminCatalog:Enabled"];var oldUsage=config["MembershipUsage:Enabled"];
        config[feature]="false";config["AdminCatalog:Enabled"]="true";config["MembershipUsage:Enabled"]="true";
        CharkhooneDbContext Db()=>new(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(connectionString).Options);
        var now=clock.GetUtcNow();var purchase=Guid.NewGuid();var plan=Guid.NewGuid();var settlement=Guid.NewGuid();
        try
        {
            await using(var db=Db())
            {
                await using var tx=await db.Database.BeginTransactionAsync();
                var review=new EfBankManualReview(db,config,clock);
                Assert.Null(await BoundInitialContributionPolicy.ReadApprovedCaseAsync(db,config,review,application,tenant,default));
            }
            config[feature]="true";
            Guid contract,allocation;
            decimal contribution;
            await using(var db=Db())
            {
                await using var tx=await db.Database.BeginTransactionAsync();
                var review=new EfBankManualReview(db,config,clock);
                var exact=await BoundInitialContributionPolicy.ReadApprovedCaseAsync(db,config,review,application,tenant,default);
                Assert.NotNull(exact);
                contract=exact!.Contract.Id;allocation=exact.Allocation.Id;contribution=exact.Allocation.TenantContributionRial;
                Assert.Equal(brokerage,exact.Destination.BrokerageId);
                Assert.Equal(CreditApplicationStatus.FundingPending,exact.Application.Status);
                Assert.False(await db.FrozenPrincipals.AnyAsync(f=>f.ContractId==contract));
                Assert.Equal(0,await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM public.bank_funding_payment_requests WHERE "FundingAllocationId"={allocation}""").SingleAsync());
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO membership_plan_catalog ("Id","Revision","Name","Uses","CapRial","FeeRial","Status")
                    VALUES ({plan},1,'Bound membership fixture',1,{exact.Allocation.BankApprovedLoanRial},1000,'Published')
                    """);
                Assert.NotNull(await new EfCustomerRevenuePostingService(db).CapturePurchaseAsync(purchase,tenant,plan,1,now));
                await tx.CommitAsync();
            }
            await using(var db=Db())
            {
                var review=new EfBankManualReview(db,config,clock);
                var requests=new EfBoundInitialContributionRequests(db,config,review,clock);
                Assert.Null(await requests.ReadOrRequestAsync(application,tenant,false,true,default));
                Assert.Equal(MembershipUsageOutcome.NotActive,(await new EfMembershipUsageService(db,config,review).UseAsync(tenant,purchase,application,now,default,true)).Outcome);
                var receiptId=Guid.NewGuid();
                db.ExternalTransactions.Add(new ExternalTransactionRow{Id=receiptId,Provider="fixture-authoritative-membership-receipt",
                    OperationType=EfCustomerRevenuePostingService.MembershipReceiptOperation,
                    AggregateType=EfCustomerRevenuePostingService.MembershipAggregate,AggregateId=purchase,
                    Status=ExternalTransactionStatus.Succeeded,AmountRial=1000m,Currency="IRR",
                    IdempotencyKey=$"fixture-membership:{receiptId:D}",ExternalReference=$"fixture-membership:{receiptId:D}",CreatedAtUtc=now,UpdatedAtUtc=now});
                await db.SaveChangesAsync();
                await new EfCustomerRevenuePostingService(db).PostMembershipAsync(receiptId,purchase,tenant,now);
            }
            await using(var db=Db())
            {
                var review=new EfBankManualReview(db,config,clock);
                var service=new EfMembershipUsageService(db,config,review);
                Assert.Equal(MembershipUsageOutcome.NotReady,(await service.UseAsync(tenant,purchase,application,now)).Outcome);
                Assert.Equal(MembershipUsageOutcome.Used,(await service.UseAsync(tenant,purchase,application,now,default,true)).Outcome);
                Assert.Equal(MembershipUsageOutcome.Existing,(await service.UseAsync(tenant,purchase,application,now,default,true)).Outcome);
            }
            Guid request;
            await using(var db=Db())
            {
                var review=new EfBankManualReview(db,config,clock);
                var requests=new EfBoundInitialContributionRequests(db,config,review,clock);
                Assert.Null(await requests.ReadOrRequestAsync(application,admin,false,true,default));
                Assert.Null(await requests.ReadOrRequestAsync(application,admin,true,true,default));
                var candidate=await requests.ReadOrRequestAsync(application,tenant,false,false,default);
                Assert.Equal("ReadyToRequest",candidate!.State);
                var created=await requests.ReadOrRequestAsync(application,tenant,false,true,default);
                request=created!.RequestId!.Value;Assert.Equal("PaymentRequested",created.State);
                Assert.Equal(request,(await requests.ReadOrRequestAsync(application,tenant,false,true,default))!.RequestId);
                Assert.False(await db.ExternalTransactions.AnyAsync(e=>e.AggregateId==request));
            }
            var dbFactory=new MonthlyPaymentLegPlanningIntegrationTests.TestDbFactory(connectionString);
            var accounting=new MonthlyPaymentLegPlanningIntegrationTests.FixtureAccounting();
            var intent=new ApprovedPaymentIntent(request,Guid.NewGuid(),contract,ApprovedPaymentPurpose.TenantContribution,
                new PaymentPartyBinding(PaymentPartyKind.Tenant,tenant,Guid.NewGuid()),new PaymentPartyBinding(PaymentPartyKind.CharKhooneSettlement,settlement,Guid.NewGuid()),
                contribution,"IRR","fixture-unconnected-contribution-provider",ProviderPaymentMode.GatewayCollection);
            var modes=new HashSet<ProviderPaymentMode>{ProviderPaymentMode.GatewayCollection};
            var wrong=intent with {AmountRial=contribution-1m};
            var wrongStore=new EfApprovedPaymentExecutionStore(dbFactory,new MonthlyPaymentLegPlanningIntegrationTests.FixtureExecutionAuthority(wrong),accounting,clock);
            Assert.Equal(PaymentExecutionClaimKind.MissingOrUnauthorized,(await wrongStore.ClaimAsync(request,wrong.Provider,modes,default)).Kind);
            var store=new EfApprovedPaymentExecutionStore(dbFactory,new MonthlyPaymentLegPlanningIntegrationTests.FixtureExecutionAuthority(intent),accounting,clock);
            Assert.Equal(PaymentExecutionClaimKind.FirstSubmission,(await store.ClaimAsync(request,intent.Provider,modes,default)).Kind);
            await using(var db=Db())Assert.Null(await new EfBoundInitialContributionRequests(db,config,new EfBankManualReview(db,config,clock),clock).ReadOrRequestAsync(application,admin,true,true,default));
            Assert.True(await store.RecordAsync(intent,new PaymentExecutionEvidence(request,ApprovedPaymentRouting.IdempotencyKey(request),ProviderExecutionStatus.Confirmed,intent.Provider,$"fixture-confirmed:{request:D}"),default));
            Guid placement;
            await using(var db=Db())
            {
                var requests=new EfBoundInitialContributionRequests(db,config,new EfBankManualReview(db,config,clock),clock);
                Assert.Equal("PaymentConfirmed",(await requests.ReadOrRequestAsync(application,tenant,false,false,default))!.State);
                Assert.Equal("ReadyToRequest",(await requests.ReadOrRequestAsync(application,admin,true,false,default))!.State);
                var created=await requests.ReadOrRequestAsync(application,admin,true,true,default);
                placement=created!.RequestId!.Value;Assert.Equal("PaymentRequested",created.State);
                Assert.Equal(placement,(await requests.ReadOrRequestAsync(application,admin,true,true,default))!.RequestId);
            }
            var placementIntent=new ApprovedPaymentIntent(placement,Guid.NewGuid(),contract,ApprovedPaymentPurpose.BrokeragePlacement,
                new PaymentPartyBinding(PaymentPartyKind.CharKhooneSettlement,settlement,Guid.NewGuid()),new PaymentPartyBinding(PaymentPartyKind.Brokerage,brokerage,Guid.NewGuid()),
                contribution,"IRR","fixture-unconnected-placement-provider",ProviderPaymentMode.AuthorizedTransfer);
            var transferModes=new HashSet<ProviderPaymentMode>{ProviderPaymentMode.AuthorizedTransfer};
            var wrongPlacement=placementIntent with {Source=placementIntent.Source with{PartyId=Guid.NewGuid()}};
            var incorrect=new EfApprovedPaymentExecutionStore(dbFactory,new MonthlyPaymentLegPlanningIntegrationTests.FixtureExecutionAuthority(wrongPlacement),accounting,clock);
            Assert.Equal(PaymentExecutionClaimKind.MissingOrUnauthorized,(await incorrect.ClaimAsync(placement,wrongPlacement.Provider,transferModes,default)).Kind);
            var placementStore=new EfApprovedPaymentExecutionStore(dbFactory,new MonthlyPaymentLegPlanningIntegrationTests.FixtureExecutionAuthority(placementIntent),accounting,clock);
            Assert.Equal(PaymentExecutionClaimKind.FirstSubmission,(await placementStore.ClaimAsync(placement,placementIntent.Provider,transferModes,default)).Kind);
            Assert.True(await placementStore.RecordAsync(placementIntent,new PaymentExecutionEvidence(placement,ApprovedPaymentRouting.IdempotencyKey(placement),ProviderExecutionStatus.Confirmed,
                placementIntent.Provider,$"fixture-confirmed:{placement:D}"),default));
            await using(var db=Db())
            {
                Assert.Equal(contribution,await db.Database.SqlQuery<decimal>($"""
                  SELECT "AmountRial" AS "Value" FROM public.brokerage_confirmed_resource_movements WHERE "InstructionId"={placement} AND "BrokerageId"={brokerage}
                    AND "ContractId"={contract} AND "Purpose"='BrokeragePlacement'
                  """).SingleAsync());
                Assert.Equal(CreditApplicationStatus.FundingPending,(await db.CreditApplications.SingleAsync(a=>a.Id==application)).Status);
                Assert.False(await db.FrozenPrincipals.AnyAsync(f=>f.ContractId==contract));
                Assert.False(await db.TenantContributions.AnyAsync(f=>f.ContractId==contract));
                Assert.False(await db.TenantContributionFundings.AnyAsync(f=>f.FundingAllocationId==allocation));
            }
        }
        finally {config[feature]=oldFeature;config["AdminCatalog:Enabled"]=oldCatalog;config["MembershipUsage:Enabled"]=oldUsage;}
    }
}
