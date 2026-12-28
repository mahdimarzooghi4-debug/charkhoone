using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;
using Charkhoone.Api.Identity;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public sealed class BrokerageEmployeeRoleProviderTests(CharkhooneApiFactory factory):IClassFixture<CharkhooneApiFactory>
{
    [Fact]
    public async Task DedicatedIssuerMapsOnlyPinnedOrdinaryEmployeeRoleAfterExactReadAndRechecks()
    {
        var subject=Guid.NewGuid();var provider=new BrokerageEmployeeRoleFixture(subject,"fixture-employee");
        using var host=factory.WithWebHostBuilder(builder=>{
            builder.UseSetting("Authentication:Authority","https://identity.invalid/realms/fixture");
            builder.UseSetting("KeycloakAdmin:BaseUrl","https://identity.invalid/");
            builder.UseSetting("KeycloakAdmin:Realm","fixture");
            builder.UseSetting("KeycloakAdmin:ClientId","fixture-admin");
            builder.UseSetting("KeycloakAdmin:ClientSecret","fixture-not-a-real-credential");
            builder.UseSetting("KeycloakAdmin:EmployeeRoleClientId","fixture-employee-role-issuer");
            builder.UseSetting("KeycloakAdmin:EmployeeRoleClientSecret","fixture-isolated-role-credential");
            builder.UseSetting("KeycloakAdmin:BrokerageEmployeeRoleIssuanceEnabled","true");
            builder.UseSetting("IdentityOtp:BrokerageEmployeeRoleClientUuid",provider.ClientId.ToString("D"));
            builder.UseSetting("IdentityOtp:BrokerageEmployeeRoleUuid",provider.RoleId.ToString("D"));
            builder.UseSetting("IdentityOtp:StaffInitialPasswordAllowedRoleIds",provider.BaselineId.ToString("D"));
            builder.ConfigureServices(services=>services.AddHttpClient(KeycloakAdminUsersClient.EmployeeRoleHttpClientName).ConfigurePrimaryHttpMessageHandler(()=>provider));
        });
        var adapter=host.Services.GetRequiredService<KeycloakAdminUsersClient>();
        var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("fixture-employee")));
        Assert.Equal(KeycloakBrokerageEmployeeRoleState.Blocked,await adapter.ReadBrokerageEmployeeRoleAsync(subject.ToString("D"),new string('A',64),default));
        Assert.Equal(KeycloakBrokerageEmployeeRoleState.EligibleUnassigned,await adapter.ReadBrokerageEmployeeRoleAsync(subject.ToString("D"),hash,default));
        Assert.Equal(KeycloakBrokerageEmployeeRoleState.Blocked,await adapter.AssignBrokerageEmployeeRoleAsync(subject.ToString("D"),hash,_=>Task.FromResult(false),default));
        provider.ForeignRole=true;
        Assert.Equal(KeycloakBrokerageEmployeeRoleState.Blocked,await adapter.AssignBrokerageEmployeeRoleAsync(subject.ToString("D"),hash,_=>Task.FromResult(true),default));
        provider.ForeignRole=false;
        provider.DenyRead=true;
        Assert.Equal(KeycloakBrokerageEmployeeRoleState.Unavailable,await adapter.AssignBrokerageEmployeeRoleAsync(subject.ToString("D"),hash,_=>Task.FromResult(true),default));
        Assert.Equal(0,provider.Writes);
        provider.DenyRead=false;
        Assert.Equal(KeycloakBrokerageEmployeeRoleState.Assigned,await adapter.AssignBrokerageEmployeeRoleAsync(subject.ToString("D"),hash,_=>Task.FromResult(true),default));
        Assert.Equal(KeycloakBrokerageEmployeeRoleState.Assigned,await adapter.AssignBrokerageEmployeeRoleAsync(subject.ToString("D"),hash,_=>Task.FromResult(true),default));
        Assert.Equal(1,provider.Writes);
    }
    [Theory]
    [InlineData(null,"fixture-isolated-role-credential")]
    [InlineData("fixture-employee-role-issuer",null)]
    [InlineData("fixture-admin","fixture-isolated-role-credential")]
    [InlineData("fixture-employee-role-issuer","fixture-not-a-real-credential")]
    public async Task EmployeeRoleIssuanceNeverFallsBackToProvisioningCredentials(string? issuerId,string? issuerSecret)
    {
        var subject=Guid.NewGuid();var provider=new BrokerageEmployeeRoleFixture(subject,"fixture-employee");
        using var host=factory.WithWebHostBuilder(builder=>{
            builder.UseSetting("Authentication:Authority","https://identity.invalid/realms/fixture");
            builder.UseSetting("KeycloakAdmin:BaseUrl","https://identity.invalid/");
            builder.UseSetting("KeycloakAdmin:Realm","fixture");
            builder.UseSetting("KeycloakAdmin:ClientId","fixture-admin");
            builder.UseSetting("KeycloakAdmin:ClientSecret","fixture-not-a-real-credential");
            builder.UseSetting("KeycloakAdmin:EmployeeRoleClientId",issuerId??"");
            builder.UseSetting("KeycloakAdmin:EmployeeRoleClientSecret",issuerSecret??"");
            builder.UseSetting("KeycloakAdmin:BrokerageEmployeeRoleIssuanceEnabled","true");
            builder.UseSetting("IdentityOtp:BrokerageEmployeeRoleClientUuid",provider.ClientId.ToString("D"));
            builder.UseSetting("IdentityOtp:BrokerageEmployeeRoleUuid",provider.RoleId.ToString("D"));
            builder.UseSetting("IdentityOtp:StaffInitialPasswordAllowedRoleIds",provider.BaselineId.ToString("D"));
            builder.ConfigureServices(services=>services.AddHttpClient(KeycloakAdminUsersClient.EmployeeRoleHttpClientName).ConfigurePrimaryHttpMessageHandler(()=>provider));
        });
        var adapter=host.Services.GetRequiredService<KeycloakAdminUsersClient>();
        var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("fixture-employee")));
        Assert.Equal(KeycloakBrokerageEmployeeRoleState.Unavailable,await adapter.AssignBrokerageEmployeeRoleAsync(subject.ToString("D"),hash,_=>Task.FromResult(true),default));
        Assert.Equal(0,provider.TokenRequests);Assert.Equal(0,provider.Writes);
    }
    [Theory]
    [InlineData(KeycloakEmployeeRoleKind.Bank,"bank-staff-employee")]
    [InlineData(KeycloakEmployeeRoleKind.Organization,"organization-staff-employee")]
    public async Task ScopedRoleNamesArePinnedAndManagerRoleNeverAccepted(KeycloakEmployeeRoleKind kind,string role)
    {
        var subject=Guid.NewGuid();var provider=new BrokerageEmployeeRoleFixture(subject,"fixture-employee",role);
        using var host=factory.WithWebHostBuilder(builder=>{
            builder.UseSetting("Authentication:Authority","https://identity.invalid/realms/fixture");
            builder.UseSetting("KeycloakAdmin:BaseUrl","https://identity.invalid/");
            builder.UseSetting("KeycloakAdmin:Realm","fixture");
            builder.UseSetting("KeycloakAdmin:ClientId","fixture-admin");
            builder.UseSetting("KeycloakAdmin:ClientSecret","fixture-not-a-real-credential");
            builder.UseSetting("KeycloakAdmin:EmployeeRoleClientId","fixture-employee-role-issuer");
            builder.UseSetting("KeycloakAdmin:EmployeeRoleClientSecret","fixture-isolated-role-credential");
            builder.UseSetting("KeycloakAdmin:"+kind+"EmployeeRoleIssuanceEnabled","true");
            builder.UseSetting("IdentityOtp:"+kind+"EmployeeRoleClientUuid",provider.ClientId.ToString("D"));
            builder.UseSetting("IdentityOtp:"+kind+"EmployeeRoleUuid",provider.RoleId.ToString("D"));
            builder.UseSetting("IdentityOtp:StaffInitialPasswordAllowedRoleIds",provider.BaselineId.ToString("D"));
            builder.ConfigureServices(services=>services.AddHttpClient(KeycloakAdminUsersClient.EmployeeRoleHttpClientName).ConfigurePrimaryHttpMessageHandler(()=>provider));
        });
        var adapter=host.Services.GetRequiredService<KeycloakAdminUsersClient>();
        var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("fixture-employee")));
        Assert.Equal(KeycloakBrokerageEmployeeRoleState.EligibleUnassigned,await adapter.ReadScopedPartnerEmployeeRoleAsync(kind,subject.ToString("D"),hash,default));
        provider.ForeignRole=true;
        Assert.Equal(KeycloakBrokerageEmployeeRoleState.Blocked,await adapter.AssignScopedPartnerEmployeeRoleAsync(kind,subject.ToString("D"),hash,_=>Task.FromResult(true),default));
        Assert.Equal(0,provider.Writes);
        provider.ForeignRole=false;
        Assert.Equal(KeycloakBrokerageEmployeeRoleState.Assigned,await adapter.AssignScopedPartnerEmployeeRoleAsync(kind,subject.ToString("D"),hash,_=>Task.FromResult(true),default));
        Assert.Equal(KeycloakBrokerageEmployeeRoleState.Assigned,await adapter.AssignScopedPartnerEmployeeRoleAsync(kind,subject.ToString("D"),hash,_=>Task.FromResult(true),default));
        Assert.Equal(1,provider.Writes);
    }
}

