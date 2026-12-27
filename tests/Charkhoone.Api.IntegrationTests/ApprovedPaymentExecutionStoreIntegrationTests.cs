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

    [Fact]
    public async Task Aggregate_profit_claim_requires_exact_report_request_and_independent_approval_in_store_and_database()
    {
        await using var isolated=new IsolatedQueueDatabase(factory.ConnectionString);
        await isolated.Factory.MigrateAsync();
        var dbFactory=new MonthlyPaymentLegPlanningIntegrationTests.TestDbFactory(isolated.Factory.ConnectionString);
        var actorId=Guid.NewGuid();var reportId=Guid.NewGuid();var requestId=Guid.NewGuid();
        var staleReportId=Guid.NewGuid();var staleRequestId=Guid.NewGuid();
        var historical=new DateTimeOffset(2026,10,12,12,0,0,TimeSpan.Zero);
        var now=new DateTimeOffset(2026,12,27,12,0,0,TimeSpan.Zero);var amount=12000000m;
        var cutoff=new DateTimeOffset(2026,12,22,0,0,0,TimeSpan.Zero);
        var staleCutoff=new DateTimeOffset(2026,11,22,0,0,0,TimeSpan.Zero);
        var contract=await MonthlyPaymentLegPlanningIntegrationTests.SeedContractAsync(dbFactory,historical.AddDays(-1));
        Guid brokerageId,bankId;
        await using(var db=await dbFactory.CreateDbContextAsync())
        {
            var binding=await db.Database.SqlQuery<BoundPlan>($"""
                SELECT b."BrokerageId",b."BankPartnerId" FROM public.credit_application_brokerage_bindings b
                JOIN public.lease_contracts l ON l."CreditApplicationId"=b."ApplicationId" WHERE l."Id"={contract}
                """).SingleAsync();
            brokerageId=binding.BrokerageId;bankId=binding.BankPartnerId;
        }
        // Synthetic fixture-only confirmed historical resource movements via
        // existing claims/ledger. Report evidence is derived from these exact
        // movements, not invented production cash or provider authority.
        async Task<ApprovedPaymentIntent> HistoricTransfer(ApprovedPaymentPurpose purpose,PaymentPartyKind sourceKind,Guid source,decimal value)
        {
            var transfer=new ApprovedPaymentIntent(Guid.NewGuid(),Guid.NewGuid(),contract,purpose,
                new(sourceKind,source,Guid.NewGuid()),new(PaymentPartyKind.Brokerage,brokerageId,Guid.NewGuid()),value,"IRR","fixture-provider",ProviderPaymentMode.AuthorizedTransfer);
            var executor=new EfApprovedPaymentExecutionStore(dbFactory,new TestAuthority{Intent=transfer},new TestFinalizer(),new FixedClock(historical));
            Assert.Equal(PaymentExecutionClaimKind.FirstSubmission,(await executor.ClaimAsync(transfer.InstructionId,transfer.Provider,
                new HashSet<ProviderPaymentMode>{ProviderPaymentMode.AuthorizedTransfer},default)).Kind);
            Assert.True(await executor.RecordAsync(transfer,new(transfer.InstructionId,ApprovedPaymentRouting.IdempotencyKey(transfer.InstructionId),
                ProviderExecutionStatus.Confirmed,transfer.Provider,$"fixture-history-{transfer.InstructionId:D}"),default));
            return transfer;
        }
        // This aggregate-profit fixture has a bound active contract, not a signed
        // approved allocation or semantic bank funding request. It cannot
        // fabricate one by issuing a generic BankFunding authorization.
        var invalidFunding=new ApprovedPaymentIntent(Guid.NewGuid(),Guid.NewGuid(),contract,ApprovedPaymentPurpose.BankFunding,
            new(PaymentPartyKind.Bank,bankId,Guid.NewGuid()),new(PaymentPartyKind.Brokerage,brokerageId,Guid.NewGuid()),2500000000m,"IRR",
            "fixture-provider",ProviderPaymentMode.AuthorizedTransfer);
        var invalidExecutor=new EfApprovedPaymentExecutionStore(dbFactory,new TestAuthority{Intent=invalidFunding},new TestFinalizer(),new FixedClock(historical));
        Assert.Equal(PaymentExecutionClaimKind.MissingOrUnauthorized,(await invalidExecutor.ClaimAsync(invalidFunding.InstructionId,invalidFunding.Provider,
            new HashSet<ProviderPaymentMode>{ProviderPaymentMode.AuthorizedTransfer},default)).Kind);
        var historicalPlacement=await HistoricTransfer(ApprovedPaymentPurpose.BrokeragePlacement,PaymentPartyKind.CharKhooneSettlement,Guid.NewGuid(),2500000000m);
        await HistoricTransfer(ApprovedPaymentPurpose.BrokeragePlacement,PaymentPartyKind.CharKhooneSettlement,Guid.NewGuid(),1200000000m);
        await using(var db=await dbFactory.CreateDbContextAsync())
        {
            db.Users.Add(new UserRow{Id=actorId,OidcSubject=$"aggregate-profit-test-{actorId:D}",CreatedAtUtc=historical});
            await db.SaveChangesAsync();
            var fingerprint=await db.Database.SqlQuery<string>($"""
                SELECT encode(sha256(convert_to(COALESCE(string_agg("InstructionId"::text||':'||"Purpose"||':'||trunc("AmountRial")::text||':'||"ContractId"::text,'|' ORDER BY "InstructionId"),''),'UTF8')),'hex') AS "Value"
                FROM public.brokerage_confirmed_resource_movements WHERE "BrokerageId"={brokerageId} AND "ConfirmedAtUtc"<{cutoff}
                """).SingleAsync();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO public.brokerage_staff("BrokerageId","UserId","Role","IsActive","UpdatedAtUtc") VALUES ({brokerageId},{actorId},'manager',true,{historical});
                INSERT INTO public.brokerage_monthly_profit_reports
                    ("Id","BrokerageId","PersianYear","PersianMonth","ProfitRial","BankInRial","SettlementInRial",
                     "RecordedReturnRial","ResourceEvidenceCount","ResourceFingerprint","PeriodEndUtc","ReportedBy","ReportedAtUtc")
                VALUES ({reportId},{brokerageId},1405,9,{amount},0,3700000000,0,2,{fingerprint},{cutoff},{actorId},{now}),
                       ({staleReportId},{brokerageId},1405,8,{amount},0,3700000000,0,2,{fingerprint},{staleCutoff},{actorId},{now});
                INSERT INTO public.brokerage_monthly_profit_payment_requests("Id","ReportId","BrokerageId","RequestedBy","RequestedAtUtc")
                VALUES ({requestId},{reportId},{brokerageId},{actorId},{now}),({staleRequestId},{staleReportId},{brokerageId},{actorId},{now});
                """);
        }
        var intent=new ApprovedPaymentIntent(requestId,Guid.NewGuid(),null,ApprovedPaymentPurpose.BrokerageMonthlyProfitReturn,
            new(PaymentPartyKind.Brokerage,brokerageId,Guid.NewGuid()),new(PaymentPartyKind.CharKhooneSettlement,Guid.NewGuid(),Guid.NewGuid()),
            amount,"IRR","fixture-provider",ProviderPaymentMode.AuthorizedTransfer);
        var authority=new TestAuthority();var finalizer=new TestFinalizer();
        var store=new EfApprovedPaymentExecutionStore(dbFactory,authority,finalizer,new FixedClock(now));
        var modes=new HashSet<ProviderPaymentMode>{ProviderPaymentMode.AuthorizedTransfer,ProviderPaymentMode.GatewayCollection};
        var wrongPurpose=intent with{Purpose=ApprovedPaymentPurpose.MembershipFee,Source=intent.Source with{Kind=PaymentPartyKind.Tenant},
            Destination=intent.Destination with{Kind=PaymentPartyKind.CharKhooneRevenue},Mode=ProviderPaymentMode.GatewayCollection};
        var rejected=new[]{
            intent with{InstructionId=Guid.NewGuid()},intent with{AmountRial=amount-1},intent with{ApprovalId=reportId},
            intent with{ApprovalId=requestId},intent with{Source=intent.Source with{PartyId=Guid.NewGuid()}},
            intent with{ContractId=Guid.NewGuid()},wrongPurpose,
        };
        Assert.Equal(PaymentExecutionClaimKind.MissingOrUnauthorized,(await store.ClaimAsync(requestId,intent.Provider,modes,default)).Kind);
        foreach(var invalid in rejected)
        {
            authority.Intent=invalid;
            Assert.Equal(PaymentExecutionClaimKind.MissingOrUnauthorized,(await store.ClaimAsync(invalid.InstructionId,invalid.Provider,modes,default)).Kind);
            // Independently bypass the store and attempt a raw claim; constraints
            // and the insert trigger must reject every mismatching fact even if
            // a future runtime grant becomes broader than intended.
            await using var db=await dbFactory.CreateDbContextAsync();
            await using var tx=await db.Database.BeginTransactionAsync();
            var external=new ExternalTransactionRow{Id=Guid.NewGuid(),Provider=invalid.Provider,OperationType="approved_payment_execution",
                AggregateType="ApprovedPaymentIntent",AggregateId=invalid.InstructionId,Status=ExternalTransactionStatus.Pending,
                AmountRial=invalid.AmountRial,Currency=invalid.Currency,IdempotencyKey=ApprovedPaymentRouting.IdempotencyKey(invalid.InstructionId),CreatedAtUtc=now,UpdatedAtUtc=now};
            db.ExternalTransactions.Add(external);await db.SaveChangesAsync();
            var error=await Assert.ThrowsAsync<PostgresException>(()=>db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO public.approved_payment_execution_claims
                 ("InstructionId","ExternalTransactionId","ApprovalId","ContractId","Purpose","SourceKind","SourcePartyId","SourceAccountBindingId",
                  "DestinationKind","DestinationPartyId","DestinationAccountBindingId","AmountRial","Currency","Provider","Mode","CreatedAtUtc")
                VALUES ({invalid.InstructionId},{external.Id},{invalid.ApprovalId},{invalid.ContractId},{invalid.Purpose.ToString()},
                    {invalid.Source.Kind.ToString()},{invalid.Source.PartyId},{invalid.Source.VerifiedAccountBindingId},
                    {invalid.Destination.Kind.ToString()},{invalid.Destination.PartyId},{invalid.Destination.VerifiedAccountBindingId},
                    {invalid.AmountRial},{invalid.Currency},{invalid.Provider},{invalid.Mode.ToString()},{now})
                """));
            Assert.Equal("23514",error.SqlState);
            // No durable claim or external transaction survives this test attempt.
        }
        await using(var db=await dbFactory.CreateDbContextAsync())
            Assert.False(await db.ExternalTransactions.AnyAsync(x=>x.AggregateId==requestId));
        authority.Intent=intent;
        var claims=await Task.WhenAll(Enumerable.Range(0,4).Select(_=>store.ClaimAsync(requestId,intent.Provider,modes,default)));
        Assert.Single(claims.Where(c=>c.Kind==PaymentExecutionClaimKind.FirstSubmission));
        Assert.Equal(3,claims.Count(c=>c.Kind==PaymentExecutionClaimKind.QueryExisting));
        // Request/claim alone do not prove any cash or accounting record.
        await using(var db=await dbFactory.CreateDbContextAsync())
        {
            Assert.False(await db.JournalEntries.AnyAsync(x=>x.ReferenceId==requestId));
            Assert.False(await db.Database.SqlQuery<bool>($"""
                SELECT EXISTS(SELECT 1 FROM public.brokerage_confirmed_profit_receipts WHERE "ReportId"={reportId}) AS "Value"
                """).SingleAsync());
            Assert.Equal(ExternalTransactionStatus.Pending,(await db.ExternalTransactions.SingleAsync(x=>x.AggregateId==requestId)).Status);
        }
        // A historical journal reversal after requesting but before a second
        // first-submission must block that new transfer, while the existing
        // claimed instruction stays query-only and remains reconcilable.
        await using(var db=await dbFactory.CreateDbContextAsync())
        {
            var journal=await db.JournalEntries.SingleAsync(x=>x.ReferenceId==historicalPlacement.InstructionId);
            var lines=await db.JournalLines.Where(x=>x.JournalEntryId==journal.Id).ToListAsync();
            var reversalId=Guid.NewGuid();
            db.JournalEntries.Add(new JournalEntryRow{Id=reversalId,ReferenceType="FixtureReversal",ReferenceId=journal.Id,
                IdempotencyKey=$"fixture-resource-reversal-{journal.Id:D}",Description="Fixture historical resource reversal",OccurredAtUtc=now,PostedAtUtc=now,ReversalOfJournalEntryId=journal.Id});
            db.JournalLines.AddRange(lines.Select(x=>new JournalLineRow{Id=Guid.NewGuid(),JournalEntryId=reversalId,
                LedgerAccountId=x.LedgerAccountId,DebitRial=x.CreditRial,CreditRial=x.DebitRial}));
            await db.SaveChangesAsync();
        }
        var stale=intent with{InstructionId=staleRequestId,ApprovalId=Guid.NewGuid()};
        authority.Intent=stale;
        Assert.Equal(PaymentExecutionClaimKind.MissingOrUnauthorized,(await store.ClaimAsync(staleRequestId,stale.Provider,modes,default)).Kind);
        await using(var db=await dbFactory.CreateDbContextAsync())
            Assert.False(await db.ExternalTransactions.AnyAsync(x=>x.AggregateId==staleRequestId));
        authority.Intent=intent;
        Assert.Equal(PaymentExecutionClaimKind.QueryExisting,(await store.ClaimAsync(requestId,intent.Provider,modes,default)).Kind);
        var evidence=new PaymentExecutionEvidence(requestId,ApprovedPaymentRouting.IdempotencyKey(requestId),ProviderExecutionStatus.Confirmed,intent.Provider,"synthetic-profit-receipt");
        authority.Intent=null;
        Assert.False(await store.RecordAsync(intent,evidence,default));
        authority.Intent=intent;
        finalizer.WrongAmount=true;
        Assert.False(await store.RecordAsync(intent,evidence,default));
        finalizer.WrongAmount=false;
        Assert.True(await store.RecordAsync(intent,evidence,default));
        Assert.True(await store.RecordAsync(intent,evidence,default));
        Assert.Equal(PaymentExecutionOutcome.Reconciled,(await store.ClaimAsync(requestId,intent.Provider,modes,default)).TerminalOutcome);
        await using(var db=await dbFactory.CreateDbContextAsync())
        {
            Assert.Equal(1,await db.ExternalTransactions.CountAsync(x=>x.AggregateId==requestId));
            Assert.Equal(1,await db.JournalEntries.CountAsync(x=>x.ReferenceId==requestId));
            Assert.Equal(requestId,await db.Database.SqlQuery<Guid>($"""
                SELECT "BrokerageProfitPaymentRequestId" AS "Value" FROM public.approved_payment_execution_claims WHERE "InstructionId"={requestId}
                """).SingleAsync());
            Assert.True(await db.Database.SqlQuery<bool>($"""SELECT ("ContractId" IS NULL) AS "Value" FROM public.approved_payment_execution_claims WHERE "InstructionId"={requestId}""").SingleAsync());
            var messages=await db.OutboxMessages.Where(x=>x.Type=="approved-payment.reconciled.v1").ToListAsync();
            var message=Assert.Single(messages.Where(x=>x.PayloadJson.Contains(requestId.ToString("D"))));
            Assert.Contains(nameof(ApprovedPaymentPurpose.BrokerageMonthlyProfitReturn),message.PayloadJson);
            Assert.DoesNotContain(intent.Source.VerifiedAccountBindingId.ToString("D"),message.PayloadJson);
            Assert.Equal(amount,await db.Database.SqlQuery<decimal>($"""
                SELECT "AmountRial" AS "Value" FROM public.brokerage_confirmed_profit_receipts WHERE "ReportId"={reportId} AND "BrokerageId"={brokerageId}
                """).SingleAsync());
        }
    }

    [Fact]
    public async Task Same_provider_reference_cannot_confirm_two_approved_instructions_even_concurrently()
    {
        await using var isolated=new IsolatedQueueDatabase(factory.ConnectionString);
        await isolated.Factory.MigrateAsync();
        var dbFactory=new TestDbFactory(isolated.Factory.ConnectionString);
        var now=DateTimeOffset.UtcNow;var modes=new HashSet<ProviderPaymentMode>{ProviderPaymentMode.GatewayCollection};
        var first=new ApprovedPaymentIntent(Guid.NewGuid(),Guid.NewGuid(),null,ApprovedPaymentPurpose.MembershipFee,
            new(PaymentPartyKind.Tenant,Guid.NewGuid(),Guid.NewGuid()),new(PaymentPartyKind.CharKhooneRevenue,Guid.NewGuid(),Guid.NewGuid()),
            100000m,"IRR","fixture-provider",ProviderPaymentMode.GatewayCollection);
        var second=first with{InstructionId=Guid.NewGuid(),ApprovalId=Guid.NewGuid()};
        var storeA=new EfApprovedPaymentExecutionStore(dbFactory,new TestAuthority{Intent=first},new TestFinalizer(),TimeProvider.System);
        var storeB=new EfApprovedPaymentExecutionStore(dbFactory,new TestAuthority{Intent=second},new TestFinalizer(),TimeProvider.System);
        Assert.Equal(PaymentExecutionClaimKind.FirstSubmission,(await storeA.ClaimAsync(first.InstructionId,first.Provider,modes,default)).Kind);
        Assert.Equal(PaymentExecutionClaimKind.FirstSubmission,(await storeB.ClaimAsync(second.InstructionId,second.Provider,modes,default)).Kind);
        const string reference="same-provider-reference";
        PaymentExecutionEvidence Confirm(ApprovedPaymentIntent i)=>new(i.InstructionId,ApprovedPaymentRouting.IdempotencyKey(i.InstructionId),ProviderExecutionStatus.Confirmed,i.Provider,reference);
        var results=await Task.WhenAll(storeA.RecordAsync(first,Confirm(first),default),storeB.RecordAsync(second,Confirm(second),default));
        Assert.Single(results.Where(x=>x));
        var winner=results[0]?first:second;var loser=results[0]?second:first;
        var losingStore=results[0]?storeB:storeA;
        Assert.False(await losingStore.RecordAsync(loser,Confirm(loser),default));
        Assert.Equal(PaymentExecutionClaimKind.QueryExisting,(await losingStore.ClaimAsync(loser.InstructionId,loser.Provider,modes,default)).Kind);
        await using(var db=await dbFactory.CreateDbContextAsync())
        {
            Assert.Equal(1,await db.ExternalTransactions.CountAsync(x=>x.Provider==first.Provider&&x.ExternalReference==reference&&x.Status==ExternalTransactionStatus.Succeeded));
            Assert.Equal(1,await db.JournalEntries.CountAsync(x=>x.ReferenceId==winner.InstructionId));
            Assert.False(await db.JournalEntries.AnyAsync(x=>x.ReferenceId==loser.InstructionId));
            Assert.Equal(1,await db.OutboxMessages.CountAsync(x=>x.Type=="approved-payment.reconciled.v1"));
        }
        // DB-level unique partial index protects even an accidental direct write
        // while leaving legitimate different provider and legacy identities alone.
        async Task<ExternalTransactionRow> AddRaw(string provider,string aggregate,string operation)
        {
            await using var db=await dbFactory.CreateDbContextAsync();
            var id=Guid.NewGuid();var row=new ExternalTransactionRow{Id=Guid.NewGuid(),Provider=provider,OperationType=operation,
                AggregateType=aggregate,AggregateId=id,Status=ExternalTransactionStatus.Succeeded,AmountRial=100000m,Currency="IRR",
                IdempotencyKey=$"independent-fixture-{id:D}",ExternalReference=reference,CreatedAtUtc=now,UpdatedAtUtc=now};
            db.ExternalTransactions.Add(row);await db.SaveChangesAsync();return row;
        }
        var duplicate=await Assert.ThrowsAsync<DbUpdateException>(()=>AddRaw(first.Provider,"ApprovedPaymentIntent","approved_payment_execution"));
        Assert.Equal("23505",Assert.IsType<PostgresException>(duplicate.InnerException).SqlState);
        await AddRaw("different-provider","ApprovedPaymentIntent","approved_payment_execution");
        await AddRaw(first.Provider,"PaymentInstruction","legacy-fixture");
    }

    public sealed class BoundPlan {public Guid BrokerageId{get;set;}public Guid BankPartnerId{get;set;}}
    private sealed class FixedClock(DateTimeOffset now):TimeProvider {public override DateTimeOffset GetUtcNow()=>now;}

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
