using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Charkhoone.Application.Contracts;
using Charkhoone.Domain.CreditApplications;
using Charkhoone.Domain.Finance;
using Charkhoone.Infrastructure.Partners;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;
public sealed class StructuredPublicPlanSelectionIntegrationTests(CharkhooneApiFactory factory):IClassFixture<CharkhooneApiFactory>
{
    private sealed class TrustedAdapter:IStructuredPropertyContractEvidenceAdapter
    {
        public string Provider=>"fixture-authoritative";
        public Task<ExternalPropertyContractEvidenceResponse> CheckAsync(
            ExternalPropertyContractEvidenceRequest request,CancellationToken cancellationToken=default)=>throw new InvalidOperationException("Selection is not a provider request.");
    }

    [Fact]
    public async Task SelectionRequiresExplicitChoiceAndExactActiveBindingWithoutProviderCall()
    {
        await using var isolated=new IsolatedQueueDatabase(factory.ConnectionString);
        var host=isolated.Factory;await host.MigrateAsync();
        var now=DateTimeOffset.UtcNow;var user=Guid.NewGuid();var bank=Guid.NewGuid();var brokerage=Guid.NewGuid();var relationship=Guid.NewGuid();
        var subject=$"structured-customer-{user:D}";var bankKey=$"structured-bank-{bank:D}";
        await using var db=new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(host.ConnectionString).Options);
        db.Users.Add(new UserRow{Id=user,OidcSubject=subject,CreatedAtUtc=now});await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
          INSERT INTO central_bank_directory ("Id","BankId","Name") VALUES({bank},{bankKey},'Structured bank');
          INSERT INTO brokerage_partners ("Id","Name","IsActive") VALUES({brokerage},'Exact structured brokerage',true);
          """);
        Assert.Equal(NominationOutcome.Created,await BankPlanBrokerageBinding.AuthorizeAsync(db,bank,relationship,brokerage,user,now,default));
        var details=new BankPlanDraftDetails("Public",12,"12","10000000","50000000","100000000",
            now.AddDays(-2).ToString("yyyy-MM-dd"),now.AddDays(2).ToString("yyyy-MM-dd"),["A1","C3"],[]);
        BankLoanPlanVersionRow Make(string title,BankPlanDraftDetails proposed)=>new(){Id=Guid.NewGuid(),PlanId=Guid.NewGuid(),
            Version="v1",BankId=bankKey,Title=title,InterestTerms="Fixture only",Scope=BankLoanPlanScope.Public,
            Status=BankLoanPlanStatus.Published,TermMonths=12,CreatedAtUtc=now,StructuredDetailsJson=proposed.CanonicalJson()};
        var plan=Make("Bound candidate",details);var unbound=Make("Unbound candidate",details);
        var expired=Make("Expired candidate",details with { StartsOn=now.AddDays(-5).ToString("yyyy-MM-dd"),EndsOn=now.AddDays(-3).ToString("yyyy-MM-dd")});
        db.BankLoanPlanVersions.AddRange(plan,unbound,expired);
        var app=Guid.NewGuid();db.CreditApplications.Add(new CreditApplicationRow{Id=app,ApplicantUserId=user,Status=CreditApplicationStatus.PlanSelectionPending,CreatedAtUtc=now,UpdatedAtUtc=now});
        await db.SaveChangesAsync();
        foreach(var p in new[]{plan,expired})
            await db.Database.ExecuteSqlInterpolatedAsync($"""
              INSERT INTO bank_loan_plan_brokerage_bindings ("PlanVersionId","RelationshipId","BankPartnerId","BrokerageId","BoundAtUtc")
              VALUES({p.Id},{relationship},{bank},{brokerage},{now})
              """);
        using var enabled=host.WithWebHostBuilder(builder=>{
            builder.UseSetting("BankPlanAuthoring:BrokerageBindingEnabled","true");
            builder.UseSetting("BankPlanAuthoring:StructuredPublicationEnabled","true");
            builder.UseSetting("BankPlanAuthoring:StructuredPublicSelectionEnabled","true");
            builder.UseSetting("StructuredPropertyContract:PublicRegistrationEnabled","true");
            builder.ConfigureServices(s=>s.AddScoped<IExternalPropertyContractEvidenceAdapter,TrustedAdapter>());
        });
        using var disabled=host.CreateClient();disabled.DefaultRequestHeaders.Add("X-Test-Subject",subject);
        using var customer=enabled.CreateClient();customer.DefaultRequestHeaders.Add("X-Test-Subject",subject);
        var route=$"/api/v1/credit-applications/{app:D}";
        Assert.Equal(HttpStatusCode.Conflict,(await disabled.PostAsJsonAsync(route+"/loan-plan",new{planId=plan.PlanId,version=plan.Version,confirmStructuredPlan=true})).StatusCode);
        var legacy=JsonDocument.Parse(await customer.GetStringAsync(route+"/loan-plans"));
        Assert.DoesNotContain(legacy.RootElement.GetProperty("items").EnumerateArray(),p=>p.GetProperty("planId").GetGuid()==plan.PlanId);
        var choices=JsonDocument.Parse(await customer.GetStringAsync(route+"/loan-plans?includeStructuredPublic=true"));
        var actual=Assert.Single(choices.RootElement.GetProperty("items").EnumerateArray().Where(p=>
            p.GetProperty("planId").GetGuid()==plan.PlanId||p.GetProperty("planId").GetGuid()==unbound.PlanId||p.GetProperty("planId").GetGuid()==expired.PlanId));
        Assert.Equal(plan.PlanId,actual.GetProperty("planId").GetGuid());
        Assert.Equal("Exact structured brokerage",actual.GetProperty("structuredPublicTerms").GetProperty("brokerageName").GetString());
        Assert.Equal(HttpStatusCode.Conflict,(await customer.PostAsJsonAsync(route+"/loan-plan",new{planId=unbound.PlanId,version=unbound.Version,confirmStructuredPlan=true})).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await customer.PostAsJsonAsync(route+"/loan-plan",new{planId=expired.PlanId,version=expired.Version,confirmStructuredPlan=true})).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await customer.PostAsJsonAsync(route+"/loan-plan",new{planId=plan.PlanId,version=plan.Version})).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await customer.PostAsJsonAsync(route+"/loan-plan",new{planId=plan.PlanId,version=plan.Version,confirmStructuredPlan=true})).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await customer.PostAsJsonAsync(route+"/loan-plan",new{planId=plan.PlanId,version=plan.Version,confirmStructuredPlan=true})).StatusCode);
        Assert.Equal(CreditApplicationStatus.PropertyContractPending,(await db.CreditApplications.AsNoTracking().SingleAsync(a=>a.Id==app)).Status);
        var accepted=await db.Database.SqlQuery<Guid>($"""SELECT "BrokerageId" AS "Value" FROM credit_application_brokerage_bindings WHERE "ApplicationId"={app}""").SingleAsync();
        Assert.Equal(brokerage,accepted);
        Assert.False(await db.FundingAllocations.AnyAsync(a=>a.CreditApplicationId==app));
    }
}
