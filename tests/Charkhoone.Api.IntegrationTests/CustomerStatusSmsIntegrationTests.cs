using System.Net;
using System.Text.Json;
using Charkhoone.Api.Identity;
using Charkhoone.Domain.Contracts;
using Charkhoone.Domain.Payments;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public sealed class CustomerStatusSmsIntegrationTests
{
    [Fact]
    public async Task TransactionalTriggerUsesExactRolesAndClaimCannotBeRetried()
    {
        await using var isolated = new IsolatedQueueDatabase(Environment.GetEnvironmentVariable("CHARKHOONE_INTEGRATION_POSTGRES") ??
            "Host=localhost;Port=5432;Database=charkhoone_integration;Username=postgres;Password=postgres");
        await isolated.Factory.MigrateAsync();
        var owner=Guid.NewGuid();var tenant=Guid.NewGuid();var foreign=Guid.NewGuid();var contract=Guid.NewGuid();
        var obligation=Guid.NewGuid();var ownerPayment=Guid.NewGuid();var tenantPayment=Guid.NewGuid();
        var now=DateTimeOffset.UtcNow;
        await using var scope=isolated.Factory.Services.CreateAsyncScope();
        var db=scope.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
        db.Users.AddRange(new UserRow{Id=owner,OidcSubject="fixture-owner",CreatedAtUtc=now},new UserRow{Id=tenant,OidcSubject="fixture-tenant",CreatedAtUtc=now},new UserRow{Id=foreign,OidcSubject="fixture-foreign",CreatedAtUtc=now});
        var lease=new LeaseContractRow{Id=contract,OwnerUserId=owner,TenantUserId=tenant,PropertyId=Guid.NewGuid(),Status=LeaseContractStatus.Active,CreatedAtUtc=now,UpdatedAtUtc=now};
        db.LeaseContracts.Add(lease);
        db.MonthlyObligations.Add(new MonthlyObligationRow{Id=obligation,ContractId=contract,ContractMonthNumber=1,DueAtUtc=now.AddDays(1),Status=MonthlyObligationStatus.Open,CreatedAtUtc=now,UpdatedAtUtc=now});
        var income=new PaymentInstructionRow{Id=ownerPayment,ObligationId=obligation,DueAtUtc=now.AddDays(1),BeneficiaryId="fixture-owner",AmountRial=1000,IdempotencyKey="sms-fixture-owner",Status=PaymentInstructionStatus.Created,CreatedAtUtc=now,UpdatedAtUtc=now};
        var expense=new PaymentInstructionRow{Id=tenantPayment,ObligationId=obligation,DueAtUtc=now.AddDays(1),BeneficiaryId="fixture-bank",AmountRial=1000,IdempotencyKey="sms-fixture-tenant",Status=PaymentInstructionStatus.Created,CreatedAtUtc=now,UpdatedAtUtc=now};
        db.PaymentInstructions.AddRange(income,expense);
        db.MonthlyObligationComponents.AddRange(new MonthlyObligationComponentRow{PaymentInstructionId=ownerPayment,MonthlyObligationId=obligation,Kind=MonthlyObligationComponentKind.OwnerPayment},new MonthlyObligationComponentRow{PaymentInstructionId=tenantPayment,MonthlyObligationId=obligation,Kind=MonthlyObligationComponentKind.BankInterest});
        await db.SaveChangesAsync();
        var source=scope.ServiceProvider.GetRequiredService<NpgsqlDataSource>();
        Assert.Null(await CustomerStatusSmsDispatcher.ClaimAsync(source,now.AddMinutes(-1),default)); // no insert notifications
        await using(var tx=await db.Database.BeginTransactionAsync()){
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE lease_contracts SET \"Status\"='CancellationPending' WHERE \"Id\"={contract}");
            await tx.RollbackAsync();
        }
        Assert.Null(await CustomerStatusSmsDispatcher.ClaimAsync(source,now.AddMinutes(-1),default)); // rollback suppresses send
        lease.Status=LeaseContractStatus.SettlementPending;income.Status=PaymentInstructionStatus.Pending;expense.Status=PaymentInstructionStatus.Pending;
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE payment_instructions SET \"Status\"=\"Status\" WHERE \"Id\"={ownerPayment}"); // no-op
        Assert.Null(await CustomerStatusSmsDispatcher.ClaimAsync(source,now.AddDays(1),default)); // never send backlog before enable time
        var first=await Task.WhenAll(Enumerable.Range(0,4).Select(_=>CustomerStatusSmsDispatcher.ClaimAsync(source,now.AddMinutes(-1),default)));
        Assert.All(first,x=>Assert.NotNull(x));var notices=first.Select(x=>x!).ToArray();
        Assert.Equal(4,notices.Select(x=>x.Id).Distinct().Count());
        Assert.Equal(2,notices.Count(x=>x.Kind=="Contract"));
        Assert.Contains(notices,x=>x.Kind=="Contract"&&x.User==owner&&x.Role=="Owner");
        Assert.Contains(notices,x=>x.Kind=="Contract"&&x.User==tenant&&x.Role=="Tenant");
        Assert.Contains(notices,x=>x.Source==ownerPayment&&x.User==owner&&x.Role=="Owner");
        Assert.Contains(notices,x=>x.Source==tenantPayment&&x.User==tenant&&x.Role=="Tenant");
        Assert.DoesNotContain(notices,x=>x.User==foreign);
        foreach(var n in notices) Assert.True(await CustomerStatusSmsDispatcher.StillRelevantAsync(source,n,default));
        var ownerNotice=notices.Single(x=>x.Source==ownerPayment);
        Assert.False(await CustomerStatusSmsDispatcher.StillRelevantAsync(source,ownerNotice with {User=foreign},default));
        Assert.False(await CustomerStatusSmsDispatcher.StillRelevantAsync(source,ownerNotice with {Subject="fixture-foreign"},default));
        Assert.False(await CustomerStatusSmsDispatcher.StillRelevantAsync(source,ownerNotice with {Role="Tenant"},default));
        await CustomerStatusSmsDispatcher.FinishAsync(source,ownerNotice.Id,"Unconfirmed",null,default);
        Assert.Null(await CustomerStatusSmsDispatcher.ClaimAsync(source,now.AddMinutes(-1),default)); // accepted/ambiguous/crash claims never requeued

        // The finance read path intentionally flags any exact Unknown provider evidence,
        // even if an instruction's local status is Succeeded. SMS must not say successful.
        income.Status=PaymentInstructionStatus.Succeeded;expense.Status=PaymentInstructionStatus.Succeeded;
        db.ExternalTransactions.Add(new ExternalTransactionRow{Id=Guid.NewGuid(),Provider="fixture",OperationType="payment",AggregateType="PaymentInstruction",AggregateId=ownerPayment,Status=ExternalTransactionStatus.Unknown,AmountRial=1000,IdempotencyKey="sms-fixture-external-unknown",CreatedAtUtc=now,UpdatedAtUtc=now});
        await db.SaveChangesAsync();
        var ownerSuccess=await CustomerStatusSmsDispatcher.ClaimAsync(source,now.AddMinutes(-1),default);
        var tenantSuccess=await CustomerStatusSmsDispatcher.ClaimAsync(source,now.AddMinutes(-1),default);
        var successes=new[]{ownerSuccess!,tenantSuccess!};Assert.All(successes,x=>Assert.NotNull(x));
        Assert.False(await CustomerStatusSmsDispatcher.StillRelevantAsync(source,successes.Single(x=>x.Source==ownerPayment),default));
        Assert.True(await CustomerStatusSmsDispatcher.StillRelevantAsync(source,successes.Single(x=>x.Source==tenantPayment),default)); // not another payment's evidence
        income.Status=PaymentInstructionStatus.Reversed;await db.SaveChangesAsync();
        Assert.Equal(1,await CustomerStatusSmsDispatcher.ExpirePendingAsync(source,now.AddDays(1),default));
        Assert.Null(await CustomerStatusSmsDispatcher.ClaimAsync(source,now.AddMinutes(-1),default)); // skipped stale records cannot be sent even after a config rollback

    }

    [Fact]
    public async Task SeparateTemplateAndTransportFailClosed()
    {
        var values=new Dictionary<string,string?>{["CustomerStatusSms:ApiKey"]="fixture-key",["CustomerStatusSms:TemplateId"]="1234",["CustomerStatusSms:FromUtc"]="2026-12-24T18:00:00Z",["IdentityMessaging:SmsIr:TemplateId"]="5678"};
        IConfiguration config=new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        Assert.True(CustomerStatusSmsDispatcher.TryConfiguration(config,out var template,out _));
        config["CustomerStatusSms:TemplateId"]="5678";
        Assert.False(CustomerStatusSmsDispatcher.TryConfiguration(config,out _,out _));
        using var handler=new FixtureHandler();
        using var transport=new CustomerStatusSmsTransport(new HttpClient(handler),"fixture-key",template);
        Assert.Null(await transport.SendAsync("invalid","دریافت","موفق",default));
        Assert.Equal(0,handler.Calls);
        Assert.Equal(91L,await transport.SendAsync("09111111111","دریافت","موفق",default));
        Assert.Equal(1,handler.Calls);
        handler.Body="{\"status\":1,\"data\":{}}";
        Assert.Null(await transport.SendAsync("09111111111","دریافت","موفق",default));
        Assert.Equal(2,handler.Calls);
    }

    private sealed class FixtureHandler:HttpMessageHandler
    {
        public int Calls {get;private set;}
        public string Body {get;set;}="{\"status\":1,\"data\":{\"messageId\":91}}";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Calls++;Assert.Equal("https://api.sms.ir/v1/send/verify",request.RequestUri!.AbsoluteUri);
            using var json=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            Assert.Equal(1234,json.RootElement.GetProperty("templateId").GetInt32());
            var parameters=json.RootElement.GetProperty("parameters").EnumerateArray().ToArray();
            Assert.Equal(new[]{"TYPE","STATUS"},parameters.Select(x=>x.GetProperty("name").GetString()).ToArray());
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(Body)};
        }
    }
}
