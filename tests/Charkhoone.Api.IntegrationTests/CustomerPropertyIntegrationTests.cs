using System.Net;
using System.Text.Json;
using Charkhoone.Domain.Contracts;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public sealed class CustomerPropertyIntegrationTests(CharkhooneApiFactory factory) :
    IClassFixture<CharkhooneApiFactory>, IAsyncLifetime
{
    public Task InitializeAsync() => factory.MigrateAsync();
    public Task DisposeAsync() => Task.CompletedTask;
    [Fact]
    public async Task PropertyAssociationsAreDistinctRoleScopedAndPaginated()
    {
        var user=Guid.NewGuid();var other=Guid.NewGuid();var third=Guid.NewGuid();
        var a=Guid.NewGuid();var b=Guid.NewGuid();var foreign=Guid.NewGuid();
        var latest=Guid.NewGuid();var subject=$"property-{user:D}";
        var now=DateTimeOffset.UtcNow;
        await using (var scope=factory.Services.CreateAsyncScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
            db.Users.AddRange(new UserRow{Id=user,OidcSubject=subject,CreatedAtUtc=now},
                new UserRow{Id=other,OidcSubject=$"property-{other:D}",CreatedAtUtc=now},
                new UserRow{Id=third,OidcSubject=$"property-{third:D}",CreatedAtUtc=now});
            db.LeaseContracts.AddRange(
                new LeaseContractRow{Id=Guid.NewGuid(),PropertyId=a,TenantUserId=user,OwnerUserId=other,Status=LeaseContractStatus.Cancelled,CreatedAtUtc=now.AddDays(-4),UpdatedAtUtc=now.AddDays(-3)},
                new LeaseContractRow{Id=latest,PropertyId=a,TenantUserId=other,OwnerUserId=user,Status=LeaseContractStatus.Active,CreatedAtUtc=now.AddDays(-2),UpdatedAtUtc=now},
                new LeaseContractRow{Id=Guid.NewGuid(),PropertyId=b,TenantUserId=user,OwnerUserId=other,Status=LeaseContractStatus.Draft,CreatedAtUtc=now.AddDays(-2),UpdatedAtUtc=now.AddDays(-1)},
                // An unrelated more recent contract on a shared property must NOT determine the user's result.
                new LeaseContractRow{Id=Guid.NewGuid(),PropertyId=a,TenantUserId=third,OwnerUserId=other,Status=LeaseContractStatus.Settled,CreatedAtUtc=now,UpdatedAtUtc=now.AddDays(1)},
                new LeaseContractRow{Id=Guid.NewGuid(),PropertyId=foreign,TenantUserId=third,OwnerUserId=other,Status=LeaseContractStatus.Active,CreatedAtUtc=now,UpdatedAtUtc=now});
            await db.SaveChangesAsync();
        }
        using var anonymous=factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized,(await anonymous.GetAsync("/api/v1/customer/properties")).StatusCode);
        using var client=factory.CreateAuthenticatedClient(subject);
        using var first=JsonDocument.Parse(await client.GetStringAsync("/api/v1/customer/properties?pageSize=1"));
        Assert.True(first.RootElement.GetProperty("hasMore").GetBoolean());
        var item=first.RootElement.GetProperty("items")[0];
        Assert.Equal(a,item.GetProperty("propertyId").GetGuid());
        Assert.Equal(latest,item.GetProperty("contractId").GetGuid());
        Assert.Equal("Owner",item.GetProperty("role").GetString());
        using var second=JsonDocument.Parse(await client.GetStringAsync("/api/v1/customer/properties?page=2&pageSize=1"));
        Assert.False(second.RootElement.GetProperty("hasMore").GetBoolean());
        Assert.Equal(b,second.RootElement.GetProperty("items")[0].GetProperty("propertyId").GetGuid());
        Assert.Equal(HttpStatusCode.BadRequest,(await client.GetAsync("/api/v1/customer/properties?pageSize=26")).StatusCode);
        using var unknown=factory.CreateAuthenticatedClient("unknown-"+Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Forbidden,(await unknown.GetAsync("/api/v1/customer/properties")).StatusCode);
    }
}
