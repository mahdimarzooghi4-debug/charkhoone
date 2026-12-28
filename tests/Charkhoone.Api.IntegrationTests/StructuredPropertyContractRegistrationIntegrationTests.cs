using System.Text.Json;
using System.Globalization;
using Charkhoone.Application.Contracts;
using Charkhoone.Domain.CreditApplications;
using Charkhoone.Domain.Finance;
using Charkhoone.Infrastructure.Contracts;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public sealed class StructuredPropertyContractRegistrationIntegrationTests(CharkhooneApiFactory factory):IClassFixture<CharkhooneApiFactory>
{
    [Fact]
    public async Task PublicExactStructuredSelectionRequiresAuthoritativeGrossScheduleAndCapturesNoOrganizationDebt()
    {
        await using var isolated=new IsolatedQueueDatabase(factory.ConnectionString);var host=isolated.Factory;await host.MigrateAsync();
        var now=DateTimeOffset.UtcNow;var app=Guid.NewGuid();var tenant=Guid.NewGuid();var owner=Guid.NewGuid();
        var bank=Guid.NewGuid();var brokerage=Guid.NewGuid();var relation=Guid.NewGuid();var planId=Guid.NewGuid();var version=Guid.NewGuid();
        var bankId=$"fixture-structured-registry-{bank:D}";
        await using(var db=CreateDb(host.ConnectionString))
        {
            db.Users.AddRange(new UserRow{Id=tenant,OidcSubject=tenant.ToString("D"),CreatedAtUtc=now},
                new UserRow{Id=owner,OidcSubject=owner.ToString("D"),CreatedAtUtc=now});
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO public.central_bank_directory ("Id","BankId","Name") VALUES({bank},{bankId},'Fixture bank');
                INSERT INTO public.brokerage_partners ("Id","Name","IsActive") VALUES({brokerage},'Fixture brokerage',true);
                INSERT INTO public.central_bank_brokerage_relationships ("Id","BankPartnerId","BrokerageId","AuthorizedBy","AuthorizedAtUtc")
                  VALUES({relation},{bank},{brokerage},{owner},{now});
                """);
            db.BankLoanPlanVersions.Add(new BankLoanPlanVersionRow{Id=version,PlanId=planId,Version="v1",BankId=bankId,Title="Fixture terms",
                InterestTerms="Fixture conditions",Scope=BankLoanPlanScope.Public,Status=BankLoanPlanStatus.Published,TermMonths=12,CreatedAtUtc=now,
                StructuredDetailsJson=JsonSerializer.Serialize(new{scope="Public",termMonths=12,annualRatePercent="23",minFinanceToman="1000000",
                    maxFinanceToman="500000000",totalResourcesToman="1000000000",startsOn=now.AddDays(-1).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),
                    endsOn=now.AddDays(1).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),grades=new[]{"C3"},organizationIds=Array.Empty<Guid>()})});
            db.CreditApplications.Add(new CreditApplicationRow{Id=app,ApplicantUserId=tenant,Status=CreditApplicationStatus.PropertyContractPending,
                BankLoanPlanId=planId,BankLoanPlanVersion="v1",CreatedAtUtc=now,UpdatedAtUtc=now});
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO public.bank_loan_plan_brokerage_bindings ("PlanVersionId","RelationshipId","BankPartnerId","BrokerageId","BoundAtUtc")
                  VALUES({version},{relation},{bank},{brokerage},{now});
                INSERT INTO public.credit_application_brokerage_bindings ("ApplicationId","PlanVersionId","RelationshipId","BankPartnerId","BrokerageId","AcceptedAtUtc")
                  VALUES({app},{version},{relation},{bank},{brokerage},{now});
                """);
        }
        await AssertForBoundCaseAsync(host.ConnectionString,app,tenant,owner,0,now.AddSeconds(1));
    }

    // Also called with an actual previously bound organization consent from
    // OrganizationCaseConsentIntegrationTests, after subsequent revocation.
    internal static async Task AssertForBoundCaseAsync(string connectionString,Guid app,Guid tenant,Guid owner,int share,DateTimeOffset now)
    {
        StructuredPropertyContractSelection expected;
        await using(var db=CreateDb(connectionString))
        {
            expected=(await StructuredContractPayerStore.ReadSelectionAsync(db,app,default))!;
            Assert.NotNull(expected);Assert.Equal(share,expected.OrganizationShareBps);
        }
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{
            ["StructuredPropertyContract:PublicRegistrationEnabled"]="true",["StructuredPropertyContract:OrganizationRegistrationEnabled"]="true"}).Build();
        var disabled=new ConfigurationBuilder().Build();
        var property=Guid.NewGuid();var reference=$"fixture-contract:{app:D}";
        var rows=Enumerable.Range(1,12).Select(i=>new LeaseContractScheduleMonthInput(i,now.AddMonths(i),90_000_000,10_000_000)).ToArray();
        // Gross debtor amount deliberately differs from owner + bank payouts.
        var gross=rows.Select(r=>new StructuredTenantMonthlyPaymentInput(r.ContractMonthNumber,r.DueAtUtc,70_000_001m+r.ContractMonthNumber)).ToArray();
        var due=new StructuredPropertyContractPayerEvidence(expected,"fixture-authoritative-debtor-schedule",gross);
        ExternalPropertyContractEvidenceResponse Response(StructuredPropertyContractPayerEvidence? evidence)=>
            new(ExternalPropertyContractEvidenceStatus.Confirmed,FixtureAdapter.ProviderName,owner,property,1405,6,27,
                1_000_000_000m,30_000_000m,"fixture-owner-beneficiary","fixture-bank-beneficiary",rows,reference,StructuredPayerEvidence:evidence);

        var valid=new FixtureAdapter(request=>{Assert.Equal(expected,request.StructuredSelection);return Response(due);});
        async Task<ReconcilePropertyContractResult> Reconcile(IExternalPropertyContractEvidenceAdapter adapter,IConfiguration settings,DateTimeOffset at)
        {
            await using var db=CreateDb(connectionString);
            var terms=new EfLeaseContractTermsService(db,settings,adapter);
            return await new EfPropertyContractRegistrationService(db,adapter,terms,settings).ReconcileAsync(app,tenant,at);
        }
        Assert.Equal(ReconcilePropertyContractOutcome.InvalidState,(await Reconcile(valid,disabled,now)).Outcome);
        Assert.Equal(0,valid.CallCount); // default off
        Assert.Equal(ReconcilePropertyContractOutcome.InvalidState,(await Reconcile(new UnavailablePropertyContractEvidenceAdapter(),config,now)).Outcome);
        var missing=new FixtureAdapter(request=>Response(null));
        Assert.Equal(ReconcilePropertyContractOutcome.Indeterminate,(await Reconcile(missing,config,now)).Outcome);
        var mismatch=new FixtureAdapter(request=>Response(due with{Selection=expected with{PlanVersionId=Guid.NewGuid()}}));
        Assert.Equal(ReconcilePropertyContractOutcome.Indeterminate,(await Reconcile(mismatch,config,now.AddSeconds(1))).Outcome);
        var incomplete=new FixtureAdapter(request=>Response(due with{TenantMonthlyPayments=gross.Take(11).ToArray()}));
        Assert.Equal(ReconcilePropertyContractOutcome.Indeterminate,(await Reconcile(incomplete,config,now.AddSeconds(2))).Outcome);
        await using(var db=CreateDb(connectionString))
        {
            Assert.False(await db.LeaseContracts.AnyAsync(c=>c.CreditApplicationId==app));
            Assert.Equal(CreditApplicationStatus.PropertyContractPending,(await db.CreditApplications.SingleAsync(a=>a.Id==app)).Status);
        }
        var first=await Reconcile(valid,config,now.AddSeconds(3));
        Assert.Equal(ReconcilePropertyContractOutcome.Registered,first.Outcome);Assert.NotNull(first.Registration);
        var contract=first.Registration!.ContractId;
        await using(var db=CreateDb(connectionString))
        {
            var terms=new EfLeaseContractTermsService(db);
            var snapshot=await terms.GetAsync(contract);
            Assert.NotNull(snapshot);Assert.NotNull(snapshot!.StructuredPayerTerms);
            var payer=snapshot.StructuredPayerTerms!;
            Assert.Equal(expected,payer.Selection);Assert.Equal(due.PayerTermsReference,payer.PayerTermsReference);Assert.Equal(12,payer.Months.Count);
            for(var i=0;i<12;i++)
            {
                var computed=BankPlanFinancialPolicy.SplitMonthlyPayment(gross[i].TenantMonthlyPaymentRial,share);
                Assert.Equal(gross[i].TenantMonthlyPaymentRial,payer.Months[i].TenantMonthlyPaymentRial);
                Assert.Equal(computed.OrganizationRial,payer.Months[i].OrganizationPaymentRial);Assert.Equal(computed.TenantRial,payer.Months[i].TenantPaymentRial);
                Assert.NotEqual(rows[i].OwnerPaymentRial+rows[i].BankInterestRial,payer.Months[i].TenantMonthlyPaymentRial);
            }
            Assert.False(await db.MonthlyObligations.AnyAsync(x=>x.ContractId==contract));
            Assert.False(await db.CreditEligibilityAssessments.AnyAsync(x=>x.CreditApplicationId==app));
            Assert.Equal(CreditApplicationStatus.ExternalChecksPending,(await db.CreditApplications.SingleAsync(a=>a.Id==app)).Status);
            Assert.Throws<Npgsql.PostgresException>(()=>db.Database.ExecuteSqlInterpolated($"""
                UPDATE public.structured_contract_payer_months SET "TenantPaymentRial"=0 WHERE "ContractId"={contract} AND "ContractMonthNumber"=1
                """));
        }
        // Confirmed exact historical read needs no live adapter call or flag.
        var replay=await Reconcile(valid,disabled,now.AddSeconds(4));
        Assert.Equal(ReconcilePropertyContractOutcome.AlreadyRegistered,replay.Outcome);Assert.Equal(contract,replay.Registration!.ContractId);
        Assert.Equal(1,valid.CallCount);
    }

    private static CharkhooneDbContext CreateDb(string cs)=>new(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(cs).Options);
    private sealed class FixtureAdapter(Func<ExternalPropertyContractEvidenceRequest,ExternalPropertyContractEvidenceResponse> response):IStructuredPropertyContractEvidenceAdapter
    {
        public const string ProviderName="integration-structured-contract-fixture";
        public string Provider=>ProviderName;
        public int CallCount{get;private set;}
        public Task<ExternalPropertyContractEvidenceResponse> CheckAsync(ExternalPropertyContractEvidenceRequest request,CancellationToken cancellationToken=default)
        {CallCount++;return Task.FromResult(response(request));}
    }
}
