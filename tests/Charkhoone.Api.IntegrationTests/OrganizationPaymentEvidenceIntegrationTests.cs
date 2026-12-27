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

public sealed class OrganizationPaymentEvidenceIntegrationTests(CharkhooneApiFactory factory):IClassFixture<CharkhooneApiFactory>
{
    [Fact]
    public async Task OwnDocumentaryPaymentRequiresIndependentGrantNeverAllocatesOrPosts()
    {
        await using var isolate=new IsolatedQueueDatabase(factory.ConnectionString);
        var host=isolate.Factory;
        await host.MigrateAsync();
        var actor=Guid.NewGuid();var manager=Guid.NewGuid();var subject=Guid.NewGuid();var outsider=Guid.NewGuid();
        var org=Guid.NewGuid();var foreign=Guid.NewGuid();var nomination=Guid.NewGuid();var now=DateTimeOffset.UtcNow;
        var mobile="09123334456";var bank="fixture-"+Guid.NewGuid().ToString("D");var issuer=Guid.NewGuid();
        await using var db=new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(host.ConnectionString).Options);
        db.Users.AddRange(new UserRow{Id=actor,OidcSubject=actor.ToString("D"),CreatedAtUtc=now},
            new UserRow{Id=manager,OidcSubject=subject.ToString("D"),CreatedAtUtc=now},new UserRow{Id=outsider,OidcSubject=outsider.ToString("D"),CreatedAtUtc=now});
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
          INSERT INTO central_organization_directory ("Id","Name") VALUES({org},'Own org'),({foreign},'Foreign org');
          INSERT INTO central_bank_directory ("Id","BankId","Name") VALUES({issuer},{bank},'Fixture bank');
          INSERT INTO central_organization_manager_nominations ("Id","PartnerId","UserId","NominatedBy","NominatedAtUtc")
          VALUES({nomination},{org},{manager},{actor},{now});
          INSERT INTO central_account_provisioning ("Id","Category","OrganizationId","ActorId","PayloadHash","UsernameHash","ExpectedMobile","State","Subject","RequestedAtUtc","CompletedAtUtc","ActivationState","ActivationActorId","ActivationRequestedAtUtc","ActivationCompletedAtUtc")
          VALUES({Guid.NewGuid()},'organization-manager',{org},{actor},{new string('a',64)},{Guid.NewGuid().ToString("N")+Guid.NewGuid().ToString("N")},{mobile},'created',{subject},{now},{now},'activated',{actor},{now},{now});
          """);
        var journalCount=await db.JournalEntries.CountAsync();var paymentCount=await db.PaymentInstructions.CountAsync();var obligations=await db.MonthlyObligations.CountAsync();
        using var enabled=host.WithWebHostBuilder(b=>{
            b.UseSetting("CentralPartnerDirectory:OrganizationsEnabled","true");
            b.UseSetting("OrganizationPanel:ReadEnabled","true");
            b.UseSetting("OrganizationPanel:GrantAdministrationEnabled","true");
            b.UseSetting("ManualPaymentEvidence:Enabled","true");
            b.UseSetting("PilotOperations:Enabled","true");
            b.UseSetting("PilotOperations:AllowedSubjects:0",actor.ToString("D"));
            b.UseSetting("OrganizationPaymentEvidence:Enabled","true");
            b.UseSetting("OrganizationPaymentEvidence:GrantAdministrationEnabled","true");
            b.ConfigureServices(ss=>ss.AddSingleton<IClaimsTransformation>(new FixtureClaims(subject,outsider,actor,mobile)));
        });
        HttpClient Client(Guid s){var c=enabled.CreateClient();c.DefaultRequestHeaders.Add("X-Test-Subject",s.ToString("D"));return c;}
        using var valid=Client(subject);using var denied=Client(outsider);using var admin=Client(actor);using var anon=enabled.CreateClient();
        var api=$"/api/v1/partners/organizations/{org:D}/payment-evidence";
        var foreignApi=$"/api/v1/partners/organizations/{foreign:D}/payment-evidence";
        var adminPath=$"/api/v1/admin/organizations/{org:D}/manager-nominations/{nomination:D}";
        var grant=adminPath+"/organization-payment-evidence-grant";
        var id=Guid.NewGuid();
        Task<HttpResponseMessage> Post(HttpClient client,string path,object payload)=>client.PostAsync(path,new StringContent(JsonSerializer.Serialize(payload),System.Text.Encoding.UTF8,"application/json"));
        var local=TimeZoneInfo.ConvertTime(now.AddMinutes(-2),TimeZoneInfo.FindSystemTimeZoneById("Asia/Tehran")).ToString("yyyy-MM-dd'T'HH:mm",System.Globalization.CultureInfo.InvariantCulture);
        var receipt=Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes("%PDF-1.4 fixture"));
        object Input(Guid key,string reference="REF-01",string amount="1000000",bool confirm=true,Guid? issuerId=null,string? bytes=null)=>new{id=key,issuerBankId=issuerId??issuer,bankReference=reference,amountRial=amount,paidAtLocal=local,method="transfer",reason="Documented organization payment",receiptBase64=bytes??receipt,confirm};
        Assert.Equal(HttpStatusCode.Unauthorized,(await anon.GetAsync(api)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await valid.GetAsync(api)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await valid.PutAsync(grant,null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await admin.PutAsync(grant,null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await admin.PutAsync(adminPath+"/organization-read-grant",null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await valid.GetAsync(api)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await admin.PutAsync(grant,null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await denied.GetAsync(api)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await admin.GetAsync(api)).StatusCode);
        using(var wrongPhone=Client(subject)){
           wrongPhone.DefaultRequestHeaders.Add("X-Test-Phone","09120001122");
           wrongPhone.DefaultRequestHeaders.Add("X-Test-Phone-Verified","true");
           Assert.Equal(HttpStatusCode.NotFound,(await wrongPhone.GetAsync(api)).StatusCode);
           Assert.Equal(HttpStatusCode.NotFound,(await Post(wrongPhone,api,Input(Guid.NewGuid(),reference:"WRONG-PHONE"))).StatusCode);
        }
        Assert.Equal(HttpStatusCode.NotFound,(await Post(valid,foreignApi,Input(Guid.NewGuid()))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await Post(valid,api,Input(id,amount:"1.2"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await Post(valid,api,Input(id,confirm:false))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await Post(valid,api,Input(id,bytes:"AAAA"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await Post(valid,api,Input(id,issuerId:Guid.NewGuid()))).StatusCode);
        using(var response=await valid.GetAsync(api)){
            Assert.Equal(HttpStatusCode.OK,response.StatusCode);Assert.True(response.Headers.CacheControl!.NoStore);
            var str=await response.Content.ReadAsStringAsync();Assert.DoesNotContain(foreign.ToString("D"),str);Assert.DoesNotContain(subject.ToString("D"),str);
            using var json=JsonDocument.Parse(str);Assert.Equal(issuer,Assert.Single(json.RootElement.GetProperty("banks").EnumerateArray()).GetProperty("id").GetGuid());
        }
        // Client cannot submit a case identifier or fabricate an allocation.
        using(var extra=JsonDocument.Parse(JsonSerializer.Serialize(Input(id)))){
           var payload=extra.RootElement.EnumerateObject().ToDictionary(x=>x.Name,x=>(object)x.Value.Clone());payload["caseId"]=Guid.NewGuid();
           Assert.Equal(HttpStatusCode.BadRequest,(await Post(valid,api,payload)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.OK,(await Post(valid,api,Input(id,reference:"ref-۰۱"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await Post(valid,api,Input(id))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await Post(valid,api,Input(id,amount:"1000001"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await Post(valid,api,Input(Guid.NewGuid()))).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await Post(valid,api,Input(Guid.NewGuid(),reference:"REF-02"))).StatusCode);
        var manual=await db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM manual_payment_evidence e JOIN organization_payment_evidence_submissions s ON e."Id"=s."EvidenceId"
            WHERE s."OrganizationId"={org} AND e."PartnerOrganizationId"={org} AND e."CaseId" IS NULL AND e."Status"='PendingReconciliation' AND e."PaymentType"='partner'
            """).SingleAsync();
        Assert.Equal(2,manual);
        Assert.Equal(1,await db.AuditEvents.CountAsync(x=>x.AggregateId==id&&x.Action=="organization_payment_evidence_recorded"));
        Assert.Equal(journalCount,await db.JournalEntries.CountAsync());Assert.Equal(paymentCount,await db.PaymentInstructions.CountAsync());Assert.Equal(obligations,await db.MonthlyObligations.CountAsync());
        // Admin's central manual evidence uses the same global issuer/reference constraint.
        Assert.Equal(HttpStatusCode.Conflict,(await Post(admin,"/api/v1/pilot/manual-payments",new{id=Guid.NewGuid(),paymentType="partner",targetKind="organizations",targetId=foreign,issuerBankId=issuer,bankReference="REF-01",amountRial="1000000",paidAtLocal=local,method="transfer",reason="Duplicate",receiptBase64=receipt})).StatusCode);
        using(var response=await valid.GetAsync(api)){
            using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(2,json.RootElement.GetProperty("items").GetArrayLength());
            Assert.All(json.RootElement.GetProperty("items").EnumerateArray(),r=>Assert.Equal("PendingReconciliation",r.GetProperty("status").GetString()));
        }
        using(var export=await valid.GetAsync(api+"/export")){
            Assert.Equal(HttpStatusCode.OK,export.StatusCode);Assert.True(export.Headers.CacheControl!.NoStore);
            var body=await export.Content.ReadAsStringAsync();Assert.DoesNotContain("REF-01",body);
            using var report=JsonDocument.Parse(body);var rows=report.RootElement.GetProperty("rows");Assert.Equal(2,rows.GetArrayLength());
            Assert.All(rows.EnumerateArray(),r=>Assert.Equal("PendingReconciliation",r[5].GetString()));
        }
        Assert.Equal(HttpStatusCode.NoContent,(await admin.PostAsync(grant+"/revoke",null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await valid.GetAsync(api+"/export")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await valid.GetAsync(api)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await Post(valid,api,Input(Guid.NewGuid(),reference:"REF-03"))).StatusCode);
    }
    private sealed class FixtureClaims(Guid manager,Guid outsider,Guid admin,string mobile):IClaimsTransformation
    {
        public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal p)
        {
            if(p.Identity is ClaimsIdentity i)
            {
                if(p.FindFirstValue("sub")==admin.ToString("D"))i.AddClaim(new Claim("realm_access","{\"roles\":[\"platform-admin\"]}"));
                if(Guid.TryParse(p.FindFirstValue("sub"),out var id)&&(id==manager||id==outsider))
                {i.AddClaim(new Claim("charkhoone_roles","organization-staff"));if(!p.HasClaim(c=>c.Type=="phone_number_verified"))i.AddClaim(new Claim("phone_number_verified","true"));if(!p.HasClaim(c=>c.Type=="phone_number"))i.AddClaim(new Claim("phone_number",mobile));}
            }
            return Task.FromResult(p);
        }
    }
}
