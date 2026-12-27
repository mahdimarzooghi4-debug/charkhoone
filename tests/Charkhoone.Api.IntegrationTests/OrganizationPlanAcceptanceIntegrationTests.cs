using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Charkhoone.Domain.Finance;
using Charkhoone.Infrastructure.Partners;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public sealed class OrganizationPlanAcceptanceIntegrationTests(CharkhooneApiFactory factory):IClassFixture<CharkhooneApiFactory>
{
    [Fact]
    public async Task AssignedExactVersionRequiresIndependentActiveManagerGrantAndPreservesImmutableRevisions()
    {
        await using var isolate=new IsolatedQueueDatabase(factory.ConnectionString);
        var host=isolate.Factory;
        await host.MigrateAsync();
        var actor=Guid.NewGuid();var manager=Guid.NewGuid();var subject=Guid.NewGuid();var outsider=Guid.NewGuid();
        var org=Guid.NewGuid();var foreign=Guid.NewGuid();var nomination=Guid.NewGuid();var now=DateTimeOffset.UtcNow;
        var mobile="09123334456";var bank="fixture-"+Guid.NewGuid().ToString("D");
        await using var db=new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(host.ConnectionString).Options);
        db.Users.AddRange(new UserRow{Id=actor,OidcSubject=actor.ToString("D"),CreatedAtUtc=now},
            new UserRow{Id=manager,OidcSubject=subject.ToString("D"),CreatedAtUtc=now},new UserRow{Id=outsider,OidcSubject=outsider.ToString("D"),CreatedAtUtc=now});
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
          INSERT INTO central_organization_directory ("Id","Name") VALUES({org},'Own org'),({foreign},'Foreign org');
          INSERT INTO central_bank_directory ("Id","BankId","Name") VALUES({Guid.NewGuid()},{bank},'Fixture bank');
          INSERT INTO central_organization_manager_nominations ("Id","PartnerId","UserId","NominatedBy","NominatedAtUtc")
          VALUES({nomination},{org},{manager},{actor},{now});
          INSERT INTO central_account_provisioning ("Id","Category","OrganizationId","ActorId","PayloadHash","UsernameHash","ExpectedMobile","State","Subject","RequestedAtUtc","CompletedAtUtc","ActivationState","ActivationActorId","ActivationRequestedAtUtc","ActivationCompletedAtUtc")
          VALUES({Guid.NewGuid()},'organization-manager',{org},{actor},{new string('a',64)},{Guid.NewGuid().ToString("N")+Guid.NewGuid().ToString("N")},{mobile},'created',{subject},{now},{now},'activated',{actor},{now},{now});
          """);
        BankLoanPlanVersionRow Plan(Guid scope,BankLoanPlanStatus status)
        {
            var id=Guid.NewGuid();
            return new(){Id=id,PlanId=Guid.NewGuid(),Version="v1",Title="Fixture terms",BankId=bank,InterestTerms="Fixture conditions",
                Scope=BankLoanPlanScope.Organizational,Status=status,TermMonths=12,CreatedAtUtc=now,AllowedOrganizations=[new(){PlanVersionId=id,OrganizationId=scope}]};
        }
        var own=Plan(org,BankLoanPlanStatus.Published);var other=Plan(foreign,BankLoanPlanStatus.Published);var draft=Plan(org,BankLoanPlanStatus.Draft);var legacy=Plan(org,BankLoanPlanStatus.Published);
        // Canonical version property supplied by the parent structured-plan migration.
        string Details(Guid organization)=>JsonSerializer.Serialize(new{scope="Organizational",termMonths=12,annualRatePercent="23",
            minFinanceToman="1000000",maxFinanceToman="500000000",totalResourcesToman="1000000000",startsOn="2027-01-01",endsOn="2027-12-31",
            grades=new[]{"A1","C3"},organizationIds=new[]{organization}});
        own.StructuredDetailsJson=Details(org);
        other.StructuredDetailsJson=Details(foreign);
        draft.StructuredDetailsJson=Details(org);
        db.BankLoanPlanVersions.AddRange(own,other,draft,legacy);await db.SaveChangesAsync();
        using var enabled=host.WithWebHostBuilder(b=>{
            b.UseSetting("CentralPartnerDirectory:OrganizationsEnabled","true");
            b.UseSetting("OrganizationPanel:ReadEnabled","true");
            b.UseSetting("OrganizationPanel:GrantAdministrationEnabled","true");
            b.UseSetting("OrganizationPlanAcceptance:Enabled","true");
            b.UseSetting("OrganizationPlanAcceptance:GrantAdministrationEnabled","true");
            b.ConfigureServices(s=>s.AddSingleton<IClaimsTransformation>(new FixtureClaims(subject,outsider,actor,mobile)));
        });
        HttpClient Client(Guid s){var c=enabled.CreateClient();c.DefaultRequestHeaders.Add("X-Test-Subject",s.ToString("D"));return c;}
        using var valid=Client(subject);using var denied=Client(outsider);using var admin=Client(actor);
        string Path(Guid o,Guid p)=>$"/api/v1/partners/organizations/{o:D}/plan-acceptance/{p:D}";
        var api=Path(org,own.Id);var adminPath=$"/api/v1/admin/organizations/{org:D}/manager-nominations/{nomination:D}";
        var grant=adminPath+"/organization-plan-acceptance-grant";var id=Guid.NewGuid();
        object Accept(Guid key,string mode,int bps,bool confirm=true)=>new{id=key,mode,organizationShareBps=bps,confirm};
        Assert.Equal(HttpStatusCode.NotFound,(await valid.GetAsync(api)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await valid.PutAsync(grant,null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await admin.PutAsync(grant,null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await admin.PutAsync(adminPath+"/organization-read-grant",null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await valid.GetAsync(api)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await admin.PutAsync(grant,null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await valid.GetAsync($"/api/v1/partners/organizations/{org:D}/plan-acceptance-access")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await denied.GetAsync(api)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await valid.PostAsJsonAsync(Path(org,other.Id),Accept(id,"Shared",2500))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await valid.PostAsJsonAsync(Path(org,draft.Id),Accept(id,"Shared",2500))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await valid.PostAsJsonAsync(Path(org,legacy.Id),Accept(id,"Shared",2500))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await valid.PostAsJsonAsync(api,Accept(id,"Shared",0))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await valid.PostAsJsonAsync(api,Accept(id,"Tenant",10000))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await valid.PostAsJsonAsync(api,Accept(id,"Shared",2500,false))).StatusCode);
        using(var response=await valid.GetAsync(api)){
            Assert.Equal(HttpStatusCode.OK,response.StatusCode);Assert.True(response.Headers.CacheControl!.NoStore);
            var body=await response.Content.ReadAsStringAsync();Assert.DoesNotContain("organizationIds",body);Assert.DoesNotContain(foreign.ToString("D"),body);
            using var json=JsonDocument.Parse(body);Assert.Equal("23",json.RootElement.GetProperty("plan").GetProperty("details").GetProperty("annualRatePercent").GetString());}
        Assert.Equal(HttpStatusCode.NoContent,(await valid.PostAsJsonAsync(api,Accept(id,"Shared",2500))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await valid.PostAsJsonAsync(api,Accept(id,"Shared",2500))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await valid.PostAsJsonAsync(api,Accept(id,"Tenant",0))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await valid.PostAsJsonAsync(api,Accept(Guid.NewGuid(),"Organization",10000))).StatusCode);
        Assert.Empty(await OrganizationPlanAcceptance.ReadActiveAsync(db,own.Id,[foreign],default));
        Assert.Empty(await OrganizationPlanAcceptance.ReadActiveAsync(db,other.Id,[org],default));
        var active=Assert.Single(await OrganizationPlanAcceptance.ReadActiveAsync(db,own.Id,[org],default));
        Assert.Equal(id,active.Id);Assert.Equal(2500,active.OrganizationShareBps);
        Assert.Equal(HttpStatusCode.NoContent,(await valid.PostAsJsonAsync(api+"/"+id.ToString("D")+"/revoke",new{confirm=true})).StatusCode);
        Assert.Empty(await OrganizationPlanAcceptance.ReadActiveAsync(db,own.Id,[org],default));
        Assert.Equal(HttpStatusCode.Conflict,(await valid.PostAsJsonAsync(api,Accept(id,"Shared",2500))).StatusCode);
        var second=Guid.NewGuid();Assert.Equal(HttpStatusCode.NoContent,(await valid.PostAsJsonAsync(api,Accept(second,"Organization",10000))).StatusCode);
        var current=Assert.Single(await OrganizationPlanAcceptance.ReadActiveAsync(db,own.Id,[org],default));Assert.Equal(second,current.Id);Assert.Equal(10000,current.OrganizationShareBps);
        using(var json=JsonDocument.Parse(await valid.GetStringAsync(api)))Assert.Equal(2500,Assert.Single(json.RootElement.GetProperty("history").EnumerateArray()).GetProperty("organizationShareBps").GetInt32());
        Assert.Equal(1,await db.AuditEvents.CountAsync(a=>a.AggregateId==id&&a.Action=="organization_plan_accepted"));
        Assert.Equal(1,await db.AuditEvents.CountAsync(a=>a.AggregateId==id&&a.Action=="organization_plan_acceptance_revoked"));
        Assert.Equal(HttpStatusCode.NoContent,(await admin.PostAsync(grant+"/revoke",null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await valid.PostAsJsonAsync(api+"/"+second.ToString("D")+"/revoke",new{confirm=true})).StatusCode);
    }
    private sealed class FixtureClaims(Guid manager,Guid outsider,Guid admin,string mobile):IClaimsTransformation
    {
        public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal p)
        {
            if(p.Identity is ClaimsIdentity i)
            {
                if(p.FindFirstValue("sub")==admin.ToString("D"))i.AddClaim(new Claim("realm_access","{\"roles\":[\"platform-admin\"]}"));
                if(Guid.TryParse(p.FindFirstValue("sub"),out var id)&&(id==manager||id==outsider))
                {i.AddClaim(new Claim("charkhoone_roles","organization-staff"));i.AddClaim(new Claim("phone_number_verified","true"));i.AddClaim(new Claim("phone_number",mobile));}
            }
            return Task.FromResult(p);
        }
    }
}
