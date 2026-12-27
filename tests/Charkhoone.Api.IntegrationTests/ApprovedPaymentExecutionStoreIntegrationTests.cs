using Charkhoone.Application.Payments;
using Charkhoone.Domain.Payments;
using Charkhoone.Infrastructure.Payments;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public sealed class ApprovedPaymentExecutionStoreIntegrationTests(CharkhooneApiFactory factory):IClassFixture<CharkhooneApiFactory>
{
    [Fact]
    public async Task Durable_reservation_and_atomic_existing_ledger_finalization_are_exact_and_replay_safe()
    {
        await using var isolated=new IsolatedQueueDatabase(factory.ConnectionString);
        await isolated.Factory.MigrateAsync();
        var dbFactory=new TestDbFactory(isolated.Factory.ConnectionString);
        // Synthetic membership route is deliberately fixture-only. The real
        // membership purchase does not provide authorization for this executor.
        var intent=new ApprovedPaymentIntent(Guid.NewGuid(),Guid.NewGuid(),null,ApprovedPaymentPurpose.MembershipFee,
            new(PaymentPartyKind.Tenant,Guid.NewGuid(),Guid.NewGuid()),new(PaymentPartyKind.CharKhooneRevenue,Guid.NewGuid(),Guid.NewGuid()),
            25000000m,"IRR","fixture-provider",ProviderPaymentMode.GatewayCollection);
        var authority=new TestAuthority();
        var finalizer=new TestFinalizer();
        var store=new EfApprovedPaymentExecutionStore(dbFactory,authority,finalizer,TimeProvider.System);
        var modes=new HashSet<ProviderPaymentMode>{ProviderPaymentMode.GatewayCollection};
        var key=ApprovedPaymentRouting.IdempotencyKey(intent.InstructionId);
        PaymentExecutionEvidence Evidence(ProviderExecutionStatus status,string? reference=null)=>new(intent.InstructionId,key,status,intent.Provider,reference);

        Assert.Equal(PaymentExecutionClaimKind.MissingOrUnauthorized,(await store.ClaimAsync(intent.InstructionId,intent.Provider,modes,default)).Kind);
        authority.Intent=intent;
        Assert.Equal(PaymentExecutionClaimKind.MissingOrUnauthorized,(await store.ClaimAsync(intent.InstructionId,"wrong-provider",modes,default)).Kind);
        Assert.Equal(PaymentExecutionClaimKind.MissingOrUnauthorized,(await store.ClaimAsync(intent.InstructionId,intent.Provider,new HashSet<ProviderPaymentMode>{ProviderPaymentMode.AuthorizedTransfer},default)).Kind);
        await using(var db=await dbFactory.CreateDbContextAsync())
            Assert.Equal(0,await db.ExternalTransactions.CountAsync(x=>x.AggregateId==intent.InstructionId));

        // Independent connections/instances simulate concurrent processes. Only
        // one may reserve first submission, all others must query the same key.
        var claims=await Task.WhenAll(Enumerable.Range(0,6).Select(_=>
            new EfApprovedPaymentExecutionStore(dbFactory,authority,finalizer,TimeProvider.System)
                .ClaimAsync(intent.InstructionId,intent.Provider,modes,default)));
        Assert.Single(claims,x=>x.Kind==PaymentExecutionClaimKind.FirstSubmission);
        Assert.Equal(5,claims.Count(x=>x.Kind==PaymentExecutionClaimKind.QueryExisting));
        Assert.All(claims,x=>Assert.Equal(intent,x.Intent));
        var restarted=new EfApprovedPaymentExecutionStore(dbFactory,authority,finalizer,TimeProvider.System);
        Assert.Equal(PaymentExecutionClaimKind.QueryExisting,(await restarted.ClaimAsync(intent.InstructionId,intent.Provider,modes,default)).Kind);
        await using(var db=await dbFactory.CreateDbContextAsync())
        {
            var ext=await db.ExternalTransactions.SingleAsync(x=>x.AggregateId==intent.InstructionId);
            Assert.Equal(key,ext.IdempotencyKey);
            Assert.Equal(ExternalTransactionStatus.Pending,ext.Status);
            Assert.Equal(1,await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM public.approved_payment_execution_claims WHERE "InstructionId"={intent.InstructionId}""").SingleAsync());
        }

        // The DB itself rejects mutation of route evidence, including with a
        // broadly privileged integration fixture role.
        await using(var db=await dbFactory.CreateDbContextAsync()){
            var error=await Assert.ThrowsAsync<PostgresException>(()=>db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE public.approved_payment_execution_claims SET "ApprovalId"={Guid.NewGuid()} WHERE "InstructionId"={intent.InstructionId}"""));
            Assert.Equal("23514",error.SqlState);
        }
        // Changed/revoked approval or account binding never reuses a claim.
        authority.Intent=intent with{Destination=intent.Destination with{VerifiedAccountBindingId=Guid.NewGuid()}};
        Assert.Equal(PaymentExecutionClaimKind.MissingOrUnauthorized,(await restarted.ClaimAsync(intent.InstructionId,intent.Provider,modes,default)).Kind);
        Assert.False(await restarted.RecordAsync(intent,Evidence(ProviderExecutionStatus.Confirmed,"fixture-ref"),default));
        authority.Intent=null;
        Assert.False(await restarted.RecordAsync(intent,Evidence(ProviderExecutionStatus.Confirmed,"fixture-ref"),default));
        authority.Intent=intent;
        Assert.False(await restarted.RecordAsync(intent,Evidence(ProviderExecutionStatus.Confirmed),default));
        Assert.False(await restarted.RecordAsync(intent,Evidence(ProviderExecutionStatus.Confirmed,"fixture-ref") with{IdempotencyKey="different"},default));
        Assert.True(await restarted.RecordAsync(intent,Evidence(ProviderExecutionStatus.Indeterminate),default));
        await using(var db=await dbFactory.CreateDbContextAsync())
            Assert.Equal(ExternalTransactionStatus.Unknown,(await db.ExternalTransactions.SingleAsync(x=>x.AggregateId==intent.InstructionId)).Status);

        // A finalizer can stage a balanced but wrong-sized journal; store must
        // reject and roll back every staged row rather than report success.
        finalizer.WrongAmount=true;
        Assert.False(await restarted.RecordAsync(intent,Evidence(ProviderExecutionStatus.Confirmed,"fixture-ref"),default));
        await using(var db=await dbFactory.CreateDbContextAsync())
        {
            Assert.Equal(ExternalTransactionStatus.Unknown,(await db.ExternalTransactions.SingleAsync(x=>x.AggregateId==intent.InstructionId)).Status);
            Assert.False(await db.JournalEntries.AnyAsync(x=>x.ReferenceId==intent.InstructionId));
            Assert.False(await db.LedgerAccounts.AnyAsync(x=>x.Code.StartsWith("fixture:"+intent.InstructionId.ToString("D"))));
        }

        finalizer.WrongAmount=false;
        var results=await Task.WhenAll(Enumerable.Range(0,4).Select(_=>new EfApprovedPaymentExecutionStore(dbFactory,authority,finalizer,TimeProvider.System)
            .RecordAsync(intent,Evidence(ProviderExecutionStatus.Confirmed,"fixture-ref"),default)));
        Assert.All(results,x=>Assert.True(x));
        Assert.Equal(PaymentExecutionOutcome.Reconciled,(await restarted.ClaimAsync(intent.InstructionId,intent.Provider,modes,default)).TerminalOutcome);
        Assert.False(await restarted.RecordAsync(intent,Evidence(ProviderExecutionStatus.Confirmed,"other-ref"),default));
        Assert.False(await restarted.RecordAsync(intent,Evidence(ProviderExecutionStatus.DefinitiveFailure,"fixture-ref"),default));
        await using(var db=await dbFactory.CreateDbContextAsync())
        {
            var external=await db.ExternalTransactions.SingleAsync(x=>x.AggregateId==intent.InstructionId);
            Assert.Equal(ExternalTransactionStatus.Succeeded,external.Status);
            Assert.Equal("fixture-ref",external.ExternalReference);
            var journal=await db.JournalEntries.SingleAsync(x=>x.ReferenceId==intent.InstructionId);
            Assert.Equal(EfApprovedPaymentExecutionStore.JournalKey(intent.InstructionId),journal.IdempotencyKey);
            var lines=await db.JournalLines.Where(x=>x.JournalEntryId==journal.Id).ToListAsync();
            Assert.Equal(intent.AmountRial,lines.Sum(x=>x.DebitRial));
            Assert.Equal(intent.AmountRial,lines.Sum(x=>x.CreditRial));
            var projection=await db.OutboxMessages.Where(x=>x.Type=="approved-payment.reconciled.v1").ToListAsync();
            Assert.Single(projection);
            Assert.Contains(intent.InstructionId.ToString("D"),projection[0].PayloadJson);
            Assert.DoesNotContain(intent.Source.VerifiedAccountBindingId.ToString("D"),projection[0].PayloadJson);
            Assert.DoesNotContain(intent.Destination.VerifiedAccountBindingId.ToString("D"),projection[0].PayloadJson);
        }

        await using(var db=await dbFactory.CreateDbContextAsync()){
            var error=await Assert.ThrowsAsync<PostgresException>(()=>db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE public.approved_payment_execution_claims SET "FinalizedOutcome"='Failed',"JournalEntryId"=NULL WHERE "InstructionId"={intent.InstructionId}"""));
            Assert.Equal("23514",error.SqlState);
            var deletion=await Assert.ThrowsAsync<PostgresException>(()=>db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM public.approved_payment_execution_claims WHERE "InstructionId"={intent.InstructionId}"""));
            Assert.Equal("23514",deletion.SqlState);
        }
        // Defensive same-aggregate overlap and independently persisted terminal
        // failure. Failure writes no new ledger and is never resubmitted.
        var legacy=intent with{InstructionId=Guid.NewGuid(),ApprovalId=Guid.NewGuid()};
        await using(var db=await dbFactory.CreateDbContextAsync())
        {
            var now=DateTimeOffset.UtcNow;
            db.ExternalTransactions.Add(new ExternalTransactionRow{Id=Guid.NewGuid(),Provider="legacy-fixture",OperationType="legacy",
                AggregateType="PaymentInstruction",AggregateId=legacy.InstructionId,Status=ExternalTransactionStatus.Pending,
                AmountRial=legacy.AmountRial,Currency="IRR",IdempotencyKey="legacy:"+legacy.InstructionId.ToString("D"),CreatedAtUtc=now,UpdatedAtUtc=now});
            await db.SaveChangesAsync();
        }
        authority.Intent=legacy;
        Assert.Equal(PaymentExecutionClaimKind.MissingOrUnauthorized,(await restarted.ClaimAsync(legacy.InstructionId,legacy.Provider,modes,default)).Kind);
        var priorJournal=intent with{InstructionId=Guid.NewGuid(),ApprovalId=Guid.NewGuid()};
        await using(var db=await dbFactory.CreateDbContextAsync()){
            await using var tx=await db.Database.BeginTransactionAsync();
            var staged=await finalizer.FinalizeAsync(db,priorJournal,new(priorJournal.InstructionId,ApprovedPaymentRouting.IdempotencyKey(priorJournal.InstructionId),
                ProviderExecutionStatus.Confirmed,priorJournal.Provider,"fixture-prior-journal"),DateTimeOffset.UtcNow,default);
            Assert.True(staged.Applied);
            await db.SaveChangesAsync();await tx.CommitAsync();
        }
        authority.Intent=priorJournal;
        Assert.Equal(PaymentExecutionClaimKind.MissingOrUnauthorized,(await restarted.ClaimAsync(priorJournal.InstructionId,priorJournal.Provider,modes,default)).Kind);
        var failure=intent with{InstructionId=Guid.NewGuid(),ApprovalId=Guid.NewGuid()};
        authority.Intent=failure;
        Assert.Equal(PaymentExecutionClaimKind.FirstSubmission,(await restarted.ClaimAsync(failure.InstructionId,failure.Provider,modes,default)).Kind);
        Assert.True(await restarted.RecordAsync(failure,new(failure.InstructionId,ApprovedPaymentRouting.IdempotencyKey(failure.InstructionId),
            ProviderExecutionStatus.DefinitiveFailure,failure.Provider,"fixture-failure-ref"),default));
        Assert.Equal(PaymentExecutionOutcome.Failed,(await restarted.ClaimAsync(failure.InstructionId,failure.Provider,modes,default)).TerminalOutcome);
        await using(var db=await dbFactory.CreateDbContextAsync())
        {
            Assert.False(await db.JournalEntries.AnyAsync(x=>x.ReferenceId==failure.InstructionId));
            Assert.Equal(ExternalTransactionStatus.Failed,(await db.ExternalTransactions.SingleAsync(x=>x.AggregateId==failure.InstructionId)).Status);
            Assert.Equal(1,await db.OutboxMessages.CountAsync(x=>x.Type=="approved-payment.failed.v1"));
        }
    }

    private sealed class TestDbFactory(string connection):IDbContextFactory<CharkhooneDbContext>
    {
        public CharkhooneDbContext CreateDbContext()=>new(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(connection).Options);
        public Task<CharkhooneDbContext> CreateDbContextAsync(CancellationToken cancellationToken=default)=>Task.FromResult(CreateDbContext());
    }

    private sealed class TestAuthority:IEfApprovedPaymentAuthority
    {
        public ApprovedPaymentIntent? Intent { get; set; }
        public Task<ApprovedPaymentIntent?> ReadAuthorizedAsync(CharkhooneDbContext db,Guid id,CancellationToken ct)
        {
            Assert.NotNull(db.Database.CurrentTransaction);
            return Task.FromResult(Intent?.InstructionId==id?Intent:null);
        }
    }

    private sealed class TestFinalizer:IEfApprovedPaymentFinalizer
    {
        public bool WrongAmount { get; set; }
        public Task<ApprovedPaymentFinalization> FinalizeAsync(CharkhooneDbContext db,ApprovedPaymentIntent intent,
            PaymentExecutionEvidence evidence,DateTimeOffset now,CancellationToken ct)
        {
            Assert.NotNull(db.Database.CurrentTransaction);
            if(evidence.Status==ProviderExecutionStatus.DefinitiveFailure)
                return Task.FromResult(new ApprovedPaymentFinalization(true,null));
            var debit=Guid.NewGuid();var credit=Guid.NewGuid();var journal=Guid.NewGuid();
            var prefix="fixture:"+intent.InstructionId.ToString("D");
            var amount=WrongAmount?intent.AmountRial-1:intent.AmountRial;
            db.LedgerAccounts.AddRange(new LedgerAccountRow{Id=debit,Code=prefix+":debit",Name="Fixture debit",Currency="IRR",CreatedAtUtc=now},
                new LedgerAccountRow{Id=credit,Code=prefix+":credit",Name="Fixture credit",Currency="IRR",CreatedAtUtc=now});
            db.JournalEntries.Add(new JournalEntryRow{Id=journal,ReferenceType="ApprovedPaymentIntent",ReferenceId=intent.InstructionId,
                IdempotencyKey=EfApprovedPaymentExecutionStore.JournalKey(intent.InstructionId),Description="Fixture-only journal",OccurredAtUtc=now,PostedAtUtc=now});
            db.JournalLines.AddRange(new JournalLineRow{Id=Guid.NewGuid(),JournalEntryId=journal,LedgerAccountId=debit,DebitRial=amount},
                new JournalLineRow{Id=Guid.NewGuid(),JournalEntryId=journal,LedgerAccountId=credit,CreditRial=amount});
            return Task.FromResult(new ApprovedPaymentFinalization(true,journal));
        }
    }
}
