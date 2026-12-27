using System.Collections.Concurrent;
using System.Security.Cryptography;
using Charkhoone.Application.Payments;
using Charkhoone.Infrastructure.Payments;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public sealed class VerifiedProviderPaymentAccountBindingIntegrationTests(CharkhooneApiFactory factory):IClassFixture<CharkhooneApiFactory>
{
    [Fact]
    public async Task Verified_accounts_are_exact_private_expiring_revocable_and_never_exchange_party_or_capability()
    {
        await using var isolated=new IsolatedQueueDatabase(factory.ConnectionString);
        await isolated.Factory.MigrateAsync();
        var dbFactory=new TestDbFactory(isolated.Factory.ConnectionString);
        var clock=new TestClock(DateTimeOffset.UtcNow);
        var initial=clock.UtcNow;var key=Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{
            [EfVerifiedPaymentAccountBindings.KeySetting]=key
        }).Build(); // explicitly off by default
        var auth=new FixtureAuthority();
        var provider=new FixtureProvider(clock);
        var service=new EfVerifiedPaymentAccountBindings(dbFactory,auth,provider,config,clock);

        ProviderAccountEnrollment Enrollment(PaymentPartyKind kind,Guid partyId,ProviderPaymentAccountUse use,string alias)=>
            new(Guid.NewGuid(),Guid.NewGuid(),kind,partyId,provider.Provider,use,alias,
                "fixture-query:"+Guid.NewGuid().ToString("N"),initial.AddMinutes(-5),initial.AddHours(1));
        var source=Enrollment(PaymentPartyKind.Tenant,Guid.NewGuid(),ProviderPaymentAccountUse.CollectionPayer,"opaque-tenant-account-"+Guid.NewGuid().ToString("N"));
        var dest=Enrollment(PaymentPartyKind.CharKhooneRevenue,Guid.NewGuid(),ProviderPaymentAccountUse.CollectionMerchant,"opaque-revenue-account-"+Guid.NewGuid().ToString("N"));
        auth.Enrollments[source.BindingId]=source;
        Assert.Equal(ProviderAccountBindingOutcome.Blocked,await service.VerifyAsync(source.BindingId));
        Assert.Equal(0,provider.QueryCount);
        config[EfVerifiedPaymentAccountBindings.EnabledSetting]="true";
        Assert.Equal(ProviderAccountBindingOutcome.Blocked,await service.VerifyAsync(Guid.NewGuid()));
        provider.Authenticated=false;
        Assert.Equal(ProviderAccountBindingOutcome.Blocked,await service.VerifyAsync(source.BindingId));
        provider.Authenticated=true;
        Assert.Equal(0,provider.QueryCount);

        var wrongUse=Enrollment(PaymentPartyKind.Owner,Guid.NewGuid(),ProviderPaymentAccountUse.TransferDebit,"opaque-owner-account-"+Guid.NewGuid().ToString("N"));
        auth.Enrollments[wrongUse.BindingId]=wrongUse;
        Assert.Equal(ProviderAccountBindingOutcome.Blocked,await service.VerifyAsync(wrongUse.BindingId));
        var rawAccount=Enrollment(PaymentPartyKind.Tenant,Guid.NewGuid(),ProviderPaymentAccountUse.CollectionPayer,"IR000000000000000000000000");
        auth.Enrollments[rawAccount.BindingId]=rawAccount;
        Assert.Equal(ProviderAccountBindingOutcome.Blocked,await service.VerifyAsync(rawAccount.BindingId));
        Assert.Equal(0,provider.QueryCount);

        foreach(var mutate in new Func<ProviderAccountVerificationProof,ProviderAccountVerificationProof>[]{
            p=>p with {OwnershipVerified=false},
            p=>p with {PartyId=Guid.NewGuid()},
            p=>p with {Use=ProviderPaymentAccountUse.TransferDebit},
            p=>p with {AccountAlias="opaque-other-account"},
            p=>p with {AuthorizationId=Guid.NewGuid()},
            p=>p with {VerificationQueryReference="opaque-other-query"},
            p=>p with {EvidenceExpiresAtUtc=initial},
            p=>p with {VerifiedAtUtc=initial.AddMinutes(-6)},
            p=>p with {Provider="unrelated-fixture"}
        }){
            provider.Mutate=(_,p)=>mutate(p);
            Assert.Equal(ProviderAccountBindingOutcome.Indeterminate,await service.VerifyAsync(source.BindingId));
        }
        await using(var db=await dbFactory.CreateDbContextAsync()){
            Assert.Equal(0,await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM public.provider_payment_accounts""").SingleAsync());
            Assert.Equal(0,await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM public.provider_payment_account_registry_key""").SingleAsync());
        }

        // If authorization changes after the provider query, no row is committed.
        provider.Mutate=(e,p)=>{auth.Enrollments[e.BindingId]=e with {AuthorizationId=Guid.NewGuid()};return p;};
        Assert.Equal(ProviderAccountBindingOutcome.Blocked,await service.VerifyAsync(source.BindingId));
        auth.Enrollments[source.BindingId]=source;
        provider.Mutate=null;

        // Multiple independent connections may query the same existing evidence
        // read-only; only one account+binding can be committed.
        var results=await Task.WhenAll(Enumerable.Range(0,5).Select(_=>
            new EfVerifiedPaymentAccountBindings(dbFactory,auth,provider,config,clock).VerifyAsync(source.BindingId)));
        Assert.Single(results,x=>x==ProviderAccountBindingOutcome.Verified);
        Assert.Equal(4,results.Count(x=>x==ProviderAccountBindingOutcome.Existing));
        var calls=provider.QueryCount;
        Assert.Equal(ProviderAccountBindingOutcome.Existing,await service.VerifyAsync(source.BindingId));
        Assert.Equal(calls,provider.QueryCount);
        auth.Enrollments[dest.BindingId]=dest;
        Assert.Equal(ProviderAccountBindingOutcome.Verified,await service.VerifyAsync(dest.BindingId));

        await using(var db=await dbFactory.CreateDbContextAsync()){
            Assert.Equal(2,await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM public.provider_payment_accounts""").SingleAsync());
            Assert.Equal(2,await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM public.provider_payment_account_bindings""").SingleAsync());
            var raw=await db.Database.SqlQuery<string>($"""
                SELECT (row_to_json(a)::text||row_to_json(b)::text) AS "Value"
                FROM public.provider_payment_accounts a JOIN public.provider_payment_account_bindings b ON b."AccountId"=a."Id"
                WHERE b."Id"={source.BindingId}
                """).SingleAsync();
            Assert.DoesNotContain(source.AccountAlias,raw);
            Assert.DoesNotContain(source.VerificationQueryReference,raw);
            Assert.DoesNotContain(FixtureProvider.ProofReference(source),raw);
            Assert.Equal(1,await db.Database.SqlQuery<int>($"""
                SELECT count(*)::int AS "Value" FROM public.provider_payment_account_bindings b
                JOIN public.provider_payment_accounts a ON a."Id"=b."AccountId" WHERE b."Id"={source.BindingId}
                AND octet_length(a."AccountDigest")=32 AND octet_length(b."ProviderQueryDigest")=32 AND octet_length(b."ProviderProofDigest")=32
                AND b."ExpiresAtUtc"={source.AuthorizationExpiresAtUtc}
                """).SingleAsync());
        }

        var payment=new ApprovedPaymentIntent(Guid.NewGuid(),Guid.NewGuid(),null,ApprovedPaymentPurpose.MembershipFee,
            new(source.PartyKind,source.PartyId,source.BindingId),new(dest.PartyKind,dest.PartyId,dest.BindingId),
            25000000m,"IRR",provider.Provider,ProviderPaymentMode.GatewayCollection);
        async Task<bool> Current(ApprovedPaymentIntent i){
            await using var db=await dbFactory.CreateDbContextAsync();
            await using var tx=await db.Database.BeginTransactionAsync();
            return await EfVerifiedPaymentAccountBindings.HasCurrentBindingsForIntentAsync(db,config,i,clock.UtcNow,default);
        }
        await using(var db=await dbFactory.CreateDbContextAsync())
            Assert.False(await EfVerifiedPaymentAccountBindings.HasCurrentBindingsForIntentAsync(db,config,payment,clock.UtcNow,default));
        Assert.True(await Current(payment));
        Assert.False(await Current(payment with{Source=payment.Source with{PartyId=Guid.NewGuid()}}));
        Assert.False(await Current(payment with{Destination=payment.Destination with{VerifiedAccountBindingId=source.BindingId}}));
        Assert.False(await Current(payment with{Provider="other-provider"}));
        Assert.False(await Current(payment with{Purpose=ApprovedPaymentPurpose.TenantMonthly,ContractId=Guid.NewGuid()}));

        // A provider account is not interchangeable between different legal
        // entities or between platform revenue and settlement, even if a party
        // id is the same. Different uses of the same legal account need their
        // own provider verification/approval.
        var conflicting=Enrollment(PaymentPartyKind.CharKhooneSettlement,dest.PartyId,ProviderPaymentAccountUse.CollectionMerchant,dest.AccountAlias);
        auth.Enrollments[conflicting.BindingId]=conflicting;
        Assert.Equal(ProviderAccountBindingOutcome.Blocked,await service.VerifyAsync(conflicting.BindingId));
        var settlement=Enrollment(PaymentPartyKind.CharKhooneSettlement,dest.PartyId,ProviderPaymentAccountUse.CollectionMerchant,"opaque-settlement-account-"+Guid.NewGuid().ToString("N"));
        auth.Enrollments[settlement.BindingId]=settlement;
        Assert.Equal(ProviderAccountBindingOutcome.Verified,await service.VerifyAsync(settlement.BindingId));
        var transfer=Enrollment(settlement.PartyKind,settlement.PartyId,ProviderPaymentAccountUse.TransferDebit,settlement.AccountAlias);
        auth.Enrollments[transfer.BindingId]=transfer;
        Assert.Equal(ProviderAccountBindingOutcome.Verified,await service.VerifyAsync(transfer.BindingId));
        var another=Enrollment(PaymentPartyKind.Tenant,Guid.NewGuid(),ProviderPaymentAccountUse.CollectionPayer,"opaque-another-account-"+Guid.NewGuid().ToString("N"));
        auth.Enrollments[another.BindingId]=another;
        provider.Mutate=(_,p)=>p with{EvidenceReference=FixtureProvider.ProofReference(source)};
        Assert.Equal(ProviderAccountBindingOutcome.Blocked,await service.VerifyAsync(another.BindingId));
        provider.Mutate=null;
        await using(var db=await dbFactory.CreateDbContextAsync()){
            Assert.Equal(3,await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM public.provider_payment_accounts""").SingleAsync());
            Assert.Equal(4,await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM public.provider_payment_account_bindings""").SingleAsync());
        }

        // The key cannot be silently changed to re-claim an existing account.
        config[EfVerifiedPaymentAccountBindings.KeySetting]=Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        Assert.False(await Current(payment));
        Assert.Equal(ProviderAccountBindingOutcome.Blocked,await service.VerifyAsync(another.BindingId));
        config[EfVerifiedPaymentAccountBindings.KeySetting]=key;
        Assert.True(await Current(payment));

        // A broad test DB role cannot alter account owner, verification expiry,
        // key identity or delete a binding. Only exact authorized revocation
        // may write its two terminal fields.
        await using(var db=await dbFactory.CreateDbContextAsync()){
            var ownerEdit=await Assert.ThrowsAsync<PostgresException>(()=>db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE public.provider_payment_accounts SET "PartyId"={Guid.NewGuid()}
                  WHERE "Id"=(SELECT "AccountId" FROM public.provider_payment_account_bindings WHERE "Id"={source.BindingId})
                """));
            Assert.Equal("23514",ownerEdit.SqlState);
            var expiryEdit=await Assert.ThrowsAsync<PostgresException>(()=>db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE public.provider_payment_account_bindings SET "ExpiresAtUtc"={initial.AddDays(1)} WHERE "Id"={source.BindingId}
                """));
            Assert.Equal("23514",expiryEdit.SqlState);
            var deleted=await Assert.ThrowsAsync<PostgresException>(()=>db.Database.ExecuteSqlInterpolatedAsync($"""
                DELETE FROM public.provider_payment_account_bindings WHERE "Id"={source.BindingId}
                """));
            Assert.Equal("23514",deleted.SqlState);
            var keyEdit=await Assert.ThrowsAsync<PostgresException>(()=>db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE public.provider_payment_account_registry_key SET "Fingerprint"={RandomNumberGenerator.GetBytes(32)}
                """));
            Assert.Equal("23514",keyEdit.SqlState);
        }

        Assert.False(await service.RevokeAsync(dest.BindingId)); // missing authority
        var decision=new ProviderAccountRevocation(dest.BindingId,Guid.NewGuid(),Guid.NewGuid(),dest.PartyKind,dest.Provider);
        auth.Revocations[dest.BindingId]=decision;
        Assert.False(await service.RevokeAsync(dest.BindingId)); // wrong party
        decision=decision with{PartyId=dest.PartyId};auth.Revocations[dest.BindingId]=decision;
        Assert.True(await service.RevokeAsync(dest.BindingId));
        Assert.True(await service.RevokeAsync(dest.BindingId));
        auth.Revocations[dest.BindingId]=decision with{DecisionId=Guid.NewGuid()};
        Assert.False(await service.RevokeAsync(dest.BindingId));
        Assert.False(await Current(payment));
        Assert.Equal(ProviderAccountBindingOutcome.Blocked,await service.VerifyAsync(dest.BindingId));

        // Expiry and feature disable are independent read barriers. A verified
        // binding is never refreshed based on caller data or reused after expiry.
        var tenantMonthly=payment with{Purpose=ApprovedPaymentPurpose.TenantMonthly,ContractId=Guid.NewGuid(),
            Destination=new(settlement.PartyKind,settlement.PartyId,settlement.BindingId)};
        Assert.True(await Current(tenantMonthly));
        config[EfVerifiedPaymentAccountBindings.EnabledSetting]="false";
        Assert.False(await Current(tenantMonthly));
        config[EfVerifiedPaymentAccountBindings.EnabledSetting]="true";
        clock.UtcNow=initial.AddHours(2);
        Assert.False(await Current(tenantMonthly));
        Assert.Equal(ProviderAccountBindingOutcome.Blocked,await service.VerifyAsync(source.BindingId));
    }

    private sealed class TestDbFactory(string connection):IDbContextFactory<CharkhooneDbContext>
    {
        public CharkhooneDbContext CreateDbContext()=>new(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(connection).Options);
        public Task<CharkhooneDbContext> CreateDbContextAsync(CancellationToken cancellationToken=default)=>Task.FromResult(CreateDbContext());
    }

    private sealed class TestClock(DateTimeOffset initial):TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; }=initial;
        public override DateTimeOffset GetUtcNow()=>UtcNow;
    }

    private sealed class FixtureAuthority:IEfProviderPaymentAccountAuthority
    {
        public ConcurrentDictionary<Guid,ProviderAccountEnrollment> Enrollments { get; }=new();
        public ConcurrentDictionary<Guid,ProviderAccountRevocation> Revocations { get; }=new();
        public Task<ProviderAccountEnrollment?> ReadAuthorizedEnrollmentAsync(CharkhooneDbContext db,Guid bindingId,CancellationToken ct){
            Assert.NotNull(db.Database.CurrentTransaction);
            return Task.FromResult(Enrollments.TryGetValue(bindingId,out var e)?e:null);
        }
        public Task<ProviderAccountRevocation?> ReadAuthorizedRevocationAsync(CharkhooneDbContext db,Guid bindingId,CancellationToken ct){
            Assert.NotNull(db.Database.CurrentTransaction);
            return Task.FromResult(Revocations.TryGetValue(bindingId,out var e)?e:null);
        }
    }

    // Explicit test-only authenticated-evidence simulation. Not wired in DI,
    // never contacts a real provider, and cannot authorize a transfer.
    private sealed class FixtureProvider(TestClock clock):IProviderAccountVerificationAdapter
    {
        public string Provider=>"fixture-provider";
        public bool Authenticated { get; set; }=true;
        public bool GuaranteesAuthenticatedReadOnlyQuery=>Authenticated;
        public Func<ProviderAccountEnrollment,ProviderAccountVerificationProof,ProviderAccountVerificationProof>? Mutate { get; set; }
        private int queries;
        public int QueryCount=>Volatile.Read(ref queries);
        public static string ProofReference(ProviderAccountEnrollment e)=>"fixture-proof:"+e.BindingId.ToString("N");
        public Task<ProviderAccountVerificationProof> QueryVerifiedAsync(ProviderAccountEnrollment e,CancellationToken ct){
            Interlocked.Increment(ref queries);
            var p=new ProviderAccountVerificationProof(true,true,e.BindingId,e.AuthorizationId,e.PartyKind,e.PartyId,e.Provider,e.Use,
                e.AccountAlias,e.VerificationQueryReference,ProofReference(e),clock.UtcNow.AddMinutes(-1),clock.UtcNow.AddHours(2));
            return Task.FromResult(Mutate?.Invoke(e,p)??p);
        }
    }
}
