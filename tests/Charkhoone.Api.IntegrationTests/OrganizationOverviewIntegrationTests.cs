using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Charkhoone.Domain.Finance;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public sealed class OrganizationOverviewIntegrationTests(CharkhooneApiFactory factory)
    : IClassFixture<CharkhooneApiFactory>, IAsyncLifetime
{
    public Task InitializeAsync() => factory.MigrateAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task ActiveExplicitManagerGrantOnlyExposesPublishedExactPlanAllowances()
    {
        var actor=Guid.NewGuid(); var manager=Guid.NewGuid(); var outsider=Guid.NewGuid();
        var subject=Guid.NewGuid(); var otherSubject=Guid.NewGuid();
        var org=Guid.NewGuid(); var foreign=Guid.NewGuid(); var nomination=Guid.NewGuid();
        var provision=Guid.NewGuid(); var mobile="09"+Random.Shared.NextInt64(100000000,999999999).ToString();
        var bankId="fixture-"+Guid.NewGuid().ToString("D"); var now=DateTimeOffset.UtcNow;
        await using var db = new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(factory.ConnectionString).Options);
        db.Users.AddRange(new UserRow{Id=actor,OidcSubject=actor.ToString("D"),CreatedAtUtc=now},
            new UserRow{Id=manager,OidcSubject=subject.ToString("D"),CreatedAtUtc=now},
            new UserRow{Id=outsider,OidcSubject=otherSubject.ToString("D"),CreatedAtUtc=now});
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO central_organization_directory ("Id","Name") VALUES ({org},'Own org'),({foreign},'Foreign org');
            INSERT INTO central_bank_directory ("Id","BankId","Name") VALUES ({Guid.NewGuid()},{bankId},'Own bank');
            INSERT INTO central_organization_manager_nominations ("Id","PartnerId","UserId","NominatedBy","NominatedAtUtc")
                VALUES ({nomination},{org},{manager},{actor},{now});
            INSERT INTO central_account_provisioning ("Id","Category","OrganizationId","ActorId","PayloadHash","UsernameHash","ExpectedMobile","State","Subject","RequestedAtUtc","CompletedAtUtc","ActivationState","ActivationActorId","ActivationRequestedAtUtc","ActivationCompletedAtUtc")
                VALUES ({provision},'organization-manager',{org},{actor},{new string('a',64)},{Guid.NewGuid().ToString("N")+Guid.NewGuid().ToString("N")},{mobile},'created',{subject},{now},{now},'activated',{actor},{now},{now});
            """);

        BankLoanPlanVersionRow Plan(Guid scope,BankLoanPlanScope kind,BankLoanPlanStatus status,string title)
        {
            var id=Guid.NewGuid();
            return new(){Id=id,PlanId=Guid.NewGuid(),Version="v1",Title=title,BankId=bankId,InterestTerms="Terms",
                Scope=kind,Status=status,TermMonths=12,CreatedAtUtc=now,
                AllowedOrganizations=[new(){PlanVersionId=id,OrganizationId=scope}]};
        }
        var own=Plan(org,BankLoanPlanScope.Organizational,BankLoanPlanStatus.Published,"Own plan");
        db.BankLoanPlanVersions.AddRange(own,Plan(foreign,BankLoanPlanScope.Organizational,BankLoanPlanStatus.Published,"Foreign plan"),
            Plan(org,BankLoanPlanScope.Organizational,BankLoanPlanStatus.Draft,"Draft plan"));
        await db.SaveChangesAsync();

        using var enabled=factory.WithWebHostBuilder(b=>{
            b.UseSetting("CentralPartnerDirectory:OrganizationsEnabled","true");
            b.UseSetting("OrganizationPanel:ReadEnabled","true");
            b.UseSetting("OrganizationPanel:GrantAdministrationEnabled","true");
            b.UseSetting("OrganizationPanel:AllowedManagerNominationIds:0",nomination.ToString("D"));
            b.ConfigureServices(s=>s.AddSingleton<IClaimsTransformation>(new FixtureRole(subject,otherSubject,actor,mobile)));
        });
        string Path(Guid id) => $"/api/v1/partners/organizations/{id:D}/overview";
        using var valid=enabled.CreateClient(); valid.DefaultRequestHeaders.Add("X-Test-Subject",subject.ToString("D"));
        using var denied=enabled.CreateClient(); denied.DefaultRequestHeaders.Add("X-Test-Subject",otherSubject.ToString("D"));
        using var roleless=enabled.CreateClient(); roleless.DefaultRequestHeaders.Add("X-Test-Subject",actor.ToString("D"));
        using var anon=enabled.CreateClient();
        using var off=factory.CreateAuthenticatedClient(subject.ToString("D"));
        using var noGrantFactory=factory.WithWebHostBuilder(b=>{
            b.UseSetting("CentralPartnerDirectory:OrganizationsEnabled","true");
            b.UseSetting("OrganizationPanel:ReadEnabled","true");
            b.UseSetting("OrganizationPanel:GrantAdministrationEnabled","true");
            b.ConfigureServices(s=>s.AddSingleton<IClaimsTransformation>(new FixtureRole(subject,otherSubject,actor,mobile)));
        });
        using var noGrant=noGrantFactory.CreateClient(); noGrant.DefaultRequestHeaders.Add("X-Test-Subject",subject.ToString("D"));
        Assert.Equal(HttpStatusCode.Unauthorized,(await anon.GetAsync(Path(org))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await roleless.GetAsync(Path(org))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await off.GetAsync(Path(org))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await noGrant.GetAsync(Path(org))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await denied.GetAsync(Path(org))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await valid.GetAsync(Path(foreign))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await valid.GetAsync(Path(org))).StatusCode);
        var selector="/api/v1/partners/organizations/accessible";
        using(var absent=JsonDocument.Parse(await valid.GetStringAsync(selector)))Assert.Empty(absent.RootElement.EnumerateArray());
        var grant=$"/api/v1/admin/organizations/{org:D}/manager-nominations/{nomination:D}/organization-read-grant";
        Assert.Equal(HttpStatusCode.Forbidden,(await valid.PutAsync(grant,null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await roleless.PutAsync($"/api/v1/admin/organizations/{foreign:D}/manager-nominations/{nomination:D}/organization-read-grant",null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await roleless.PutAsync(grant,null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await roleless.PutAsync(grant,null)).StatusCode);
        using(var ownSelector=JsonDocument.Parse(await valid.GetStringAsync(selector)))Assert.Equal(org,Assert.Single(ownSelector.RootElement.EnumerateArray()).GetProperty("id").GetGuid());
        using var response=await valid.GetAsync(Path(org));
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
        using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(org,json.RootElement.GetProperty("organization").GetProperty("id").GetGuid());
        Assert.False(json.RootElement.GetProperty("casesAvailable").GetBoolean());
        Assert.Equal(own.Id,Assert.Single(json.RootElement.GetProperty("plans").GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        using(var export=await valid.GetAsync(Path(org)+"/export")){
            Assert.Equal(HttpStatusCode.OK,export.StatusCode);Assert.True(export.Headers.CacheControl!.NoStore);
            var body=await export.Content.ReadAsStringAsync();Assert.DoesNotContain(own.Id.ToString("D"),body);
            using var report=JsonDocument.Parse(body);Assert.Equal(org,report.RootElement.GetProperty("scopeId").GetGuid());Assert.Single(report.RootElement.GetProperty("rows").EnumerateArray());
        }
        Assert.Equal(HttpStatusCode.NotFound,(await valid.GetAsync(Path(foreign)+"/export")).StatusCode);
        using var page2=JsonDocument.Parse(await valid.GetStringAsync(Path(org)+"?page=2"));
        Assert.Empty(page2.RootElement.GetProperty("plans").GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.Forbidden,(await valid.PostAsync(grant+"/revoke",null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await roleless.PostAsync(grant+"/revoke",null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await valid.GetAsync(Path(org)+"/export")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await valid.GetAsync(Path(org))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await roleless.PutAsync(grant,null)).StatusCode);
        using(var absent=JsonDocument.Parse(await valid.GetStringAsync(selector)))Assert.Empty(absent.RootElement.EnumerateArray());
        await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE central_organization_manager_nominations SET "CancelledBy"={actor},"CancelledAtUtc"={now} WHERE "Id"={nomination}""");
        Assert.Equal(HttpStatusCode.NotFound,(await valid.GetAsync(Path(org))).StatusCode);
    }

    private sealed class FixtureRole(Guid manager,Guid outsider,Guid admin,string mobile):IClaimsTransformation
    {
        public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal p)
        {
            if(p.Identity is ClaimsIdentity adminIdentity && p.FindFirstValue("sub")==admin.ToString("D") && !p.HasClaim(c=>c.Type=="realm_access"))adminIdentity.AddClaim(new Claim("realm_access","{\"roles\":[\"platform-admin\"]}"));
            if(p.Identity is ClaimsIdentity identity && Guid.TryParse(p.FindFirstValue("sub"),out var id)&&(id==manager||id==outsider))
            {
                identity.AddClaim(new Claim("charkhoone_roles","organization-staff"));
                identity.AddClaim(new Claim("phone_number_verified","true"));
                identity.AddClaim(new Claim("phone_number","+98"+mobile[1..]));
            }
            return Task.FromResult(p);
        }
    }
}
