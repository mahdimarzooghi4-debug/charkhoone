using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Charkhoone.Application.BankFunding;
using Charkhoone.Application.Contracts;
using Charkhoone.Application.Payments;
using Charkhoone.Infrastructure.Payments;
using Npgsql;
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
    [Theory]
    [InlineData(false,false,false)]
    [InlineData(true,false,false)]
    [InlineData(true,true,false)]
    [InlineData(true,false,true)]
    [InlineData(true,true,true)]
    public async Task OperationalManualDecisionsRequireCorrelationAndExactScope(bool correlation,bool decline,bool boundPlan)
    {
        await using var isolated=new IsolatedQueueDatabase(factory.ConnectionString);
        var host=isolated.Factory;await host.MigrateAsync();
        var admin=Guid.NewGuid();var manager=Guid.NewGuid();var applicant=Guid.NewGuid();var owner=Guid.NewGuid();
        var bank=Guid.NewGuid();var foreign=Guid.NewGuid();var nomination=Guid.NewGuid();var app=Guid.NewGuid();var contract=Guid.NewGuid();
        var plan=Guid.NewGuid();var planVersion=Guid.NewGuid();var brokerage=Guid.NewGuid();var relationship=Guid.NewGuid();
        var bankKey=$"fixture-bank-{bank:D}";var foreignKey=$"fixture-bank-{foreign:D}";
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
            db.BankLoanPlanVersions.Add(new BankLoanPlanVersionRow {Id=planVersion,PlanId=plan,Version="public-v1",BankId=bankKey,
                Title="Exact fixture plan",InterestTerms="Trusted persisted terms",Scope=BankLoanPlanScope.Public,Status=BankLoanPlanStatus.Published,
                TermMonths=12,CreatedAtUtc=now.AddDays(-4)});
            db.CreditApplications.Add(new CreditApplicationRow{Id=app,ApplicantUserId=applicant,Status=boundPlan?CreditApplicationStatus.PropertyContractPending:CreditApplicationStatus.DecisionReady,
                BankLoanPlanId=plan,BankLoanPlanVersion="public-v1",CreatedAtUtc=now.AddHours(-4),UpdatedAtUtc=now.AddHours(-1)});
            db.LeaseContracts.Add(new LeaseContractRow {Id=contract,TenantUserId=applicant,OwnerUserId=owner,PropertyId=Guid.NewGuid(),
                CreditApplicationId=app,Status=LeaseContractStatus.Draft,BankLoanPlanId=plan,BankLoanPlanVersion="public-v1",
                CreatedAtUtc=now.AddHours(-3),UpdatedAtUtc=now.AddHours(-2)});
            await db.SaveChangesAsync();
            if(boundPlan)
            {
                // Real immutable binding constraints: the fixture enters the same
                // accepted selection state enforced by the INSERT trigger.
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO brokerage_partners ("Id","Name","IsActive") VALUES ({brokerage},'Exact brokerage fixture',true);
                    INSERT INTO central_bank_brokerage_relationships ("Id","BankPartnerId","BrokerageId","AuthorizedBy","AuthorizedAtUtc")
                      VALUES ({relationship},{bank},{brokerage},{admin},{now.AddDays(-4)});
                    INSERT INTO bank_loan_plan_brokerage_bindings ("PlanVersionId","RelationshipId","BankPartnerId","BrokerageId","BoundAtUtc")
                      VALUES ({planVersion},{relationship},{bank},{brokerage},{now.AddDays(-4)});
                    INSERT INTO credit_application_brokerage_bindings ("ApplicationId","PlanVersionId","RelationshipId","BankPartnerId","BrokerageId","AcceptedAtUtc")
                      VALUES ({app},{planVersion},{relationship},{bank},{brokerage},{now.AddHours(-4)});
                    """);
                (await db.CreditApplications.SingleAsync(x=>x.Id==app)).Status=CreditApplicationStatus.DecisionReady;
                await db.SaveChangesAsync();
            }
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

        var signingKey=Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        var reviewClock=new ReviewClock(now);var forbiddenFund=new ForbiddenFundAdapter();
        using var enabled=host.WithWebHostBuilder(b=>{
            b.UseSetting("CentralPartnerDirectory:BanksEnabled","true");
            b.UseSetting("CentralPartnerDirectory:ManagerNominationsEnabled","true");
            b.UseSetting("BankManualReview:GrantAdministrationEnabled","true");
            b.UseSetting("BankManualReview:Enabled","true");
            b.UseSetting("BankManualReview:CorrelationEnabled",correlation?"true":"false");
            b.UseSetting("BankManualReview:CorrelationKey",signingKey);
            b.UseSetting("BankManualReview:BankIds:0",bankKey);
            b.UseSetting("BankPlanAuthoring:BrokerageBindingEnabled",boundPlan?"true":"false");
            b.UseSetting("BankManualReview:BoundPlanReviewEnabled",boundPlan?"true":"false");
            b.UseSetting("BankFundingRequests:Enabled","true");
            // This boundary test exercises many independent denied and replay requests in one minute.
            // Production limits remain unchanged and have their own integration coverage.
            b.UseSetting("Security:RateLimits:SensitiveMutation:PermitLimit","100");
            b.UseSetting("ExternalAdapters:BankApproval:Mode","Unavailable");
            b.UseSetting("ExternalAdapters:Fund:Mode","Unavailable");
            b.ConfigureServices(s=>{
                s.AddSingleton<IClaimsTransformation>(new FixtureClaims(adminSubject,managerSubject));
                s.AddSingleton<TimeProvider>(reviewClock);
                if(boundPlan)s.AddSingleton<IExternalFundAdapter>(forbiddenFund);
            });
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
            Assert.Equal(correlation,await review.CanReceiveAsync(bankKey,default));
            Assert.False(await review.CanReceiveAsync(foreignKey,default));
            Assert.False(await review.CanReceiveAsync(bankKey.ToUpperInvariant(),default));
            await tx.RollbackAsync();
        }
        Assert.Equal(HttpStatusCode.NotFound,(await wrong.GetAsync(queue)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,(await anon.GetAsync(queue)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await m.GetAsync($"/api/v1/partners/banks/{foreign:D}/manual-review")).StatusCode);

        var after=await customer.GetFromJsonAsync<JsonElement>(summary);
        Assert.Equal(correlation,after.GetProperty("canSend").GetBoolean());
        Assert.Equal(revision,after.GetProperty("revision").GetString());
        if(!correlation)
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable,(await customer.PostAsJsonAsync(confirm,new{revision,confirm=true})).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,(await m.GetAsync(queue)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,(await m.PutAsJsonAsync(queue+$"/{Guid.NewGuid():D}/decision",new{revision,decision="Approved",approvedLoanRial="900000000",decisionReference="fixture",confirm=true})).StatusCode);
            return;
        }
        if(boundPlan)
        {
            var cfg=enabled.Services.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>();
            cfg["BankManualReview:BoundPlanReviewEnabled"]="false";
            Assert.False((await customer.GetFromJsonAsync<JsonElement>(summary)).GetProperty("canSend").GetBoolean());
            Assert.Equal(HttpStatusCode.ServiceUnavailable,(await customer.PostAsJsonAsync(confirm,new{revision,confirm=true})).StatusCode);
            cfg["BankManualReview:BoundPlanReviewEnabled"]="true";
        }
        // Actual applicant consent and normal funding admission, no pre-seeded
        // operational approval or synthetic correlation.
        Assert.Equal(HttpStatusCode.OK,(await customer.PostAsJsonAsync(confirm,new{revision,confirm=true})).StatusCode);
        var queueResponse=await m.GetAsync(queue);Assert.Equal(HttpStatusCode.OK,queueResponse.StatusCode);
        Assert.True(queueResponse.Headers.CacheControl?.NoStore);
        var raw=await queueResponse.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Private tenant",raw);Assert.DoesNotContain("09123334456",raw);
        using var parsed=JsonDocument.Parse(raw);
        var item=Assert.Single(parsed.RootElement.GetProperty("items").EnumerateArray());
        var approval=item.GetProperty("approvalId").GetGuid();var reference=item.GetProperty("bankReference").GetString()!;
        Assert.True(EfBankManualReview.ValidReferenceCode(reference));
        Assert.Equal(revision,item.GetProperty("revision").GetString());Assert.False(item.GetProperty("decisionRecorded").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound,(await m.GetAsync(queue+$"/{approval:D}/decision")).StatusCode);
        var foreignApp=Guid.NewGuid();var foreignApproval=Guid.NewGuid();var foreignPlan=Guid.NewGuid();
        await using(var db=new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(host.ConnectionString).Options))
        {
            Assert.Equal(approval,(await db.BankApprovals.SingleAsync(x=>x.CreditApplicationId==app)).Id);
            Assert.False(await db.FundingAllocations.AnyAsync(x=>x.CreditApplicationId==app));
            db.BankLoanPlanVersions.Add(new BankLoanPlanVersionRow {Id=Guid.NewGuid(),PlanId=foreignPlan,Version="public-v1",BankId=foreignKey,
                Title="Foreign fixture plan",InterestTerms="Trusted persisted terms",Scope=BankLoanPlanScope.Public,Status=BankLoanPlanStatus.Published,
                TermMonths=12,CreatedAtUtc=now.AddDays(-4)});
            db.CreditApplications.Add(new CreditApplicationRow{Id=foreignApp,ApplicantUserId=applicant,Status=CreditApplicationStatus.BankApprovalPending,
                BankLoanPlanId=foreignPlan,BankLoanPlanVersion="public-v1",CreatedAtUtc=now.AddHours(-4),UpdatedAtUtc=now.AddHours(-1)});
            db.BankApprovals.Add(new BankApprovalRow{Id=foreignApproval,CreditApplicationId=foreignApp,
                Provider=EfBankManualReview.ProviderName,Status="Indeterminate",MaximumEligibleLoanRial=1_100_000_000m,
                IdempotencyKey=$"bank-approval:{foreignApp:D}:v1",CreatedAtUtc=now,UpdatedAtUtc=now});
            await db.SaveChangesAsync();
        }
        var decision=decline?"Declined":"Approved";string? amount=decline?null:"900000000";
        Task<HttpResponseMessage> Decide(HttpClient client,Guid id,string rev,string? amt,string bankRef,CancellationToken ct=default)=>
            client.PutAsJsonAsync(queue+$"/{id:D}/decision",new{revision=rev,decision,approvedLoanRial=amt,decisionReference=bankRef,confirm=true},ct);
        // Reject foreign IDs without taking the other applicant's row lock.
        await using(var lockDb=new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(host.ConnectionString).Options))
        await using(var held=await lockDb.Database.BeginTransactionAsync())
        {
            _=await lockDb.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM credit_applications WHERE "Id"={foreignApp} FOR UPDATE""").SingleAsync();
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5));
            Assert.Equal(HttpStatusCode.NotFound,(await Decide(m,foreignApproval,revision,amount,reference,timeout.Token)).StatusCode);
            await held.RollbackAsync();
        }
        Assert.Equal(HttpStatusCode.BadRequest,(await m.PutAsJsonAsync(queue+$"/{approval:D}/decision",
            new{revision,decision,approvedLoanRial=amount,decisionReference=reference,confirm=false})).StatusCode);
        reviewClock.UtcNow=reviewClock.UtcNow.AddDays(8);
        var expiredReference=reference;
        Assert.Equal(HttpStatusCode.Conflict,(await Decide(m,approval,revision,amount,expiredReference)).StatusCode);
        await using(var retry=enabled.Services.CreateAsyncScope())
        {
            var funding=retry.ServiceProvider.GetRequiredService<IBankFundingService>();
            Assert.Equal(ProcessBankFundingOutcome.BankApprovalIndeterminate,(await funding.ProcessAsync(app,applicant,reviewClock.UtcNow)).Outcome);
        }
        using(var renewed=JsonDocument.Parse(await m.GetStringAsync(queue)))
            reference=Assert.Single(renewed.RootElement.GetProperty("items").EnumerateArray()).GetProperty("bankReference").GetString()!;
        Assert.NotEqual(expiredReference,reference);
        Assert.Equal(HttpStatusCode.Conflict,(await Decide(m,approval,revision,amount,expiredReference)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await Decide(m,approval,new string('f',64),amount,reference)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await Decide(m,approval,revision,amount,"CKMR-"+new string('f',32))).StatusCode);
        if(!decline)Assert.Equal(HttpStatusCode.Conflict,(await Decide(m,approval,revision,"1100000001",reference)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await Decide(wrong,approval,revision,amount,reference)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await Decide(customer,approval,revision,amount,reference)).StatusCode);
        if(boundPlan)
        {
            // A failure in the immediate exact bound reflection must roll back
            // the signed decision itself. Same input is then safely retryable.
            var refusing=new RejectBoundReflectionService();
            using var failing=enabled.WithWebHostBuilder(b=>b.ConfigureServices(s=>s.AddSingleton<IBankFundingService>(refusing)));
            using var failingManager=failing.CreateClient();
            failingManager.DefaultRequestHeaders.Add("X-Test-Subject",managerSubject);
            Assert.Equal(HttpStatusCode.Conflict,(await Decide(failingManager,approval,revision,amount,reference)).StatusCode);
            Assert.Equal(1,refusing.Calls);
            await using var verifyDb=new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(host.ConnectionString).Options);
            Assert.False(await verifyDb.Database.SqlQuery<bool>($"""
                SELECT EXISTS(SELECT 1 FROM bank_manual_review_decisions WHERE "ApprovalId"={approval}) AS "Value"
                """).SingleAsync());
            Assert.Equal("Indeterminate",(await verifyDb.BankApprovals.SingleAsync(x=>x.Id==approval)).Status);
            Assert.False(await verifyDb.FundingAllocations.AnyAsync(x=>x.CreditApplicationId==app));
        }
        Assert.Equal(HttpStatusCode.OK,(await Decide(m,approval,revision,amount,reference)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await Decide(m,approval,revision,amount,reference)).StatusCode);
        if(!decline)Assert.Equal(HttpStatusCode.Conflict,(await Decide(m,approval,revision,"800000000",reference)).StatusCode);
        var receipt=await m.GetFromJsonAsync<JsonElement>(queue+$"/{approval:D}/decision");
        Assert.Equal(reference,receipt.GetProperty("bankReference").GetString());
        Assert.Equal(decision,receipt.GetProperty("decision").GetString());
        Assert.Equal(HttpStatusCode.NotFound,(await wrong.GetAsync(queue+$"/{approval:D}/decision")).StatusCode);
        var configuration=enabled.Services.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>();
        configuration["BankManualReview:CorrelationKey"]=Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        try
        {
            Assert.Equal(HttpStatusCode.NotFound,(await m.GetAsync(queue+$"/{approval:D}/decision")).StatusCode);
            await using var stopped=enabled.Services.CreateAsyncScope();
            var funding=stopped.ServiceProvider.GetRequiredService<IBankFundingService>();
            Assert.Equal(ProcessBankFundingOutcome.InvalidState,(await funding.ProcessAsync(app,applicant,reviewClock.UtcNow)).Outcome);
        }
        finally{configuration["BankManualReview:CorrelationKey"]=signingKey;}
        await using(var db=new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(host.ConnectionString).Options))
        {
            // The bound path applies the signed decision in the same API
            // transaction without needing the worker. Legacy is unchanged.
            Assert.Equal(boundPlan&&!decline,await db.FundingAllocations.AnyAsync(x=>x.CreditApplicationId==app));
            Assert.False(await db.FrozenPrincipals.AnyAsync(x=>x.ContractId==contract));
            Assert.Equal(boundPlan?decision:"Indeterminate",(await db.BankApprovals.SingleAsync(x=>x.Id==approval)).Status);
            Assert.Equal(boundPlan?(decline?CreditApplicationStatus.Rejected:CreditApplicationStatus.FundingPending):
                CreditApplicationStatus.BankApprovalPending,(await db.CreditApplications.SingleAsync(x=>x.Id==app)).Status);
            Assert.Equal(1,await db.AuditEvents.CountAsync(x=>x.AggregateId==approval&&x.Action=="bank_manual_decision_recorded"));
        }
        await using(var services=enabled.Services.CreateAsyncScope())
        {
            var funding=services.ServiceProvider.GetRequiredService<IBankFundingService>();
            var result=await funding.ProcessAsync(app,applicant,reviewClock.UtcNow.AddMinutes(2));
            if(decline)Assert.Equal(boundPlan?ProcessBankFundingOutcome.InvalidState:ProcessBankFundingOutcome.BankDeclined,result.Outcome);
            else if(boundPlan)
            {
                Assert.Equal(ProcessBankFundingOutcome.AwaitingDestinationAwareFunding,result.Outcome);
                Assert.Equal(CreditApplicationStatus.FundingPending,result.Funding!.ApplicationStatus);
                Assert.Equal(900_000_000m,result.Funding.BankApprovedLoanRial);
                Assert.Null(result.Funding.FundReference);
            }
            else Assert.NotEqual(ProcessBankFundingOutcome.Funded,result.Outcome);
        }
        var fundingRequest=queue+$"/{approval:D}/funding-payment-request";
        Guid? canonicalRequest=null;
        if(boundPlan&&!decline)
        {
            await BoundInitialContributionIntegrationProof.AssertAsync(host.ConnectionString,configuration,reviewClock,app,applicant,admin,brokerage);
            Assert.Equal(HttpStatusCode.Forbidden,(await customer.GetAsync(fundingRequest)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,(await wrong.GetAsync(fundingRequest)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,(await m.GetAsync($"/api/v1/partners/banks/{foreign:D}/manual-review/{approval:D}/funding-payment-request")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest,(await m.PostAsJsonAsync(fundingRequest,new {amountRial="1",brokerageId=foreign})).StatusCode);
            configuration["BankFundingRequests:Enabled"]="false";
            Assert.Equal(HttpStatusCode.NotFound,(await m.GetAsync(fundingRequest)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,(await m.PostAsync(fundingRequest,null)).StatusCode);
            configuration["BankFundingRequests:Enabled"]="true";
            var candidate=await m.GetAsync(fundingRequest);
            Assert.Equal(HttpStatusCode.OK,candidate.StatusCode);Assert.True(candidate.Headers.CacheControl!.NoStore);
            var view=await candidate.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("ReadyToRequest",view.GetProperty("state").GetString());Assert.Equal(JsonValueKind.Null,view.GetProperty("requestId").ValueKind);
            Assert.Equal(brokerage,view.GetProperty("brokerageId").GetGuid());Assert.Equal("900000000",view.GetProperty("amountRial").GetString());
            // A stale consent cannot create a new canonical payment request.
            await using(var invalid=new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(host.ConnectionString).Options))
            {
                var oldConsent=await invalid.Database.SqlQuery<string>($"""SELECT bank_consent_revision AS "Value" FROM public.customer_intake_summaries WHERE application_id={app}""").SingleAsync();
                var different=new string('b',64);
                Assert.NotEqual(oldConsent,different);
                await invalid.Database.ExecuteSqlInterpolatedAsync($"""UPDATE public.customer_intake_summaries SET bank_consent_revision={different} WHERE application_id={app}""");
                Assert.Equal(HttpStatusCode.NotFound,(await m.PostAsync(fundingRequest,null)).StatusCode);
                await invalid.Database.ExecuteSqlInterpolatedAsync($"""UPDATE public.customer_intake_summaries SET bank_consent_revision={oldConsent} WHERE application_id={app}""");
            }
            var posted=await Task.WhenAll(m.PostAsync(fundingRequest,null),m.PostAsync(fundingRequest,null));
            foreach(var response in posted)Assert.Equal(HttpStatusCode.OK,response.StatusCode);
            var one=await posted[0].Content.ReadFromJsonAsync<JsonElement>();var two=await posted[1].Content.ReadFromJsonAsync<JsonElement>();
            canonicalRequest=one.GetProperty("requestId").GetGuid();
            Assert.Equal(canonicalRequest.Value,two.GetProperty("requestId").GetGuid());
            Assert.Equal("PaymentRequested",one.GetProperty("state").GetString());
            var replay=await m.GetFromJsonAsync<JsonElement>(fundingRequest);
            Assert.Equal(canonicalRequest.Value,replay.GetProperty("requestId").GetGuid());
            await using(var proofDb=new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(host.ConnectionString).Options))
            {
                Assert.Equal(1,await proofDb.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM bank_funding_payment_requests WHERE "BankApprovalId"={approval}""").SingleAsync());
                Assert.Equal(1,await proofDb.AuditEvents.CountAsync(x=>x.AggregateId==canonicalRequest.Value&&x.Action=="bank_funding_payment_requested"));
                Assert.False(await proofDb.ExternalTransactions.AnyAsync(x=>x.AggregateId==canonicalRequest.Value));
                Assert.Equal(0,await proofDb.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM approved_payment_execution_claims WHERE "InstructionId"={canonicalRequest.Value}""").SingleAsync());
                Assert.Equal("23514",(await Assert.ThrowsAsync<PostgresException>(()=>proofDb.Database.ExecuteSqlInterpolatedAsync($"""UPDATE bank_funding_payment_requests SET "AmountRial"=2 WHERE "Id"={canonicalRequest.Value}"""))).SqlState);
                var intent=new ApprovedPaymentIntent(canonicalRequest.Value,Guid.NewGuid(),contract,ApprovedPaymentPurpose.BankFunding,
                    new PaymentPartyBinding(PaymentPartyKind.Bank,bank,Guid.NewGuid()),new PaymentPartyBinding(PaymentPartyKind.Brokerage,brokerage,Guid.NewGuid()),900_000_000m,"IRR","fixture-unconnected-provider",ProviderPaymentMode.AuthorizedTransfer);
                Assert.True(await BankFundingRequestExecutionBinding.MatchesAsync(proofDb,intent,default));
                Assert.False(await BankFundingRequestExecutionBinding.MatchesAsync(proofDb,intent with { InstructionId=Guid.NewGuid() },default));
                Assert.False(await BankFundingRequestExecutionBinding.MatchesAsync(proofDb,intent with { AmountRial=1m },default));
                Assert.False(await BankFundingRequestExecutionBinding.MatchesAsync(proofDb,intent with { Destination=intent.Destination with{PartyId=foreign} },default));
                Assert.False(await BankFundingRequestExecutionBinding.MatchesAsync(proofDb,intent with { ApprovalId=approval },default));
                Assert.False(await BankFundingRequestExecutionBinding.MatchesAsync(proofDb,intent with { Purpose=ApprovedPaymentPurpose.BrokeragePlacement },default));
                await using var exactTx=await proofDb.Database.BeginTransactionAsync();
                Assert.True(await BankFundingRequestExecutionBinding.IsCurrentAsync(proofDb,intent,default));
                await exactTx.CommitAsync();
                // Now use the exact persisted request with a separate synthetic
                // execution authority/finalizer in the isolated integration DB.
                // No live provider or real debit occurs. Wrong source must fail
                // both through the store and at the database claim guard.
                var dbFactory=new MonthlyPaymentLegPlanningIntegrationTests.TestDbFactory(host.ConnectionString);
                var modes=new HashSet<ProviderPaymentMode>{ProviderPaymentMode.AuthorizedTransfer};
                var wrongSource=intent with { Source=intent.Source with { PartyId=foreign } };
                var wrongStore=new EfApprovedPaymentExecutionStore(dbFactory,new MonthlyPaymentLegPlanningIntegrationTests.FixtureExecutionAuthority(wrongSource),
                    new MonthlyPaymentLegPlanningIntegrationTests.FixtureAccounting(),reviewClock);
                Assert.Equal(PaymentExecutionClaimKind.MissingOrUnauthorized,(await wrongStore.ClaimAsync(wrongSource.InstructionId,wrongSource.Provider,modes,default)).Kind);
                Assert.False(await proofDb.ExternalTransactions.AnyAsync(x=>x.AggregateId==canonicalRequest.Value));
                await using(var invalidClaimDb=await dbFactory.CreateDbContextAsync())
                await using(var invalidClaimTx=await invalidClaimDb.Database.BeginTransactionAsync())
                {
                    var current=reviewClock.UtcNow;
                    var external=new ExternalTransactionRow{Id=Guid.NewGuid(),Provider=wrongSource.Provider,OperationType="approved_payment_execution",
                        AggregateType="ApprovedPaymentIntent",AggregateId=wrongSource.InstructionId,Status=Charkhoone.Domain.Payments.ExternalTransactionStatus.Pending,
                        AmountRial=wrongSource.AmountRial,Currency="IRR",IdempotencyKey=ApprovedPaymentRouting.IdempotencyKey(wrongSource.InstructionId),CreatedAtUtc=current,UpdatedAtUtc=current};
                    invalidClaimDb.ExternalTransactions.Add(external);await invalidClaimDb.SaveChangesAsync();
                    var invalid=await Assert.ThrowsAsync<PostgresException>(()=>invalidClaimDb.Database.ExecuteSqlInterpolatedAsync($"""
                        INSERT INTO public.approved_payment_execution_claims
                         ("InstructionId","ExternalTransactionId","ApprovalId","ContractId","Purpose","SourceKind","SourcePartyId","SourceAccountBindingId",
                          "DestinationKind","DestinationPartyId","DestinationAccountBindingId","AmountRial","Currency","Provider","Mode","CreatedAtUtc")
                        VALUES ({wrongSource.InstructionId},{external.Id},{wrongSource.ApprovalId},{wrongSource.ContractId},{wrongSource.Purpose.ToString()},
                          {wrongSource.Source.Kind.ToString()},{wrongSource.Source.PartyId},{wrongSource.Source.VerifiedAccountBindingId},
                          {wrongSource.Destination.Kind.ToString()},{wrongSource.Destination.PartyId},{wrongSource.Destination.VerifiedAccountBindingId},
                          {wrongSource.AmountRial},{wrongSource.Currency},{wrongSource.Provider},{wrongSource.Mode.ToString()},{current})
                        """));
                    Assert.Equal("23514",invalid.SqlState);
                    await invalidClaimTx.RollbackAsync();
                }
                var store=new EfApprovedPaymentExecutionStore(dbFactory,new MonthlyPaymentLegPlanningIntegrationTests.FixtureExecutionAuthority(intent),
                    new MonthlyPaymentLegPlanningIntegrationTests.FixtureAccounting(),reviewClock);
                Assert.Equal(PaymentExecutionClaimKind.FirstSubmission,(await store.ClaimAsync(intent.InstructionId,intent.Provider,modes,default)).Kind);
                // A request and even a reserved claim are not a received resource.
                Assert.Equal(0,await proofDb.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM public.brokerage_confirmed_resource_movements WHERE "InstructionId"={intent.InstructionId}""").SingleAsync());
                var confirmed=new PaymentExecutionEvidence(intent.InstructionId,ApprovedPaymentRouting.IdempotencyKey(intent.InstructionId),
                    ProviderExecutionStatus.Confirmed,intent.Provider,"fixture-signed-bank-funding-"+intent.InstructionId.ToString("D"));
                Assert.True(await store.RecordAsync(intent,confirmed,default));
                Assert.Equal(PaymentExecutionOutcome.Reconciled,(await store.ClaimAsync(intent.InstructionId,intent.Provider,modes,default)).TerminalOutcome);
                Assert.Equal(900_000_000m,await proofDb.Database.SqlQuery<decimal>($"""
                    SELECT "AmountRial" AS "Value" FROM public.brokerage_confirmed_resource_movements
                    WHERE "InstructionId"={intent.InstructionId} AND "BrokerageId"={brokerage} AND "CaseId"={app}
                      AND "ContractId"={contract} AND "Purpose"='BankFunding' AND "SourceKind"='Bank'
                    """).SingleAsync());
                Assert.Equal(900_000_000m,await proofDb.Database.SqlQuery<decimal>($"""
                    SELECT "AmountRial" AS "Value" FROM public.shared_confirmed_bank_payments
                    WHERE "Id"={intent.InstructionId} AND "BankPartnerId"={bank} AND "CaseReference"={app}
                      AND "ContractId"={contract} AND "Purpose"='BankFunding'
                    """).SingleAsync());
                Assert.Equal(0,await proofDb.Database.SqlQuery<int>($"""
                    SELECT count(*)::int AS "Value" FROM public.shared_confirmed_bank_payments
                    WHERE "Id"={intent.InstructionId} AND "BankPartnerId"={foreign}
                    """).SingleAsync());
                Assert.Equal(900_000_000m,await proofDb.Database.SqlQuery<decimal>($"""
                    SELECT "AmountRial" AS "Value" FROM public.shared_confirmed_admin_payments
                    WHERE "Id"={intent.InstructionId} AND "Purpose"='BankFunding'
                    """).SingleAsync());
            }
        }
        else
        {
            Assert.Equal(HttpStatusCode.NotFound,(await m.GetAsync(fundingRequest)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,(await m.PostAsync(fundingRequest,null)).StatusCode);
        }
        await using(var db=new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(host.ConnectionString).Options))
        {
            Assert.False(await db.FrozenPrincipals.AnyAsync(x=>x.ContractId==contract));
            if(decline)Assert.False(await db.FundingAllocations.AnyAsync(x=>x.CreditApplicationId==app));
            else if(boundPlan)
            {
                var allocation=await db.FundingAllocations.SingleAsync(x=>x.CreditApplicationId==app);
                Assert.Equal(900_000_000m,allocation.BankApprovedLoanRial);
                Assert.Equal(1_100_000_000m,allocation.TenantContributionRial);
                Assert.False(await db.FundPrincipalFreezes.AnyAsync(x=>x.FundingAllocationId==allocation.Id));
                Assert.Equal(brokerage,(await BankPlanBrokerageBinding.ReadForFundingAsync(db,contract,allocation.Id,default))!.BrokerageId);
            }
            Assert.Equal(decision,(await db.BankApprovals.SingleAsync(x=>x.Id==approval)).Status);
        }
        if(boundPlan&&!decline)
        {
            await using(var replay=enabled.Services.CreateAsyncScope())
            {
                var funding=replay.ServiceProvider.GetRequiredService<IBankFundingService>();
                Assert.Equal(ProcessBankFundingOutcome.AwaitingDestinationAwareFunding,(await funding.ProcessAsync(app,applicant,reviewClock.UtcNow.AddMinutes(3))).Outcome);
            }
            // Revocation cannot fall through to the generic legacy fund adapter.
            await using(var db=new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(host.ConnectionString).Options))
            {
                Assert.Equal(NominationOutcome.Existing,await BankPlanBrokerageBinding.RevokeAsync(db,bank,relationship,admin,reviewClock.UtcNow.AddMinutes(4),default));
            }
            await using(var revoked=enabled.Services.CreateAsyncScope())
            {
                var funding=revoked.ServiceProvider.GetRequiredService<IBankFundingService>();
                Assert.Equal(ProcessBankFundingOutcome.InvalidState,(await funding.ProcessAsync(app,applicant,reviewClock.UtcNow.AddMinutes(5))).Outcome);
            }
            Assert.Equal(0,forbiddenFund.Calls);
            Assert.Equal(HttpStatusCode.NotFound,(await m.GetAsync(fundingRequest)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,(await m.PostAsync(fundingRequest,null)).StatusCode);
            // Revocation blocks new payment authority without erasing a confirmed
            // historical resource from the immutable shared ledger projection.
            await using(var history=new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(host.ConnectionString).Options))
                Assert.Equal(900_000_000m,await history.Database.SqlQuery<decimal>($"""
                    SELECT "AmountRial" AS "Value" FROM public.shared_confirmed_bank_payments
                    WHERE "Id"={canonicalRequest!.Value} AND "BankPartnerId"={bank}
                    """).SingleAsync());
        }
        Assert.Equal(HttpStatusCode.OK,(await m.GetAsync(queue+$"/{approval:D}/decision")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await Decide(m,approval,revision,amount,reference)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await a.PostAsync(grant+"/revoke",null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await m.GetAsync(queue)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await m.GetAsync(queue+$"/{approval:D}/decision")).StatusCode);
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
    private sealed class ReviewClock(DateTimeOffset utcNow):TimeProvider
    {public DateTimeOffset UtcNow {get;set;}=utcNow;public override DateTimeOffset GetUtcNow()=>UtcNow;}
    private sealed class RejectBoundReflectionService:IBankFundingService
    {
        public int Calls {get;private set;}
        public Task<ProcessBankFundingResult> ProcessAsync(Guid applicationId,Guid applicantUserId,DateTimeOffset occurredAtUtc,CancellationToken cancellationToken=default)
            =>throw new InvalidOperationException("The manager endpoint must not call generic funding.");
        public Task<bool> ApplyBoundManualDecisionAsync(Guid applicationId,Guid applicantUserId,Guid approvalId,Guid planVersionId,
            DateTimeOffset occurredAtUtc,CancellationToken cancellationToken=default)
        {Calls++;return Task.FromResult(false);}
    }
    private sealed class ForbiddenFundAdapter:IExternalFundAdapter
    {
        public string Provider=>"fixture-forbidden-fund";
        public int Calls {get;private set;}
        public Task<FundPrincipalFreezeResponse> FreezePrincipalAsync(FundPrincipalFreezeRequest request,CancellationToken cancellationToken=default)
        {Calls++;throw new InvalidOperationException("Bound manual review must not call a fund provider.");}
        public Task<FundTenantContributionResponse> CheckTenantContributionAsync(FundTenantContributionRequest request,CancellationToken cancellationToken=default)
        {Calls++;throw new InvalidOperationException("Bound manual review must not call a fund provider.");}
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
