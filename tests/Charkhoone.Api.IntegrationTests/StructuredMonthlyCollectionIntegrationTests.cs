using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Charkhoone.Application.Payments;
using Charkhoone.Domain.Contracts;
using Charkhoone.Domain.CreditApplications;
using Charkhoone.Domain.Finance;
using Charkhoone.Domain.Payments;
using Charkhoone.Infrastructure.Payments;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public sealed class StructuredMonthlyCollectionIntegrationTests(CharkhooneApiFactory factory):IClassFixture<CharkhooneApiFactory>
{
    [Theory]
    [InlineData(false,false)]
    [InlineData(true,false)]
    [InlineData(false,true)]
    public async Task ExactOwnDueShareCreatesOnlyStableRequestAndFencesLegacy(bool organizational,bool netBankInterest)
    {
        await using var isolated=new IsolatedQueueDatabase(factory.ConnectionString);var host=isolated.Factory;await host.MigrateAsync();
        var dbFactory=new TestDbFactory(host.ConnectionString);var now=DateTimeOffset.UtcNow;var past=now.AddMonths(-2).AddDays(-3);
        var app=Guid.NewGuid();var tenant=Guid.NewGuid();var owner=Guid.NewGuid();var outsider=Guid.NewGuid();var manager=Guid.NewGuid();
        var bank=Guid.NewGuid();var brokerage=Guid.NewGuid();var relation=Guid.NewGuid();var planId=Guid.NewGuid();var version=Guid.NewGuid();
        var org=Guid.NewGuid();var foreignOrg=Guid.NewGuid();var nomination=Guid.NewGuid();var consent=Guid.NewGuid();var acceptance=Guid.NewGuid();var roster=Guid.NewGuid();var accountConsent=Guid.NewGuid();
        const string phone="09121112233";var bankId=$"fixture-structured-collection-{bank:D}";var share=organizational?2500:0;
        await using(var db=await dbFactory.CreateDbContextAsync())
        {
            db.Users.AddRange(new[]{tenant,owner,outsider,manager}.Select(id=>new UserRow{Id=id,OidcSubject=id.ToString("D"),CreatedAtUtc=past}));await db.SaveChangesAsync();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO public.central_bank_directory ("Id","BankId","Name") VALUES({bank},{bankId},'Fixture bank');
                INSERT INTO public.brokerage_partners ("Id","Name","IsActive") VALUES({brokerage},'Fixture brokerage',true);
                INSERT INTO public.central_bank_brokerage_relationships ("Id","BankPartnerId","BrokerageId","AuthorizedBy","AuthorizedAtUtc") VALUES({relation},{bank},{brokerage},{owner},{past});
                INSERT INTO public.central_organization_directory("Id","Name") VALUES({org},'Fixture organization'),({foreignOrg},'Fixture other organization');
                """);
            db.BankLoanPlanVersions.Add(new BankLoanPlanVersionRow{Id=version,PlanId=planId,Version="v1",BankId=bankId,Title="Fixture terms",InterestTerms="Fixture conditions",
                Scope=organizational?BankLoanPlanScope.Organizational:BankLoanPlanScope.Public,Status=BankLoanPlanStatus.Published,TermMonths=12,CreatedAtUtc=past,
                AllowedOrganizations=organizational?[new(){PlanVersionId=version,OrganizationId=org}]:[],
                StructuredDetailsJson=JsonSerializer.Serialize(new{scope=organizational?"Organizational":"Public",termMonths=12,annualRatePercent="23",minFinanceToman="1000000",
                    maxFinanceToman="500000000",totalResourcesToman="1000000000",startsOn=past.AddDays(-1).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),
                    endsOn=past.AddDays(1).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),grades=new[]{"C3"},organizationIds=organizational?new[]{org}:Array.Empty<Guid>()})});
            db.CreditApplications.Add(new CreditApplicationRow{Id=app,ApplicantUserId=tenant,Status=CreditApplicationStatus.PropertyContractPending,
                BankLoanPlanId=planId,BankLoanPlanVersion="v1",CreatedAtUtc=past,UpdatedAtUtc=past});await db.SaveChangesAsync();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO public.bank_loan_plan_brokerage_bindings ("PlanVersionId","RelationshipId","BankPartnerId","BrokerageId","BoundAtUtc") VALUES({version},{relation},{bank},{brokerage},{past});
                INSERT INTO public.credit_application_brokerage_bindings ("ApplicationId","PlanVersionId","RelationshipId","BankPartnerId","BrokerageId","AcceptedAtUtc") VALUES({app},{version},{relation},{bank},{brokerage},{past});
                """);
            if(netBankInterest)
            {
                var agreement=Guid.NewGuid();var starts=DateOnly.FromDateTime(past.UtcDateTime).AddDays(-10);
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                  INSERT INTO public.partner_revenue_agreements ("Id","BankDirectoryId","ContractReference","RatePercent","StartsOn","RecordedBy","RecordedAtUtc")
                  VALUES({agreement},{bank},'Fixture interest agreement',2,{starts},{owner},{past});
                  INSERT INTO public.central_bank_plan_drafts ("Id","PartnerId","BankId","PlanId","Version","Title","InterestTerms","CreatedBy","CreatedAtUtc","PublishedBy","PublishedAtUtc","RevenueAgreementId")
                  VALUES({version},{bank},{bankId},{planId},'v1','Fixture terms','Fixture conditions',{owner},{past},{owner},{past},{agreement});
                  INSERT INTO public.bank_plan_revenue_agreement_bindings ("PlanVersionId","AgreementId","BankPartnerId","BoundAtUtc")
                  VALUES({version},{agreement},{bank},{past});
                  """);
            }
            if(organizational)
            {
                var hash=Guid.NewGuid().ToString("N")+Guid.NewGuid().ToString("N");
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO public.central_organization_manager_nominations("Id","PartnerId","UserId","NominatedBy","NominatedAtUtc") VALUES({nomination},{org},{manager},{owner},{past});
                    INSERT INTO public.central_account_provisioning("Id","Category","OrganizationId","ActorId","PayloadHash","UsernameHash","ExpectedMobile","State","Subject",
                      "RequestedAtUtc","CompletedAtUtc","ActivationState","ActivationActorId","ActivationRequestedAtUtc","ActivationCompletedAtUtc")
                      VALUES({Guid.NewGuid()},'organization-manager',{org},{owner},{hash},{hash},{phone},'created',{manager},{past},{past},'activated',{owner},{past},{past});
                    INSERT INTO public.central_organization_read_grants("NominationId","Subject","AuthorizedBy","AuthorizedAtUtc") VALUES({nomination},{manager.ToString("D")},{owner},{past});
                    INSERT INTO public.organization_plan_acceptance_grants("NominationId","Subject","AuthorizedBy","AuthorizedAtUtc") VALUES({nomination},{manager.ToString("D")},{owner},{past});
                    INSERT INTO public.organization_plan_acceptances("Id","OrganizationId","PlanVersionId","OrganizationShareBps","AcceptedNominationId","AcceptedBy","AcceptedAtUtc")
                      VALUES({acceptance},{org},{version},{share},{nomination},{manager},{past});
                    INSERT INTO public.organization_beneficiary_roster("Id","OrganizationId","NationalDigest","LastFour","MobileDigest","MobileLastFour","AddedBy","AddedAtUtc")
                      VALUES({roster},{org},{new byte[32]},'1234',{new byte[32]},'5678',{manager},{past});
                    INSERT INTO public.organization_beneficiary_account_consents("Id","RosterId","UserId","ProfileUpdatedAtUtc","VerifiedUntilUtc","ConsentedAtUtc")
                      VALUES({accountConsent},{roster},{tenant},{past},{now.AddDays(10)},{past});
                    INSERT INTO public.organization_case_plan_consents("Id","ApplicationId","ApplicantUserId","OrganizationId","PlanVersionId","AcceptanceId","AccountConsentId","RosterId","OrganizationShareBps","TenantShareBps","ConsentedAtUtc")
                      VALUES({consent},{app},{tenant},{org},{version},{acceptance},{accountConsent},{roster},{share},{10000-share},{past});
                    UPDATE public.organization_case_plan_consents SET "BoundAtUtc"={past} WHERE "Id"={consent};
                    """);
            }
        }
        // Actual structured registration fixture, with authoritative gross amounts
        // that are not owner+bank payouts. No live provider call or production authority.
        await StructuredPropertyContractRegistrationIntegrationTests.AssertForBoundCaseAsync(host.ConnectionString,app,tenant,owner,share,past.AddSeconds(1));
        Guid contract;decimal tenantAmount,organizationAmount;
        await using(var db=await dbFactory.CreateDbContextAsync())
        {
            var lease=await db.LeaseContracts.SingleAsync(x=>x.CreditApplicationId==app);contract=lease.Id;
            // Explicit isolated fixture activation, not an actual bank funding.
            lease.Status=LeaseContractStatus.Active;lease.UpdatedAtUtc=now;await db.SaveChangesAsync();
            tenantAmount=await db.Database.SqlQuery<decimal>($"""SELECT "TenantPaymentRial" AS "Value" FROM public.structured_contract_payer_months WHERE "ContractId"={contract} AND "ContractMonthNumber"=1""").SingleAsync();
            organizationAmount=await db.Database.SqlQuery<decimal>($"""SELECT "OrganizationPaymentRial" AS "Value" FROM public.structured_contract_payer_months WHERE "ContractId"={contract} AND "ContractMonthNumber"=1""").SingleAsync();
            Assert.Equal(ProvisionMonthlyScheduleOutcome.InvalidContractState,(await new EfMonthlyScheduleProvisioningService(db).ProvisionAsync(contract,now)).Outcome);
        }
        await using(var db=await dbFactory.CreateDbContextAsync())
        {
            Assert.Equal(EnsureMonthlyObligationOutcome.InvalidContractState,(await new EfPaymentService(db,new UnavailablePaymentReconciliationAdapter())
                .EnsureAsync(new MonthlyObligationSetup(contract,1,past.AddMonths(1),"fixture-owner-beneficiary",90_000_000,"fixture-bank-beneficiary",10_000_000),now)).Outcome);
            Assert.False(await db.MonthlyObligations.AnyAsync(x=>x.ContractId==contract));
        }
        await using(var db=await dbFactory.CreateDbContextAsync())
        {
            db.MonthlyObligations.Add(new MonthlyObligationRow{Id=Guid.NewGuid(),ContractId=contract,ContractMonthNumber=1,DueAtUtc=past.AddMonths(1),Status=MonthlyObligationStatus.Open,CreatedAtUtc=now,UpdatedAtUtc=now});
            var err=await Assert.ThrowsAsync<DbUpdateException>(()=>db.SaveChangesAsync());Assert.Equal("23514",Assert.IsType<PostgresException>(err.InnerException).SqlState);
        }
        WebApplicationFactory<Program> Setup(bool enabled)=>host.WithWebHostBuilder(b=>{
            b.UseSetting("StructuredMonthlyCollections:ReadEnabled",enabled?"true":"false");
            b.UseSetting("StructuredMonthlyPayouts:ReadEnabled",enabled?"true":"false");
            b.UseSetting("StructuredMonthlyPayouts:NetBankInterestRequestsEnabled",enabled&&netBankInterest?"true":"false");
            foreach(var key in new[]{"CentralPartnerDirectory:OrganizationsEnabled","OrganizationPanel:ReadEnabled","OrganizationPlanAcceptance:Enabled"})b.UseSetting(key,"true");
            b.ConfigureServices(s=>s.AddSingleton<IClaimsTransformation>(new Roles(tenant,outsider,manager,owner,phone)));
        });
        static HttpClient Client(WebApplicationFactory<Program> h,Guid subject){var c=h.CreateClient();c.DefaultRequestHeaders.Add("X-Test-Subject",subject.ToString("D"));return c;}
        using var on=Setup(true);using var off=Setup(false);using var t=Client(on,tenant);using var x=Client(on,outsider);using var o=Client(on,manager);using var disabled=Client(off,tenant);using var anon=on.CreateClient();
        var route=$"/api/v1/contracts/{contract:D}/structured-collections";var orgRoute=$"/api/v1/partners/organizations/{org:D}/cases/{consent:D}/structured-collections";
        Assert.Equal(HttpStatusCode.Unauthorized,(await anon.GetAsync(route)).StatusCode);Assert.Equal(HttpStatusCode.NotFound,(await disabled.GetAsync(route)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await x.GetAsync(route)).StatusCode);Assert.Equal(HttpStatusCode.Forbidden,(await o.GetAsync(route)).StatusCode);
        async Task<JsonElement> Read(HttpClient client,string path)
        {
            using var response=await client.GetAsync(path);Assert.Equal(HttpStatusCode.OK,response.StatusCode);Assert.True(response.Headers.CacheControl!.NoStore);
            var data=await response.Content.ReadFromJsonAsync<JsonElement>();Assert.Equal(12,data.GetProperty("items").GetArrayLength());return data.GetProperty("items");
        }
        var tenantRows=await Read(t,route);Assert.Equal(tenantAmount.ToString("0",CultureInfo.InvariantCulture),tenantRows[0].GetProperty("amountRial").GetString());
        Assert.True(tenantRows[0].GetProperty("canRequest").GetBoolean());Assert.False(tenantRows[1].GetProperty("canRequest").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict,(await t.PostAsync(route+"/2/request",null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await t.PostAsJsonAsync(route+"/1/request",new{amountRial="1"})).StatusCode);
        using var request=await t.PostAsync(route+"/1/request",null);Assert.Equal(HttpStatusCode.OK,request.StatusCode);var requestId=(await request.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using var replay=await t.PostAsync(route+"/1/request",null);Assert.Equal(requestId,(await replay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid());
        tenantRows=await Read(t,route);Assert.Equal(requestId,tenantRows[0].GetProperty("requestId").GetGuid());Assert.Equal("0",tenantRows[0].GetProperty("paidRial").GetString());Assert.False(tenantRows[0].GetProperty("canRequest").GetBoolean());
        if(organizational)
        {
            Assert.Equal(HttpStatusCode.NotFound,(await o.GetAsync($"/api/v1/partners/organizations/{foreignOrg:D}/cases/{consent:D}/structured-collections")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,(await t.GetAsync(orgRoute)).StatusCode);
            var orgRows=await Read(o,orgRoute);Assert.Equal(organizationAmount.ToString("0",CultureInfo.InvariantCulture),orgRows[0].GetProperty("amountRial").GetString());
            Assert.True(orgRows[0].GetProperty("canRequest").GetBoolean());
            using var orgRequest=await o.PostAsync(orgRoute+"/1/request",null);Assert.Equal(HttpStatusCode.OK,orgRequest.StatusCode);
            var orgId=(await orgRequest.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();Assert.NotEqual(requestId,orgId);
            Assert.Equal(HttpStatusCode.Conflict,(await o.PostAsync(orgRoute+"/2/request",null)).StatusCode);
        }
        await using(var db=await dbFactory.CreateDbContextAsync())
        {
            Assert.Equal(organizational?2:1,await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM public.structured_monthly_collection_requests WHERE "ContractId"={contract}""").SingleAsync());
            Assert.False(await db.ExternalTransactions.AnyAsync());Assert.False(await db.JournalEntries.AnyAsync());Assert.False(await db.MonthlyObligations.AnyAsync(x=>x.ContractId==contract));
        }
        // The exact owner/bank schedule remains independent of tenant/org collections.
        // Capture no real funds or execution approval; only trusted due request metadata.
        using var admin=Client(on,owner);using var adminOff=Client(off,owner);
        var payoutRoute=$"/api/v1/admin/contracts/{contract:D}/structured-payouts";
        Assert.Equal(HttpStatusCode.Forbidden,(await t.GetAsync(payoutRoute)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await o.PostAsync(payoutRoute+"/1/OwnerPayout/request",null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await adminOff.GetAsync(payoutRoute)).StatusCode);
        async Task<JsonElement> PayoutRows()
        {
            using var response=await admin.GetAsync(payoutRoute);Assert.Equal(HttpStatusCode.OK,response.StatusCode);
            Assert.True(response.Headers.CacheControl!.NoStore);
            var data=await response.Content.ReadFromJsonAsync<JsonElement>();var items=data.GetProperty("items");
            Assert.Equal(24,items.GetArrayLength());return items;
        }
        var payouts=await PayoutRows();Assert.Equal("BankRemittance",payouts[0].GetProperty("purpose").GetString());
        Assert.Equal("OwnerPayout",payouts[1].GetProperty("purpose").GetString());
        decimal ownerDue,bankDue;
        await using(var db=await dbFactory.CreateDbContextAsync())
        {
            var schedule=await db.LeaseContractScheduleMonths.SingleAsync(x=>x.ContractId==contract&&x.ContractMonthNumber==1);
            ownerDue=schedule.OwnerPaymentRial;bankDue=schedule.BankInterestRial;
            // Both the EF immutable snapshot and the underlying PostgreSQL trigger must refuse mutation.
            schedule.OwnerPaymentRial+=1;
            var tracked=await Assert.ThrowsAsync<InvalidOperationException>(()=>db.SaveChangesAsync());
            Assert.Contains("immutable",tracked.Message,StringComparison.OrdinalIgnoreCase);
            db.ChangeTracker.Clear();
            var raw=await Assert.ThrowsAsync<PostgresException>(()=>db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE public.lease_contract_schedule_months SET "OwnerPaymentRial"="OwnerPaymentRial"+1
                WHERE "ContractId"={contract} AND "ContractMonthNumber"=1
                """));
            Assert.Equal("23514",raw.SqlState);
        }
        var expectedFee=netBankInterest?decimal.Floor(bankDue*0.02m):0m;
        Assert.Equal((bankDue-expectedFee).ToString("0",CultureInfo.InvariantCulture),payouts[0].GetProperty("amountRial").GetString());
        Assert.Equal(ownerDue.ToString("0",CultureInfo.InvariantCulture),payouts[1].GetProperty("amountRial").GetString());
        Assert.True(payouts[0].GetProperty("canRequest").GetBoolean());Assert.True(payouts[1].GetProperty("canRequest").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest,(await admin.PostAsJsonAsync(payoutRoute+"/1/OwnerPayout/request",new{amountRial="1"})).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await admin.PostAsync(payoutRoute+"/12/OwnerPayout/request",null)).StatusCode);
        async Task<Guid> RequestPayout(string purpose)
        {
            using var response=await admin.PostAsync(payoutRoute+"/1/"+purpose+"/request",null);
            Assert.Equal(HttpStatusCode.OK,response.StatusCode);return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        }
        var ownerRequest=await RequestPayout("OwnerPayout");var bankRequest=await RequestPayout("BankRemittance");
        Assert.NotEqual(ownerRequest,bankRequest);Assert.Equal(ownerRequest,await RequestPayout("OwnerPayout"));
        payouts=await PayoutRows();Assert.Equal("0",payouts[0].GetProperty("paidRial").GetString());Assert.Equal("0",payouts[1].GetProperty("paidRial").GetString());
        var payoutIntent=new ApprovedPaymentIntent(ownerRequest,Guid.NewGuid(),contract,ApprovedPaymentPurpose.OwnerPayout,
            new(PaymentPartyKind.CharKhooneSettlement,Guid.NewGuid(),Guid.NewGuid()),new(PaymentPartyKind.Owner,owner,Guid.NewGuid()),ownerDue,"IRR","fixture-provider",ProviderPaymentMode.AuthorizedTransfer);
        await using(var db=await dbFactory.CreateDbContextAsync())
        {
            Assert.True(await StructuredMonthlyPayoutExecutionBinding.MatchesAsync(db,payoutIntent,default));
            Assert.True(await StructuredMonthlyPayoutExecutionBinding.IsCurrentAsync(db,payoutIntent,now,default)||
                await StructuredMonthlyPayoutExecutionBinding.IsCurrentAsync(db,payoutIntent,DateTimeOffset.UtcNow,default));
            foreach(var bad in new[]{payoutIntent with{InstructionId=Guid.NewGuid()},payoutIntent with{ApprovalId=ownerRequest},
                payoutIntent with{AmountRial=ownerDue+1},payoutIntent with{Destination=payoutIntent.Destination with{PartyId=tenant}}})
                Assert.False(await StructuredMonthlyPayoutExecutionBinding.MatchesAsync(db,bad,default));
            Assert.False(await db.ExternalTransactions.AnyAsync());Assert.False(await db.JournalEntries.AnyAsync());
        }
        if(netBankInterest)
        {
            // Independent, balanced fixture interest liability. No principal or real payment.
            var net=bankDue-expectedFee;
            var bankIntent=new ApprovedPaymentIntent(bankRequest,Guid.NewGuid(),contract,ApprovedPaymentPurpose.BankRemittance,
                new(PaymentPartyKind.CharKhooneSettlement,Guid.NewGuid(),Guid.NewGuid()),new(PaymentPartyKind.Bank,bank,Guid.NewGuid()),net,"IRR","fixture-provider",ProviderPaymentMode.AuthorizedTransfer);
            var modesNet=new HashSet<ProviderPaymentMode>{ProviderPaymentMode.AuthorizedTransfer};
            var exec=new EfApprovedPaymentExecutionStore(dbFactory,new Authority(bankIntent),new Finalizer(contract),TimeProvider.System);
            Assert.Equal(PaymentExecutionClaimKind.MissingOrUnauthorized,(await exec.ClaimAsync(bankRequest,bankIntent.Provider,modesNet,default)).Kind);
            var grossIntent=bankIntent with{AmountRial=bankDue};
            var grossExec=new EfApprovedPaymentExecutionStore(dbFactory,new Authority(grossIntent),new Finalizer(contract),TimeProvider.System);
            Assert.Equal(PaymentExecutionClaimKind.MissingOrUnauthorized,(await grossExec.ClaimAsync(bankRequest,grossIntent.Provider,modesNet,default)).Kind);
            await using(var db=await dbFactory.CreateDbContextAsync())
            {
                var payable=Guid.NewGuid();var cash=Guid.NewGuid();var principal=Guid.NewGuid();var j=Guid.NewGuid();
                db.LedgerAccounts.AddRange(new LedgerAccountRow{Id=payable,Code=$"contract:{contract:D}:bank-interest-payable",Name="Fixture interest payable",ContractId=contract,CreatedAtUtc=now},
                    new LedgerAccountRow{Id=cash,Code=$"contract:{contract:D}:bank-interest-settlement-cash",Name="Fixture interest cash",ContractId=contract,CreatedAtUtc=now},
                    new LedgerAccountRow{Id=principal,Code=$"contract:{contract:D}:bank-principal-payable",Name="Fixture principal",ContractId=contract,CreatedAtUtc=now});
                db.JournalEntries.Add(new JournalEntryRow{Id=j,ReferenceType="Fixture",ReferenceId=Guid.NewGuid(),IdempotencyKey=Guid.NewGuid().ToString(),Description="Fixture isolated interest",OccurredAtUtc=now,PostedAtUtc=now});
                db.JournalLines.AddRange(new JournalLineRow{Id=Guid.NewGuid(),JournalEntryId=j,LedgerAccountId=cash,DebitRial=bankDue},new JournalLineRow{Id=Guid.NewGuid(),JournalEntryId=j,LedgerAccountId=payable,CreditRial=bankDue});
                await db.SaveChangesAsync();
            }
            Assert.Equal(PaymentExecutionClaimKind.FirstSubmission,(await exec.ClaimAsync(bankRequest,bankIntent.Provider,modesNet,default)).Kind);
            Assert.Equal(PaymentExecutionClaimKind.QueryExisting,(await exec.ClaimAsync(bankRequest,bankIntent.Provider,modesNet,default)).Kind);
            Assert.Equal("0",(await PayoutRows())[0].GetProperty("paidRial").GetString());
            var ev=new PaymentExecutionEvidence(bankRequest,ApprovedPaymentRouting.IdempotencyKey(bankRequest),ProviderExecutionStatus.Confirmed,bankIntent.Provider,"fixture-net-confirmation");
            Assert.True(await exec.RecordAsync(bankIntent,ev,default));Assert.True(await exec.RecordAsync(bankIntent,ev,default));
            Assert.Equal(net.ToString("0",CultureInfo.InvariantCulture),(await PayoutRows())[0].GetProperty("paidRial").GetString());
            Assert.Equal(bankRequest,await RequestPayout("BankRemittance"));
            await using(var db=await dbFactory.CreateDbContextAsync())
            {
                Assert.Equal(1,await db.JournalEntries.CountAsync(x=>x.ReferenceType=="BankInterestRetention"&&x.ReferenceId==bankRequest));
                var feeAccount=await db.LedgerAccounts.SingleAsync(x=>x.Code=="platform-revenue-bank-fee");
                Assert.Equal(expectedFee,await db.JournalLines.Where(x=>x.LedgerAccountId==feeAccount.Id).SumAsync(x=>x.CreditRial-x.DebitRial));
                var principal=await db.LedgerAccounts.SingleAsync(x=>x.Code==$"contract:{contract:D}:bank-principal-payable");
                Assert.False(await db.JournalLines.AnyAsync(x=>x.LedgerAccountId==principal.Id));
            }
            return;
        }
        var intent=new ApprovedPaymentIntent(requestId,Guid.NewGuid(),contract,ApprovedPaymentPurpose.TenantMonthly,
            new(PaymentPartyKind.Tenant,tenant,Guid.NewGuid()),new(PaymentPartyKind.CharKhooneSettlement,Guid.NewGuid(),Guid.NewGuid()),tenantAmount,"IRR","fixture-provider",ProviderPaymentMode.GatewayCollection);
        var modes=new HashSet<ProviderPaymentMode>{ProviderPaymentMode.GatewayCollection};
        foreach(var invalid in new[]{intent with{InstructionId=Guid.NewGuid()},intent with{AmountRial=tenantAmount-1},intent with{Source=intent.Source with{PartyId=outsider}},intent with{ApprovalId=requestId}})
        {
            var blocked=new EfApprovedPaymentExecutionStore(dbFactory,new Authority(invalid),new Finalizer(),TimeProvider.System);
            Assert.Equal(PaymentExecutionClaimKind.MissingOrUnauthorized,(await blocked.ClaimAsync(invalid.InstructionId,invalid.Provider,modes,default)).Kind);
        }
        var executor=new EfApprovedPaymentExecutionStore(dbFactory,new Authority(intent),new Finalizer(),TimeProvider.System);
        Assert.Equal(PaymentExecutionClaimKind.FirstSubmission,(await executor.ClaimAsync(requestId,intent.Provider,modes,default)).Kind);
        Assert.Equal("0",(await Read(t,route))[0].GetProperty("paidRial").GetString());
        var evidence=new PaymentExecutionEvidence(requestId,ApprovedPaymentRouting.IdempotencyKey(requestId),ProviderExecutionStatus.Confirmed,intent.Provider,"fixture-structured-confirmation");
        Assert.True(await executor.RecordAsync(intent,evidence,default));Assert.True(await executor.RecordAsync(intent,evidence,default));
        tenantRows=await Read(t,route);Assert.Equal(tenantAmount.ToString("0",CultureInfo.InvariantCulture),tenantRows[0].GetProperty("paidRial").GetString());
        Assert.True(tenantRows[1].GetProperty("canRequest").GetBoolean());
        if(organizational)Assert.False((await Read(o,orgRoute))[1].GetProperty("canRequest").GetBoolean());
    }

    private sealed class TestDbFactory(string connection):IDbContextFactory<CharkhooneDbContext>
    {public CharkhooneDbContext CreateDbContext()=>new(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(connection).Options);
     public Task<CharkhooneDbContext> CreateDbContextAsync(CancellationToken cancellationToken=default)=>Task.FromResult(CreateDbContext());}
    private sealed class Authority(ApprovedPaymentIntent i):IEfApprovedPaymentAuthority
    {public Task<ApprovedPaymentIntent?> ReadAuthorizedAsync(CharkhooneDbContext db,Guid id,CancellationToken ct)=>Task.FromResult<ApprovedPaymentIntent?>(id==i.InstructionId?i:null);}
    private sealed class Finalizer(Guid? netContract=null):IEfApprovedPaymentFinalizer
    {
        public async Task<ApprovedPaymentFinalization> FinalizeAsync(CharkhooneDbContext db,ApprovedPaymentIntent i,PaymentExecutionEvidence evidence,DateTimeOffset now,CancellationToken ct)
        {
            var debit=Guid.NewGuid();var credit=Guid.NewGuid();var journal=Guid.NewGuid();
            if(netContract is Guid c){debit=await db.LedgerAccounts.Where(x=>x.Code==$"contract:{c:D}:bank-interest-payable").Select(x=>x.Id).SingleAsync(ct);credit=await db.LedgerAccounts.Where(x=>x.Code==$"contract:{c:D}:bank-interest-settlement-cash").Select(x=>x.Id).SingleAsync(ct);}
            else db.LedgerAccounts.AddRange(new LedgerAccountRow{Id=debit,Code=$"fixture-debit-{i.InstructionId:D}",Name="Fixture debit",Currency="IRR",CreatedAtUtc=now},new LedgerAccountRow{Id=credit,Code=$"fixture-credit-{i.InstructionId:D}",Name="Fixture credit",Currency="IRR",CreatedAtUtc=now});
            db.JournalEntries.Add(new JournalEntryRow{Id=journal,ReferenceType="ApprovedPaymentIntent",ReferenceId=i.InstructionId,IdempotencyKey=EfApprovedPaymentExecutionStore.JournalKey(i.InstructionId),Description="Fixture only",OccurredAtUtc=now,PostedAtUtc=now});
            db.JournalLines.AddRange(new JournalLineRow{Id=Guid.NewGuid(),JournalEntryId=journal,LedgerAccountId=debit,DebitRial=i.AmountRial},new JournalLineRow{Id=Guid.NewGuid(),JournalEntryId=journal,LedgerAccountId=credit,CreditRial=i.AmountRial});
            return new ApprovedPaymentFinalization(true,journal);
        }
    }
    private sealed class Roles(Guid tenant,Guid outsider,Guid manager,Guid admin,string phone):IClaimsTransformation
    {
        public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal p)
        {
            if(p.Identity is ClaimsIdentity i&&Guid.TryParse(p.FindFirstValue("sub"),out var subject)&&!p.HasClaim(c=>c.Type=="charkhoone_roles"))
            {
                if(subject==admin)i.AddClaim(new Claim("realm_access","""{"roles":["platform-admin"]}"""));
                if(subject==tenant||subject==outsider)i.AddClaim(new Claim("charkhoone_roles","customer"));
                if(subject==manager){i.AddClaim(new Claim("charkhoone_roles","organization-staff"));if(!p.HasClaim(c=>c.Type=="phone_number"))i.AddClaim(new Claim("phone_number",phone));if(!p.HasClaim(c=>c.Type=="phone_number_verified"))i.AddClaim(new Claim("phone_number_verified","true"));}
            }
            return Task.FromResult(p);
        }
    }
}
