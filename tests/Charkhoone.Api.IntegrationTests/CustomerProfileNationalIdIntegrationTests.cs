using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Charkhoone.Api.Identity;
using Charkhoone.Application.IdentityVerification;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public sealed class CustomerProfileNationalIdIntegrationTests(CharkhooneApiFactory factory):IClassFixture<CharkhooneApiFactory>,IAsyncLifetime
{
    private const string Path="/api/v1/mobile/account/national-id";
    private const string SchemaKey="CustomerProfile:NationalIdEncryptionKey";
    private const string FixtureId="1234567891";
    private const string SecondFixtureId="0071234561";
    public Task InitializeAsync()=>factory.MigrateAsync();
    public Task DisposeAsync()=>Task.CompletedTask;

    [Fact]
    public async Task ProfileNationalIdIsEncryptedOwnedMaskedAndNeverTriggersInquiry()
    {
        var subject="declared-id-"+Guid.NewGuid().ToString("N");
        var other="declared-other-"+Guid.NewGuid().ToString("N");
        var exactProof=new FixtureProof();
        var key=new byte[32];key[0]=42;
        using var configured=factory.WithWebHostBuilder(builder=>
        {
            builder.UseSetting(SchemaKey,Convert.ToBase64String(key));
            builder.ConfigureServices(services=>{services.RemoveAll<IPhoneNationalMatchService>();services.AddSingleton<IPhoneNationalMatchService>(exactProof);});
        });
        using var anonymous=configured.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized,(await anonymous.GetAsync(Path)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,(await anonymous.PutAsJsonAsync(Path,new{nationalId=FixtureId})).StatusCode);
        using var owner=configured.CreateClient();owner.DefaultRequestHeaders.Add("X-Test-Subject",subject);
        using var stranger=configured.CreateClient();stranger.DefaultRequestHeaders.Add("X-Test-Subject",other);
        Assert.Equal(HttpStatusCode.NoContent,(await owner.PostAsync("/api/v1/mobile/account/activate",null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await stranger.PostAsync("/api/v1/mobile/account/activate",null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await owner.PutAsJsonAsync(Path,new{nationalId="1111111111"})).StatusCode);
        var save=await owner.PutAsJsonAsync(Path,new{nationalId="۱۲۳۴۵۶۷۸۹۱"});Assert.Equal(HttpStatusCode.OK,save.StatusCode);
        Assert.True(save.Headers.CacheControl?.NoStore);
        var saved=await save.Content.ReadFromJsonAsync<Profile>();Assert.NotNull(saved);Assert.True(saved.Saved);Assert.False(saved.Verified);Assert.Equal("••••••7891",saved.NationalIdMasked);
        Assert.Equal(new Profile(true,"••••••7891",false,true),await owner.GetFromJsonAsync<Profile>(Path));
        Assert.Equal(new Profile(false,null,false,true),await stranger.GetFromJsonAsync<Profile>(Path));
        Assert.DoesNotContain(FixtureId,await (await owner.GetAsync(Path)).Content.ReadAsStringAsync());
        await using var scope=factory.Services.CreateAsyncScope();var db=scope.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
        var ownerId=await db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM users WHERE \"OidcSubject\"={subject}").SingleAsync();
        var strangerId=await db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM users WHERE \"OidcSubject\"={other}").SingleAsync();
        var row=await CustomerProfileNationalId.ReadAsync(db,ownerId,default);Assert.NotNull(row);
        Assert.Equal(39,row.Ciphertext.Length);Assert.Equal(FixtureId,CustomerProfileNationalId.Decrypt(ownerId,row.Ciphertext,key));
        Assert.Null(CustomerProfileNationalId.Decrypt(strangerId,row.Ciphertext,key));
        Assert.Null(await CustomerProfileNationalId.ReadAsync(db,strangerId,default));
        // Only the exact account+verified-phone+national-ID fixture may read true proof.
        exactProof.User=ownerId;
        owner.DefaultRequestHeaders.Add("X-Test-Phone","09120000000");owner.DefaultRequestHeaders.Add("X-Test-Phone-Verified","true");
        Assert.True((await owner.GetFromJsonAsync<Profile>(Path))!.Verified);
        var replacement=await owner.PutAsJsonAsync(Path,new{nationalId=SecondFixtureId});Assert.Equal(HttpStatusCode.OK,replacement.StatusCode);
        Assert.Equal(new Profile(true,"••••••4561",false,true),await owner.GetFromJsonAsync<Profile>(Path));
        // Wrong or absent key cannot read or silently replace durable encrypted data.
        using var wrong=factory.WithWebHostBuilder(b=>b.UseSetting(SchemaKey,Convert.ToBase64String(new byte[32])));
        using var wrongClient=wrong.CreateClient();wrongClient.DefaultRequestHeaders.Add("X-Test-Subject",subject);
        Assert.Equal(HttpStatusCode.ServiceUnavailable,(await wrongClient.GetAsync(Path)).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable,(await wrongClient.PutAsJsonAsync(Path,new{nationalId=FixtureId})).StatusCode);
        Assert.Equal(new Profile(true,"••••••4561",false,true),await owner.GetFromJsonAsync<Profile>(Path));
        Assert.Equal(0,exactProof.NewInquiries);
    }

    [Fact]
    public async Task UnconfiguredKeyFailsClosedWithoutMutation()
    {
        using var disabled=factory.WithWebHostBuilder(b=>b.UseSetting(SchemaKey,""));
        using var client=disabled.CreateClient();client.DefaultRequestHeaders.Add("X-Test-Subject","declared-disabled-"+Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.NoContent,(await client.PostAsync("/api/v1/mobile/account/activate",null)).StatusCode);
        Assert.Equal(new Profile(false,null,false,false),await client.GetFromJsonAsync<Profile>(Path));
        Assert.Equal(HttpStatusCode.ServiceUnavailable,(await client.PutAsJsonAsync(Path,new{nationalId=FixtureId})).StatusCode);
        Assert.Equal(new Profile(false,null,false,false),await client.GetFromJsonAsync<Profile>(Path));
    }

    private sealed record Profile(bool Saved,string? NationalIdMasked,bool Verified,bool CanSave);
    private sealed class FixtureProof:IPhoneNationalMatchService
    {
        public Guid User {get;set;}
        public int NewInquiries {get;private set;}
        public Task<bool> IsVerifiedForPhoneAsync(Guid userId,string verifiedMobile,CancellationToken ct=default)=>Task.FromResult(true);
        public Task<bool> IsVerifiedForPairAsync(Guid userId,string verifiedMobile,string nationalId,CancellationToken ct=default)=>Task.FromResult(User==userId&&verifiedMobile=="09120000000"&&nationalId==FixtureId);
        public Task<PhoneNationalMatchResult> VerifyAsync(Guid userId,string verifiedMobile,string nationalId,DateTimeOffset at,CancellationToken ct=default){NewInquiries++;throw new InvalidOperationException("Profile must not start an inquiry");}
    }
}
