using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Charkhoone.Application.BankFunding;
using Charkhoone.Application.Contracts;
using Charkhoone.Domain.Contracts;
using Charkhoone.Domain.CreditApplications;
using Charkhoone.Domain.Finance;
using Charkhoone.Infrastructure.CreditApplications;
using Charkhoone.Infrastructure.Partners;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public sealed class BankManualReviewIntegrationTests(CharkhooneApiFactory factory):IClassFixture<CharkhooneApiFactory>
{
    [Fact]
    public async Task OperationalManualDecisionsRemainBlockedAndCandidateDomainIsScoped()
    {
        await using var isolated=new IsolatedQueueDatabase(factory.ConnectionString);
        var host=isolated.Factory;await host.MigrateAsync();
        var admin=Guid.NewGuid();var manager=Guid.NewGuid();var applicant=Guid.NewGuid();var owner=Guid.NewGuid();
        var bank=Guid.NewGuid();var foreign=Guid.NewGuid();var nomination=Guid.NewGuid();var app=Guid.NewGuid();var contract=Guid.NewGuid();
        var plan=Guid.NewGuid();var bankKey=$"fixture-bank-{bank:D}";var foreignKey=$"fixture-bank-{foreign:D}";
        var adminSubject=$"review-admin-{admin:D}";var managerSubject=manager.ToString("D");var applicantSubject=$"private-customer-{applicant:D}";
        var now=DateTimeOffset.UtcNow;
        await using(var db=new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(host.ConnectionString).Options))
        {
            db.Users.AddRange(new[]{(admin,adminSubject),(manager,managerSubject),(applicant,applicantSubject),(owner,$"private-owner-{owner:D}")}.
              Select(x=>new UserRow{Id=x.Item1,OidcSubject=x.Item2,CreatedAtUtc=now.AddDays(-4)}));
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO central_bank_directory ("Id","BankId","Name") VALUES
                ({bank},{bankKey},'Review bank'),({foreign},{foreignKey},'Foreign bank')
                """);
            var hash=Guid.NewGuid().ToString("N")+Guid.NewGuid().ToString("N");
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO central_account_provisioning
                  ("Id","Category","BankId","ActorId","PayloadHash","UsernameHash","ExpectedMobile","State","Subject",
                   "RequestedAtUtc","CompletedAtUtc","ActivationState","ActivationActorId","ActivationRequestedAtUtc","ActivationCompletedAtUtc")
                VALUES ({Guid.NewGuid()},'bank-manager',{bank},{admin},{hash},{hash},'09123334456','created',{manager},
                  {now},{now},'activated',{admin},{now},{now})
                """);
            db.BankLoanPlanVersions.Add(new BankLoanPlanVersionRow {Id=Guid.NewGuid(),PlanId=plan,Version="public-v1",BankId=bankKey,
                Title="Exact fixture plan",InterestTerms="Trusted persisted terms",Scope=BankLoanPlanScope.Public,Status=BankLoanPlanStatus.Published,
                TermMonths=12,CreatedAtUtc=now.AddDays(-4)});
            db.CreditApplications.Add(new CreditApplicationRow{Id=app,ApplicantUserId=applicant,Status=CreditApplicationStatus.DecisionReady,
                BankLoanPlanId=plan,BankLoanPlanVersion="public-v1",CreatedAtUtc=now.AddHours(-4),UpdatedAtUtc=now.AddHours(-1)});
            db.LeaseContracts.Add(new LeaseContractRow {Id=contract,TenantUserId=applicant,OwnerUserId=owner,PropertyId=Guid.NewGuid(),
                CreditApplicationId=app,Status=LeaseContractStatus.Draft,BankLoanPlanId=plan,BankLoanPlanVersion="public-v1",
                CreatedAtUtc=now.AddHours(-3),UpdatedAtUtc=now.AddHours(-2)});
            await db.SaveChangesAsync();
        }
        await using(var services=host.Services.CreateAsyncScope())
        {
            var service=services.ServiceProvider.GetRequiredService<ILeaseContractTermsService>();
            var captured=await service.CaptureAsync(new CaptureLeaseContractTermsCommand(contract,1405,6,27,
                1_000_000_000m,30_000_000m,"fixture-owner-beneficiary","fixture-bank-beneficiary",$"manual-review:{contract:D}",
                Enumerable.Range(1,12).Select(i=>new LeaseContractScheduleMonthInput(i,now.AddDays(10).AddMonths(i-1),90_000_000m,10_000_000m)).ToArray()),
                now.AddMinutes(-45));
            Assert.Equal(CaptureLeaseContractTermsOutcome.Captured,captured.Outcome);
        }
        await using(var db=new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(host.ConnectionString).Options))
        {
            db.CreditEligibilityAssessments.Add(new CreditEligibilityAssessmentRow {Id=Guid.NewGuid(),CreditApplicationId=app,
                Provider="fixture-credit-grade",Status="Valid",ExternalSubGrade="A1",FullDepositEquivalentRial=2_000_000_000m,
                LoanRatio=0.55m,MaximumEligibleLoanRial=1_100_000_000m,IdempotencyKey=$"credit-grade:{app:D}:v1",
                ExternalReference="fixture-grade",AttemptCount=1,CreatedAtUtc=now.AddMinutes(-30),UpdatedAtUtc=now.AddMinutes(-30)});
            await db.SaveChangesAsync();
            var rev=Guid.NewGuid();
            var fields=new Dictionary<string,CustomerIntakeSummary.Field>{["trackingCode"]=new("1234567890123",1),["owner"]=new("Private owner",1),
              ["tenant"]=new("Private tenant",1),["start"]=new("1405/06/27",1),["end"]=new("1406/06/27",1),
              ["depositRial"]=new("1000000000",1),["rentRial"]=new("30000000",1)};
            var cipher=CustomerIntakeSummary.Encrypt(app,applicant,rev,fields,new byte[32]);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
              INSERT INTO public.customer_intake_summaries(application_id,user_id,revision,ciphertext,confirmed_at)
              VALUES({app},{applicant},{rev},{cipher},{now})
              """);
        }

        using var enabled=host.WithWebHostBuilder(b=>{
            b.UseSetting("CentralPartnerDirectory:BanksEnabled","true");
            b.UseSetting("CentralPartnerDirectory:ManagerNominationsEnabled","true");
            b.UseSetting("BankManualReview:GrantAdministrationEnabled","true");
            b.UseSetting("BankManualReview:Enabled","true");
            b.UseSetting("BankManualReview:BankIds:0",bankKey);
            b.UseSetting("ExternalAdapters:BankApproval:Mode","Unavailable");
            b.UseSetting("ExternalAdapters:Fund:Mode","Unavailable");
            b.ConfigureServices(s=>s.AddSingleton<IClaimsTransformation>(new FixtureClaims(adminSubject,managerSubject)));
        });
        await using(var routes=enabled.Services.CreateAsyncScope())
        {
            var selection=routes.ServiceProvider.GetRequiredService<BankApprovalAdapterSelection>();
            var existing=routes.ServiceProvider.GetRequiredService<IExternalBankApprovalAdapter>();
            Assert.Equal(EfBankManualReview.ProviderName,selection.ForBank(bankKey).Provider);
            Assert.Same(existing,selection.ForBank(foreignKey));
            Assert.Same(existing,selection.ForBank(bankKey.ToUpperInvariant()));
            Assert.Equal("unconfigured",existing.Provider);
        }
        HttpClient Client(string subject){var c=enabled.CreateClient();c.DefaultRequestHeaders.Add("X-Test-Subject",subject);return c;}
        using var a=Client(adminSubject);using var m=Client(managerSubject);using var customer=Client(applicantSubject);
        using var wrong=Client(managerSubject);wrong.DefaultRequestHeaders.Add("X-Test-Phone","09120001122");wrong.DefaultRequestHeaders.Add("X-Test-Phone-Verified","true");
        using var anon=enabled.CreateClient();
        var nom=$"/api/v1/admin/banks/{bank:D}/manager-nominations/{nomination:D}";
        var grant=nom+"/manual-review-grant";
        var queue=$"/api/v1/partners/banks/{bank:D}/manual-review";
        var summary=$"/api/v1/customer/contract-intake/{app:D}/bank-summary";
        var confirm=$"/api/v1/customer/contract-intake/{app:D}/bank-confirm";
        Assert.Equal(HttpStatusCode.Created,(await a.PutAsJsonAsync(nom,new {userId=manager})).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await m.GetAsync(queue)).StatusCode);
        var before=await customer.GetFromJsonAsync<JsonElement>(summary);
        Assert.False(before.GetProperty("canSend").GetBoolean());
        var revision=before.GetProperty("revision").GetString()!;
        Assert.Equal(HttpStatusCode.ServiceUnavailable,(await customer.PostAsJsonAsync(confirm,new{revision,confirm=true})).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await m.PutAsync(grant,null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await a.PutAsync(grant,null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await a.PutAsync(grant,null)).StatusCode);
        await using(var routes=enabled.Services.CreateAsyncScope())
        {
            var review=routes.ServiceProvider.GetRequiredService<EfBankManualReview>();
            var db=routes.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
            await using var tx=await db.Database.BeginTransactionAsync();
            Assert.True(await review.CanReceiveAsync(bankKey,default));
            Assert.False(await review.CanReceiveAsync(foreignKey,default));
            Assert.False(await review.CanReceiveAsync(bankKey.ToUpperInvariant(),default));
            await tx.RollbackAsync();
        }
        Assert.Equal(HttpStatusCode.NotFound,(await wrong.GetAsync(queue)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,(await anon.GetAsync(queue)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await m.GetAsync($"/api/v1/partners/banks/{foreign:D}/manual-review")).StatusCode);

        var after=await customer.GetFromJsonAsync<JsonElement>(summary);
        // Missing genuine bank-facing correlation contract is a code-level
        // operational stop, even with exact mapping, consent and grant flags.
        Assert.False(EfBankManualReview.OperationalDecisionsReady());
        Assert.False(after.GetProperty("canSend").GetBoolean());
        Assert.Equal(revision,after.GetProperty("revision").GetString());
        Assert.Equal(HttpStatusCode.ServiceUnavailable,(await customer.PostAsJsonAsync(confirm,new{revision,confirm=true})).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await m.GetAsync(queue)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await m.PutAsJsonAsync(queue+$"/{Guid.NewGuid():D}/decision",new{revision,decision="Approved",approvedLoanRial="900000000",decisionReference="fixture"})).StatusCode);

        // Seed an isolated candidate solely for domain verification. No HTTP
        // confirmation or operational funding service may submit it.
        var approval=Guid.NewGuid();var foreignApp=Guid.NewGuid();var foreignApproval=Guid.NewGuid();var foreignPlan=Guid.NewGuid();
        await using(var db=new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(host.ConnectionString).Options))
        {
            Assert.False(await db.BankApprovals.AnyAsync(x=>x.CreditApplicationId==app));
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE customer_intake_summaries SET bank_consent_revision={revision},bank_consent_at={now}
                WHERE application_id={app} AND user_id={applicant}
                """);
            var application=await db.CreditApplications.SingleAsync(x=>x.Id==app);
            application.Status=CreditApplicationStatus.BankApprovalPending;
            db.BankLoanPlanVersions.Add(new BankLoanPlanVersionRow {Id=Guid.NewGuid(),PlanId=foreignPlan,Version="public-v1",BankId=foreignKey,
                Title="Foreign fixture plan",InterestTerms="Trusted persisted terms",Scope=BankLoanPlanScope.Public,Status=BankLoanPlanStatus.Published,
                TermMonths=12,CreatedAtUtc=now.AddDays(-4)});
            db.CreditApplications.Add(new CreditApplicationRow{Id=foreignApp,ApplicantUserId=applicant,Status=CreditApplicationStatus.BankApprovalPending,
                BankLoanPlanId=foreignPlan,BankLoanPlanVersion="public-v1",CreatedAtUtc=now.AddHours(-4),UpdatedAtUtc=now.AddHours(-1)});
            BankApprovalRow SeedApproval(Guid id,Guid applicationId)=>new(){Id=id,CreditApplicationId=applicationId,
                Provider=EfBankManualReview.ProviderName,Status="Indeterminate",MaximumEligibleLoanRial=1_100_000_000m,
                IdempotencyKey=$"bank-approval:{applicationId:D}:v1",CreatedAtUtc=now,UpdatedAtUtc=now};
            db.BankApprovals.AddRange(SeedApproval(approval,app),SeedApproval(foreignApproval,foreignApp));
            await db.SaveChangesAsync();
        }
        await using(var services=enabled.Services.CreateAsyncScope())
        {
            var review=services.ServiceProvider.GetRequiredService<EfBankManualReview>();
            const string phone="09123334456";
            var list=await review.ReadQueueAsync(bank,manager,managerSubject,phone,1,20,default);
            var item=Assert.Single(list!.Items);
            Assert.Equal(approval,item.ApprovalId);Assert.Equal(revision,item.Revision);
            Assert.Null(await review.ReadQueueAsync(bank,manager,managerSubject,"09120001122",1,20,default));
            Assert.Null(await review.ReadQueueAsync(foreign,manager,managerSubject,phone,1,20,default));
            Task<ManualBankDecisionOutcome> Decide(Guid id,string rev,string amount,string reference,CancellationToken ct=default)=>
                review.DecideAsync(bank,manager,managerSubject,phone,id,rev,"Approved",amount,reference,now,ct);
            // Foreign ID should be rejected without waiting for its row lock.
            await using(var lockDb=new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(host.ConnectionString).Options))
            await using(var held=await lockDb.Database.BeginTransactionAsync())
            {
                _=await lockDb.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM credit_applications WHERE "Id"={foreignApp} FOR UPDATE""").SingleAsync();
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5));
                Assert.Equal(ManualBankDecisionOutcome.NotFound,await Decide(foreignApproval,revision,"900000000","official-fixture",timeout.Token));
                await held.RollbackAsync();
            }
            Assert.Equal(ManualBankDecisionOutcome.Conflict,await Decide(approval,new string('f',64),"900000000","official-fixture"));
            Assert.Equal(ManualBankDecisionOutcome.Conflict,await Decide(approval,revision,"1100000001","official-fixture"));
            Assert.Equal(ManualBankDecisionOutcome.NotFound,await review.DecideAsync(bank,manager,managerSubject,"09120001122",approval,revision,"Approved","900000000","official-fixture",now,default));
            Assert.Equal(ManualBankDecisionOutcome.Recorded,await Decide(approval,revision,"900000000","official-fixture"));
            Assert.Equal(ManualBankDecisionOutcome.Existing,await Decide(approval,revision,"900000000","official-fixture"));
            Assert.Equal(ManualBankDecisionOutcome.Conflict,await Decide(approval,revision,"800000000","official-fixture"));
            var request=new BankApprovalRequest(approval,app,applicant,plan,"public-v1",bankKey,1_100_000_000m);
            var adapter=services.ServiceProvider.GetRequiredService<ManualBankApprovalAdapter>();
            Assert.Equal(BankApprovalDecisionStatus.Indeterminate,(await adapter.CheckAsync(request)).Status);
            var db=services.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
            await using var tx=await db.Database.BeginTransactionAsync();
            _=await db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM credit_applications WHERE "Id"={app} FOR UPDATE""").SingleAsync();
            // The immutable candidate is still examinable internally in tests.
            var evidence=await review.CurrentResponseAsync(request,default);
            Assert.Equal(BankApprovalDecisionStatus.Approved,evidence.Status);
            Assert.Equal(900_000_000m,evidence.ApprovedLoanRial);
            await tx.RollbackAsync();
        }
        await using(var services=enabled.Services.CreateAsyncScope())
        {
            // Merely pre-seeding domain evidence cannot bypass the operational stop.
            var funding=services.ServiceProvider.GetRequiredService<IBankFundingService>();
            var result=await funding.ProcessAsync(app,applicant,now.AddMinutes(2));
            Assert.Equal(ProcessBankFundingOutcome.InvalidState,result.Outcome);
        }
        await using(var db=new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(host.ConnectionString).Options))
        {
            Assert.False(await db.FundingAllocations.AnyAsync(x=>x.CreditApplicationId==app));
            Assert.False(await db.FrozenPrincipals.AnyAsync(x=>x.ContractId==contract));
            Assert.Equal("Indeterminate",(await db.BankApprovals.SingleAsync(x=>x.Id==approval)).Status);
            Assert.Equal(CreditApplicationStatus.BankApprovalPending,(await db.CreditApplications.SingleAsync(x=>x.Id==app)).Status);
            Assert.Equal(1,await db.AuditEvents.CountAsync(x=>x.AggregateId==approval&&x.Action=="bank_manual_decision_recorded"));
        }
        Assert.Equal(HttpStatusCode.NoContent,(await a.PostAsync(grant+"/revoke",null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await m.GetAsync(queue)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await a.PutAsync(grant,null)).StatusCode);
    }
    [Fact]
    public async Task MappingDoesNotReplaceExistingAdapterAndDisabledManualBankCannotFallback()
    {
        const string mapped="exact-manual-bank";
        // Register a stand-in for an existing configured adapter purely to verify
        // routing identity. No external operation or financial response is made.
        var existing=new ExistingRecordingAdapter();
        using var host=factory.WithWebHostBuilder(b=>{
            b.UseSetting("BankManualReview:Enabled","false");
            b.UseSetting("BankManualReview:BankIds:0",mapped);
            b.ConfigureServices(s=>s.AddSingleton<IExternalBankApprovalAdapter>(existing));
        });
        await using var scope=host.Services.CreateAsyncScope();
        var router=scope.ServiceProvider.GetRequiredService<BankApprovalAdapterSelection>();
        Assert.Same(existing,router.ForBank("configured-existing-bank"));
        Assert.Same(existing,router.ForBank(mapped.ToUpperInvariant()));
        var manual=router.ForBank(mapped);
        Assert.Equal(EfBankManualReview.ProviderName,manual.Provider);
        var review=scope.ServiceProvider.GetRequiredService<EfBankManualReview>();
        Assert.False(await review.CanReceiveAsync(mapped,default));
        Assert.False(await review.CanReceiveAsync("configured-existing-bank",default));
        Assert.Equal(0,existing.Calls);
    }
    private sealed class ExistingRecordingAdapter:IExternalBankApprovalAdapter
    {
        public string Provider=>"fixture-existing-provider";
        public int Calls {get;private set;}
        public Task<BankApprovalResponse> CheckAsync(BankApprovalRequest request,CancellationToken cancellationToken=default)
        {Calls++;throw new InvalidOperationException("Routing tests must not invoke a provider.");}
    }
    private sealed class FixtureClaims(string admin,string manager):IClaimsTransformation
    {
        public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal p)
        {
            if(p.Identity is ClaimsIdentity id)
            {
                if(p.FindFirstValue("sub")==admin&&!p.HasClaim(x=>x.Type=="realm_access"))
                    id.AddClaim(new Claim("realm_access","""{"roles":["platform-admin"]}"""));
                if(p.FindFirstValue("sub")==manager&&!p.HasClaim(x=>x.Type=="charkhoone_roles"))
                {
                    id.AddClaim(new Claim("charkhoone_roles","bank-staff"));
                    if(!p.HasClaim(x=>x.Type=="phone_number_verified"))id.AddClaim(new Claim("phone_number_verified","true"));
                    if(!p.HasClaim(x=>x.Type=="phone_number"))id.AddClaim(new Claim("phone_number","09123334456"));
                }
            }
            return Task.FromResult(p);
        }
    }
}
