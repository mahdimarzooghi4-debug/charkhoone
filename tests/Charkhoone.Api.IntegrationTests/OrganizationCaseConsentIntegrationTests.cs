using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Charkhoone.Api.Identity;
using Charkhoone.Domain.CreditApplications;
using Charkhoone.Domain.Finance;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public sealed class OrganizationCaseConsentIntegrationTests(CharkhooneApiFactory factory):IClassFixture<CharkhooneApiFactory>
{
    [Theory]
    [InlineData(false,false)]
    [InlineData(true,false)]
    [InlineData(false,true)]
    public async Task ExactConsentCapturesImmutableSplitAndOwnCaseWithoutAdvancingGatedFunding(bool canonicalSelectionEnabled,bool memberAssignmentEnabled)
    {
        await using var isolated=new IsolatedQueueDatabase(factory.ConnectionString);var host=isolated.Factory;await host.MigrateAsync();
        var admin=Guid.NewGuid();var manager=Guid.NewGuid();var subject=Guid.NewGuid();var tenant=Guid.NewGuid();var outsider=Guid.NewGuid();
        var org=Guid.NewGuid();var foreign=Guid.NewGuid();var nomination=Guid.NewGuid();var now=DateTimeOffset.UtcNow;
        var appId=Guid.NewGuid();var otherAppId=Guid.NewGuid();
        const string managerPhone="09123334456",tenantPhone="09121234567",national="0071234561";
        var bankPartner=Guid.NewGuid();var bank="fixture-"+Guid.NewGuid().ToString("D");var profileKey=RandomNumberGenerator.GetBytes(32);var rosterKey=RandomNumberGenerator.GetBytes(32);
        var evidenceKey="fixture-only-case-consent-evidence-key";
        await using var db=new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(host.ConnectionString).Options);
        db.Users.AddRange(new[]{(admin,admin),(manager,subject),(tenant,tenant),(outsider,outsider)}.Select(x=>new UserRow{Id=x.Item1,OidcSubject=x.Item2.ToString("D"),CreatedAtUtc=now}));
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO central_organization_directory ("Id","Name") VALUES({org},'Own org'),({foreign},'Foreign org');
            INSERT INTO central_bank_directory ("Id","BankId","Name") VALUES({bankPartner},{bank},'Fixture bank');
            INSERT INTO central_organization_manager_nominations ("Id","PartnerId","UserId","NominatedBy","NominatedAtUtc")
              VALUES({nomination},{org},{manager},{admin},{now});
            INSERT INTO central_account_provisioning ("Id","Category","OrganizationId","ActorId","PayloadHash","UsernameHash","ExpectedMobile","State","Subject","RequestedAtUtc","CompletedAtUtc","ActivationState","ActivationActorId","ActivationRequestedAtUtc","ActivationCompletedAtUtc")
              VALUES({Guid.NewGuid()},'organization-manager',{org},{admin},{new string('a',64)},{Guid.NewGuid().ToString("N")+Guid.NewGuid().ToString("N")},{managerPhone},'created',{subject},{now},{now},'activated',{admin},{now},{now});
            """);
        db.CreditApplications.AddRange(new CreditApplicationRow{Id=appId,ApplicantUserId=tenant,Status=CreditApplicationStatus.PlanSelectionPending,CreatedAtUtc=now,UpdatedAtUtc=now},
            new CreditApplicationRow{Id=otherAppId,ApplicantUserId=outsider,Status=CreditApplicationStatus.PlanSelectionPending,CreatedAtUtc=now,UpdatedAtUtc=now});
        BankLoanPlanVersionRow Plan(Guid? scope)
        {
            var id=Guid.NewGuid();return new(){Id=id,PlanId=Guid.NewGuid(),Version="v1",Title="Fixture terms",BankId=bank,InterestTerms="Fixture conditions",
                Scope=scope is null?BankLoanPlanScope.Public:BankLoanPlanScope.Organizational,Status=BankLoanPlanStatus.Published,TermMonths=12,CreatedAtUtc=now,
                AllowedOrganizations=scope is {} o?[new(){PlanVersionId=id,OrganizationId=o}]:[]};
        }
        var plan=Plan(org);var expired=Plan(org);var publicPlan=Plan(null);
        string Details(DateTimeOffset starts,DateTimeOffset ends)=>JsonSerializer.Serialize(new{scope="Organizational",termMonths=12,annualRatePercent="23",
            minFinanceToman="1000000",maxFinanceToman="500000000",totalResourcesToman="1000000000",
            startsOn=starts.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture),endsOn=ends.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture),
            grades=new[]{"A1","C3"},organizationIds=new[]{org}});
        plan.StructuredDetailsJson=Details(now.AddDays(-1),now.AddDays(30));
        expired.StructuredDetailsJson=Details(now.AddDays(-20),now.AddDays(-10));
        db.BankLoanPlanVersions.AddRange(plan,expired,publicPlan);
        var secondPlan=Plan(org);secondPlan.StructuredDetailsJson=Details(now.AddDays(-1),now.AddDays(30));
        if(memberAssignmentEnabled)db.BankLoanPlanVersions.Add(secondPlan);
        await db.SaveChangesAsync();
        using var configured=host.WithWebHostBuilder(b=>{
            b.UseSetting("CentralPartnerDirectory:OrganizationsEnabled","true");b.UseSetting("OrganizationPanel:ReadEnabled","true");b.UseSetting("OrganizationPanel:GrantAdministrationEnabled","true");
            b.UseSetting("OrganizationPlanAcceptance:Enabled","true");b.UseSetting("OrganizationPlanAcceptance:GrantAdministrationEnabled","true");b.UseSetting("OrganizationPlanAcceptance:CustomerConsentEnabled","true");
            b.UseSetting("BankPlanAuthoring:StructuredPublicationEnabled","true");
            b.UseSetting("OrganizationPlanAcceptance:CanonicalSelectionEnabled",canonicalSelectionEnabled?"true":"false");b.UseSetting("OrganizationPlanAcceptance:MemberAssignmentsEnabled",memberAssignmentEnabled?"true":"false");
            b.UseSetting("OrganizationBeneficiaryRoster:Enabled","true");b.UseSetting("OrganizationBeneficiaryRoster:GrantAdministrationEnabled","true");
            b.UseSetting("OrganizationBeneficiaryRoster:HmacKey",Convert.ToBase64String(rosterKey));b.UseSetting("OrganizationBeneficiaryRoster:AccountConsentEnabled","true");
            b.UseSetting("CustomerProfile:NationalIdEncryptionKey",Convert.ToBase64String(profileKey));b.UseSetting("IdentityMatch:HmacKey",evidenceKey);b.UseSetting("IdentityMatch:EvidenceValidFor","00:30:00");
            b.ConfigureServices(s=>s.AddSingleton<IClaimsTransformation>(new FixtureClaims(admin,subject,tenant,outsider,managerPhone,tenantPhone)));
        });
        HttpClient Client(Guid id){var c=configured.CreateClient();c.DefaultRequestHeaders.Add("X-Test-Subject",id.ToString("D"));return c;}
        using var a=Client(admin);using var m=Client(subject);using var t=Client(tenant);using var x=Client(outsider);using var anon=configured.CreateClient();
        var person=$"/api/v1/partners/organizations/{org:D}/beneficiaries";
        var planPath=$"/api/v1/partners/organizations/{org:D}/plan-acceptance/{plan.Id:D}";
        var expiredPath=$"/api/v1/partners/organizations/{org:D}/plan-acceptance/{expired.Id:D}";
        var cases=$"/api/v1/partners/organizations/{org:D}/cases";
        var foreignCases=$"/api/v1/partners/organizations/{foreign:D}/cases";
        var grantBase=$"/api/v1/admin/organizations/{org:D}/manager-nominations/{nomination:D}";
        var path=$"/api/v1/credit-applications/{appId:D}/organization-plan-consent";
        var publicPath=$"/api/v1/credit-applications/{appId:D}/loan-plan";
        var acceptance=Guid.NewGuid();var expiredAcceptance=Guid.NewGuid();
        object Choice(Guid accept,Guid version,int share,bool confirm=true)=>new{acceptanceId=accept,organizationId=org,planVersionId=version,organizationShareBps=share,confirm};
        Assert.Equal(HttpStatusCode.Unauthorized,(await anon.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await t.GetAsync($"/api/v1/credit-applications/{otherAppId:D}/organization-plan-consent")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await m.GetAsync(cases)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await a.PutAsync(grantBase+"/organization-read-grant",null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await m.GetAsync(cases)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await a.PutAsync(grantBase+"/organization-plan-acceptance-grant",null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await a.PutAsync(grantBase+"/organization-beneficiary-grant",null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await m.PostAsJsonAsync(person,new{nationalId=national,firstName="مریم",lastName="احمدی",mobile=tenantPhone,confirm=true})).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await m.PostAsJsonAsync(planPath,new{id=acceptance,mode="Shared",organizationShareBps=2500,confirm=true})).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await m.PostAsJsonAsync(expiredPath,new{id=expiredAcceptance,mode="Tenant",organizationShareBps=0,confirm=true})).StatusCode);
        var summaryPath=$"/api/v1/partners/organizations/{org:D}/plan-acceptance-summary";
        using(var response=await m.GetAsync(summaryPath)){
            Assert.Equal(HttpStatusCode.OK,response.StatusCode);Assert.True(response.Headers.CacheControl!.NoStore);
            var summary=await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(org,summary.GetProperty("organizationId").GetGuid());
            var selected=Assert.Single(summary.GetProperty("items").EnumerateArray().Where(z=>z.GetProperty("planVersionId").GetGuid()==plan.Id));
            Assert.Equal(2500,selected.GetProperty("organizationShareBps").GetInt32());
            var expiredSelected=Assert.Single(summary.GetProperty("items").EnumerateArray().Where(z=>z.GetProperty("planVersionId").GetGuid()==expired.Id));
            Assert.Equal(0,expiredSelected.GetProperty("organizationShareBps").GetInt32()); // zero is accepted, not missing
        }
        Assert.Equal(HttpStatusCode.NotFound,(await x.GetAsync(summaryPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await t.GetAsync(summaryPath)).StatusCode);

        var noChoice=await t.GetFromJsonAsync<JsonElement>(path);Assert.Equal(0,noChoice.GetProperty("choices").GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound,(await t.PostAsJsonAsync(path,Choice(acceptance,plan.Id,2500))).StatusCode);
        var ciphertext=CustomerProfileNationalId.Encrypt(tenant,national,profileKey);
        await db.Database.ExecuteSqlInterpolatedAsync($"""INSERT INTO public.customer_profile_national_id (user_id,ciphertext,updated_at) VALUES({tenant},{ciphertext},{now})""");
        static string Digest(string key,string input)=>Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key),Encoding.UTF8.GetBytes(input)));
        db.AuditEvents.Add(new AuditEventRow{Id=Guid.NewGuid(),AggregateType="User",AggregateId=tenant,Action="phone_national_match_verified_v1",
            ActorId="phone-national:fixture",Reason=$"phone:{Digest(evidenceKey,tenantPhone)};national:{Digest(evidenceKey,national)};provider:fixture;reference:fixture",OccurredAtUtc=now});
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.NotFound,(await t.PostAsJsonAsync(path,Choice(acceptance,plan.Id,2500))).StatusCode);
        var code=await db.Database.SqlQuery<int>($"""SELECT "PartnerCode" AS "Value" FROM public.central_organization_directory WHERE "Id"={org}""").SingleAsync();
        const string links="/api/v1/mobile/account/organization-links";
        Assert.Equal(HttpStatusCode.NoContent,(await t.PostAsJsonAsync(links+"/consent",new{organizationCode=code,organizationId=org,confirm=true})).StatusCode);
        Guid consentId=Assert.Single((await t.GetFromJsonAsync<JsonElement>(links)).GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid();
        if(memberAssignmentEnabled)
        {
            var members=$"/api/v1/partners/organizations/{org:D}/member-plans";
            var memberRoster=Assert.Single((await m.GetFromJsonAsync<JsonElement>(person)).GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid();
            var first=Guid.NewGuid();var second=Guid.NewGuid();
            object Assignment(Guid id,Guid member,Guid version,int bps)=>new{id,rosterId=member,planVersionId=version,organizationShareBps=bps};
            var request=new{items=new[]{Assignment(first,memberRoster,plan.Id,2500),Assignment(second,memberRoster,secondPlan.Id,6000)},confirm=true};
            Assert.Equal(HttpStatusCode.NotFound,(await x.GetAsync(members)).StatusCode);
            Assert.Equal(0,(await t.GetFromJsonAsync<JsonElement>(path)).GetProperty("choices").GetArrayLength());
            Assert.Equal(HttpStatusCode.NotFound,(await m.PostAsJsonAsync(members,new{items=new[]{Assignment(Guid.NewGuid(),Guid.NewGuid(),plan.Id,2500)},confirm=true})).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent,(await m.PostAsJsonAsync(members,request)).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent,(await m.PostAsJsonAsync(members,request)).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict,(await m.PostAsJsonAsync(members,new{items=new[]{Assignment(Guid.NewGuid(),memberRoster,plan.Id,1000)},confirm=true})).StatusCode);
            var choices=(await t.GetFromJsonAsync<JsonElement>("/api/v1/customer/organization-plan-offers")).GetProperty("choices").EnumerateArray().ToArray();
            Assert.Equal(2,choices.Length);Assert.Equal(2500,choices.Single(z=>z.GetProperty("acceptanceId").GetGuid()==first).GetProperty("organizationShareBps").GetInt32());
            Assert.Equal(6000,choices.Single(z=>z.GetProperty("acceptanceId").GetGuid()==second).GetProperty("organizationShareBps").GetInt32());
            Assert.Equal(HttpStatusCode.Forbidden,(await x.GetAsync("/api/v1/customer/organization-plan-offers")).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent,(await t.PostAsJsonAsync(path,Choice(first,plan.Id,2500))).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent,(await m.PostAsync(members+"/"+second.ToString("D")+"/revoke",null)).StatusCode);
            Assert.Single((await t.GetFromJsonAsync<JsonElement>("/api/v1/customer/organization-plan-offers")).GetProperty("choices").EnumerateArray());
            Assert.False(await db.LeaseContracts.AnyAsync(z=>z.CreditApplicationId==appId));return;
        }
        var available=await t.GetFromJsonAsync<JsonElement>(path);var only=Assert.Single(available.GetProperty("choices").EnumerateArray());
        Assert.Equal(plan.Id,only.GetProperty("planVersionId").GetGuid());Assert.Equal(2500,only.GetProperty("organizationShareBps").GetInt32());Assert.Equal(7500,only.GetProperty("tenantShareBps").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict,(await t.PostAsJsonAsync(path,Choice(expiredAcceptance,expired.Id,0))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await t.PostAsJsonAsync(path,Choice(acceptance,plan.Id,2500,false))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await t.PostAsJsonAsync(path,Choice(acceptance,plan.Id,10000))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await t.PostAsJsonAsync(path,Choice(acceptance,plan.Id,2500))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await t.PostAsJsonAsync(path,Choice(acceptance,plan.Id,2500))).StatusCode);
        var recorded=await t.GetFromJsonAsync<JsonElement>(path);var current=recorded.GetProperty("current");
        var selectionId=current.GetProperty("id").GetGuid();Assert.Equal("AwaitingStructuredProcessing",current.GetProperty("caseState").GetString());Assert.Equal(canonicalSelectionEnabled,current.GetProperty("canBind").GetBoolean());
        var app=await db.CreditApplications.AsNoTracking().SingleAsync(z=>z.Id==appId);
        Assert.Equal(CreditApplicationStatus.PlanSelectionPending,app.Status);Assert.Null(app.BankLoanPlanId);Assert.Null(app.BankLoanPlanVersion);
        Assert.False(await db.LeaseContracts.AnyAsync(z=>z.CreditApplicationId==appId));
        Assert.Equal(1,await db.AuditEvents.CountAsync(z=>z.AggregateId==appId&&z.Action=="organization_plan_request_consented"));
        Assert.Equal(HttpStatusCode.Conflict,(await t.PostAsJsonAsync(publicPath,new{planId=publicPlan.PlanId,version=publicPlan.Version})).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await m.GetAsync(foreignCases)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await t.GetAsync(cases)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await x.GetAsync(cases)).StatusCode);
        async Task<JsonElement> OwnCase(string url){
            using var response=await m.GetAsync(url);Assert.Equal(HttpStatusCode.OK,response.StatusCode);Assert.True(response.Headers.CacheControl!.NoStore);
            var raw=await response.Content.ReadAsStringAsync();Assert.DoesNotContain(tenant.ToString("D"),raw);Assert.DoesNotContain(national,raw);Assert.DoesNotContain(tenantPhone,raw);Assert.DoesNotContain(otherAppId.ToString("D"),raw);
            using var json=JsonDocument.Parse(raw);return Assert.Single(json.RootElement.GetProperty("items").EnumerateArray()).Clone();
        }
        var view=await OwnCase(cases);Assert.Equal("مریم",view.GetProperty("firstName").GetString());Assert.Equal(2500,view.GetProperty("organizationShareBps").GetInt32());Assert.Null(view.GetProperty("contractStatus").GetString());
        var scopedRosterId=Assert.Single((await m.GetFromJsonAsync<JsonElement>(person)).GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid();
        var memberCase=await OwnCase(cases+"?memberId="+scopedRosterId.ToString("D"));
        Assert.Equal(selectionId,memberCase.GetProperty("id").GetGuid());
        var memberExport=await OwnCase(cases+"/export?memberId="+scopedRosterId.ToString("D"));
        Assert.Equal(selectionId,memberExport.GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.NotFound,(await m.GetAsync(cases+"?memberId="+Guid.NewGuid().ToString("D"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await x.GetAsync(cases+"?memberId="+scopedRosterId.ToString("D"))).StatusCode);

        var bindPath=path+"/"+selectionId.ToString("D")+"/bind";
        if(!canonicalSelectionEnabled)
        {
            Assert.Equal(HttpStatusCode.NotFound,(await t.PostAsJsonAsync(bindPath,new{confirm=true})).StatusCode);
        }
        else
        {
            // The same scope/consent is insufficient without an exact active
            // published brokerage binding; no state or finance side effect.
            Assert.Equal(HttpStatusCode.Conflict,(await t.PostAsJsonAsync(bindPath,new{confirm=true})).StatusCode);
            Assert.Equal(CreditApplicationStatus.PlanSelectionPending,(await db.CreditApplications.AsNoTracking().SingleAsync(z=>z.Id==appId)).Status);
            Assert.Equal(HttpStatusCode.NotFound,(await t.PostAsJsonAsync($"/api/v1/credit-applications/{otherAppId:D}/organization-plan-consent/{selectionId:D}/bind",new{confirm=true})).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,(await m.PostAsJsonAsync(bindPath,new{confirm=true})).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest,(await t.PostAsJsonAsync(bindPath,new{confirm=true,organizationShareBps=10000})).StatusCode);
            var brokerage=Guid.NewGuid();var relation=Guid.NewGuid();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO public.brokerage_partners ("Id","Name","IsActive") VALUES({brokerage},'Fixture brokerage',true);
                INSERT INTO public.central_bank_brokerage_relationships ("Id","BankPartnerId","BrokerageId","AuthorizedBy","AuthorizedAtUtc")
                  VALUES({relation},{bankPartner},{brokerage},{admin},{now});
                INSERT INTO public.bank_loan_plan_brokerage_bindings ("PlanVersionId","RelationshipId","BankPartnerId","BrokerageId","BoundAtUtc")
                  VALUES({plan.Id},{relation},{bankPartner},{brokerage},{now});
                """);
            // Revocation and a new acceptance with identical share cannot
            // silently convert the historical old consent into a canonical one.
            Assert.Equal(HttpStatusCode.NoContent,(await m.PostAsJsonAsync(planPath+"/"+acceptance.ToString("D")+"/revoke",new{confirm=true})).StatusCode);
            var newAcceptance=Guid.NewGuid();
            Assert.Equal(HttpStatusCode.NoContent,(await m.PostAsJsonAsync(planPath,new{id=newAcceptance,mode="Shared",organizationShareBps=2500,confirm=true})).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict,(await t.PostAsJsonAsync(bindPath,new{confirm=true})).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict,(await t.PostAsJsonAsync(path,Choice(newAcceptance,plan.Id,2500))).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent,(await t.PostAsJsonAsync(path+"/"+selectionId.ToString("D")+"/withdraw",new{confirm=true})).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,(await t.PostAsJsonAsync(bindPath,new{confirm=true})).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent,(await t.PostAsJsonAsync(path,Choice(newAcceptance,plan.Id,2500))).StatusCode);
            var fresh=(await t.GetFromJsonAsync<JsonElement>(path)).GetProperty("current");
            var freshId=fresh.GetProperty("id").GetGuid();Assert.NotEqual(selectionId,freshId);
            var freshBind=path+"/"+freshId.ToString("D")+"/bind";
            var concurrent=await Task.WhenAll(t.PostAsJsonAsync(freshBind,new{confirm=true}),t.PostAsJsonAsync(freshBind,new{confirm=true}));
            Assert.All(concurrent,r=>Assert.Equal(HttpStatusCode.NoContent,r.StatusCode));
            var selectedApp=await db.CreditApplications.AsNoTracking().SingleAsync(z=>z.Id==appId);
            Assert.Equal(CreditApplicationStatus.PropertyContractPending,selectedApp.Status);
            Assert.Equal(plan.PlanId,selectedApp.BankLoanPlanId);Assert.Equal(plan.Version,selectedApp.BankLoanPlanVersion);
            Assert.True(await db.Database.SqlQuery<bool>($"""
                SELECT EXISTS(SELECT 1 FROM public.organization_case_plan_consents s
                    JOIN public.credit_application_brokerage_bindings b ON b."ApplicationId"=s."ApplicationId" AND b."PlanVersionId"=s."PlanVersionId"
                    WHERE s."Id"={freshId} AND s."AcceptanceId"={newAcceptance} AND s."BoundAtUtc"=b."AcceptedAtUtc"
                        AND s."OrganizationShareBps"=2500 AND b."RelationshipId"={relation} AND b."BrokerageId"={brokerage}) AS "Value"
                """).SingleAsync());
            var selected=(await t.GetFromJsonAsync<JsonElement>(path)).GetProperty("current");
            Assert.Equal("PlanBound",selected.GetProperty("caseState").GetString());Assert.False(selected.GetProperty("canWithdraw").GetBoolean());Assert.False(selected.GetProperty("canBind").GetBoolean());
            Assert.Equal(HttpStatusCode.Conflict,(await t.PostAsJsonAsync(path+"/"+freshId.ToString("D")+"/withdraw",new{confirm=true})).StatusCode);
            Assert.Throws<Npgsql.PostgresException>(()=>db.Database.ExecuteSqlInterpolated($"""
                UPDATE public.organization_case_plan_consents SET "WithdrawnAtUtc"=CURRENT_TIMESTAMP WHERE "Id"={freshId}
                """));
            // Later revocation preserves the previously approved exact choice.
            Assert.Equal(HttpStatusCode.NoContent,(await m.PostAsJsonAsync(planPath+"/"+newAcceptance.ToString("D")+"/revoke",new{confirm=true})).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent,(await t.PostAsync(links+"/"+consentId.ToString("D")+"/revoke",null)).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent,(await t.PostAsJsonAsync(freshBind,new{confirm=true})).StatusCode);
            Assert.Equal(1,await db.AuditEvents.CountAsync(z=>z.AggregateId==appId&&z.Action=="organization_plan_canonical_selection_bound"));
            Assert.Equal(1,await db.OutboxMessages.CountAsync(z=>z.Type=="credit-application.organization-plan-bound.v1"));
            Assert.False(await db.LeaseContracts.AnyAsync(z=>z.CreditApplicationId==appId));
            Assert.False(await db.CreditEligibilityAssessments.AnyAsync(z=>z.CreditApplicationId==appId));
            var own=(await m.GetFromJsonAsync<JsonElement>(cases)).GetProperty("items").EnumerateArray();
            Assert.Equal("PlanBound",Assert.Single(own.Where(z=>z.GetProperty("id").GetGuid()==freshId)).GetProperty("caseState").GetString());
            await StructuredPropertyContractRegistrationIntegrationTests.AssertForBoundCaseAsync(host.ConnectionString,appId,tenant,admin,2500,DateTimeOffset.UtcNow);
            var registered=(await m.GetFromJsonAsync<JsonElement>(cases)).GetProperty("items").EnumerateArray();
            Assert.Equal("ContractLinked",Assert.Single(registered.Where(z=>z.GetProperty("id").GetGuid()==freshId)).GetProperty("caseState").GetString());
            // The public selection flag alone must not enable an organizational
            // case. Its own exact bound consent/terms and underwriting flag are required.
            var gradeSettings=new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{
                ["BankPlanAuthoring:StructuredPublicationEnabled"]="true",["BankPlanAuthoring:BrokerageBindingEnabled"]="true",
                ["BankPlanAuthoring:StructuredPublicSelectionEnabled"]="true",["StructuredPropertyContract:PublicRegistrationEnabled"]="true",
                ["OrganizationPlanAcceptance:CanonicalSelectionEnabled"]="true",["StructuredPropertyContract:OrganizationRegistrationEnabled"]="true"}).Build();
            var grade=new VerifiedGradeFixture();
            await using(var underwritingDb=new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(host.ConnectionString).Options))
            {
                var denied=await new Charkhoone.Infrastructure.CreditEligibility.EfCreditEligibilityService(underwritingDb,grade,gradeSettings).EvaluateAsync(appId,tenant,DateTimeOffset.UtcNow);
                Assert.Equal(Charkhoone.Application.CreditEligibility.EvaluateCreditEligibilityOutcome.InvalidState,denied.Outcome);Assert.Equal(0,grade.CallCount);
            }
            gradeSettings["BankPlanAuthoring:StructuredOrganizationalUnderwritingEnabled"]="true";
            await using(var underwritingDb=new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(host.ConnectionString).Options))
            {
                var exactPlan=await underwritingDb.BankLoanPlanVersions.SingleAsync(p=>p.Id==plan.Id);
                var contract=await underwritingDb.LeaseContracts.SingleAsync(c=>c.CreditApplicationId==appId);
                var trusted=await Charkhoone.Infrastructure.Partners.StructuredPublicPlanPolicy.ReadTrustedTermsAsync(underwritingDb,exactPlan,contract,default);
                Assert.NotNull(trusted);Assert.Equal(freshId,trusted!.PayerTerms.Selection.ConsentId);Assert.Equal(newAcceptance,trusted.PayerTerms.Selection.AcceptanceId);
                Assert.Equal(2500,trusted.PayerTerms.Selection.OrganizationShareBps);Assert.Equal(brokerage,trusted.PayerTerms.Selection.BrokerageId);
                var allowed=await new Charkhoone.Infrastructure.CreditEligibility.EfCreditEligibilityService(underwritingDb,grade,gradeSettings).EvaluateAsync(appId,tenant,DateTimeOffset.UtcNow);
                Assert.Equal(Charkhoone.Application.CreditEligibility.EvaluateCreditEligibilityOutcome.Applied,allowed.Outcome);
                Assert.Equal(CreditApplicationStatus.DecisionReady,allowed.Eligibility!.ApplicationStatus);
                Assert.Equal(CreditAllocationCalculator.CalculateMaximumLoan(trusted.ContractTerms.FullDepositEquivalentRial,"A1"),allowed.Eligibility.MaximumEligibleLoanRial);
                Assert.False(await underwritingDb.FundingAllocations.AnyAsync(f=>f.CreditApplicationId==appId));
            }
            Assert.Equal(1,grade.CallCount);
            return;
        }
        // A later manager revision, account consent revoke or roster revoke does
        // not rewrite the separately consented request. User can withdraw it.
        Assert.Equal(HttpStatusCode.NoContent,(await m.PostAsJsonAsync(planPath+"/"+acceptance.ToString("D")+"/revoke",new{confirm=true})).StatusCode);
        var revised=Guid.NewGuid();Assert.Equal(HttpStatusCode.NoContent,(await m.PostAsJsonAsync(planPath,new{id=revised,mode="Organization",organizationShareBps=10000,confirm=true})).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await t.PostAsync(links+"/"+consentId.ToString("D")+"/revoke",null)).StatusCode);
        var roster=await m.GetFromJsonAsync<JsonElement>(person);var rosterId=Assert.Single(roster.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent,(await m.PostAsync(person+"/"+rosterId.ToString("D")+"/revoke",null)).StatusCode);
        Assert.Equal(2500,(await OwnCase(cases+"/export")).GetProperty("organizationShareBps").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict,(await t.PostAsJsonAsync(path,Choice(revised,plan.Id,10000))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await t.PostAsJsonAsync(path+"/"+selectionId.ToString("D")+"/withdraw",new{confirm=true})).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await t.PostAsJsonAsync(path+"/"+selectionId.ToString("D")+"/withdraw",new{confirm=true})).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await t.PostAsJsonAsync(publicPath,new{planId=publicPlan.PlanId,version=publicPlan.Version})).StatusCode);
        var withdrawn=await OwnCase(cases);Assert.Equal("Withdrawn",withdrawn.GetProperty("caseState").GetString());Assert.Null(withdrawn.GetProperty("contractStatus").GetString());
        Assert.Equal(HttpStatusCode.NoContent,(await a.PostAsync(grantBase+"/organization-plan-acceptance-grant/revoke",null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await m.GetAsync(cases)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await m.GetAsync(summaryPath)).StatusCode);
    }
    private sealed class VerifiedGradeFixture:Charkhoone.Application.CreditEligibility.IExternalCreditGradeAdapter
    {
        public string Provider=>"fixture-verified-organizational-grade";
        public int CallCount{get;private set;}
        public Task<Charkhoone.Application.CreditEligibility.ExternalCreditGradeResponse> CheckAsync(
            Charkhoone.Application.CreditEligibility.ExternalCreditGradeRequest request,CancellationToken cancellationToken=default)
        {CallCount++;return Task.FromResult(new Charkhoone.Application.CreditEligibility.ExternalCreditGradeResponse(
            ExternalCreditResultStatus.Valid,Provider,"A1",$"fixture-grade:{request.AssessmentId:D}"));}
    }
    private sealed class FixtureClaims(Guid admin,Guid manager,Guid tenant,Guid outsider,string managerPhone,string tenantPhone):IClaimsTransformation
    {
        public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal p){
            if(p.Identity is ClaimsIdentity i&&Guid.TryParse(p.FindFirstValue("sub"),out var id)){
                if(id==admin&&!p.HasClaim(x=>x.Type=="realm_access"))i.AddClaim(new Claim("realm_access","{\"roles\":[\"platform-admin\"]}"));
                if(!p.HasClaim(x=>x.Type=="charkhoone_roles")){
                    if(id==manager||id==outsider){i.AddClaim(new Claim("charkhoone_roles","organization-staff"));i.AddClaim(new Claim("phone_number_verified","true"));i.AddClaim(new Claim("phone_number",managerPhone));}
                    if(id==tenant){i.AddClaim(new Claim("charkhoone_roles","customer"));i.AddClaim(new Claim("phone_number_verified","true"));i.AddClaim(new Claim("phone_number",tenantPhone));}
                }
            }
            return Task.FromResult(p);
        }
    }
}
