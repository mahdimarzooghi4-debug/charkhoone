using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public sealed class BrokerageDocumentaryEvidenceIntegrationTests(CharkhooneApiFactory factory):IClassFixture<CharkhooneApiFactory>,IAsyncLifetime
{
    public Task InitializeAsync()=>factory.MigrateAsync();
    public Task DisposeAsync()=>Task.CompletedTask;

    [Fact]
    public async Task ScopedReceiptAndPaymentAreCanonicalEvidenceOnly()
    {
        var b=Guid.NewGuid();var foreign=Guid.NewGuid();var manager=Guid.NewGuid();var other=Guid.NewGuid();var viewer=Guid.NewGuid();var admin=Guid.NewGuid();
        var issuer=Guid.NewGuid();var counterparty=Guid.NewGuid();var ts=DateTimeOffset.UtcNow;
        string Subject(Guid id)=>"brokerage-documentary-manager-"+id.ToString("D");
        var adminSub="brokerage-documentary-admin-"+admin.ToString("D");
        var roleless="brokerage-documentary-roleless";
        await using var db=new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(factory.ConnectionString).Options);
        db.Users.AddRange(new UserRow{Id=manager,OidcSubject=Subject(manager),CreatedAtUtc=ts},new UserRow{Id=other,OidcSubject=Subject(other),CreatedAtUtc=ts},new UserRow{Id=viewer,OidcSubject=Subject(viewer),CreatedAtUtc=ts},new UserRow{Id=admin,OidcSubject=adminSub,CreatedAtUtc=ts});
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO brokerage_partners ("Id","Name","IsActive") VALUES ({b},'Documentary brokerage',true),({foreign},'Foreign brokerage',true);
            INSERT INTO brokerage_staff ("BrokerageId","UserId","Role","IsActive","UpdatedAtUtc") VALUES
                ({b},{manager},'manager',true,{ts}),({b},{viewer},'viewer',true,{ts}),({foreign},{other},'manager',true,{ts});
            INSERT INTO central_bank_directory ("Id","BankId","Name") VALUES
                ({issuer},{"documentary-"+issuer.ToString("D")},'Receipt bank'),({counterparty},{"documentary-"+counterparty.ToString("D")},'Counterparty bank');
            """);
        WebApplicationFactory<Program> Setup(bool enabled,bool pilot=true)=>factory.WithWebHostBuilder(builder=>{
            builder.UseSetting("ManualPaymentEvidence:Enabled","true");
            builder.UseSetting("BrokerageStaff:Enabled","true");
            builder.UseSetting("BrokeragePortal:Enabled","true");
            builder.UseSetting("CentralBrokerageRegistry:Enabled","true");
            builder.UseSetting("BrokerageDocumentaryEvidence:Enabled",enabled.ToString());
            builder.UseSetting("BrokerageDocumentaryEvidence:GrantAdministrationEnabled","true");
            builder.UseSetting("PilotOperations:Enabled",pilot.ToString());
            builder.UseSetting("PilotOperations:AllowedSubjects:0",adminSub);
            builder.ConfigureServices(s=>s.AddTransient<IClaimsTransformation,FixtureRoles>());
        });
        static HttpClient Signed(WebApplicationFactory<Program> h,string s){var c=h.CreateClient();c.DefaultRequestHeaders.Add("X-Test-Subject",s);return c;}
        static async Task<HttpResponseMessage> Post(HttpClient client,string path,object body){var json=JsonSerializer.Serialize(body);using var content=new StringContent(json,Encoding.UTF8,"application/json");content.Headers.ContentLength=Encoding.UTF8.GetByteCount(json);return await client.PostAsync(path,content); }
        using var host=Setup(true);using var offHost=Setup(false);using var noReviewHost=Setup(true,false);
        using var person=Signed(host,Subject(manager));using var outsider=Signed(host,Subject(other));using var view=Signed(host,Subject(viewer));using var a=Signed(host,adminSub);using var absent=host.CreateClient();using var denied=Signed(host,roleless);using var off=Signed(offHost,Subject(manager));using var noReview=Signed(noReviewHost,Subject(manager));
        var own=$"/api/v1/brokerages/{b:D}/documentary-evidence";
        var foreignPath=$"/api/v1/brokerages/{foreign:D}/documentary-evidence";
        var central=$"/api/v1/pilot/brokerage-documentary/{b:D}/managers/{manager:D}";
        var receiptGrant=Guid.NewGuid();var paymentGrant=Guid.NewGuid();
        object Grant(Guid id,string direction,Guid? bank=null)=>new{id,issuerBankId=bank??issuer,counterpartyBankId=counterparty,direction,maxAmountRial="2000.0000",authorizationReference="External agreement 123"};
        var id=Guid.NewGuid();var reference="CK"+Guid.NewGuid().ToString("N");var date="2026-01-01T10:00";var receipt=Convert.ToBase64String("%PDF-test"u8.ToArray());
        object Evidence(Guid req,Guid grant,string key,string amount="12.3456")=>new{id=req,grantId=grant,bankReference=key,amountRial=amount,paidAtLocal=date,method="transfer",reason="External bank transaction",receiptBase64=receipt};
        Assert.Equal(HttpStatusCode.Unauthorized,(await absent.GetAsync(own)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await denied.GetAsync(own)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await view.GetAsync(own)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await outsider.GetAsync(own)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await off.GetAsync(own)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await person.GetAsync(foreignPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await Post(person,central+"/grants",Grant(receiptGrant,"receive"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await Post(person,own,Evidence(id,receiptGrant,reference))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await Post(a,central+"/grants",Grant(Guid.NewGuid(),"receive",Guid.NewGuid()))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await Post(a,central+"/grants/batch",new[]{Grant(receiptGrant,"receive"),Grant(paymentGrant,"receive")})).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await Post(a,central+"/grants/batch",new[]{Grant(receiptGrant,"receive"),Grant(paymentGrant,"pay")})).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await noReview.GetAsync(own)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await Post(noReview,own,Evidence(id,receiptGrant,reference))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await Post(a,central+"/grants",Grant(paymentGrant,"pay"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await Post(a,central+"/grants",Grant(Guid.NewGuid(),"receive"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await Post(person,own,Evidence(id,receiptGrant,reference,"2000.0001"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await Post(person,own,Evidence(id,receiptGrant,reference))).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await Post(person,own,Evidence(id,receiptGrant,reference))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await Post(person,own,Evidence(id,receiptGrant,reference,"13"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await Post(person,own,Evidence(Guid.NewGuid(),paymentGrant,reference))).StatusCode);
        var paymentId=Guid.NewGuid();var paymentRef="CK"+Guid.NewGuid().ToString("N");
        Assert.Equal(HttpStatusCode.OK,(await Post(person,own,Evidence(paymentId,paymentGrant,paymentRef))).StatusCode);
        // Existing central manual intake cannot register the same bank/reference again.
        Assert.Equal(HttpStatusCode.Conflict,(await Post(a,"/api/v1/pilot/manual-payments",new{id=Guid.NewGuid(),paymentType="partner",targetKind="brokerages",targetId=b,issuerBankId=issuer,bankReference=reference,amountRial="12.3456",paidAtLocal=date,method="transfer",reason="Central duplicate",receiptBase64=receipt})).StatusCode);
        var list=await person.GetFromJsonAsync<JsonElement>(own);
        Assert.Equal(2,list.GetProperty("grants").GetArrayLength());
        Assert.Equal(2,list.GetProperty("items").GetArrayLength());
        Assert.All(list.GetProperty("items").EnumerateArray(),x=>{
            Assert.Equal("PendingReconciliation",x.GetProperty("status").GetString());
            Assert.False(x.TryGetProperty("receipt",out _));Assert.False(x.TryGetProperty("actorSubject",out _));Assert.False(x.TryGetProperty("caseId",out _));
        });
        using(var export=await person.GetAsync(own+"/export")){
            Assert.Equal(HttpStatusCode.OK,export.StatusCode);Assert.True(export.Headers.CacheControl!.NoStore);
            var body=await export.Content.ReadAsStringAsync();Assert.DoesNotContain(id.ToString("D"),body);Assert.DoesNotContain(paymentId.ToString("D"),body);
            using var doc=JsonDocument.Parse(body);Assert.Equal(2,doc.RootElement.GetProperty("rows").GetArrayLength());
            Assert.All(doc.RootElement.GetProperty("rows").EnumerateArray(),r=>Assert.Equal("PendingReconciliation",r[6].GetString()));
        }
        Assert.Equal(HttpStatusCode.NotFound,(await person.GetAsync(foreignPath+"/export")).StatusCode);
        var review=await a.GetFromJsonAsync<JsonElement>(central);
        Assert.Equal(2,review.GetProperty("items").GetArrayLength());
        Assert.Equal(2,await db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM manual_payment_evidence WHERE "PartnerBrokerageId"={b} AND "CaseId" IS NULL AND "PartnerBankId" IS NULL AND "PartnerOrganizationId" IS NULL AND "Status"='PendingReconciliation'
            """).SingleAsync());
        Assert.Equal(1,await db.AuditEvents.CountAsync(x=>x.AggregateId==id&&x.Action=="brokerage_documentary_evidence_recorded"));
        Assert.Equal(0,await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM partner_revenue_agreements WHERE "BrokerageId"={b}""").SingleAsync());
        Assert.False(await db.PaymentInstructions.AnyAsync(x=>x.Id==id||x.Id==paymentId||x.IdempotencyKey==reference||x.IdempotencyKey==paymentRef));
        Assert.False(await db.ExternalTransactions.AnyAsync(x=>x.AggregateId==id||x.AggregateId==paymentId||x.ExternalReference==reference||x.ExternalReference==paymentRef));
        Assert.False(await db.JournalEntries.AnyAsync(x=>x.ReferenceId==id||x.ReferenceId==paymentId||x.IdempotencyKey==reference||x.IdempotencyKey==paymentRef));
        Assert.Equal(HttpStatusCode.NoContent,(await a.PostAsync(central+$"/grants/{receiptGrant:D}/revoke",null)).StatusCode);
        var rolledBack=Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Conflict,(await Post(a,central+"/grants/batch",new[]{Grant(rolledBack,"receive"),Grant(Guid.NewGuid(),"pay")})).StatusCode);
        Assert.False(await db.Database.SqlQuery<bool>($"""SELECT EXISTS(SELECT 1 FROM brokerage_documentary_grants WHERE "Id"={rolledBack}) AS "Value" """).SingleAsync());
        Assert.Equal(HttpStatusCode.NotFound,(await Post(person,own,Evidence(Guid.NewGuid(),receiptGrant,"REVOKED"))).StatusCode);
        await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE brokerage_staff SET "UpdatedAtUtc"={ts.AddSeconds(1)} WHERE "BrokerageId"={b} AND "UserId"={manager}""");
        Assert.Equal(HttpStatusCode.NotFound,(await Post(person,own,Evidence(Guid.NewGuid(),paymentGrant,"STALE"))).StatusCode);
        await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE brokerage_staff SET "IsActive"=false WHERE "BrokerageId"={b} AND "UserId"={manager}""");
        Assert.Equal(HttpStatusCode.NotFound,(await person.GetAsync(own)).StatusCode);
    }
    private sealed class FixtureRoles:IClaimsTransformation
    {
        public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal p){
            if(p.Identity is ClaimsIdentity id){
                var sub=p.FindFirstValue("sub");
                if(sub?.StartsWith("brokerage-documentary-admin-",StringComparison.Ordinal)==true)id.AddClaim(new Claim("realm_access","{\"roles\":[\"platform-admin\"]}"));
                if(sub?.StartsWith("brokerage-documentary-manager-",StringComparison.Ordinal)==true)id.AddClaim(new Claim("charkhoone_roles","brokerage-staff-manager"));
            }
            return Task.FromResult(p);
        }
    }
}