// Disposable provider contract fixture, never a production issuer or secret.
internal sealed class BrokerageEmployeeRoleFixture(Guid subject,string username,string roleName="brokerage-staff"):HttpMessageHandler
{
    internal Guid ClientId {get;}=Guid.NewGuid();
    internal Guid RoleId {get;}=Guid.NewGuid();
    internal Guid BaselineId {get;}=Guid.NewGuid();
    internal bool Assigned {get;set;}
    internal bool ConfirmAssignment {get;set;}=true;
    internal bool ForeignRole {get;set;}
    internal bool DenyRead {get;set;}
    internal int Writes {get;private set;}
    internal int TokenRequests {get;private set;}
    private object EmployeeRole=>new{id=RoleId.ToString("D"),name=roleName,clientRole=true,composite=false,containerId=ClientId.ToString("D")};
    private object BaselineRole=>new{id=BaselineId.ToString("D"),name="offline_access",clientRole=false,composite=false,containerId="fixture-realm"};
    private static HttpResponseMessage Json(object value)=>new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(value),Encoding.UTF8,"application/json")};
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct)
    {
        var path=req.RequestUri!.AbsolutePath;
        if(path=="/realms/fixture/protocol/openid-connect/token"&&req.Method==HttpMethod.Post)
        {
            var tokenBody=await req.Content!.ReadAsStringAsync(ct);
            Assert.Contains("client_id=fixture-employee-role-issuer",tokenBody);
            Assert.Contains("client_secret=fixture-isolated-role-credential",tokenBody);
            Assert.DoesNotContain("client_id=fixture-admin",tokenBody);
            TokenRequests++;
            return Json(new{access_token="fixture-token"});
        }
        Assert.Equal("Bearer",req.Headers.Authorization?.Scheme);Assert.Equal("fixture-token",req.Headers.Authorization?.Parameter);
        const string prefix="/admin/realms/fixture/";
        Assert.StartsWith(prefix,path);
        var target=prefix+"users/"+subject.ToString("D");
        var roleMap=target+"/role-mappings/clients/"+ClientId.ToString("D");
        if(req.Method==HttpMethod.Get){
            if(path==target)return Json(new{id=subject.ToString("D"),username,enabled=true,requiredActions=Array.Empty<string>()});
            if(path==target+"/groups")return Json(Array.Empty<object>());
            if(path==prefix+"clients/"+ClientId.ToString("D"))return DenyRead?new(HttpStatusCode.Forbidden):Json(new{id=ClientId.ToString("D"),clientId="charkhoone-api"});
            if(path==prefix+"clients/"+ClientId.ToString("D")+"/roles/"+roleName)return Json(EmployeeRole);
            if(path==target+"/role-mappings/realm/composite")return Json(new[]{BaselineRole});
            if(path==target+"/role-mappings")return Json(new{realmMappings=new[]{BaselineRole},clientMappings=Assigned?new Dictionary<string,object>{{"charkhoone-api",new{mappings=new[]{EmployeeRole}}}}:new Dictionary<string,object>()});
            if(path==roleMap+"/composite")return Json(ForeignRole?new[]{new{id=Guid.NewGuid().ToString("D"),name="brokerage-staff-manager",clientRole=true,composite=false,containerId=ClientId.ToString("D")}}:Assigned?new[]{EmployeeRole}:Array.Empty<object>());
        }
        if(req.Method==HttpMethod.Post&&path==roleMap){
            var payload=await req.Content!.ReadAsStringAsync(ct);
            using var doc=JsonDocument.Parse(payload);
            var role=Assert.Single(doc.RootElement.EnumerateArray().ToArray());
            Assert.Equal(RoleId.ToString("D"),role.GetProperty("id").GetString());Assert.Equal(roleName,role.GetProperty("name").GetString());
            Assert.Equal(ClientId.ToString("D"),role.GetProperty("containerId").GetString());Assert.True(role.GetProperty("clientRole").GetBoolean());Assert.False(role.GetProperty("composite").GetBoolean());
            Writes++;if(ConfirmAssignment)Assigned=true;
            return new(HttpStatusCode.NoContent);
        }
        throw new InvalidOperationException("Unexpected fixture request: "+req.Method+" "+path);
    }
}
