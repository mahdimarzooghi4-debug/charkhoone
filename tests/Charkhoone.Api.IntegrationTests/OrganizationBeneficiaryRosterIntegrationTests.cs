using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Charkhoone.Api.Identity;
using Charkhoone.Infrastructure.IdentityVerification;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public sealed class OrganizationBeneficiaryRosterIntegrationTests(CharkhooneApiFactory factory):IClassFixture<CharkhooneApiFactory>
{
    [Fact]
    public async Task ExactManagerGrantRegistersMaskedRosterAndOnlyCurrentVerifiedCustomerMatches()
    {
        await using var isolated=new IsolatedQueueDatabase(factory.ConnectionString);
        var host=isolated.Factory;await host.MigrateAsync();
        var admin=Guid.NewGuid();var manager=Guid.NewGuid();var outsider=Guid.NewGuid();var tenant=Guid.NewGuid();var subject=Guid.NewGuid();
        var org=Guid.NewGuid();var foreignOrg=Guid.NewGuid();var nomination=Guid.NewGuid();var now=DateTimeOffset.UtcNow;
        const string managerPhone="09121112222",tenantPhone="09121234567",national="0071234561";
        var profileKey=RandomNumberGenerator.GetBytes(32);var rosterKey=RandomNumberGenerator.GetBytes(32);
        var evidenceKey="fixture-only-separate-evidence-key-long-enough";
        await using var db=new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(host.ConnectionString).Options);
        db.Users.AddRange(new[]{(admin,admin),(manager,subject),(outsider,outsider),(tenant,tenant)}.Select(x=>new UserRow{Id=x.Item1,OidcSubject=x.Item2.ToString("D"),CreatedAtUtc=now}));
        await db.SaveChangesAsync();
        var hash=Guid.NewGuid().ToString("N")+Guid.NewGuid().ToString("N");
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO central_organization_directory ("Id","Name") VALUES({org},'Own organization'),({foreignOrg},'Another organization');
            INSERT INTO central_organization_manager_nominations ("Id","PartnerId","UserId","NominatedBy","NominatedAtUtc")
                VALUES({nomination},{org},{manager},{admin},{now});
            INSERT INTO central_account_provisioning ("Id","Category","OrganizationId","ActorId","PayloadHash","UsernameHash","ExpectedMobile","State","Subject","RequestedAtUtc","CompletedAtUtc","ActivationState","ActivationActorId","ActivationRequestedAtUtc","ActivationCompletedAtUtc")
                VALUES({Guid.NewGuid()},'organization-manager',{org},{admin},{hash},{hash},{managerPhone},'created',{subject},{now},{now},'activated',{admin},{now},{now});
            """);
        using var configured=host.WithWebHostBuilder(b=>{
            b.UseSetting("CentralPartnerDirectory:OrganizationsEnabled","true");
            b.UseSetting("OrganizationPanel:GrantAdministrationEnabled","true");
            b.UseSetting("OrganizationBeneficiaryRoster:Enabled","true");
            b.UseSetting("OrganizationBeneficiaryRoster:GrantAdministrationEnabled","true");
            b.UseSetting("OrganizationBeneficiaryRoster:HmacKey",Convert.ToBase64String(rosterKey));
            b.UseSetting("OrganizationBeneficiaryRoster:AccountConsentEnabled","true");
            b.UseSetting("CustomerProfile:NationalIdEncryptionKey",Convert.ToBase64String(profileKey));
            b.UseSetting("IdentityMatch:HmacKey",evidenceKey);
            b.UseSetting("IdentityMatch:EvidenceValidFor","00:30:00");
            b.ConfigureServices(s=>s.AddSingleton<IClaimsTransformation>(new FixtureClaims(admin,subject,outsider,managerPhone,tenant,tenantPhone)));
        });
        HttpClient Client(Guid s){var c=configured.CreateClient();c.DefaultRequestHeaders.Add("X-Test-Subject",s.ToString("D"));return c;}
        using var a=Client(admin);using var m=Client(subject);using var outsiderClient=Client(outsider);using var t=Client(tenant);using var anon=configured.CreateClient();
        const string links="/api/v1/mobile/account/organization-links";
        var basePath=$"/api/v1/partners/organizations/{org:D}/beneficiaries";
        var foreignPath=$"/api/v1/partners/organizations/{foreignOrg:D}/beneficiaries";
        var grantBase=$"/api/v1/admin/organizations/{org:D}/manager-nominations/{nomination:D}";
        var grant=grantBase+"/organization-beneficiary-grant";
        Assert.Equal(HttpStatusCode.Unauthorized,(await anon.GetAsync(basePath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await a.GetAsync(basePath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await m.GetAsync(basePath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await m.PutAsync(grant,null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await a.PutAsync(grant,null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await a.PutAsync(grantBase+"/organization-read-grant",null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await m.GetAsync(basePath)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await a.PutAsync(grant,null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await a.PutAsync(grant,null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await outsiderClient.GetAsync(basePath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await m.GetAsync(foreignPath)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await m.PostAsJsonAsync(basePath,new{nationalId="1234567890",confirm=true})).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await m.PostAsJsonAsync(basePath,new{nationalId=national,firstName="مریم",lastName="احمدی",confirm=true})).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await m.PostAsJsonAsync(basePath,new{nationalId=national,confirm=true,userId=tenant})).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await m.PostAsJsonAsync(basePath,new{nationalId=national,confirm=false})).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await m.PostAsJsonAsync(foreignPath,new{nationalId=national,firstName="مریم",lastName="احمدی",mobile=tenantPhone,confirm=true})).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await m.PostAsJsonAsync(basePath,new{nationalId=national,firstName="مریم",lastName="احمدی",mobile=tenantPhone,confirm=true})).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await m.PostAsJsonAsync(basePath,new{nationalId=national,firstName="مریم",lastName="احمدی",mobile=tenantPhone,confirm=true})).StatusCode);
        Guid member;
        using(var response=await m.GetAsync(basePath)){
            Assert.Equal(HttpStatusCode.OK,response.StatusCode);Assert.True(response.Headers.CacheControl!.NoStore);
            var body=await response.Content.ReadAsStringAsync();Assert.DoesNotContain(national,body);Assert.DoesNotContain(tenantPhone,body);Assert.DoesNotContain("NationalDigest",body);Assert.DoesNotContain("MobileDigest",body);
            using var json=JsonDocument.Parse(body);
            var row=Assert.Single(json.RootElement.GetProperty("items").EnumerateArray());
            Assert.Equal("••••••4561",row.GetProperty("maskedNationalId").GetString());Assert.Equal("•••••••4567",row.GetProperty("maskedMobile").GetString());member=row.GetProperty("id").GetGuid();
            Assert.Equal("Pending",row.GetProperty("accountLinkStatus").GetString());
        }
        // Batch is scoped and all valid entries are committed once; no raw identifiers in the response.
        static string FixtureNational(string firstNine) {
            var rem=firstNine.Select((ch,i)=>(ch-'0')*(10-i)).Sum()%11;
            return firstNine+(rem<2?rem:11-rem).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        var bulkNational=FixtureNational("007123457");
        var anotherNational=FixtureNational("007123458");
        var bulkPath=basePath+"/bulk";
        object Member(string id,string first="مریم",string last="احمدی")=>new{nationalId=id,firstName=first,lastName=last,mobile=id==national?tenantPhone:"09121234568"};
        Assert.Equal(HttpStatusCode.NotFound,(await m.PostAsJsonAsync(foreignPath+"/bulk",new{members=new[]{Member(bulkNational)},confirm=true})).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await outsiderClient.PostAsJsonAsync(bulkPath,new{members=new[]{Member(bulkNational)},confirm=true})).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await m.PostAsJsonAsync(bulkPath,new{members=new[]{Member(anotherNational),Member("123")},confirm=true})).StatusCode);
        Assert.Equal(1,await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM organization_beneficiary_roster WHERE "OrganizationId"={org}""").SingleAsync());
        using(var response=await m.PostAsJsonAsync(bulkPath,new{members=new[]{Member(national),Member(bulkNational),Member(bulkNational)},confirm=true})){
            Assert.Equal(HttpStatusCode.OK,response.StatusCode);var raw=await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain(national,raw);Assert.DoesNotContain(bulkNational,raw);
            using var json=JsonDocument.Parse(raw);
            Assert.Equal(1,json.RootElement.GetProperty("added").GetInt32());
            Assert.Equal(1,json.RootElement.GetProperty("existing").GetInt32());
            Assert.Equal(1,json.RootElement.GetProperty("duplicates").GetInt32());
        }
        using(var response=await m.PostAsJsonAsync(bulkPath,new{members=new[]{Member(national),Member(bulkNational)},confirm=true})){
            Assert.Equal(HttpStatusCode.OK,response.StatusCode);var result=await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(0,result.GetProperty("added").GetInt32());
            Assert.Equal(2,result.GetProperty("existing").GetInt32());
        }
        Assert.Equal(2,await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM organization_beneficiary_roster WHERE "OrganizationId"={org}""").SingleAsync());
        Assert.Equal(HttpStatusCode.BadRequest,(await m.PostAsJsonAsync(bulkPath,new{members=new[]{Member(anotherNational),Member(anotherNational,"علی")},confirm=true})).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await m.GetAsync(foreignPath+"/export")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await outsiderClient.GetAsync(basePath+"/export")).StatusCode);
        using(var response=await m.GetAsync(basePath+"/export")){
            Assert.Equal(HttpStatusCode.OK,response.StatusCode);Assert.True(response.Headers.CacheControl!.NoStore);
            var raw=await response.Content.ReadAsStringAsync();Assert.DoesNotContain(national,raw);Assert.DoesNotContain(tenantPhone,raw);Assert.DoesNotContain("Digest",raw);
            using var json=JsonDocument.Parse(raw);Assert.Equal(2,json.RootElement.GetProperty("items").GetArrayLength());Assert.All(json.RootElement.GetProperty("items").EnumerateArray(),x=>Assert.False(x.TryGetProperty("id",out _)));
        }
        var named=await m.GetFromJsonAsync<JsonElement>(basePath);
        var namedRow=Assert.Single(named.GetProperty("items").EnumerateArray().Where(v=>v.GetProperty("maskedMobile").GetString()=="•••••••4568"));
        Assert.Equal("مریم",namedRow.GetProperty("firstName").GetString());Assert.Equal("احمدی",namedRow.GetProperty("lastName").GetString());
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{
            ["CentralPartnerDirectory:OrganizationsEnabled"]="true",["OrganizationBeneficiaryRoster:Enabled"]="true",
            ["OrganizationBeneficiaryRoster:HmacKey"]=Convert.ToBase64String(rosterKey),
            ["CustomerProfile:NationalIdEncryptionKey"]=Convert.ToBase64String(profileKey),
            ["IdentityMatch:HmacKey"]=evidenceKey,["IdentityMatch:EvidenceValidFor"]="00:30:00"
        }).Build();
        var matches=new EfPhoneNationalMatchService(db,new UnavailablePhoneNationalMatchAdapter(),config,TimeProvider.System);
        ClaimsPrincipal Principal(Guid s,string phone,bool verified=true,string role="customer")=>new(new ClaimsIdentity(new[]{
            new Claim("sub",s.ToString("D")),new Claim("charkhoone_roles",role),new Claim("phone_number_verified",verified?"true":"false"),new Claim("phone_number",phone)
        },"fixture"));
        var p=Principal(tenant,tenantPhone);
        Assert.Empty(await OrganizationBeneficiaryEligibility.ReadEligibleOrganizationIdsAsync(db,config,matches,p,tenant,default));
        var ciphertext=CustomerProfileNationalId.Encrypt(tenant,national,profileKey);
        await db.Database.ExecuteSqlInterpolatedAsync($"""INSERT INTO customer_profile_national_id (user_id,ciphertext,updated_at) VALUES({tenant},{ciphertext},{now})""");
        // An encrypted self-reported national ID is still insufficient.
        Assert.Empty(await OrganizationBeneficiaryEligibility.ReadEligibleOrganizationIdsAsync(db,config,matches,p,tenant,default));
        var orgCode=await db.Database.SqlQuery<int>($"""SELECT "PartnerCode" AS "Value" FROM public.central_organization_directory WHERE "Id"={org}""").SingleAsync();
        var foreignCode=await db.Database.SqlQuery<int>($"""SELECT "PartnerCode" AS "Value" FROM public.central_organization_directory WHERE "Id"={foreignOrg}""").SingleAsync();
        Assert.Equal(HttpStatusCode.Unauthorized,(await anon.GetAsync(links)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await m.GetAsync(links)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await t.PostAsJsonAsync(links+"/preview",new{organizationCode=orgCode})).StatusCode);
        static string Digest(string key,string input)=>Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key),Encoding.UTF8.GetBytes(input)));
        db.AuditEvents.Add(new AuditEventRow{Id=Guid.NewGuid(),AggregateType="User",AggregateId=tenant,Action="phone_national_match_verified_v1",
            ActorId="phone-national:fixture",Reason=$"phone:{Digest(evidenceKey,tenantPhone)};national:{Digest(evidenceKey,national)};provider:fixture;reference:fixture",
            OccurredAtUtc=now});
        await db.SaveChangesAsync();
        Assert.Equal(new[]{org},await OrganizationBeneficiaryEligibility.ReadEligibleOrganizationIdsAsync(db,config,matches,p,tenant,default));
        db.AuditEvents.Add(new AuditEventRow{Id=Guid.NewGuid(),AggregateType="User",AggregateId=tenant,Action="phone_national_match_verified_v1",ActorId="phone-national:fixture",Reason=$"phone:{Digest(evidenceKey,managerPhone)};national:{Digest(evidenceKey,national)};provider:fixture;reference:other-phone",OccurredAtUtc=now});
        await db.SaveChangesAsync();
        Assert.Empty(await OrganizationBeneficiaryEligibility.ReadEligibleOrganizationIdsAsync(db,config,matches,Principal(tenant,managerPhone),tenant,default));
        Assert.Empty(await OrganizationBeneficiaryEligibility.ReadEligibleOrganizationIdsAsync(db,config,matches,Principal(tenant,tenantPhone,false),tenant,default));
        Assert.Empty(await OrganizationBeneficiaryEligibility.ReadEligibleOrganizationIdsAsync(db,config,matches,Principal(tenant,tenantPhone,true,"organization-staff"),tenant,default));
        Assert.Empty(await OrganizationBeneficiaryEligibility.ReadEligibleOrganizationIdsAsync(db,config,matches,Principal(outsider,tenantPhone),tenant,default));
        // Customer consent is separate from eligibility. A preview is scoped to
        // this verified account's exact pair and does not disclose to the manager.
        async Task<string?> LinkState(){
            var roster=await m.GetFromJsonAsync<JsonElement>(basePath);
            return roster.GetProperty("items").EnumerateArray().Single(x=>x.GetProperty("id").GetGuid()==member).GetProperty("accountLinkStatus").GetString();
        }
        Assert.Equal("Pending",await LinkState());
        Assert.Equal(HttpStatusCode.NotFound,(await t.PostAsJsonAsync(links+"/preview",new{organizationCode=foreignCode})).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await t.PostAsJsonAsync(links+"/preview",new{organizationCode=orgCode,nationalId=national})).StatusCode);
        using(var response=await t.PostAsJsonAsync(links+"/preview",new{organizationCode=orgCode})){
            Assert.Equal(HttpStatusCode.OK,response.StatusCode);Assert.True(response.Headers.CacheControl!.NoStore);
            var view=await response.Content.ReadFromJsonAsync<JsonElement>();Assert.Equal(org,view.GetProperty("organizationId").GetGuid());
        }
        Assert.Equal("Pending",await LinkState());
        Assert.Equal(HttpStatusCode.BadRequest,(await t.PostAsJsonAsync(links+"/consent",new{organizationCode=orgCode,organizationId=org,confirm=false})).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await t.PostAsJsonAsync(links+"/consent",new{organizationCode=orgCode,organizationId=foreignOrg,confirm=true})).StatusCode);
        var consent=new{organizationCode=orgCode,organizationId=org,confirm=true};
        Assert.Equal(HttpStatusCode.NoContent,(await t.PostAsJsonAsync(links+"/consent",consent)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await t.PostAsJsonAsync(links+"/consent",consent)).StatusCode);
        Assert.Equal("Linked",await LinkState());
        Guid consentId;
        using(var response=await t.GetAsync(links)){
            Assert.Equal(HttpStatusCode.OK,response.StatusCode);
            var body=await response.Content.ReadFromJsonAsync<JsonElement>();var item=Assert.Single(body.GetProperty("items").EnumerateArray());
            Assert.Equal(org,item.GetProperty("organizationId").GetGuid());Assert.True(item.GetProperty("current").GetBoolean());consentId=item.GetProperty("id").GetGuid();
        }
        using(var response=await m.GetAsync(basePath+"/export")){
            var raw=await response.Content.ReadAsStringAsync();Assert.DoesNotContain(tenant.ToString("D"),raw);Assert.DoesNotContain(consentId.ToString("D"),raw);
            using var json=JsonDocument.Parse(raw);Assert.Contains(json.RootElement.GetProperty("items").EnumerateArray(),x=>x.GetProperty("accountLinkStatus").GetString()=="Linked");
        }
        Assert.Equal(HttpStatusCode.Forbidden,(await m.PostAsync(links+"/"+consentId.ToString("D")+"/revoke",null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await t.PostAsync(links+"/"+consentId.ToString("D")+"/revoke",null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await t.PostAsync(links+"/"+consentId.ToString("D")+"/revoke",null)).StatusCode);
        Assert.Equal("Pending",await LinkState());
        Assert.Equal(HttpStatusCode.NoContent,(await t.PostAsJsonAsync(links+"/consent",consent)).StatusCode);
        Assert.Equal("Linked",await LinkState());
        await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE public.customer_profile_national_id SET updated_at=clock_timestamp() WHERE user_id={tenant}""");
        Assert.Equal("Pending",await LinkState());
        Assert.Equal(HttpStatusCode.NoContent,(await t.PostAsJsonAsync(links+"/consent",consent)).StatusCode);
        Assert.Equal("Linked",await LinkState());
        config["OrganizationBeneficiaryRoster:HmacKey"]=Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        Assert.Empty(await OrganizationBeneficiaryEligibility.ReadEligibleOrganizationIdsAsync(db,config,matches,p,tenant,default));
        config["OrganizationBeneficiaryRoster:HmacKey"]=Convert.ToBase64String(rosterKey);
        Assert.Equal(HttpStatusCode.NotFound,(await m.PostAsync(foreignPath+"/"+member.ToString("D")+"/revoke",null)).StatusCode);
        Assert.Equal(new[]{org},await OrganizationBeneficiaryEligibility.ReadEligibleOrganizationIdsAsync(db,config,matches,p,tenant,default));
        Assert.Equal(HttpStatusCode.NoContent,(await m.PostAsync(basePath+"/"+member.ToString("D")+"/revoke",null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await m.PostAsync(basePath+"/"+member.ToString("D")+"/revoke",null)).StatusCode);
        Assert.Empty(await OrganizationBeneficiaryEligibility.ReadEligibleOrganizationIdsAsync(db,config,matches,p,tenant,default));
        var afterRevoke=await t.GetFromJsonAsync<JsonElement>(links);Assert.False(Assert.Single(afterRevoke.GetProperty("items").EnumerateArray()).GetProperty("current").GetBoolean());
        // Complete a pre-upgrade row in place: never replace ID, original actor/time,
        // national digest or a previously bound mobile; exact retry adds no audit.
        var legacy=Guid.NewGuid();var legacyDigest=HMACSHA256.HashData(rosterKey,Encoding.ASCII.GetBytes("charkhoone:organization-beneficiary:v1:"+anotherNational));
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO public.organization_beneficiary_roster ("Id","OrganizationId","NationalDigest","LastFour","AddedBy","AddedAtUtc")
              VALUES({legacy},{org},{legacyDigest},{anotherNational[^4..]},{manager},{now})
            """);
        var completePath=basePath+"/"+legacy.ToString("D")+"/complete";
        var completion=new{nationalId=anotherNational,firstName="علی",lastName="رضایی",mobile="09121234589",confirm=true};
        Assert.Equal(HttpStatusCode.NotFound,(await m.PostAsJsonAsync(foreignPath+"/"+legacy.ToString("D")+"/complete",completion)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await m.PostAsJsonAsync(completePath,new{nationalId=bulkNational,firstName="علی",lastName="رضایی",mobile="09121234589",confirm=true})).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await m.PostAsJsonAsync(basePath,completion)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await m.PostAsJsonAsync(completePath,completion)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await m.PostAsJsonAsync(completePath,completion)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await m.PostAsJsonAsync(completePath,new{nationalId=anotherNational,firstName="علی",lastName="رضایی",mobile="09121234588",confirm=true})).StatusCode);
        Assert.Equal(1,await db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM public.organization_beneficiary_roster
            WHERE "Id"={legacy} AND "NationalDigest"={legacyDigest} AND "AddedBy"={manager} AND "AddedAtUtc"={now} AND "MobileLastFour"='4589'
            """).SingleAsync());
        Assert.Equal(1,await db.AuditEvents.CountAsync(x=>x.AggregateId==legacy&&x.Action=="organization_beneficiary_completed"));
        Assert.Equal(HttpStatusCode.NoContent,(await a.PostAsync(grant+"/revoke",null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await m.GetAsync(basePath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await m.GetAsync(basePath+"/export")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await m.PostAsJsonAsync(basePath,new{nationalId=national,firstName="مریم",lastName="احمدی",mobile=tenantPhone,confirm=true})).StatusCode);
    }
    private sealed class FixtureClaims(Guid admin,Guid manager,Guid outsider,string phone,Guid tenant,string tenantPhone):IClaimsTransformation
    {
        public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal p){
            if(p.Identity is ClaimsIdentity identity&&Guid.TryParse(p.FindFirstValue("sub"),out var subject)){
                if(subject==admin&&!p.HasClaim(x=>x.Type=="realm_access"))identity.AddClaim(new Claim("realm_access","{\"roles\":[\"platform-admin\"]}"));
                if(subject==tenant&&!p.HasClaim(x=>x.Type=="charkhoone_roles")){
                    identity.AddClaim(new Claim("charkhoone_roles","customer"));identity.AddClaim(new Claim("phone_number_verified","true"));identity.AddClaim(new Claim("phone_number",tenantPhone));
                }
                if((subject==manager||subject==outsider)&&!p.HasClaim(x=>x.Type=="charkhoone_roles")){
                    identity.AddClaim(new Claim("charkhoone_roles","organization-staff"));
                    identity.AddClaim(new Claim("phone_number_verified","true"));
                    identity.AddClaim(new Claim("phone_number",phone));
                }
            }
            return Task.FromResult(p);
        }
    }
}
