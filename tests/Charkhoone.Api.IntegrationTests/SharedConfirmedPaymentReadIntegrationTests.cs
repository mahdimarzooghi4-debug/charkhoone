using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Charkhoone.Application.Payments;
using Charkhoone.Domain.Contracts;
using Charkhoone.Domain.CreditApplications;
using Charkhoone.Domain.Finance;
using Charkhoone.Infrastructure.Payments;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public sealed class SharedConfirmedPaymentReadIntegrationTests(CharkhooneApiFactory factory):IClassFixture<CharkhooneApiFactory>
{
    [Fact]
    public async Task OneConfirmedTransactionHasExactRevocableScopedViewsWithoutManualEvidenceOrIdentityDisclosure()
    {
        await using var isolated=new IsolatedQueueDatabase(factory.ConnectionString);
        var host=isolated.Factory;await host.MigrateAsync();
        var dbFactory=new MonthlyPaymentLegPlanningIntegrationTests.TestDbFactory(host.ConnectionString);
        var past=DateTimeOffset.UtcNow.AddDays(-2);var confirmed=past.AddDays(1);var now=DateTimeOffset.UtcNow;
        var contract=await MonthlyPaymentLegPlanningIntegrationTests.SeedContractAsync(dbFactory,past);
        var admin=Guid.NewGuid();var bankManager=Guid.NewGuid();var orgManager=Guid.NewGuid();var tenant=Guid.NewGuid();var owner=Guid.NewGuid();
        var bankNomination=Guid.NewGuid();var orgNomination=Guid.NewGuid();var org=Guid.NewGuid();var foreignOrg=Guid.NewGuid();var foreignBank=Guid.NewGuid();
        var caseId=Guid.NewGuid();var orgContract=Guid.NewGuid();var planId=Guid.NewGuid();var planVersion=Guid.NewGuid();
        var consent=Guid.NewGuid();var accountConsent=Guid.NewGuid();var roster=Guid.NewGuid();var acceptance=Guid.NewGuid();
        const string bankPhone="09123334456",orgPhone="09121112233",version="org-v1";
        BoundPlan bank;
        await using(var db=await dbFactory.CreateDbContextAsync())
        {
            bank=await db.Database.SqlQuery<BoundPlan>($"""
                SELECT b."BankPartnerId",b."BrokerageId",b."RelationshipId",d."BankId",l."TenantUserId",l."OwnerUserId"
                FROM public.credit_application_brokerage_bindings b JOIN public.lease_contracts l ON l."CreditApplicationId"=b."ApplicationId"
                JOIN public.central_bank_directory d ON d."Id"=b."BankPartnerId" WHERE l."Id"={contract}
                """).SingleAsync();
            db.Users.AddRange(new[]{admin,bankManager,orgManager,tenant,owner}.Select(id=>new UserRow{Id=id,OidcSubject=id.ToString("D"),CreatedAtUtc=past}));await db.SaveChangesAsync();
            var h1=Guid.NewGuid().ToString("N")+Guid.NewGuid().ToString("N");var h2=Guid.NewGuid().ToString("N")+Guid.NewGuid().ToString("N");
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO public.central_bank_directory("Id","BankId","Name") VALUES({foreignBank},{"foreign-"+foreignBank.ToString("D")},'Fixture foreign bank');
                INSERT INTO public.central_organization_directory("Id","Name") VALUES({org},'Fixture own organization'),({foreignOrg},'Fixture other organization');
                INSERT INTO public.central_bank_manager_nominations("Id","PartnerId","UserId","NominatedBy","NominatedAtUtc")
                  VALUES({bankNomination},{bank.BankPartnerId},{bankManager},{admin},{past});
                INSERT INTO public.central_organization_manager_nominations("Id","PartnerId","UserId","NominatedBy","NominatedAtUtc")
                  VALUES({orgNomination},{org},{orgManager},{admin},{past});
                INSERT INTO public.central_account_provisioning("Id","Category","BankId","ActorId","PayloadHash","UsernameHash","ExpectedMobile","State","Subject",
                  "RequestedAtUtc","CompletedAtUtc","ActivationState","ActivationActorId","ActivationRequestedAtUtc","ActivationCompletedAtUtc")
                  VALUES({Guid.NewGuid()},'bank-manager',{bank.BankPartnerId},{admin},{h1},{h1},{bankPhone},'created',{bankManager},{past},{past},'activated',{admin},{past},{past});
                INSERT INTO public.central_account_provisioning("Id","Category","OrganizationId","ActorId","PayloadHash","UsernameHash","ExpectedMobile","State","Subject",
                  "RequestedAtUtc","CompletedAtUtc","ActivationState","ActivationActorId","ActivationRequestedAtUtc","ActivationCompletedAtUtc")
                  VALUES({Guid.NewGuid()},'organization-manager',{org},{admin},{h2},{h2},{orgPhone},'created',{orgManager},{past},{past},'activated',{admin},{past},{past});
                INSERT INTO public.central_bank_read_summary_grants("NominationId","Capability","Subject","BankId","AuthorizedBy","AuthorizedAtUtc") VALUES
                  ({bankNomination},'summary',{bankManager.ToString("D")},{bank.BankId},{admin},{past}),
                  ({bankNomination},'request-references',{bankManager.ToString("D")},{bank.BankId},{admin},{past});
                INSERT INTO public.central_organization_read_grants("NominationId","Subject","AuthorizedBy","AuthorizedAtUtc") VALUES({orgNomination},{orgManager.ToString("D")},{admin},{past});
                INSERT INTO public.organization_plan_acceptance_grants("NominationId","Subject","AuthorizedBy","AuthorizedAtUtc") VALUES({orgNomination},{orgManager.ToString("D")},{admin},{past});
                """);
            db.BankLoanPlanVersions.Add(new BankLoanPlanVersionRow{Id=planVersion,PlanId=planId,Version=version,BankId=bank.BankId,Title="Fixture organization plan",InterestTerms="Fixture",Scope=BankLoanPlanScope.Organizational,
                Status=BankLoanPlanStatus.Published,TermMonths=12,CreatedAtUtc=past,AllowedOrganizations=[new(){PlanVersionId=planVersion,OrganizationId=org}]});
            db.CreditApplications.Add(new CreditApplicationRow{Id=caseId,ApplicantUserId=tenant,Status=CreditApplicationStatus.PropertyContractPending,BankLoanPlanId=planId,BankLoanPlanVersion=version,CreatedAtUtc=past,UpdatedAtUtc=past});
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO public.bank_loan_plan_brokerage_bindings("PlanVersionId","RelationshipId","BankPartnerId","BrokerageId","BoundAtUtc")
                  VALUES({planVersion},{bank.RelationshipId},{bank.BankPartnerId},{bank.BrokerageId},{past});
                INSERT INTO public.credit_application_brokerage_bindings("ApplicationId","PlanVersionId","RelationshipId","BankPartnerId","BrokerageId","AcceptedAtUtc")
                  VALUES({caseId},{planVersion},{bank.RelationshipId},{bank.BankPartnerId},{bank.BrokerageId},{past});
                INSERT INTO public.organization_plan_acceptances("Id","OrganizationId","PlanVersionId","OrganizationShareBps","AcceptedNominationId","AcceptedBy","AcceptedAtUtc")
                  VALUES({acceptance},{org},{planVersion},2500,{orgNomination},{orgManager},{past});
                INSERT INTO public.organization_beneficiary_roster("Id","OrganizationId","NationalDigest","LastFour","MobileDigest","MobileLastFour","AddedBy","AddedAtUtc")
                  VALUES({roster},{org},{new byte[32]},'1234',{new byte[32]},'5678',{orgManager},{past});
                INSERT INTO public.organization_beneficiary_account_consents("Id","RosterId","UserId","ProfileUpdatedAtUtc","VerifiedUntilUtc","ConsentedAtUtc")
                  VALUES({accountConsent},{roster},{tenant},{past},{confirmed.AddDays(10)},{past});
                INSERT INTO public.organization_case_plan_consents("Id","ApplicationId","ApplicantUserId","OrganizationId","PlanVersionId","AcceptanceId","AccountConsentId","RosterId","OrganizationShareBps","TenantShareBps","ConsentedAtUtc")
                  VALUES({consent},{caseId},{tenant},{org},{planVersion},{acceptance},{accountConsent},{roster},2500,7500,{past});
                """);
            db.LeaseContracts.Add(new LeaseContractRow{Id=orgContract,TenantUserId=tenant,OwnerUserId=owner,PropertyId=Guid.NewGuid(),CreditApplicationId=caseId,BankLoanPlanId=planId,BankLoanPlanVersion=version,Status=LeaseContractStatus.Active,CreatedAtUtc=past,UpdatedAtUtc=past});
            await db.SaveChangesAsync();
        }
        // Explicit synthetic authority/finalizer in the isolated test. No real
        // provider is queried and no production authority is registered.
        var settlement=Guid.NewGuid();var revenue=Guid.NewGuid();
        async Task<ApprovedPaymentIntent> Transfer(ApprovedPaymentPurpose purpose,PaymentPartyKind fromKind,Guid from,
            PaymentPartyKind toKind,Guid to,Guid? lease,ProviderPaymentMode mode,bool finish=true,bool authorized=true)
        {
            var i=new ApprovedPaymentIntent(Guid.NewGuid(),Guid.NewGuid(),lease,purpose,new(fromKind,from,Guid.NewGuid()),new(toKind,to,Guid.NewGuid()),120000m,"IRR","fixture-provider",mode);
            var executor=new EfApprovedPaymentExecutionStore(dbFactory,new Authority(i),new Finalizer(),new FixedClock(confirmed));
            Assert.Equal(authorized?PaymentExecutionClaimKind.FirstSubmission:PaymentExecutionClaimKind.MissingOrUnauthorized,
                (await executor.ClaimAsync(i.InstructionId,i.Provider,new HashSet<ProviderPaymentMode>{mode},default)).Kind);
            if(finish&&authorized)Assert.True(await executor.RecordAsync(i,new(i.InstructionId,ApprovedPaymentRouting.IdempotencyKey(i.InstructionId),ProviderExecutionStatus.Confirmed,i.Provider,$"fixture-reference-{i.InstructionId:D}"),default));
            return i;
        }
        var shared=await Transfer(ApprovedPaymentPurpose.OrganizationShare,PaymentPartyKind.Organization,org,PaymentPartyKind.CharKhooneSettlement,settlement,orgContract,ProviderPaymentMode.GatewayCollection);
        var foreign=await Transfer(ApprovedPaymentPurpose.OrganizationShare,PaymentPartyKind.Organization,foreignOrg,PaymentPartyKind.CharKhooneSettlement,settlement,orgContract,ProviderPaymentMode.GatewayCollection);
        var unrequestedFunding=await Transfer(ApprovedPaymentPurpose.BankFunding,PaymentPartyKind.Bank,bank.BankPartnerId,PaymentPartyKind.Brokerage,bank.BrokerageId,contract,ProviderPaymentMode.AuthorizedTransfer,authorized:false);
        // Keep the accepted-plan routing proof distinct from actual bank-funding
        // authorization, which the signed review/request fixture exercises.
        var placement=await Transfer(ApprovedPaymentPurpose.BrokeragePlacement,PaymentPartyKind.CharKhooneSettlement,settlement,PaymentPartyKind.Brokerage,bank.BrokerageId,contract,ProviderPaymentMode.AuthorizedTransfer);
        var payout=await Transfer(ApprovedPaymentPurpose.OwnerPayout,PaymentPartyKind.CharKhooneSettlement,settlement,PaymentPartyKind.Owner,bank.OwnerUserId,contract,ProviderPaymentMode.AuthorizedTransfer);
        var monthly=await Transfer(ApprovedPaymentPurpose.TenantMonthly,PaymentPartyKind.Tenant,bank.TenantUserId,PaymentPartyKind.CharKhooneSettlement,settlement,contract,ProviderPaymentMode.GatewayCollection);
        var membership=await Transfer(ApprovedPaymentPurpose.MembershipFee,PaymentPartyKind.Tenant,tenant,PaymentPartyKind.CharKhooneRevenue,revenue,null,ProviderPaymentMode.GatewayCollection);
        var pending=await Transfer(ApprovedPaymentPurpose.OrganizationShare,PaymentPartyKind.Organization,org,PaymentPartyKind.CharKhooneSettlement,settlement,orgContract,ProviderPaymentMode.GatewayCollection,false);

        WebApplicationFactory<Program> Setup(bool enabled)=>host.WithWebHostBuilder(builder=>{
            builder.UseSetting("SharedConfirmedPayments:ReadEnabled",enabled?"true":"false");
            foreach(var key in new[]{"CentralPartnerDirectory:BanksEnabled","CentralPartnerDirectory:ManagerNominationsEnabled","BankReadSummary:RuntimeEnabled","BankReadSummary:RequestReferencesRuntimeEnabled",
                "CentralPartnerDirectory:OrganizationsEnabled","OrganizationPanel:ReadEnabled","OrganizationPlanAcceptance:Enabled"})builder.UseSetting(key,"true");
            builder.ConfigureServices(services=>services.AddSingleton<IClaimsTransformation>(new Roles(admin,bankManager,orgManager,bankPhone,orgPhone)));
        });
        static HttpClient Signed(WebApplicationFactory<Program> f,Guid subject){var c=f.CreateClient();c.DefaultRequestHeaders.Add("X-Test-Subject",subject.ToString("D"));return c;}
        using var on=Setup(true);using var off=Setup(false);using var bankClient=Signed(on,bankManager);using var orgClient=Signed(on,orgManager);
        using var adminClient=Signed(on,admin);using var customer=Signed(on,tenant);using var disabled=Signed(off,admin);using var anonymous=on.CreateClient();
        var bankPath=$"/api/v1/partners/banks/{bank.BankPartnerId:D}/confirmed-payments";var orgPath=$"/api/v1/partners/organizations/{org:D}/confirmed-payments";const string adminPath="/api/v1/admin/confirmed-payments";
        Assert.Equal(HttpStatusCode.Unauthorized,(await anonymous.GetAsync(adminPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await disabled.GetAsync(adminPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await bankClient.GetAsync(adminPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await customer.GetAsync(bankPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await bankClient.GetAsync(orgPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await bankClient.GetAsync($"/api/v1/partners/banks/{foreignBank:D}/confirmed-payments")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await orgClient.GetAsync($"/api/v1/partners/organizations/{foreignOrg:D}/confirmed-payments")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await bankClient.GetAsync(bankPath+"?page=0")).StatusCode);
        async Task<JsonElement> Read(HttpClient client,string path)
        {
            using var response=await client.GetAsync(path);Assert.Equal(HttpStatusCode.OK,response.StatusCode);Assert.True(response.Headers.CacheControl!.NoStore);
            var raw=await response.Content.ReadAsStringAsync();Assert.DoesNotContain("fixture-reference",raw);Assert.DoesNotContain(tenant.ToString("D"),raw);
            Assert.DoesNotContain(shared.Source.VerifiedAccountBindingId.ToString("D"),raw);return JsonSerializer.Deserialize<JsonElement>(raw);
        }
        static HashSet<Guid> Ids(JsonElement v)=>v.GetProperty("items").EnumerateArray().Select(x=>x.GetProperty("id").GetGuid()).ToHashSet();
        var bankPage=await Read(bankClient,bankPath);var orgPage=await Read(orgClient,orgPath);var adminPage=await Read(adminClient,adminPath);
        Assert.True(new[]{shared.InstructionId,placement.InstructionId,payout.InstructionId,monthly.InstructionId}.ToHashSet().SetEquals(Ids(bankPage)));
        Assert.Equal(shared.InstructionId,Assert.Single(Ids(orgPage)));
        Assert.True(new[]{shared.InstructionId,foreign.InstructionId,placement.InstructionId,payout.InstructionId,monthly.InstructionId,membership.InstructionId}.ToHashSet().SetEquals(Ids(adminPage)));
        Assert.DoesNotContain(pending.InstructionId,Ids(adminPage));
        Assert.DoesNotContain(unrequestedFunding.InstructionId,Ids(bankPage));Assert.DoesNotContain(unrequestedFunding.InstructionId,Ids(adminPage));
        Assert.Equal(bank.BankPartnerId,bankPage.GetProperty("scopeId").GetGuid());Assert.Equal(org,orgPage.GetProperty("scopeId").GetGuid());
        Assert.Equal(JsonValueKind.Null,adminPage.GetProperty("scopeId").ValueKind);
        var orgRow=orgPage.GetProperty("items")[0];Assert.Equal(consent,orgRow.GetProperty("caseReference").GetGuid());Assert.Equal(JsonValueKind.Null,orgRow.GetProperty("contractId").ValueKind);
        Assert.Equal("120000",orgRow.GetProperty("amountRial").GetString());Assert.Equal("IRR",orgRow.GetProperty("currency").GetString());
        Assert.Equal(caseId,bankPage.GetProperty("items").EnumerateArray().Single(x=>x.GetProperty("id").GetGuid()==shared.InstructionId).GetProperty("caseReference").GetGuid());
        var export=await Read(orgClient,orgPath+"/export");Assert.Equal("organization-confirmed-payments",export.GetProperty("report").GetString());
        Assert.Equal(consent.ToString("D"),export.GetProperty("rows")[0][0].GetString());
        Assert.Empty(Ids(await Read(orgClient,orgPath+"?page=2")));
        await using(var db=await dbFactory.CreateDbContextAsync())
        {
            var journal=await db.JournalEntries.SingleAsync(x=>x.ReferenceId==shared.InstructionId);var lines=await db.JournalLines.Where(x=>x.JournalEntryId==journal.Id).ToListAsync();var reversal=Guid.NewGuid();
            db.JournalEntries.Add(new JournalEntryRow{Id=reversal,ReferenceType="FixtureReversal",ReferenceId=journal.Id,IdempotencyKey=$"fixture-reversal-{journal.Id:D}",
                Description="Fixture reversal",OccurredAtUtc=now,PostedAtUtc=now,ReversalOfJournalEntryId=journal.Id});
            db.JournalLines.AddRange(lines.Select(x=>new JournalLineRow{Id=Guid.NewGuid(),JournalEntryId=reversal,LedgerAccountId=x.LedgerAccountId,DebitRial=x.CreditRial,CreditRial=x.DebitRial}));
            await db.SaveChangesAsync();
        }
        Assert.Empty(Ids(await Read(orgClient,orgPath)));Assert.DoesNotContain(shared.InstructionId,Ids(await Read(bankClient,bankPath)));Assert.DoesNotContain(shared.InstructionId,Ids(await Read(adminClient,adminPath)));
        await using(var db=await dbFactory.CreateDbContextAsync())
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE public.central_bank_read_summary_grants SET "RevokedBy"={admin},"RevokedAtUtc"={now} WHERE "NominationId"={bankNomination} AND "Capability"='request-references';
                UPDATE public.organization_plan_acceptance_grants SET "RevokedBy"={admin},"RevokedAtUtc"={now} WHERE "NominationId"={orgNomination};
                """);
        Assert.Equal(HttpStatusCode.NotFound,(await bankClient.GetAsync(bankPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await orgClient.GetAsync(orgPath)).StatusCode);
    }

    public sealed class BoundPlan {public Guid BankPartnerId{get;set;}public Guid BrokerageId{get;set;}public Guid RelationshipId{get;set;}public string BankId{get;set;}="";public Guid TenantUserId{get;set;}public Guid OwnerUserId{get;set;}}
    private sealed class FixedClock(DateTimeOffset now):TimeProvider {public override DateTimeOffset GetUtcNow()=>now;}
    private sealed class Authority(ApprovedPaymentIntent i):IEfApprovedPaymentAuthority
    {public Task<ApprovedPaymentIntent?> ReadAuthorizedAsync(CharkhooneDbContext db,Guid id,CancellationToken ct)=>Task.FromResult<ApprovedPaymentIntent?>(id==i.InstructionId?i:null);}
    private sealed class Finalizer:IEfApprovedPaymentFinalizer
    {
        public Task<ApprovedPaymentFinalization> FinalizeAsync(CharkhooneDbContext db,ApprovedPaymentIntent i,PaymentExecutionEvidence evidence,DateTimeOffset now,CancellationToken ct)
        {
            var debit=Guid.NewGuid();var credit=Guid.NewGuid();var journal=Guid.NewGuid();
            db.LedgerAccounts.AddRange(new LedgerAccountRow{Id=debit,Code=$"fixture-debit-{i.InstructionId:D}",Name="Fixture debit",Currency="IRR",CreatedAtUtc=now},new LedgerAccountRow{Id=credit,Code=$"fixture-credit-{i.InstructionId:D}",Name="Fixture credit",Currency="IRR",CreatedAtUtc=now});
            db.JournalEntries.Add(new JournalEntryRow{Id=journal,ReferenceType="ApprovedPaymentIntent",ReferenceId=i.InstructionId,IdempotencyKey=EfApprovedPaymentExecutionStore.JournalKey(i.InstructionId),Description="Fixture only",OccurredAtUtc=now,PostedAtUtc=now});
            db.JournalLines.AddRange(new JournalLineRow{Id=Guid.NewGuid(),JournalEntryId=journal,LedgerAccountId=debit,DebitRial=i.AmountRial},new JournalLineRow{Id=Guid.NewGuid(),JournalEntryId=journal,LedgerAccountId=credit,CreditRial=i.AmountRial});
            return Task.FromResult(new ApprovedPaymentFinalization(true,journal));
        }
    }
    private sealed class Roles(Guid admin,Guid bank,Guid org,string bankPhone,string orgPhone):IClaimsTransformation
    {
        public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal p)
        {
            if(p.Identity is ClaimsIdentity i&&Guid.TryParse(p.FindFirstValue("sub"),out var subject))
            {
                if(subject==admin&&!p.HasClaim(c=>c.Type=="realm_access"))i.AddClaim(new Claim("realm_access","{\"roles\":[\"platform-admin\"]}"));
                if((subject==bank||subject==org)&&!p.HasClaim(c=>c.Type=="charkhoone_roles"))
                {
                    i.AddClaim(new Claim("charkhoone_roles",subject==bank?"bank-staff":"organization-staff"));
                    if(!p.HasClaim(c=>c.Type=="phone_number"))i.AddClaim(new Claim("phone_number",subject==bank?bankPhone:orgPhone));
                    if(!p.HasClaim(c=>c.Type=="phone_number_verified"))i.AddClaim(new Claim("phone_number_verified","true"));
                }
            }
            return Task.FromResult(p);
        }
    }
}
