using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Charkhoone.Application.Payments;
using Charkhoone.Infrastructure.Payments;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Npgsql;

namespace Charkhoone.Api.IntegrationTests;

public sealed class BrokerageMonthlyProfitIntegrationTests(CharkhooneApiFactory factory):IClassFixture<CharkhooneApiFactory>
{
    private sealed class FixedClock(DateTimeOffset now):TimeProvider {public override DateTimeOffset GetUtcNow()=>now;}
    public sealed class Binding {public Guid BrokerageId{get;set;}public Guid BankPartnerId{get;set;}public Guid ApplicationId{get;set;}}
    private sealed class FixtureRoles:IClaimsTransformation
    {
        public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal p)
        {
            if(p.Identity is ClaimsIdentity id){
                var sub=p.FindFirstValue("sub");
                if(sub?.StartsWith("profit-test-admin-",StringComparison.Ordinal)==true)id.AddClaim(new Claim("realm_access","{\"roles\":[\"platform-admin\"]}"));
                if(sub?.StartsWith("profit-test-manager-",StringComparison.Ordinal)==true)id.AddClaim(new Claim("charkhoone_roles","brokerage-staff-manager"));
            }
            return Task.FromResult(p);
        }
    }

    [Fact]
    public async Task ConfirmedResourceProjectionAndMonthlyReportAreExactScopedReplaySafeAndNotMoneyMovement()
    {
        await using var isolated=new IsolatedQueueDatabase(factory.ConnectionString);
        await isolated.Factory.MigrateAsync();
        var dbFactory=new MonthlyPaymentLegPlanningIntegrationTests.TestDbFactory(isolated.Factory.ConnectionString);
        var historical=new DateTimeOffset(2026,10,12,12,0,0,TimeSpan.Zero);
        var now=new DateTimeOffset(2026,12,27,12,0,0,TimeSpan.Zero);
        var moneyClock=new FixedClock(historical);var apiClock=new FixedClock(now);
        var contract=await MonthlyPaymentLegPlanningIntegrationTests.SeedContractAsync(dbFactory,historical.AddDays(-1));
        await using var db=await dbFactory.CreateDbContextAsync();
        var bound=await db.Database.SqlQuery<Binding>($"""
            SELECT b."BrokerageId",b."BankPartnerId",b."ApplicationId" FROM public.credit_application_brokerage_bindings b
            JOIN public.lease_contracts l ON l."CreditApplicationId"=b."ApplicationId" WHERE l."Id"={contract}
            """).SingleAsync();
        var manager=Guid.NewGuid();var foreignManager=Guid.NewGuid();var viewer=Guid.NewGuid();var admin=Guid.NewGuid();var foreign=Guid.NewGuid();
        string ManagerSubject(Guid id)=>"profit-test-manager-"+id.ToString("D");
        var adminSub="profit-test-admin-"+admin.ToString("D");
        db.Users.AddRange(new UserRow{Id=manager,OidcSubject=ManagerSubject(manager),CreatedAtUtc=historical},
            new UserRow{Id=foreignManager,OidcSubject=ManagerSubject(foreignManager),CreatedAtUtc=historical},
            new UserRow{Id=viewer,OidcSubject=ManagerSubject(viewer),CreatedAtUtc=historical},
            new UserRow{Id=admin,OidcSubject=adminSub,CreatedAtUtc=historical});
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO public.brokerage_partners ("Id","Name","IsActive") VALUES({foreign},'Other brokerage',true);
            INSERT INTO public.brokerage_staff ("BrokerageId","UserId","Role","IsActive","UpdatedAtUtc") VALUES
                ({bound.BrokerageId},{manager},'manager',true,{historical}),({bound.BrokerageId},{viewer},'viewer',true,{historical}),
                ({foreign},{foreignManager},'manager',true,{historical})
            """);
        var settlement=Guid.NewGuid();
        async Task<ApprovedPaymentIntent> Transfer(ApprovedPaymentPurpose purpose,PaymentPartyKind sourceKind,Guid source,
            PaymentPartyKind destinationKind,Guid destination,decimal amount,bool confirmed=true,bool authorized=true)
        {
            var intent=new ApprovedPaymentIntent(Guid.NewGuid(),Guid.NewGuid(),contract,purpose,
                new(sourceKind,source,Guid.NewGuid()),new(destinationKind,destination,Guid.NewGuid()),amount,"IRR",
                "fixture-profit-provider",ProviderPaymentMode.AuthorizedTransfer);
            var store=new EfApprovedPaymentExecutionStore(dbFactory,new MonthlyPaymentLegPlanningIntegrationTests.FixtureExecutionAuthority(intent),
                new MonthlyPaymentLegPlanningIntegrationTests.FixtureAccounting(),moneyClock);
            Assert.Equal(authorized?PaymentExecutionClaimKind.FirstSubmission:PaymentExecutionClaimKind.MissingOrUnauthorized,
                (await store.ClaimAsync(intent.InstructionId,intent.Provider,
                    new HashSet<ProviderPaymentMode>{ProviderPaymentMode.AuthorizedTransfer},default)).Kind);
            if(confirmed&&authorized)Assert.True(await store.RecordAsync(intent,new(intent.InstructionId,ApprovedPaymentRouting.IdempotencyKey(intent.InstructionId),
                ProviderExecutionStatus.Confirmed,intent.Provider,"fixture-"+intent.InstructionId.ToString("D")),default));
            return intent;
        }
        WebApplicationFactory<Program> Setup(bool enabled)=>isolated.Factory.WithWebHostBuilder(builder=>{
            builder.UseSetting("BrokerageStaff:Enabled","true");builder.UseSetting("BrokeragePortal:Enabled","true");
            builder.UseSetting("BrokerageMonthlyProfit:Enabled",enabled.ToString());builder.UseSetting("BrokeragePlatformRevenue:Enabled",enabled.ToString());
            builder.ConfigureServices(s=>{s.AddTransient<IClaimsTransformation,FixtureRoles>();s.AddSingleton<TimeProvider>(apiClock);});
        });
        static HttpClient Signed(WebApplicationFactory<Program> h,string subject){var c=h.CreateClient();c.DefaultRequestHeaders.Add("X-Test-Subject",subject);return c;}
        using var host=Setup(true);using var offHost=Setup(false);
        using var managerClient=Signed(host,ManagerSubject(manager));using var outsider=Signed(host,ManagerSubject(foreignManager));
        using var viewerClient=Signed(host,ManagerSubject(viewer));using var adminClient=Signed(host,adminSub);
        using var off=Signed(offHost,ManagerSubject(manager));using var anonymous=host.CreateClient();
        var own=$"/api/v1/brokerages/{bound.BrokerageId:D}";var central=$"/api/v1/admin/brokerages/{bound.BrokerageId:D}";
        var reportId=Guid.NewGuid();
        object Input(Guid id,string amount="30",int month=8)=>new{id,persianYear=1405,persianMonth=month,profitRial=amount,reportedRatePercent="2.8"};
        Assert.Equal(HttpStatusCode.Unauthorized,(await anonymous.GetAsync(own+"/resources")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await off.GetAsync(own+"/resources")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await outsider.GetAsync(own+"/resources")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await viewerClient.GetAsync(own+"/resources")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await managerClient.GetAsync(central+"/resources")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await managerClient.PostAsJsonAsync(own+"/monthly-profits",Input(reportId))).StatusCode);
        var noResources=await managerClient.GetFromJsonAsync<JsonElement>(own+"/resources");Assert.False(noResources.GetProperty("hasConfirmedResources").GetBoolean());

        // This fixture proves the resource and report API, not a signed bank review.
        // Confirmed bank-source resources are covered by the real bound review/request
        // fixture in BankManualReviewIntegrationTests. An arbitrary bound funding
        // claim without that canonical request must now be rejected.
        await Transfer(ApprovedPaymentPurpose.BankFunding,PaymentPartyKind.Bank,bound.BankPartnerId,PaymentPartyKind.Brokerage,bound.BrokerageId,1000,authorized:false);
        await Transfer(ApprovedPaymentPurpose.BrokeragePlacement,PaymentPartyKind.CharKhooneSettlement,settlement,PaymentPartyKind.Brokerage,bound.BrokerageId,1000);
        await Transfer(ApprovedPaymentPurpose.BrokeragePlacement,PaymentPartyKind.CharKhooneSettlement,settlement,PaymentPartyKind.Brokerage,bound.BrokerageId,200);
        await Transfer(ApprovedPaymentPurpose.BrokerageReturn,PaymentPartyKind.Brokerage,bound.BrokerageId,PaymentPartyKind.CharKhooneSettlement,settlement,30);
        await Transfer(ApprovedPaymentPurpose.BrokeragePlacement,PaymentPartyKind.CharKhooneSettlement,settlement,PaymentPartyKind.Brokerage,bound.BrokerageId,1234,false);
        await Transfer(ApprovedPaymentPurpose.BankFunding,PaymentPartyKind.Bank,Guid.NewGuid(),PaymentPartyKind.Brokerage,bound.BrokerageId,4567,authorized:false);
        var data=await managerClient.GetFromJsonAsync<JsonElement>(own+"/resources");
        Assert.Equal("0",data.GetProperty("bankInRial").GetString());Assert.Equal("1200",data.GetProperty("settlementInRial").GetString());
        Assert.Equal("30",data.GetProperty("recordedReturnRial").GetString());Assert.Equal("1170",data.GetProperty("netRecordedRial").GetString());
        Assert.Equal(3,data.GetProperty("items").GetArrayLength());
        Assert.All(data.GetProperty("items").EnumerateArray(),r=>{Assert.Equal(contract,r.GetProperty("contractId").GetGuid());Assert.Equal(bound.ApplicationId,r.GetProperty("caseId").GetGuid());});
        var exported=await managerClient.GetFromJsonAsync<JsonElement>(own+"/resources/export");
        Assert.Equal(bound.BrokerageId,exported.GetProperty("scopeId").GetGuid());
        Assert.Equal("brokerage-resources",exported.GetProperty("report").GetString());
        Assert.Equal(3,exported.GetProperty("rows").GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound,(await outsider.GetAsync(own+"/resources/export")).StatusCode);
        var adminData=await adminClient.GetFromJsonAsync<JsonElement>(central+"/resources");
        Assert.Equal("1170",adminData.GetProperty("netRecordedRial").GetString());
        Assert.Equal(HttpStatusCode.Conflict,(await managerClient.PostAsJsonAsync(own+"/monthly-profits",Input(Guid.NewGuid(),month:10))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await managerClient.PostAsJsonAsync(own+"/monthly-profits",Input(Guid.NewGuid(),"30.5"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await outsider.PostAsJsonAsync(own+"/monthly-profits",Input(reportId))).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await managerClient.PostAsJsonAsync(own+"/monthly-profits",Input(reportId))).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await managerClient.PostAsJsonAsync(own+"/monthly-profits",Input(reportId))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await managerClient.PostAsJsonAsync(own+"/monthly-profits",Input(reportId,"31"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await managerClient.PostAsJsonAsync(own+"/monthly-profits",Input(Guid.NewGuid()))).StatusCode);
        var reports=await adminClient.GetFromJsonAsync<JsonElement>(central+"/monthly-profits");var item=Assert.Single(reports.GetProperty("items").EnumerateArray());
        Assert.Equal("30",item.GetProperty("profitRial").GetString());Assert.Equal("2.8",item.GetProperty("reportedRatePercent").GetString());
        Assert.Equal("1200",item.GetProperty("principalInRial").GetString());Assert.False(item.GetProperty("paymentRequested").GetBoolean());
        var beforeExternal=await db.ExternalTransactions.CountAsync();var beforeJournals=await db.JournalEntries.CountAsync();
        var requestPath=own+$"/monthly-profits/{reportId:D}/payment-request";
        Assert.Equal(HttpStatusCode.NotFound,(await outsider.PostAsync(requestPath,null)).StatusCode);
        var first=await managerClient.PostAsync(requestPath,null);var replay=await managerClient.PostAsync(requestPath,null);
        Assert.Equal(HttpStatusCode.OK,first.StatusCode);Assert.Equal(HttpStatusCode.OK,replay.StatusCode);
        Assert.Equal((await first.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("paymentRequestId").GetGuid(),(await replay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("paymentRequestId").GetGuid());
        reports=await managerClient.GetFromJsonAsync<JsonElement>(own+"/monthly-profits");item=Assert.Single(reports.GetProperty("items").EnumerateArray());
        Assert.True(item.GetProperty("paymentRequested").GetBoolean());Assert.Equal("0",item.GetProperty("paidRial").GetString());
        var profitExport=await adminClient.GetFromJsonAsync<JsonElement>(central+"/monthly-profits/export");
        var profitRow=Assert.Single(profitExport.GetProperty("rows").EnumerateArray());
        Assert.Equal("requested",profitRow[8].GetString());Assert.Equal("0",profitRow[9].GetString());

        Assert.Equal(beforeExternal,await db.ExternalTransactions.CountAsync());Assert.Equal(beforeJournals,await db.JournalEntries.CountAsync());
        Assert.Equal(1,await db.AuditEvents.CountAsync(x=>x.AggregateId==reportId&&x.Action=="brokerage_monthly_profit_reported"));
        var immutable=await Assert.ThrowsAsync<PostgresException>(()=>db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE public.brokerage_monthly_profit_reports SET "ProfitRial"=31 WHERE "Id"={reportId}
            """));
        Assert.Equal("23514",immutable.SqlState);
        // A platform share is independent of the 30-rial whole-profit report.
        // The administrator declares 6 rials; only the manager may request that exact amount, then synthetic
        // provider confirmation posts exactly that amount to platform revenue.
        var revenueId=Guid.NewGuid();var agreement=Guid.NewGuid();var foreignAgreement=Guid.NewGuid();
        var revenuePath=own+"/platform-revenue";
        Assert.Equal(HttpStatusCode.NotFound,(await managerClient.GetAsync(revenuePath)).StatusCode);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
          INSERT INTO public.brokerage_agreement_read_grants ("BrokerageId","UserId","Subject","MembershipUpdatedAtUtc","AuthorizedBy","AuthorizedAtUtc")
          VALUES({bound.BrokerageId},{manager},{ManagerSubject(manager)},{historical},{admin},{historical});
          INSERT INTO public.partner_revenue_agreements ("Id","BrokerageId","ContractReference","RatePercent","StartsOn","RecordedBy","RecordedAtUtc")
          VALUES({agreement},{bound.BrokerageId},'Fixture share',20,{new DateOnly(2026,1,1)},{admin},{historical}),
                ({foreignAgreement},{foreign},'Foreign share',20,{new DateOnly(2026,1,1)},{admin},{historical});
          """);
        object Share(Guid id,Guid ag,string value="6")=>new{id,agreementId=ag,persianYear=1405,persianMonth=8,amountRial=value,confirm=true};
        Assert.Equal(HttpStatusCode.NotFound,(await outsider.GetAsync(revenuePath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await viewerClient.GetAsync(revenuePath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await off.GetAsync(revenuePath)).StatusCode);
        var adminRevenuePath=central+"/platform-revenue";
        var payPath=revenuePath+$"/{revenueId:D}/payment-request";
        Assert.Equal(HttpStatusCode.Forbidden,(await managerClient.PostAsJsonAsync(adminRevenuePath,Share(revenueId,agreement))).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed,(await managerClient.PostAsJsonAsync(revenuePath,Share(revenueId,agreement))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await adminClient.PostAsJsonAsync(adminRevenuePath,Share(revenueId,foreignAgreement))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await managerClient.PostAsync(payPath,null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await adminClient.PostAsJsonAsync(adminRevenuePath,Share(revenueId,agreement))).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await adminClient.PostAsJsonAsync(adminRevenuePath,Share(revenueId,agreement))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await adminClient.PostAsJsonAsync(adminRevenuePath,Share(revenueId,agreement,"30"))).StatusCode);
        var unpaid=Assert.Single((await managerClient.GetFromJsonAsync<JsonElement>(revenuePath)).GetProperty("items").EnumerateArray());
        Assert.True(unpaid.GetProperty("declaredByAdmin").GetBoolean());Assert.False(unpaid.GetProperty("paymentRequested").GetBoolean());
        Assert.Equal("6",unpaid.GetProperty("amountRial").GetString());
        var changed=await Assert.ThrowsAsync<PostgresException>(()=>db.Database.ExecuteSqlInterpolatedAsync($"""
          UPDATE public.brokerage_platform_revenue_declarations SET "AmountRial"=30 WHERE "Id"={revenueId}
          """));Assert.Equal("23514",changed.SqlState);
        var tampered=await Assert.ThrowsAsync<PostgresException>(()=>db.Database.ExecuteSqlInterpolatedAsync($"""
          INSERT INTO public.brokerage_platform_revenue_requests ("Id","BrokerageId","AgreementId","PersianYear","PersianMonth","EligibleOn","AmountRial","RequestedBy","RequestedAtUtc")
          SELECT "Id","BrokerageId","AgreementId","PersianYear","PersianMonth","EligibleOn",30,{manager},{now}
          FROM public.brokerage_platform_revenue_declarations WHERE "Id"={revenueId}
          """));Assert.Equal("23514",tampered.SqlState);
        Assert.Equal(HttpStatusCode.BadRequest,(await managerClient.PostAsJsonAsync(payPath,new{amountRial="30"})).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await outsider.PostAsync(payPath,null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await viewerClient.PostAsync(payPath,null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await managerClient.PostAsync(payPath,null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await managerClient.PostAsync(payPath,null)).StatusCode);
        var declared=Assert.Single((await managerClient.GetFromJsonAsync<JsonElement>(revenuePath)).GetProperty("items").EnumerateArray());
        Assert.True(declared.GetProperty("paymentRequested").GetBoolean());Assert.Equal("6",declared.GetProperty("amountRial").GetString());Assert.Equal(JsonValueKind.Null,declared.GetProperty("confirmedAtUtc").ValueKind);
        Assert.Equal(beforeJournals,await db.JournalEntries.CountAsync());
        var shareIntent=new ApprovedPaymentIntent(revenueId,Guid.NewGuid(),null,ApprovedPaymentPurpose.BrokeragePlatformRevenue,
            new(PaymentPartyKind.Brokerage,bound.BrokerageId,Guid.NewGuid()),new(PaymentPartyKind.CharKhooneRevenue,Guid.NewGuid(),Guid.NewGuid()),6,"IRR","fixture-profit-provider",ProviderPaymentMode.GatewayCollection);
        var gatewayModes=new HashSet<ProviderPaymentMode>{ProviderPaymentMode.GatewayCollection};
        var wrong=shareIntent with{AmountRial=30};
        var wrongExec=new EfApprovedPaymentExecutionStore(dbFactory,new MonthlyPaymentLegPlanningIntegrationTests.FixtureExecutionAuthority(wrong),new RevenueAccounting(),apiClock);
        Assert.Equal(PaymentExecutionClaimKind.MissingOrUnauthorized,(await wrongExec.ClaimAsync(revenueId,wrong.Provider,gatewayModes,default)).Kind);
        var shareExec=new EfApprovedPaymentExecutionStore(dbFactory,new MonthlyPaymentLegPlanningIntegrationTests.FixtureExecutionAuthority(shareIntent),new RevenueAccounting(),apiClock);
        Assert.Equal(PaymentExecutionClaimKind.FirstSubmission,(await shareExec.ClaimAsync(revenueId,shareIntent.Provider,gatewayModes,default)).Kind);
        Assert.Equal(PaymentExecutionClaimKind.QueryExisting,(await shareExec.ClaimAsync(revenueId,shareIntent.Provider,gatewayModes,default)).Kind);
        var shareEvidence=new PaymentExecutionEvidence(revenueId,ApprovedPaymentRouting.IdempotencyKey(revenueId),ProviderExecutionStatus.Confirmed,shareIntent.Provider,"fixture-share-confirmation");
        Assert.True(await shareExec.RecordAsync(shareIntent,shareEvidence,default));Assert.True(await shareExec.RecordAsync(shareIntent,shareEvidence,default));
        var paidShare=Assert.Single((await adminClient.GetFromJsonAsync<JsonElement>(central+"/platform-revenue")).GetProperty("items").EnumerateArray());
        Assert.Equal("6",paidShare.GetProperty("amountRial").GetString());Assert.NotEqual(JsonValueKind.Null,paidShare.GetProperty("confirmedAtUtc").ValueKind);
        var revAccount=await db.LedgerAccounts.SingleAsync(x=>x.Code=="platform-revenue-brokerage-share");
        Assert.Equal(6m,await db.JournalLines.Where(x=>x.LedgerAccountId==revAccount.Id).SumAsync(x=>x.CreditRial-x.DebitRial));
        Assert.Equal("0",Assert.Single((await managerClient.GetFromJsonAsync<JsonElement>(own+"/monthly-profits")).GetProperty("items").EnumerateArray()).GetProperty("paidRial").GetString());
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE public.brokerage_staff SET "IsActive"=false WHERE "BrokerageId"={bound.BrokerageId} AND "UserId"={manager}
            """);
        Assert.Equal(HttpStatusCode.NotFound,(await managerClient.GetAsync(own+"/monthly-profits")).StatusCode);
    }
    private sealed class RevenueAccounting:IEfApprovedPaymentFinalizer
    {
        public Task<ApprovedPaymentFinalization> FinalizeAsync(CharkhooneDbContext db,ApprovedPaymentIntent i,PaymentExecutionEvidence evidence,DateTimeOffset now,CancellationToken ct)
        {
            var clearing=Guid.NewGuid();var revenue=Guid.NewGuid();var journal=Guid.NewGuid();
            db.LedgerAccounts.AddRange(new LedgerAccountRow{Id=clearing,Code="platform-revenue-receipts-clearing",Name="Fixture clearing",CreatedAtUtc=now},
               new LedgerAccountRow{Id=revenue,Code="platform-revenue-brokerage-share",Name="Fixture brokerage share",CreatedAtUtc=now});
            db.JournalEntries.Add(new JournalEntryRow{Id=journal,ReferenceType="ApprovedPaymentIntent",ReferenceId=i.InstructionId,IdempotencyKey=EfApprovedPaymentExecutionStore.JournalKey(i.InstructionId),Description="Fixture only",OccurredAtUtc=now,PostedAtUtc=now});
            db.JournalLines.AddRange(new JournalLineRow{Id=Guid.NewGuid(),JournalEntryId=journal,LedgerAccountId=clearing,DebitRial=i.AmountRial},
               new JournalLineRow{Id=Guid.NewGuid(),JournalEntryId=journal,LedgerAccountId=revenue,CreditRial=i.AmountRial});
            return Task.FromResult(new ApprovedPaymentFinalization(true,journal));
        }
    }
}
