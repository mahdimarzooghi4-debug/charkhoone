using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Charkhoone.Domain.Contracts;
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

public sealed class BankFundingEvidenceIntegrationTests(CharkhooneApiFactory factory) : IClassFixture<CharkhooneApiFactory>
{
    [Fact]
    public async Task ManualReceiptIsScopedIndependentImmutableAndNeverFinancialPosting()
    {
        await using var isolated = new IsolatedQueueDatabase(factory.ConnectionString);
        var host = isolated.Factory;
        await host.MigrateAsync();
        var adminId = Guid.NewGuid(); var managerId = Guid.NewGuid();
        var applicant = Guid.NewGuid(); var owner = Guid.NewGuid();
        var partner = Guid.NewGuid(); var foreign = Guid.NewGuid(); var nomination = Guid.NewGuid();
        var bankKey = "fixture-" + partner.ToString("D"); var foreignKey = bankKey.ToUpperInvariant();
        var now = DateTimeOffset.UtcNow;
        var adminSubject = "bank-evidence-admin-" + adminId.ToString("D");
        var managerSubject = managerId.ToString("D");
        await using var db = new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(host.ConnectionString).Options);
        db.Users.AddRange(new[] { (adminId,adminSubject), (managerId,managerSubject), (applicant,applicant.ToString("D")), (owner,owner.ToString("D")) }
            .Select(x => new UserRow {Id=x.Item1,OidcSubject=x.Item2,CreatedAtUtc=now}));
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO central_bank_directory ("Id","BankId","Name") VALUES
                ({partner},{bankKey},'Our bank'),({foreign},{foreignKey},'Foreign bank');
            """);

        async Task<(Guid Application, Guid Allocation, Guid Freeze)> Seed(string key, string title)
        {
            var plan = Guid.NewGuid(); var app = Guid.NewGuid(); var contract = Guid.NewGuid();
            var allocation = Guid.NewGuid(); var freeze = Guid.NewGuid();
            db.BankLoanPlanVersions.Add(new BankLoanPlanVersionRow { Id=Guid.NewGuid(), PlanId=plan, Version="v1",
                BankId=key,Title=title,InterestTerms="Fixture terms",TermMonths=12,
                Scope=BankLoanPlanScope.Public,Status=BankLoanPlanStatus.Published,CreatedAtUtc=now });
            db.CreditApplications.Add(new CreditApplicationRow {Id=app,ApplicantUserId=applicant,
                BankLoanPlanId=plan,BankLoanPlanVersion="v1",Status=CreditApplicationStatus.ExternalCheckIndeterminate,
                CreatedAtUtc=now,UpdatedAtUtc=now});
            db.LeaseContracts.Add(new LeaseContractRow {Id=contract,PropertyId=Guid.NewGuid(),TenantUserId=applicant,OwnerUserId=owner,
                CreditApplicationId=app,BankLoanPlanId=plan,BankLoanPlanVersion="v1",Status=LeaseContractStatus.Draft,CreatedAtUtc=now,UpdatedAtUtc=now});
            await db.SaveChangesAsync();
            db.BankApprovals.Add(new BankApprovalRow {Id=Guid.NewGuid(),CreditApplicationId=app,
                MaximumEligibleLoanRial=1100000m,ApprovedLoanRial=1000000m,
                ExternalReference="bank-approval-"+app.ToString("N"),Status="Approved",Provider="fixture",
                IdempotencyKey="bank-approval:"+app.ToString("D")+":v1",AttemptCount=1,CreatedAtUtc=now,UpdatedAtUtc=now});
            db.FundingAllocations.Add(new FundingAllocationRow {Id=allocation,CreditApplicationId=app,ContractId=contract,
                BankLoanPlanId=plan,BankLoanPlanVersion="v1",BankId=key,
                FullDepositEquivalentRial=2000000m,MaximumEligibleLoanRial=1100000m,BankApprovedLoanRial=1000000m,
                TenantContributionRial=1000000m,CreatedAtUtc=now,UpdatedAtUtc=now});
            await db.SaveChangesAsync();
            db.FundPrincipalFreezes.Add(new FundPrincipalFreezeRow {Id=freeze,FundingAllocationId=allocation,
                Status="Indeterminate",Provider="fixture-fund",IdempotencyKey="fund-principal-freeze:"+allocation.ToString("D")+":v1",CreatedAtUtc=now,UpdatedAtUtc=now});
            await db.SaveChangesAsync();
            return (app,allocation,freeze);
        }
        var target=await Seed(bankKey,"Our request");
        var second=await Seed(bankKey,"Second request");
        var alien=await Seed(foreignKey,"FOREIGN_PRIVATE_TITLE");
        var journalCount=await db.JournalEntries.CountAsync();
        var paymentCount=await db.PaymentInstructions.CountAsync();
        using var enabled=host.WithWebHostBuilder(builder=>{
            builder.UseSetting("CentralPartnerDirectory:BanksEnabled","true");
            builder.UseSetting("CentralPartnerDirectory:ManagerNominationsEnabled","true");
            builder.UseSetting("BankReadSummary:GrantAdministrationEnabled","true");
            builder.UseSetting("BankReadSummary:RuntimeEnabled","true");
            builder.UseSetting("ManualPaymentEvidence:Enabled","true");
            builder.UseSetting("BankManualFundingEvidence:GrantAdministrationEnabled","true");
            builder.UseSetting("BankManualFundingEvidence:RuntimeEnabled","true");
            builder.ConfigureServices(s=>s.AddSingleton<IClaimsTransformation>(new FixtureClaims(adminSubject,managerSubject)));
        });
        using var admin=enabled.CreateClient();admin.DefaultRequestHeaders.Add("X-Test-Subject",adminSubject);
        using var manager=enabled.CreateClient();manager.DefaultRequestHeaders.Add("X-Test-Subject",managerSubject);
        using var wrongPhone=enabled.CreateClient();wrongPhone.DefaultRequestHeaders.Add("X-Test-Subject",managerSubject);wrongPhone.DefaultRequestHeaders.Add("X-Test-Phone","09120001122");
        using var anon=enabled.CreateClient();
        var route=$"/api/v1/admin/banks/{partner:D}/manager-nominations/{nomination:D}";
        var grant=route+"/funding-evidence-grant";
        var read=$"/api/v1/partners/banks/{partner:D}/funding-evidence";
        Assert.Equal(HttpStatusCode.Created,(await admin.PutAsJsonAsync(route,new {userId=managerId})).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await admin.PutAsync(grant,null)).StatusCode);
        var hash=Guid.NewGuid().ToString("N")+Guid.NewGuid().ToString("N");
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO central_account_provisioning
            ("Id","Category","BankId","ActorId","PayloadHash","UsernameHash","ExpectedMobile","State","Subject",
            "RequestedAtUtc","CompletedAtUtc","ActivationState","ActivationActorId","ActivationRequestedAtUtc","ActivationCompletedAtUtc")
            VALUES ({Guid.NewGuid()},'bank-manager',{partner},{adminId},{hash},{hash},'09123334456','created',{managerId},
                {now},{now},'activated',{adminId},{now},{now})
            """);
        Assert.Equal(HttpStatusCode.NoContent,(await admin.PutAsync(route+"/read-summary-grant",null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await manager.GetAsync(read)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await manager.PutAsync(grant,null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await admin.PutAsync(grant,null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,(await anon.GetAsync(read)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await wrongPhone.GetAsync(read)).StatusCode);
        using var list=await manager.GetAsync(read);
        Assert.Equal(HttpStatusCode.OK,list.StatusCode);
        var raw=await list.Content.ReadAsStringAsync();
        Assert.DoesNotContain("FOREIGN_PRIVATE_TITLE",raw);Assert.DoesNotContain(applicant.ToString("D"),raw);
        using var data=JsonDocument.Parse(raw);
        Assert.Equal(2,data.RootElement.GetProperty("targets").GetArrayLength());
        var requestId=Guid.NewGuid();
        var local=TimeZoneInfo.ConvertTime(now.AddMinutes(-2),TimeZoneInfo.FindSystemTimeZoneById("Asia/Tehran")).ToString("yyyy-MM-dd'T'HH:mm",System.Globalization.CultureInfo.InvariantCulture);
        Task<HttpResponseMessage> Submit(Guid request,Guid allocation,Guid freeze,string reference,string amount="1000000",string? receipt=null)
            =>manager.PostAsync(read,new StringContent(JsonSerializer.Serialize(new {id=request,allocationId=allocation,freezeId=freeze,
                bankReference=reference,amountRial=amount,paidAtLocal=local,method="transfer",reason="Bank receipt",
                receiptBase64=receipt??Convert.ToBase64String(Encoding.ASCII.GetBytes("%PDF-1.4 fixture"))}),Encoding.UTF8,"application/json"));
        // Holding another bank application must not block an unauthorized receipt attempt.
        await using(var foreignLock=await db.Database.BeginTransactionAsync())
        {
            await db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM credit_applications WHERE "Id"={alien.Application} FOR UPDATE""").SingleAsync();
            using var denied=await Submit(Guid.NewGuid(),alien.Allocation,alien.Freeze,"REF01").WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(HttpStatusCode.NotFound,denied.StatusCode);
            await foreignLock.RollbackAsync();
        }
        Assert.Equal(HttpStatusCode.BadRequest,(await Submit(requestId,target.Allocation,target.Freeze,"REF01","999999")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await Submit(requestId,target.Allocation,target.Freeze,"REF01",receipt:"AAAA")).StatusCode);
        // Regression: a concurrent worker/manual decision locks application
        // before bank. Observe the actual receipt query blocked on application;
        // bank lock must remain obtainable, proving there is no lock inversion.
        Task<HttpResponseMessage> pending;
        await using(var applicationLock=await db.Database.BeginTransactionAsync())
        {
            await db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM credit_applications WHERE "Id"={target.Application} FOR UPDATE""").SingleAsync();
            pending=Submit(requestId,target.Allocation,target.Freeze,"ref۰۱");
            await using var observer=new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(host.ConnectionString).Options);
            var waiting=false;
            for(var i=0;i<100&&!waiting;i++)
            {
                waiting=await observer.Database.SqlQuery<bool>($"""
                    SELECT EXISTS (SELECT 1 FROM pg_stat_activity WHERE datname=current_database()
                        AND wait_event_type='Lock' AND query LIKE '%funding_allocations%' AND query LIKE '%FOR UPDATE OF a%') AS "Value"
                    """).SingleAsync();
                if(!waiting)await Task.Delay(50);
            }
            Assert.True(waiting,"Receipt submit must wait for the application's authoritative lock.");
            await db.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '2s'");
            Assert.Equal(partner,await db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM central_bank_directory WHERE "Id"={partner} FOR UPDATE""").SingleAsync());
            await applicationLock.CommitAsync();
        }
        using(var response=await pending.WaitAsync(TimeSpan.FromSeconds(10)))
            Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await Submit(requestId,target.Allocation,target.Freeze,"REF01")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await Submit(Guid.NewGuid(),target.Allocation,target.Freeze,"REF02")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await Submit(Guid.NewGuid(),second.Allocation,second.Freeze,"REF01")).StatusCode);
        var history=await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM manual_payment_evidence WHERE "Id"={requestId} AND "Status"='PendingReconciliation' AND "PaymentType"='bank-funding' AND "BankReference"='REF01' AND "BankFundingAllocationId"={target.Allocation} AND "BankFundingFreezeId"={target.Freeze}""").SingleAsync();
        Assert.Equal(1,history);
        Assert.Equal(1,await db.AuditEvents.CountAsync(a=>a.AggregateId==requestId&&a.Action=="manual_bank_funding_evidence_recorded"));
        Assert.Equal(journalCount,await db.JournalEntries.CountAsync());Assert.Equal(paymentCount,await db.PaymentInstructions.CountAsync());
        Assert.False(await db.FrozenPrincipals.AnyAsync());
        Assert.Equal(CreditApplicationStatus.ExternalCheckIndeterminate,(await db.CreditApplications.AsNoTracking().SingleAsync(a=>a.Id==target.Application)).Status);
        Assert.Equal("Indeterminate",(await db.FundPrincipalFreezes.AsNoTracking().SingleAsync(a=>a.Id==target.Freeze)).Status);
        using(var export=await manager.GetAsync(read+"/export")){
            Assert.Equal(HttpStatusCode.OK,export.StatusCode);Assert.True(export.Headers.CacheControl!.NoStore);
            var body=await export.Content.ReadAsStringAsync();Assert.DoesNotContain(requestId.ToString("D"),body);Assert.DoesNotContain("REF01",body);
            using var doc=JsonDocument.Parse(body);Assert.Single(doc.RootElement.GetProperty("rows").EnumerateArray());
            Assert.Equal("PendingReconciliation",doc.RootElement.GetProperty("rows")[0][4].GetString());
        }
        Assert.Equal(HttpStatusCode.NoContent,(await admin.PostAsync(grant+"/revoke",null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await manager.GetAsync(read+"/export")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await manager.GetAsync(read)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await Submit(requestId,target.Allocation,target.Freeze,"REF01")).StatusCode);
    }
    private sealed class FixtureClaims(string admin,string manager):IClaimsTransformation
    {
        public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal p)
        {
            if(p.Identity is ClaimsIdentity i)
            {
                if(p.FindFirstValue("sub")==admin&&!p.HasClaim(c=>c.Type=="realm_access"))
                    i.AddClaim(new Claim("realm_access","""{"roles":["platform-admin"]}"""));
                if(p.FindFirstValue("sub")==manager&&!p.HasClaim(c=>c.Type=="charkhoone_roles"))
                {
                    i.AddClaim(new Claim("charkhoone_roles","bank-staff"));
                    if(!p.HasClaim(c=>c.Type=="phone_number_verified"))i.AddClaim(new Claim("phone_number_verified","true"));
                    if(!p.HasClaim(c=>c.Type=="phone_number"))i.AddClaim(new Claim("phone_number","09123334456"));
                }
            }
            return Task.FromResult(p);
        }
    }
}
