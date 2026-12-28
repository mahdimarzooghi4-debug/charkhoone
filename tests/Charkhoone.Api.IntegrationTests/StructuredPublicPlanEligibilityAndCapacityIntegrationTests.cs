using Charkhoone.Application.Contracts;
using Charkhoone.Application.CreditEligibility;
using Charkhoone.Domain.CreditApplications;
using Charkhoone.Domain.Finance;
using Charkhoone.Infrastructure.Contracts;
using Charkhoone.Infrastructure.CreditApplications;
using Charkhoone.Infrastructure.CreditEligibility;
using Charkhoone.Infrastructure.Partners;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;
public sealed class StructuredPublicPlanEligibilityAndCapacityIntegrationTests(CharkhooneApiFactory factory):IClassFixture<CharkhooneApiFactory>
{
    [Fact]
    public async Task VerifiedGradeAndExactInterestAndCapacityAcrossVersionsConstrainApproval()
    {
        await using var isolated=new IsolatedQueueDatabase(factory.ConnectionString);
        var host=isolated.Factory;await host.MigrateAsync();
        var now=DateTimeOffset.UtcNow;var owner=Guid.NewGuid();var bank=Guid.NewGuid();var brokerage=Guid.NewGuid();var relationship=Guid.NewGuid();
        var planId=Guid.NewGuid();var planVersion=Guid.NewGuid();var key=$"fixture-structured-capacity-{bank:D}";
        var cfg=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{
            ["BankPlanAuthoring:BrokerageBindingEnabled"]="true",["BankPlanAuthoring:StructuredPublicationEnabled"]="true",
            ["BankPlanAuthoring:StructuredPublicSelectionEnabled"]="true",["StructuredPropertyContract:PublicRegistrationEnabled"]="true"}).Build();
        CharkhooneDbContext Db()=>new(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(host.ConnectionString).Options);
        const decimal approved=300_000_000m,previousAllocation=500_000_000m,deposit=1_000_000_000m;
        var details=new BankPlanDraftDetails("Public",12,"12","10000000","50000000","100000000",
            now.AddDays(-2).ToString("yyyy-MM-dd"),now.AddDays(2).ToString("yyyy-MM-dd"),["A1","C3"],[]);
        await using(var db=Db())
        {
            db.Users.Add(new UserRow{Id=owner,OidcSubject=owner.ToString("D"),CreatedAtUtc=now});await db.SaveChangesAsync();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO central_bank_directory ("Id","BankId","Name") VALUES({bank},{key},'Fixture bank');
                INSERT INTO brokerage_partners ("Id","Name","IsActive") VALUES({brokerage},'Fixture brokerage',true);
                """);
            Assert.Equal(NominationOutcome.Created,await BankPlanBrokerageBinding.AuthorizeAsync(db,bank,relationship,brokerage,owner,now,default));
            db.BankLoanPlanVersions.AddRange(new BankLoanPlanVersionRow{Id=planVersion,PlanId=planId,Version="v2",BankId=key,Title="Exact structured plan",
                InterestTerms="Fixture only",Scope=BankLoanPlanScope.Public,Status=BankLoanPlanStatus.Published,TermMonths=12,CreatedAtUtc=now,StructuredDetailsJson=details.CanonicalJson()},
                new BankLoanPlanVersionRow{Id=Guid.NewGuid(),PlanId=planId,Version="v1",BankId=key,Title="Prior terms",
                InterestTerms="Fixture only",Scope=BankLoanPlanScope.Public,Status=BankLoanPlanStatus.Retired,TermMonths=12,CreatedAtUtc=now.AddDays(-5)});
            var historicalApp=Guid.NewGuid();var historicalContract=Guid.NewGuid();var historicalUser=Guid.NewGuid();
            db.Users.Add(new UserRow{Id=historicalUser,OidcSubject=historicalUser.ToString("D"),CreatedAtUtc=now});
            db.CreditApplications.Add(new CreditApplicationRow{Id=historicalApp,ApplicantUserId=historicalUser,Status=CreditApplicationStatus.ApprovedFunded,
                BankLoanPlanId=planId,BankLoanPlanVersion="v1",CreatedAtUtc=now,UpdatedAtUtc=now});
            db.LeaseContracts.Add(new LeaseContractRow{Id=historicalContract,CreditApplicationId=historicalApp,TenantUserId=historicalUser,OwnerUserId=owner,
                PropertyId=Guid.NewGuid(),Status=Charkhoone.Domain.Contracts.LeaseContractStatus.Draft,BankLoanPlanId=planId,BankLoanPlanVersion="v1",CreatedAtUtc=now,UpdatedAtUtc=now});
            db.FundingAllocations.Add(new FundingAllocationRow{Id=Guid.NewGuid(),CreditApplicationId=historicalApp,ContractId=historicalContract,
                BankLoanPlanId=planId,BankLoanPlanVersion="v1",BankId=key,FullDepositEquivalentRial=deposit,MaximumEligibleLoanRial=previousAllocation,
                BankApprovedLoanRial=previousAllocation,TenantContributionRial=deposit-previousAllocation,CreatedAtUtc=now,UpdatedAtUtc=now});
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO bank_loan_plan_brokerage_bindings ("PlanVersionId","RelationshipId","BankPartnerId","BrokerageId","BoundAtUtc")
                VALUES({planVersion},{relationship},{bank},{brokerage},{now})
                """);
        }

        async Task<(Guid App,Guid User,Guid Contract)> Case(string grade,bool eligible)
        {
            var app=Guid.NewGuid();var user=Guid.NewGuid();var property=Guid.NewGuid();
            await using(var db=Db())
            {
                db.Users.Add(new UserRow{Id=user,OidcSubject=user.ToString("D"),CreatedAtUtc=now});
                db.CreditApplications.Add(new CreditApplicationRow{Id=app,ApplicantUserId=user,Status=CreditApplicationStatus.PlanSelectionPending,CreatedAtUtc=now,UpdatedAtUtc=now});
                await db.SaveChangesAsync();
            }
            var marker=new Evidence(owner,property,now,approved,deposit);
            await using(var db=Db())
            {
                var selection=await new EfCreditApplicationService(db,cfg,marker).SelectBankLoanPlanAsync(app,user,planId,"v2",now,default,true);
                Assert.Equal(Charkhoone.Application.CreditApplications.SelectBankLoanPlanOutcome.Selected,selection.Outcome);
            }
            Guid contract;
            await using(var db=Db())
            {
                var result=await new EfPropertyContractRegistrationService(db,marker,new EfLeaseContractTermsService(db,cfg,marker),cfg).ReconcileAsync(app,user,now.AddSeconds(1));
                Assert.Equal(ReconcilePropertyContractOutcome.Registered,result.Outcome);
                contract=result.Registration!.ContractId;
            }
            var external=new Grade(grade);
            await using(var db=Db())
            {
                var result=await new EfCreditEligibilityService(db,external,cfg).EvaluateAsync(app,user,now.AddSeconds(2));
                Assert.Equal(EvaluateCreditEligibilityOutcome.Applied,result.Outcome);
                Assert.Equal(eligible?CreditApplicationStatus.DecisionReady:CreditApplicationStatus.Rejected,result.Eligibility!.ApplicationStatus);
                if(eligible)Assert.Equal(500_000_000m,result.Eligibility.MaximumEligibleLoanRial);
                else Assert.Null(result.Eligibility.MaximumEligibleLoanRial);
            }
            Assert.Equal(1,external.CallCount);
            return(app,user,contract);
        }

        var first=await Case("A1",true);var second=await Case("A1",true);var rejected=await Case("B1",false);
        await using(var db=Db())
        {
            // The first validated approval consumes capacity only in the same bank-lock
            // transaction which inserts its allocation. No payment or provider dispatch.
            await using var tx=await db.Database.BeginTransactionAsync();
            var plan=await db.BankLoanPlanVersions.SingleAsync(p=>p.Id==planVersion);
            var contract=await db.LeaseContracts.SingleAsync(c=>c.Id==first.Contract);
            var eligibility=await db.CreditEligibilityAssessments.SingleAsync(e=>e.CreditApplicationId==first.App);
            Assert.False(await StructuredPublicPlanPolicy.ValidApprovedAmountAsync(db,plan,contract,eligibility,approved-1_000L,default));
            Assert.True(await StructuredPublicPlanPolicy.ValidApprovedAmountAsync(db,plan,contract,eligibility,approved,default));
            db.FundingAllocations.Add(new FundingAllocationRow{Id=Guid.NewGuid(),CreditApplicationId=first.App,ContractId=first.Contract,
                BankLoanPlanId=planId,BankLoanPlanVersion="v2",BankId=key,FullDepositEquivalentRial=deposit,MaximumEligibleLoanRial=eligibility.MaximumEligibleLoanRial!.Value,
                BankApprovedLoanRial=approved,TenantContributionRial=deposit-approved,CreatedAtUtc=now,UpdatedAtUtc=now});
            await db.SaveChangesAsync();await tx.CommitAsync();
        }
        await using(var db=Db())
        {
            // This subsequent same-bank approval must see committed capacity
            // from both the prior version and first current-version case.
            await using var tx=await db.Database.BeginTransactionAsync();
            var plan=await db.BankLoanPlanVersions.SingleAsync(p=>p.Id==planVersion);
            var contract=await db.LeaseContracts.SingleAsync(c=>c.Id==second.Contract);
            var eligibility=await db.CreditEligibilityAssessments.SingleAsync(e=>e.CreditApplicationId==second.App);
            Assert.False(await StructuredPublicPlanPolicy.ValidApprovedAmountAsync(db,plan,contract,eligibility,approved,default));
            Assert.False(await db.FundingAllocations.AnyAsync(a=>a.CreditApplicationId==second.App||a.CreditApplicationId==rejected.App));
        }
    }

    private sealed class Grade(string grade):IExternalCreditGradeAdapter
    {
        public string Provider=>"fixture-verified-grade";
        public int CallCount{get;private set;}
        public Task<ExternalCreditGradeResponse> CheckAsync(ExternalCreditGradeRequest request,CancellationToken cancellationToken=default)
        {CallCount++;return Task.FromResult(new ExternalCreditGradeResponse(ExternalCreditResultStatus.Valid,Provider,grade,$"fixture-grade:{request.AssessmentId:D}"));}
    }

    private sealed class Evidence(Guid owner,Guid property,DateTimeOffset now,decimal approved,decimal deposit):IStructuredPropertyContractEvidenceAdapter
    {
        public string Provider=>"fixture-authoritative-contract";
        public Task<ExternalPropertyContractEvidenceResponse> CheckAsync(ExternalPropertyContractEvidenceRequest request,CancellationToken cancellationToken=default)
        {
            var interest=BankPlanFinancialPolicy.MonthlyBankInterest(approved,12m);
            var rows=Enumerable.Range(1,12).Select(i=>new LeaseContractScheduleMonthInput(i,now.AddMonths(i),90_000_000m,interest)).ToArray();
            var gross=rows.Select(r=>new StructuredTenantMonthlyPaymentInput(r.ContractMonthNumber,r.DueAtUtc,r.OwnerPaymentRial+r.BankInterestRial)).ToArray();
            var structured=new StructuredPropertyContractPayerEvidence(request.StructuredSelection!,"fixture-schedule",gross);
            return Task.FromResult(new ExternalPropertyContractEvidenceResponse(ExternalPropertyContractEvidenceStatus.Confirmed,Provider,owner,property,1405,6,27,
                deposit,0,"fixture-owner","fixture-bank",rows,$"fixture-contract:{request.CreditApplicationId:D}",StructuredPayerEvidence:structured));
        }
    }
}
