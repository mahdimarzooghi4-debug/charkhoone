using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Charkhoone.Domain.CreditApplications;
using Charkhoone.Domain.Finance;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public sealed class BankPlanAuthoringIntegrationTests(CharkhooneApiFactory factory) : IClassFixture<CharkhooneApiFactory>
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExactActivatedManagerAndIndependentCapabilityPublishVersionWithoutSecondApproval(bool knownLender)
    {
        await using var isolated=new IsolatedQueueDatabase(factory.ConnectionString);
        var host=isolated.Factory;
        await host.MigrateAsync();
        var adminId=Guid.NewGuid();var managerId=Guid.NewGuid();var rolelessId=Guid.NewGuid();
        var partner=Guid.NewGuid();var foreign=Guid.NewGuid();var nomination=Guid.NewGuid();
        var bankId=knownLender?$"fixture-{partner:D}":$"central-directory:{partner:D}"; var foreignKey=bankId.ToUpperInvariant();
        var adminSubject=$"plan-admin-{adminId:D}";var managerSubject=managerId.ToString("D");var rolelessSubject=rolelessId.ToString("D");
        var now=DateTimeOffset.UtcNow;
        await using var db=new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(host.ConnectionString).Options);
        db.Users.AddRange(new[]{(adminId,adminSubject),(managerId,managerSubject),(rolelessId,rolelessSubject)}
            .Select(u=>new UserRow{Id=u.Item1,OidcSubject=u.Item2,CreatedAtUtc=now}));
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO central_bank_directory ("Id","BankId","Name") VALUES
            ({partner},{bankId},'Authorized fixture bank'),({foreign},{foreignKey},'Foreign fixture bank')
            """);
        var hash=Guid.NewGuid().ToString("N")+Guid.NewGuid().ToString("N");
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO central_account_provisioning
            ("Id","Category","BankId","ActorId","PayloadHash","UsernameHash","ExpectedMobile","State","Subject",
            "RequestedAtUtc","CompletedAtUtc","ActivationState","ActivationActorId","ActivationRequestedAtUtc","ActivationCompletedAtUtc")
            VALUES({Guid.NewGuid()},'bank-manager',{partner},{adminId},{hash},{hash},'09123334456','created',{managerId},
            {now},{now},'activated',{adminId},{now},{now})
            """);
        BankLoanPlanVersionRow Published(string bank,string title)=>new(){Id=Guid.NewGuid(),PlanId=Guid.NewGuid(),
            Version="v1",BankId=bank,Title=title,InterestTerms="Existing terms",Scope=BankLoanPlanScope.Public,
            Status=BankLoanPlanStatus.Published,TermMonths=12,CreatedAtUtc=now};
        var source=Published(bankId,"Existing bank plan");var foreignSource=Published(foreignKey,"Foreign plan");
        if(knownLender)db.BankLoanPlanVersions.Add(source);db.BankLoanPlanVersions.Add(foreignSource);await db.SaveChangesAsync();
        using var enabled=host.WithWebHostBuilder(builder=>{
            builder.UseSetting("CentralPartnerDirectory:BanksEnabled","true");
            builder.UseSetting("CentralPartnerDirectory:ManagerNominationsEnabled","true");
            builder.UseSetting("BankReadSummary:GrantAdministrationEnabled","true");
            builder.UseSetting("BankReadSummary:RuntimeEnabled","true");
            builder.UseSetting("BankPlanAuthoring:GrantAdministrationEnabled","true");
            builder.UseSetting("BankPlanAuthoring:RuntimeEnabled","true");
            builder.ConfigureServices(s=>s.AddSingleton<IClaimsTransformation>(new FixtureClaims(adminSubject,managerSubject)));
        });
        HttpClient Client(string subject){var c=enabled.CreateClient();c.DefaultRequestHeaders.Add("X-Test-Subject",subject);return c;}
        using var admin=Client(adminSubject);using var manager=Client(managerSubject);using var roleless=Client(rolelessSubject);
        using var wrongPhone=Client(managerSubject);wrongPhone.DefaultRequestHeaders.Add("X-Test-Phone","09120001122");
        wrongPhone.DefaultRequestHeaders.Add("X-Test-Phone-Verified","true");
        using var anonymous=enabled.CreateClient();
        var nom=$"/api/v1/admin/banks/{partner:D}/manager-nominations/{nomination:D}";
        var grant=nom+"/plan-authoring-grant";var read=$"/api/v1/partners/banks/{partner:D}/plan-authoring";
        var foreignRead=$"/api/v1/partners/banks/{foreign:D}/plan-authoring";
        Assert.Equal(HttpStatusCode.Created,(await admin.PutAsJsonAsync(nom,new{userId=managerId})).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,(await anonymous.GetAsync(read)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await roleless.GetAsync(read)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await admin.PutAsync(nom+"/read-summary-grant",null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await manager.GetAsync(read)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await manager.PutAsync(grant,null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await admin.PutAsJsonAsync(grant,new{allowAll=true})).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await admin.PutAsync(grant,null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await wrongPhone.GetAsync(read)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await manager.GetAsync(foreignRead)).StatusCode);
        // Structured conditions remain a durable, scoped, fully editable draft.
        var organization=Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""INSERT INTO central_organization_directory ("Id","Name") VALUES({organization},'Eligible organization fixture')""");
        string Details(Guid org,int term,string rate="17.5")=>JsonSerializer.Serialize(new{
            scope="Organizational",termMonths=term,annualRatePercent=rate,minFinanceToman="50000000",
            maxFinanceToman="550000000",totalResourcesToman="10000000000",startsOn="2027-01-01",endsOn="2027-06-30",
            grades=new[]{"A1","C3"},organizationIds=new[]{org}});
        var structuredId=Guid.NewGuid();var structuredPath=read+"/draft/"+structuredId.ToString("D");
        Assert.Equal(HttpStatusCode.Conflict,(await manager.PostAsJsonAsync(read+"/draft",new{id=structuredId,title="Organizational draft",interestTerms="Terms",detailsJson=Details(Guid.NewGuid(),18)})).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await manager.PostAsJsonAsync(read+"/draft",new{id=structuredId,title="Organizational draft",interestTerms="Terms",detailsJson=Details(organization,18,"101")})).StatusCode);
        var structured=new{id=structuredId,title="Organizational draft",interestTerms="Terms",detailsJson=Details(organization,18)};
        Assert.Equal(HttpStatusCode.NoContent,(await manager.PostAsJsonAsync(read+"/draft",structured)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await manager.PostAsJsonAsync(read+"/draft",structured)).StatusCode);
        using var structuredRead=JsonDocument.Parse(await manager.GetStringAsync(read));
        var selected=structuredRead.RootElement.GetProperty("drafts").EnumerateArray().Single(x=>x.GetProperty("id").GetGuid()==structuredId);
        var canonical=selected.GetProperty("detailsJson").GetString()!;
        using var detailsRead=JsonDocument.Parse(canonical);
        Assert.Equal(18,detailsRead.RootElement.GetProperty("termMonths").GetInt32());
        Assert.Equal("17.5",detailsRead.RootElement.GetProperty("annualRatePercent").GetString());
        Assert.Contains(structuredRead.RootElement.GetProperty("organizations").EnumerateArray(),o=>o.GetProperty("id").GetGuid()==organization);
        var change=new{title="Revised organizational draft",interestTerms="Updated terms",detailsJson=Details(organization,24,"14"),
            expectedTitle="Organizational draft",expectedTerms="Terms",expectedDetailsJson=canonical};
        Assert.Equal(HttpStatusCode.NoContent,(await manager.PutAsJsonAsync(structuredPath,change)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await manager.PutAsJsonAsync(structuredPath,change)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await manager.PostAsJsonAsync(structuredPath+"/publish",new{expectedTitle="Revised organizational draft",expectedTerms="Updated terms",confirm=true})).StatusCode);
        Assert.False(await db.BankLoanPlanVersions.AnyAsync(x=>x.Id==structuredId));
        if(knownLender){
            using var after=JsonDocument.Parse(await manager.GetStringAsync(read));
            var changed=after.RootElement.GetProperty("drafts").EnumerateArray().Single(x=>x.GetProperty("id").GetGuid()==structuredId);
            var expected=changed.GetProperty("detailsJson").GetString();
            var service=new Charkhoone.Infrastructure.Partners.EfBankPlanAuthoring(db);
            Assert.Equal(Charkhoone.Infrastructure.Partners.NominationOutcome.Created,
                await service.PublishAsync(partner,managerId,managerSubject,"09123334456",structuredId,
                    "Revised organizational draft","Updated terms",now,CancellationToken.None,expected,true));
            var published=await db.BankLoanPlanVersions.AsNoTracking().Include(p=>p.AllowedOrganizations).SingleAsync(p=>p.Id==structuredId);
            Assert.Equal(BankLoanPlanScope.Organizational,published.Scope);Assert.Equal(24,published.TermMonths);
            Assert.Equal(expected,published.StructuredDetailsJson);Assert.Equal(organization,Assert.Single(published.AllowedOrganizations).OrganizationId);
            Assert.DoesNotContain(await Charkhoone.Infrastructure.CreditApplications.EfBankLoanPlanReadService.ReadPublishedPublicAsync(db),p=>p.PlanId==published.PlanId);
        }
        var draftId=Guid.NewGuid();var draft=read+"/draft/"+draftId.ToString("D");var publish=draft+"/publish";
        Assert.Equal(HttpStatusCode.NotFound,(await manager.PostAsJsonAsync(read+"/draft",new{id=Guid.NewGuid(),sourceVersionId=foreignSource.Id,title="Foreign",interestTerms="Terms"})).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await manager.PostAsJsonAsync(read+"/draft",new{id=draftId,title="New",interestTerms="Terms",rate=12})).StatusCode);
        var input=new{id=draftId,title="New",interestTerms="Exact terms"};
        Assert.Equal(HttpStatusCode.NoContent,(await manager.PostAsJsonAsync(read+"/draft",input)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await manager.PostAsJsonAsync(read+"/draft",input)).StatusCode);
        Assert.False(await db.BankLoanPlanVersions.AnyAsync(x=>x.Id==draftId));
        using(var response=await manager.GetAsync(read)){
            Assert.Equal(HttpStatusCode.OK,response.StatusCode);Assert.True(response.Headers.CacheControl!.NoStore);
            var body=await response.Content.ReadAsStringAsync();Assert.Contains("Exact terms",body);Assert.DoesNotContain("Foreign plan",body);
            using var json=JsonDocument.Parse(body);Assert.Equal(knownLender,json.RootElement.GetProperty("canPublish").GetBoolean());
        }
        Assert.Equal(HttpStatusCode.Conflict,(await manager.PutAsJsonAsync(draft,new{title="Edited",interestTerms="New exact terms",expectedTitle="Stale",expectedTerms="Exact terms"})).StatusCode);
        var edit=new{title="Edited",interestTerms="New exact terms",expectedTitle="New",expectedTerms="Exact terms"};
        Assert.Equal(HttpStatusCode.NoContent,(await manager.PutAsJsonAsync(draft,edit)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await manager.PostAsJsonAsync(publish,new{expectedTitle="Edited",expectedTerms="New exact terms",confirm=false})).StatusCode);
        var publishInput=new{expectedTitle="Edited",expectedTerms="New exact terms",confirm=true};
        if(!knownLender)
        {
            Assert.Equal(HttpStatusCode.Conflict,(await manager.PostAsJsonAsync(publish,publishInput)).StatusCode);
            Assert.False(await db.BankLoanPlanVersions.AnyAsync(x=>x.Id==draftId));
            Assert.Equal(0,await db.AuditEvents.CountAsync(x=>x.AggregateId==draftId&&x.Action=="bank_plan_published"));
            Assert.Equal(HttpStatusCode.NoContent,(await admin.PostAsync(grant+"/revoke",null)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,(await manager.GetAsync(read)).StatusCode);
            return;
        }
        Assert.Equal(HttpStatusCode.NoContent,(await manager.PostAsJsonAsync(publish,publishInput)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await manager.PostAsJsonAsync(publish,publishInput)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await manager.PutAsJsonAsync(draft,edit)).StatusCode);
        var first=await db.BankLoanPlanVersions.AsNoTracking().SingleAsync(x=>x.Id==draftId);
        Assert.Equal(BankLoanPlanStatus.Published,first.Status);Assert.Equal("New exact terms",first.InterestTerms);Assert.Equal(12,first.TermMonths);
        var revisionId=Guid.NewGuid();
        Assert.Equal(HttpStatusCode.NoContent,(await manager.PostAsJsonAsync(read+"/draft",new{id=revisionId,sourceVersionId=draftId,title="Revision",interestTerms="Revision terms"})).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await manager.PostAsJsonAsync(read+"/draft",new{id=Guid.NewGuid(),sourceVersionId=draftId,title="Duplicate",interestTerms="Terms"})).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await manager.PostAsJsonAsync(read+"/draft/"+revisionId.ToString("D")+"/publish",new{expectedTitle="Revision",expectedTerms="Revision terms",confirm=true})).StatusCode);
        var retired=await db.BankLoanPlanVersions.AsNoTracking().SingleAsync(x=>x.Id==draftId);var latest=await db.BankLoanPlanVersions.AsNoTracking().SingleAsync(x=>x.Id==revisionId);
        Assert.Equal(BankLoanPlanStatus.Retired,retired.Status);Assert.Equal("New exact terms",retired.InterestTerms);
        Assert.Equal(first.PlanId,latest.PlanId);Assert.Equal("v2",latest.Version);Assert.Equal(BankLoanPlanStatus.Published,latest.Status);
        Assert.Equal(1,await db.AuditEvents.CountAsync(x=>x.AggregateId==draftId&&x.Action=="bank_plan_published"));
        Assert.Equal(HttpStatusCode.NoContent,(await admin.PostAsync(grant+"/revoke",null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await manager.GetAsync(read)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await manager.PostAsJsonAsync(read+"/draft",new{id=Guid.NewGuid(),title="Denied",interestTerms="Terms"})).StatusCode);
    }
    [Fact]
    public async Task BrokerageSelectionIsAuthorizedPerBankPublishedVersionAndAcceptedCase()
    {
        await using var isolated=new IsolatedQueueDatabase(factory.ConnectionString);
        var host=isolated.Factory;await host.MigrateAsync();
        var adminId=Guid.NewGuid();var managerId=Guid.NewGuid();var tenant=Guid.NewGuid();var owner=Guid.NewGuid();
        var bank=Guid.NewGuid();var otherBank=Guid.NewGuid();var nomination=Guid.NewGuid();
        var brokerage=Guid.NewGuid();var secondBrokerage=Guid.NewGuid();var inactive=Guid.NewGuid();
        var relation=Guid.NewGuid();var secondRelation=Guid.NewGuid();var foreignRelation=Guid.NewGuid();
        var bankKey=$"reviewed-lender-{bank:D}";var adminSubject=$"binding-admin-{adminId:D}";
        var managerSubject=managerId.ToString("D");var tenantSubject=$"binding-tenant-{tenant:D}";
        var now=DateTimeOffset.UtcNow;
        await using var db=new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(host.ConnectionString).Options);
        db.Users.AddRange(new[]{(adminId,adminSubject),(managerId,managerSubject),(tenant,tenantSubject),(owner,$"binding-owner-{owner:D}")}
            .Select(u=>new UserRow{Id=u.Item1,OidcSubject=u.Item2,CreatedAtUtc=now}));
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO central_bank_directory ("Id","BankId","Name") VALUES
              ({bank},{bankKey},'Binding bank'),({otherBank},'binding-foreign','Other bank');
            INSERT INTO brokerage_partners ("Id","Name","IsActive") VALUES
              ({brokerage},'Exact brokerage A',true),({secondBrokerage},'Exact brokerage B',true),({inactive},'Inactive brokerage',false);
            """);
        var hash=Guid.NewGuid().ToString("N")+Guid.NewGuid().ToString("N");
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO central_account_provisioning
            ("Id","Category","BankId","ActorId","PayloadHash","UsernameHash","ExpectedMobile","State","Subject",
            "RequestedAtUtc","CompletedAtUtc","ActivationState","ActivationActorId","ActivationRequestedAtUtc","ActivationCompletedAtUtc")
            VALUES({Guid.NewGuid()},'bank-manager',{bank},{adminId},{hash},{hash},'09123334456','created',{managerId},
            {now},{now},'activated',{adminId},{now},{now})
            """);
        var agreement=Guid.NewGuid();var secondAgreement=Guid.NewGuid();var foreignAgreement=Guid.NewGuid();
        var starts=DateOnly.FromDateTime(now.UtcDateTime).AddDays(-10);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
          INSERT INTO partner_revenue_agreements ("Id","BankDirectoryId","ContractReference","RatePercent","StartsOn","RecordedBy","RecordedAtUtc") VALUES
            ({agreement},{bank},'Agreement A',2,{starts},{adminId},{now}),
            ({secondAgreement},{bank},'Agreement B',4,{starts},{adminId},{now}),
            ({foreignAgreement},{otherBank},'Foreign agreement',3,{starts},{adminId},{now})
          """);
        var legacy=new BankLoanPlanVersionRow{Id=Guid.NewGuid(),PlanId=Guid.NewGuid(),Version="legacy-v1",BankId=bankKey,
            Title="Legacy source",InterestTerms="Existing terms",Scope=BankLoanPlanScope.Public,Status=BankLoanPlanStatus.Published,TermMonths=12,CreatedAtUtc=now};
        db.BankLoanPlanVersions.Add(legacy);await db.SaveChangesAsync();
        using var enabled=host.WithWebHostBuilder(builder=>{
            builder.UseSetting("CentralPartnerDirectory:BanksEnabled","true");
            builder.UseSetting("CentralPartnerDirectory:ManagerNominationsEnabled","true");
            builder.UseSetting("BankReadSummary:GrantAdministrationEnabled","true");
            builder.UseSetting("BankReadSummary:RuntimeEnabled","true");
            builder.UseSetting("BankPlanAuthoring:GrantAdministrationEnabled","true");
            builder.UseSetting("BankPlanAuthoring:RuntimeEnabled","true");
            builder.UseSetting("BankPlanAuthoring:BrokerageBindingEnabled","true");
            builder.UseSetting("BankPlanAuthoring:RevenueAgreementBindingEnabled","true");
            builder.UseSetting("BankPlanAuthoring:CatalogPublicationEnabled","true");
            builder.UseSetting("BankPlanAuthoring:BrokerageRelationshipAdministrationEnabled","true");
            builder.ConfigureServices(s=>s.AddSingleton<IClaimsTransformation>(new FixtureClaims(adminSubject,managerSubject)));
        });
        HttpClient Client(string subject){var c=enabled.CreateClient();c.DefaultRequestHeaders.Add("X-Test-Subject",subject);return c;}
        using var admin=Client(adminSubject);using var manager=Client(managerSubject);using var customer=Client(tenantSubject);
        var nom=$"/api/v1/admin/banks/{bank:D}/manager-nominations/{nomination:D}";
        var read=$"/api/v1/partners/banks/{bank:D}/plan-authoring";
        var relationships=$"/api/v1/admin/banks/{bank:D}/brokerage-relationships";
        Assert.Equal(HttpStatusCode.Created,(await admin.PutAsJsonAsync(nom,new{userId=managerId})).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await admin.PutAsync(nom+"/read-summary-grant",null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await admin.PutAsync(nom+"/plan-authoring-grant",null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await manager.PutAsJsonAsync(relationships+"/"+relation,new{brokerageId=brokerage})).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await admin.PutAsJsonAsync(relationships+"/"+Guid.NewGuid(),new{brokerageId=inactive})).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await admin.PutAsJsonAsync(relationships+"/"+relation,new{brokerageId=brokerage})).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await admin.PutAsJsonAsync(relationships+"/"+relation,new{brokerageId=brokerage})).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await admin.PutAsJsonAsync(relationships+"/"+relation,new{brokerageId=secondBrokerage})).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await admin.PutAsJsonAsync(relationships+"/"+secondRelation,new{brokerageId=secondBrokerage})).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await admin.PutAsJsonAsync($"/api/v1/admin/banks/{otherBank:D}/brokerage-relationships/{foreignRelation:D}",new{brokerageId=brokerage})).StatusCode);
        using(var listed=JsonDocument.Parse(await manager.GetStringAsync(read))){
            Assert.True(listed.RootElement.GetProperty("brokerageBindingEnabled").GetBoolean());
            var ids=listed.RootElement.GetProperty("brokerages").EnumerateArray().Select(x=>x.GetProperty("relationshipId").GetGuid()).ToArray();
            Assert.Contains(relation,ids);Assert.Contains(secondRelation,ids);Assert.DoesNotContain(foreignRelation,ids);
            var agreements=listed.RootElement.GetProperty("revenueAgreements").EnumerateArray().Select(x=>x.GetProperty("id").GetGuid()).ToArray();
            Assert.Contains(agreement,agreements);Assert.Contains(secondAgreement,agreements);Assert.DoesNotContain(foreignAgreement,agreements);
        }
        var catalogId=Guid.NewGuid();var catalogPath=read+"/draft/"+catalogId.ToString("D");
        var details=JsonSerializer.Serialize(new{scope="Public",termMonths=12,annualRatePercent="17.5",
            minFinanceToman="50000000",maxFinanceToman="550000000",totalResourcesToman="10000000000",
            startsOn=now.AddDays(-2).ToString("yyyy-MM-dd"),endsOn=now.AddDays(2).ToString("yyyy-MM-dd"),
            grades=new[]{"A1","C3"},organizationIds=Array.Empty<Guid>()});
        Assert.Equal(HttpStatusCode.NoContent,(await manager.PostAsJsonAsync(read+"/draft",new{id=catalogId,title="Public catalogue fixture",interestTerms="Terms",detailsJson=details,brokerageRelationshipId=relation,revenueAgreementId=agreement})).StatusCode);
        using var catalogRead=JsonDocument.Parse(await manager.GetStringAsync(read));
        var exactDetails=catalogRead.RootElement.GetProperty("drafts").EnumerateArray().Single(x=>x.GetProperty("id").GetGuid()==catalogId).GetProperty("detailsJson").GetString();
        Assert.Equal(HttpStatusCode.NoContent,(await manager.PostAsJsonAsync(catalogPath+"/publish",new{expectedTitle="Public catalogue fixture",expectedTerms="Terms",expectedDetailsJson=exactDetails,expectedBrokerageRelationshipId=relation,expectedRevenueAgreementId=agreement,confirm=true})).StatusCode);
        var catalog=await db.BankLoanPlanVersions.AsNoTracking().SingleAsync(p=>p.Id==catalogId);
        Assert.True(catalog.CatalogOnly);
        var organization=Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""INSERT INTO central_organization_directory ("Id","Name") VALUES({organization},'Restricted fixture')""");
        var restricted=Guid.NewGuid();
        var restrictedDetails=JsonSerializer.Serialize(new{scope="Organizational",termMonths=12,annualRatePercent="17.5",
            minFinanceToman="50000000",maxFinanceToman="550000000",totalResourcesToman="10000000000",
            startsOn=now.AddDays(-2).ToString("yyyy-MM-dd"),endsOn=now.AddDays(2).ToString("yyyy-MM-dd"),
            grades=new[]{"A1","C3"},organizationIds=new[]{organization}});
        Assert.Equal(HttpStatusCode.NoContent,(await manager.PostAsJsonAsync(read+"/draft",new{id=restricted,title="Restricted catalogue fixture",interestTerms="Terms",detailsJson=restrictedDetails,brokerageRelationshipId=relation,revenueAgreementId=agreement})).StatusCode);
        using var restrictedRead=JsonDocument.Parse(await manager.GetStringAsync(read));
        var exactRestricted=restrictedRead.RootElement.GetProperty("drafts").EnumerateArray().Single(x=>x.GetProperty("id").GetGuid()==restricted).GetProperty("detailsJson").GetString();
        Assert.Equal(HttpStatusCode.NoContent,(await manager.PostAsJsonAsync(read+"/draft/"+restricted+"/publish",new{expectedTitle="Restricted catalogue fixture",expectedTerms="Terms",expectedDetailsJson=exactRestricted,expectedBrokerageRelationshipId=relation,expectedRevenueAgreementId=agreement,confirm=true})).StatusCode);
        using var publicBrowse=JsonDocument.Parse(await customer.GetStringAsync("/api/v1/customer/public-plan-offers"));
        Assert.Contains(publicBrowse.RootElement.EnumerateArray(),p=>p.GetProperty("planId").GetGuid()==catalog.PlanId);
        Assert.DoesNotContain(publicBrowse.RootElement.EnumerateArray(),p=>p.GetProperty("title").GetString()=="Restricted catalogue fixture");
        Assert.DoesNotContain(await Charkhoone.Infrastructure.CreditApplications.EfBankLoanPlanReadService.ReadPublishedPublicAsync(db),p=>p.PlanId==catalog.PlanId);
        // A missing relationship may still be saved as an unfinished draft,
        // but must not publish in the explicitly enabled one-brokerage mode.
        var missingDestination=Guid.NewGuid();
        Assert.Equal(HttpStatusCode.NoContent,(await manager.PostAsJsonAsync(read+"/draft",new{id=missingDestination,title="Incomplete",interestTerms="Terms"})).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await manager.PostAsJsonAsync(read+"/draft/"+missingDestination+"/publish",new{expectedTitle="Incomplete",expectedTerms="Terms",confirm=true})).StatusCode);
        Assert.False(await db.BankLoanPlanVersions.AnyAsync(p=>p.Id==missingDestination));

        var plan=Guid.NewGuid();var path=read+"/draft/"+plan;
        Assert.Equal(HttpStatusCode.Conflict,(await manager.PostAsJsonAsync(read+"/draft",new{id=plan,title="New",interestTerms="Terms",brokerageRelationshipId=foreignRelation})).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await manager.PostAsJsonAsync(read+"/draft",new{id=plan,title="New",interestTerms="Terms",brokerageRelationshipId=relation,revenueAgreementId=foreignAgreement})).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await manager.PostAsJsonAsync(read+"/draft",new{id=plan,title="New",interestTerms="Terms",brokerageRelationshipId=relation,revenueAgreementId=agreement})).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await manager.PutAsJsonAsync(path,new{title="New",interestTerms="Terms",expectedTitle="New",expectedTerms="Terms",brokerageRelationshipId=relation,expectedBrokerageRelationshipId=relation,revenueAgreementId=secondAgreement,expectedRevenueAgreementId=foreignAgreement})).StatusCode);

        Assert.Equal(HttpStatusCode.Conflict,(await manager.PutAsJsonAsync(path,new{title="New",interestTerms="Terms",expectedTitle="New",expectedTerms="Terms",brokerageRelationshipId=secondRelation,expectedBrokerageRelationshipId=foreignRelation})).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await manager.PostAsJsonAsync(path+"/publish",new{expectedTitle="New",expectedTerms="Terms",confirm=true})).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await manager.PostAsJsonAsync(path+"/publish",new{expectedTitle="New",expectedTerms="Terms",confirm=true,expectedBrokerageRelationshipId=relation,expectedRevenueAgreementId=agreement})).StatusCode);
        var first=await db.BankLoanPlanVersions.AsNoTracking().SingleAsync(p=>p.Id==plan);
        Assert.Equal(agreement,await db.Database.SqlQuery<Guid>($"""SELECT "AgreementId" AS "Value" FROM bank_plan_revenue_agreement_bindings WHERE "PlanVersionId"={plan}""").SingleAsync());
        await Assert.ThrowsAsync<Npgsql.PostgresException>(async()=>await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE bank_plan_revenue_agreement_bindings SET "AgreementId"={secondAgreement} WHERE "PlanVersionId"={plan}"""));

        var app=Guid.NewGuid();
        db.CreditApplications.Add(new CreditApplicationRow{Id=app,ApplicantUserId=tenant,Status=CreditApplicationStatus.PlanSelectionPending,CreatedAtUtc=now,UpdatedAtUtc=now});
        await db.SaveChangesAsync();
        Assert.NotEqual(HttpStatusCode.OK,(await customer.PostAsJsonAsync($"/api/v1/credit-applications/{app:D}/loan-plan",new{planId=catalog.PlanId,version=catalog.Version})).StatusCode);
        await Assert.ThrowsAsync<Npgsql.PostgresException>(async()=>{await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE credit_applications SET "BankLoanPlanId"={catalog.PlanId},"BankLoanPlanVersion"={catalog.Version} WHERE "Id"={app}
            """);});
        Assert.Equal(HttpStatusCode.OK,(await customer.PostAsJsonAsync($"/api/v1/credit-applications/{app:D}/loan-plan",new{planId=first.PlanId,version=first.Version})).StatusCode);
        var contract=Guid.NewGuid();var allocation=Guid.NewGuid();
        db.LeaseContracts.Add(new LeaseContractRow{Id=contract,TenantUserId=tenant,OwnerUserId=owner,PropertyId=Guid.NewGuid(),CreditApplicationId=app,
            Status=Charkhoone.Domain.Contracts.LeaseContractStatus.Draft,BankLoanPlanId=first.PlanId,BankLoanPlanVersion=first.Version,CreatedAtUtc=now,UpdatedAtUtc=now});
        db.FundingAllocations.Add(new FundingAllocationRow{Id=allocation,CreditApplicationId=app,ContractId=contract,BankLoanPlanId=first.PlanId,
            BankLoanPlanVersion=first.Version,BankId=bankKey,FullDepositEquivalentRial=100m,MaximumEligibleLoanRial=70m,BankApprovedLoanRial=60m,
            TenantContributionRial=40m,CreatedAtUtc=now,UpdatedAtUtc=now});
        await db.SaveChangesAsync();
        var binding=await Charkhoone.Infrastructure.Partners.BankPlanBrokerageBinding.ReadForContractAsync(db,contract,default);
        Assert.NotNull(binding);Assert.Equal(brokerage,binding.BrokerageId);
        Assert.Equal(brokerage,(await Charkhoone.Infrastructure.Partners.BankPlanBrokerageBinding.ReadForFundingAsync(db,contract,allocation,default))!.BrokerageId);
        Assert.Null(await Charkhoone.Infrastructure.Partners.BankPlanBrokerageBinding.ReadForFundingAsync(db,contract,Guid.NewGuid(),default));
        var revision=Guid.NewGuid();
        Assert.Equal(HttpStatusCode.NoContent,(await manager.PostAsJsonAsync(read+"/draft",new{id=revision,sourceVersionId=plan,title="Revised",interestTerms="Terms",brokerageRelationshipId=secondRelation,revenueAgreementId=secondAgreement})).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await manager.PostAsJsonAsync(read+"/draft/"+revision+"/publish",new{expectedTitle="Revised",expectedTerms="Terms",confirm=true,expectedBrokerageRelationshipId=secondRelation,expectedRevenueAgreementId=secondAgreement})).StatusCode);
        Assert.Equal(brokerage,(await Charkhoone.Infrastructure.Partners.BankPlanBrokerageBinding.ReadForContractAsync(db,contract,default))!.BrokerageId);
        Assert.Equal(secondAgreement,await db.Database.SqlQuery<Guid>($"""SELECT "AgreementId" AS "Value" FROM bank_plan_revenue_agreement_bindings WHERE "PlanVersionId"={revision}""").SingleAsync());
        Assert.Equal(agreement,await db.Database.SqlQuery<Guid>($"""SELECT "AgreementId" AS "Value" FROM bank_plan_revenue_agreement_bindings WHERE "PlanVersionId"={plan}""").SingleAsync());
        await Assert.ThrowsAsync<Npgsql.PostgresException>(async()=>{await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE bank_loan_plan_brokerage_bindings SET "BrokerageId"={secondBrokerage} WHERE "PlanVersionId"={plan}
            """);});
        await Assert.ThrowsAsync<Npgsql.PostgresException>(async()=>{await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE credit_application_brokerage_bindings SET "PlanVersionId"={revision} WHERE "ApplicationId"={app}
            """);});
        Assert.Equal(HttpStatusCode.NoContent,(await admin.PostAsync(relationships+"/"+relation+"/revoke",null)).StatusCode);
        Assert.Equal(brokerage,(await Charkhoone.Infrastructure.Partners.BankPlanBrokerageBinding.ReadForContractAsync(db,contract,default))!.BrokerageId);
        Assert.Null(await Charkhoone.Infrastructure.Partners.BankPlanBrokerageBinding.ReadForFundingAsync(db,contract,allocation,default));
        Assert.Equal(HttpStatusCode.OK,(await customer.PostAsJsonAsync($"/api/v1/credit-applications/{app:D}/loan-plan",new{planId=first.PlanId,version=first.Version})).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await manager.PostAsJsonAsync(read+"/draft",new{id=Guid.NewGuid(),title="Revoked",interestTerms="Terms",brokerageRelationshipId=relation})).StatusCode);
    }
    private sealed class FixtureClaims(string admin, string manager) : IClaimsTransformation
    {
        public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
        {
            if (principal.Identity is ClaimsIdentity identity)
            {
                if (principal.FindFirstValue("sub") == admin && !principal.HasClaim(c => c.Type == "realm_access"))
                    identity.AddClaim(new Claim("realm_access", """{"roles":["platform-admin"]}"""));
                if (principal.FindFirstValue("sub") == manager && !principal.HasClaim(c => c.Type == "charkhoone_roles"))
                {
                    identity.AddClaim(new Claim("charkhoone_roles", "bank-staff"));
                    if (!principal.HasClaim(c => c.Type == "phone_number_verified"))
                        identity.AddClaim(new Claim("phone_number_verified", "true"));
                    if (!principal.HasClaim(c => c.Type == "phone_number"))
                        identity.AddClaim(new Claim("phone_number", "09123334456"));
                }
            }
            return Task.FromResult(principal);
        }
    }
}
