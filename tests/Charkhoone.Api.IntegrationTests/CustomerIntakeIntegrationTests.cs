using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Charkhoone.Infrastructure.CreditApplications;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
namespace Charkhoone.Api.IntegrationTests;
public sealed class CustomerIntakeIntegrationTests(CharkhooneApiFactory factory):IClassFixture<CharkhooneApiFactory>,IAsyncLifetime
{
    private const string Path="/api/v1/customer/contract-intake";
    public Task InitializeAsync()=>factory.MigrateAsync();
    public Task DisposeAsync()=>Task.CompletedTask;
    [Fact]
    public async Task ConfirmedSummaryIsEncryptedOwnedAndDraftDoesNotSubmit()
    {
        var key=new byte[32];key[0]=23;
        using var configured=factory.WithWebHostBuilder(b=>b.UseSetting("CustomerProfile:NationalIdEncryptionKey",Convert.ToBase64String(key)));
        using var anon=configured.CreateClient();Assert.Equal(HttpStatusCode.Unauthorized,(await anon.GetAsync(Path)).StatusCode);
        using var owner=configured.CreateClient();owner.DefaultRequestHeaders.Add("X-Test-Subject","intake-"+Guid.NewGuid().ToString("N"));
        using var other=configured.CreateClient();other.DefaultRequestHeaders.Add("X-Test-Subject","intake-other-"+Guid.NewGuid().ToString("N"));
        foreach(var c in new[]{owner,other})Assert.Equal(HttpStatusCode.NoContent,(await c.PostAsync("/api/v1/mobile/account/activate",null)).StatusCode);
        var fields=new Dictionary<string,CustomerIntakeSummary.Field>{
            ["trackingCode"]=new("0000123456789",1),["owner"]=new("fixture-owner",1),["tenant"]=new("fixture-tenant",1),
            ["start"]=new("1405/10/01",1),["end"]=new("1406/10/01",1),["depositRial"]=new("5000000000",2),["rentRial"]=new("100000000",2)};
        Assert.Equal(HttpStatusCode.BadRequest,(await owner.PostAsJsonAsync(Path,new {role="Tenant",confirm=false,fields})).StatusCode);
        var response=await owner.PostAsJsonAsync(Path,new {role="Tenant",confirm=true,fields});
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        var result=await response.Content.ReadFromJsonAsync<JsonElement>();var item=result.GetProperty("intake");var app=item.GetProperty("applicationId").GetGuid();var rev=item.GetProperty("revision").GetGuid();
        Assert.Equal("Draft",item.GetProperty("status").GetString());Assert.True(response.Headers.CacheControl?.NoStore);
        var replay=await owner.PostAsJsonAsync(Path,new {role="Tenant",confirm=true,fields});Assert.Equal(rev,(await replay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("intake").GetProperty("revision").GetGuid());
        Assert.Equal(JsonValueKind.Null,(await other.GetFromJsonAsync<JsonElement>(Path)).GetProperty("intake").ValueKind);
        Assert.Equal(HttpStatusCode.NotFound,(await other.PostAsJsonAsync($"{Path}/{app}/next",new {revision=rev,confirmIdentity=true})).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await owner.PostAsJsonAsync($"{Path}/{app}/next",new {revision=Guid.NewGuid(),confirmIdentity=true})).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await owner.PostAsJsonAsync($"{Path}/{app}/next",new {revision=rev,confirmIdentity=false})).StatusCode);
        await using var scope=configured.Services.CreateAsyncScope();var db=scope.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
        var stored=await CustomerIntakeSummary.ReadAsync(db,app,default);Assert.NotNull(stored);
        Assert.DoesNotContain("fixture-owner",Encoding.UTF8.GetString(stored.Ciphertext));
        Assert.Equal(fields["owner"],CustomerIntakeSummary.Decrypt(stored,key)!["owner"]);
        Assert.Null(CustomerIntakeSummary.Decrypt(stored,new byte[32]));
        Assert.Equal("Draft",(await db.CreditApplications.AsNoTracking().SingleAsync(x=>x.Id==app)).Status.ToString());
    }
}
