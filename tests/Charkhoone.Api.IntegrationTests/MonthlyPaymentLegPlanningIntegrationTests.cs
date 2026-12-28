using Charkhoone.Application.Payments;
using Charkhoone.Domain.Contracts;
using Charkhoone.Domain.CreditApplications;
using Charkhoone.Domain.Finance;
using Charkhoone.Domain.Payments;
using Charkhoone.Infrastructure.Payments;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public sealed class MonthlyPaymentLegPlanningIntegrationTests(CharkhooneApiFactory factory):IClassFixture<CharkhooneApiFactory>
{
    [Fact]
    public void Required_terms_are_explicit_and_conserved_without_invented_allocation_or_rounding()
    {
        var now=DateTimeOffset.UtcNow;
        var facts=new MonthlyLegBaseFacts(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),
            Guid.NewGuid(),Guid.NewGuid(),false,1,now.AddDays(1),now,"trusted-terms","legacy-owner","legacy-bank",
            90_000_000m,10_000_000m,Guid.NewGuid(),Guid.NewGuid());
        var approval=Approve(facts);
        Assert.Null(MonthlyPaymentLegPolicy.Build(facts,null));
        Assert.Null(MonthlyPaymentLegPolicy.Build(facts,approval with{OwnerPayoutRial=approval.OwnerPayoutRial+1}));
        Assert.Null(MonthlyPaymentLegPolicy.Build(facts,approval with{TenantCollectionRial=0}));
        Assert.Null(MonthlyPaymentLegPolicy.Build(facts,approval with{CollectionTotalRial=approval.CollectionTotalRial+.5m}));
        Assert.Null(MonthlyPaymentLegPolicy.Build(facts,approval with{PlanVersionId=Guid.NewGuid()}));
        Assert.Null(MonthlyPaymentLegPolicy.Build(facts,approval with{TermsSourceReference="changed"}));
        Assert.Null(MonthlyPaymentLegPolicy.Build(facts,approval with{FundingModel=(MonthlyLegFundingModel)99}));
        Assert.Null(MonthlyPaymentLegPolicy.Build(facts with{LegacyOwnerInstructionId=null},approval));
        var plan=Assert.IsType<MonthlyPaymentLegPlan>(MonthlyPaymentLegPolicy.Build(facts,approval));
        Assert.Equal(4,plan.Legs.Count);
        Assert.Equal(plan.PlanId,MonthlyPaymentLegPolicy.Build(facts,approval)!.PlanId);
        Assert.Equal(plan.TermsFingerprint,MonthlyPaymentLegPolicy.Build(facts,approval)!.TermsFingerprint);
        var changed=MonthlyPaymentLegPolicy.Build(facts,approval with{
            CollectionTotalRial=approval.CollectionTotalRial+1,TenantCollectionRial=approval.TenantCollectionRial+1,
            BrokeragePlacementRial=approval.BrokeragePlacementRial+1})!;
        Assert.Equal(plan.Legs.Select(x=>x.LegId),changed.Legs.Select(x=>x.LegId));
        Assert.NotEqual(plan.TermsFingerprint,changed.TermsFingerprint);
        Assert.DoesNotContain(plan.Legs,x=>x.LegId==facts.LegacyOwnerInstructionId||x.LegId==facts.LegacyBankInstructionId);

        // A hypothetical future *captured* organizational acceptance is
        // evaluated exactly; no current active acceptance, share rounding or
        // assumption becomes persisted organizational payment authorization.
        var orgFacts=facts with{OrganizationalPlan=true};
        Assert.Null(MonthlyPaymentLegPolicy.Build(orgFacts,approval));
        var org=new MonthlyLegOrganizationAcceptance(Guid.NewGuid(),Guid.NewGuid(),facts.PlanVersionId,2500);
        var orgApproval=approval with{Organization=org,OrganizationCollectionRial=27_500_000m,TenantCollectionRial=82_500_000m};
        var withOrg=Assert.IsType<MonthlyPaymentLegPlan>(MonthlyPaymentLegPolicy.Build(orgFacts,orgApproval));
        Assert.Equal(5,withOrg.Legs.Count);
        Assert.Equal(org.OrganizationId,withOrg.Legs.Single(x=>x.Purpose==ApprovedPaymentPurpose.OrganizationShare).SourcePartyId);
        Assert.Null(MonthlyPaymentLegPolicy.Build(orgFacts,orgApproval with{OrganizationCollectionRial=27_500_001m,TenantCollectionRial=82_499_999m}));
        Assert.Null(MonthlyPaymentLegPolicy.Build(orgFacts,orgApproval with{Organization=org with{PlanVersionId=Guid.NewGuid()}}));
        var tinyFacts=orgFacts with{OwnerPaymentRial=90,BankInterestRial=10};
        var tinyApproval=orgApproval with{CollectionTotalRial=101,TenantCollectionRial=67,OrganizationCollectionRial=34,
            OwnerPayoutRial=90,BankRemittanceRial=10,BrokeragePlacementRial=1,Organization=org with{ShareBps=3333}};
        Assert.Null(MonthlyPaymentLegPolicy.Build(tinyFacts,tinyApproval)); // explicitly no unapproved rounding

        var owner=withOrg.Legs.Single(x=>x.Purpose==ApprovedPaymentPurpose.OwnerPayout);
        var confirmed=withOrg.Legs.Where(x=>x.Mode==ProviderPaymentMode.GatewayCollection)
            .Select(x=>new MonthlyLegConfirmedCollection(x.LegId,x.AmountRial,Guid.NewGuid(),Guid.NewGuid())).ToArray();
        var reservation=Reserve(withOrg,owner);
        Assert.Null(MonthlyPaymentLegPolicy.PayoutCandidate(withOrg,owner.LegId,[],reservation));
        Assert.Null(MonthlyPaymentLegPolicy.PayoutCandidate(withOrg,owner.LegId,confirmed,null));
        Assert.Null(MonthlyPaymentLegPolicy.PayoutCandidate(withOrg,owner.LegId,[confirmed[0],confirmed[1] with{ExternalTransactionId=confirmed[0].ExternalTransactionId}],reservation));
        Assert.Null(MonthlyPaymentLegPolicy.PayoutCandidate(withOrg,owner.LegId,confirmed,reservation with{UnconsumedForRequestedLegRial=owner.AmountRial-1}));
        Assert.Null(MonthlyPaymentLegPolicy.PayoutCandidate(withOrg,owner.LegId,confirmed,reservation with{AvailableBalanceAtReservationRial=reservation.ReservedTotalRial-1}));
        Assert.Null(MonthlyPaymentLegPolicy.PayoutCandidate(withOrg,owner.LegId,confirmed,reservation with{SourceCollectionLegIds=[Guid.NewGuid()]}));
        Assert.Null(MonthlyPaymentLegPolicy.PayoutCandidate(withOrg,owner.LegId,confirmed,reservation with{PayoutAllocations=[new(owner.LegId,owner.AmountRial)]}));
        var ready=Assert.IsType<MonthlyPayoutFundingCandidate>(MonthlyPaymentLegPolicy.PayoutCandidate(withOrg,owner.LegId,confirmed,reservation));
        Assert.Equal(owner.LegId,ready.LegId);Assert.Equal(owner.AmountRial,ready.AmountRial);
        Assert.Equal(reservation.SourceAccountBindingId,ready.SourceAccountBindingId);
    }

    [Fact]
    public async Task Exact_public_candidate_is_immutable_replay_safe_and_payout_funding_requires_existing_confirmed_collection_and_reservation()
    {
        await using var isolated=new IsolatedQueueDatabase(factory.ConnectionString);
        await isolated.Factory.MigrateAsync();
        var dbFactory=new TestDbFactory(isolated.Factory.ConnectionString);
        var now=DateTimeOffset.UtcNow;var contract=await SeedContractAsync(dbFactory,now);
        Guid obligationId;
        await using(var db=await dbFactory.CreateDbContextAsync()){
            var provisioned=await new EfMonthlyScheduleProvisioningService(db).ProvisionAsync(contract,now);
            Assert.Equal(ProvisionMonthlyScheduleOutcome.Provisioned,provisioned.Outcome);
            obligationId=await db.MonthlyObligations.Where(x=>x.ContractId==contract&&x.ContractMonthNumber==1).Select(x=>x.Id).SingleAsync();
        }
        var config=new ConfigurationBuilder().AddInMemoryCollection().Build();
        var terms=new FixtureTermsAuthority();
        var funds=new FixtureFundsAuthority();
        var planner=new EfMonthlyPaymentLegPlanner(dbFactory,terms,funds,config,TimeProvider.System);
        Assert.Equal(MonthlyLegPlanOutcome.Blocked,(await planner.PrepareAsync(obligationId)).Outcome);
        config[EfMonthlyPaymentLegPlanner.EnabledSetting]="true";
        Assert.Equal(MonthlyLegPlanOutcome.UnsupportedTerms,(await planner.PrepareAsync(obligationId)).Outcome);
        var facts=Assert.IsType<MonthlyLegBaseFacts>(terms.LastFacts);
        Assert.Equal(contract,facts.ContractId);
        terms.Approval=Approve(facts);
        var exact=terms.Approval!;
        terms.Approval=exact with{BrokerageId=Guid.NewGuid()};
        Assert.Equal(MonthlyLegPlanOutcome.UnsupportedTerms,(await planner.PrepareAsync(obligationId)).Outcome);
        terms.Approval=exact;
        var candidates=await Task.WhenAll(Enumerable.Range(0,4).Select(_=>
            new EfMonthlyPaymentLegPlanner(dbFactory,terms,funds,config,TimeProvider.System).PrepareAsync(obligationId)));
        Assert.Single(candidates,x=>x.Outcome==MonthlyLegPlanOutcome.Prepared);
        Assert.Equal(3,candidates.Count(x=>x.Outcome==MonthlyLegPlanOutcome.Existing));
        var plan=Assert.IsType<MonthlyPaymentLegPlan>(candidates[0].Plan);
        Assert.All(candidates,x=>Assert.Equal(plan.PlanId,x.Plan!.PlanId));
        Assert.Equal(4,plan.Legs.Count);
        await using(var db=await dbFactory.CreateDbContextAsync()){
            Assert.Equal(1,await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM public.monthly_payment_leg_plans WHERE "ObligationId"={obligationId}""").SingleAsync());
            Assert.Equal(4,await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM public.monthly_payment_legs WHERE "PlanId"={plan.PlanId}""").SingleAsync());
            Assert.Equal(2,await db.PaymentInstructions.CountAsync(x=>x.ObligationId==obligationId&&x.Status==PaymentInstructionStatus.Created));
            Assert.Equal(0,await db.ExternalTransactions.CountAsync());
            Assert.Equal(0,await db.JournalEntries.CountAsync());
            Assert.Equal(1,await db.AuditEvents.CountAsync(x=>x.AggregateId==plan.PlanId&&x.Action=="monthly_payment_leg_plan_prepared"));
        }
        terms.Approval=exact with{CollectionTotalRial=exact.CollectionTotalRial+1,TenantCollectionRial=exact.TenantCollectionRial+1,
            BrokeragePlacementRial=exact.BrokeragePlacementRial+1};
        Assert.Equal(MonthlyLegPlanOutcome.Conflict,(await planner.PrepareAsync(obligationId)).Outcome);
        terms.Approval=exact;

        var payout=plan.Legs.Single(x=>x.Purpose==ApprovedPaymentPurpose.OwnerPayout);
        var collect=plan.Legs.Single(x=>x.Purpose==ApprovedPaymentPurpose.TenantMonthly);
        async Task<MonthlyPayoutFundingCandidate?> Ready()
        {
            await using var db=await dbFactory.CreateDbContextAsync();
            await using var tx=await db.Database.BeginTransactionAsync();
            return await planner.ReadPayoutFundingCandidateAsync(db,obligationId,payout.LegId);
        }
        funds.Reservation=Reserve(plan,payout);
        Assert.Null(await Ready()); // Reservation alone is insufficient.

        // Test-only canonical confirmation through the existing durable
        // execution store and ledger. No external provider is contacted, the
        // synthetic authority/finalizer is not registered, and legacy
        // PaymentInstruction rows remain untouched.
        var intent=new ApprovedPaymentIntent(collect.LegId,Guid.NewGuid(),contract,collect.Purpose,
            new(collect.SourceKind,collect.SourcePartyId,Guid.NewGuid()),new(collect.DestinationKind,collect.DestinationPartyId,Guid.NewGuid()),
            collect.AmountRial,"IRR","fixture-provider",collect.Mode);
        var execution=new EfApprovedPaymentExecutionStore(dbFactory,new FixtureExecutionAuthority(intent),new FixtureAccounting(),TimeProvider.System);
        Assert.Equal(PaymentExecutionClaimKind.FirstSubmission,(await execution.ClaimAsync(intent.InstructionId,intent.Provider,
            new HashSet<ProviderPaymentMode>{ProviderPaymentMode.GatewayCollection},default)).Kind);
        Assert.Null(await Ready()); // Pending provider attempt is not available funds.
        var evidence=new PaymentExecutionEvidence(intent.InstructionId,ApprovedPaymentRouting.IdempotencyKey(intent.InstructionId),
            ProviderExecutionStatus.Confirmed,intent.Provider,"fixture-confirmed-collection");
        Assert.True(await execution.RecordAsync(intent,evidence,default));
        var exactReservation=funds.Reservation!;
        funds.Reservation=null;
        Assert.Null(await Ready()); // Confirmed collection alone is not a reservation.
        funds.Reservation=exactReservation with{UnconsumedForRequestedLegRial=payout.AmountRial-1};
        Assert.Null(await Ready());
        funds.Reservation=exactReservation;
        var funding=Assert.IsType<MonthlyPayoutFundingCandidate>(await Ready());
        Assert.Equal(payout.LegId,funding.LegId);
        Assert.Equal(exactReservation.ReservationId,funding.ReservationId);
        Assert.Equal(exactReservation.SourceAccountBindingId,funding.SourceAccountBindingId);
        Assert.Equal(payout.AmountRial,funding.AmountRial);
        await using(var db=await dbFactory.CreateDbContextAsync()){
            Assert.Equal(2,await db.PaymentInstructions.CountAsync(x=>x.ObligationId==obligationId&&x.Status==PaymentInstructionStatus.Created));
            Assert.False(await db.ExternalTransactions.AnyAsync(x=>x.AggregateId==payout.LegId));
            Assert.False(await db.JournalEntries.AnyAsync(x=>x.ReferenceId==payout.LegId));
            var changed=await Assert.ThrowsAsync<PostgresException>(()=>db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE public.monthly_payment_legs SET "AmountRial"="AmountRial"+1 WHERE "Id"={payout.LegId}
                """));
            Assert.Equal("23514",changed.SqlState);
            var deleted=await Assert.ThrowsAsync<PostgresException>(()=>db.Database.ExecuteSqlInterpolatedAsync($"""
                DELETE FROM public.monthly_payment_leg_plans WHERE "Id"={plan.PlanId}
                """));
            Assert.Equal("23514",deleted.SqlState);
            // Old worker remains independent until an explicit cutover. Once
            // any old component progresses, this path is fail-closed.
            var old=await db.PaymentInstructions.SingleAsync(x=>x.Id==facts.LegacyOwnerInstructionId);
            old.Status=PaymentInstructionStatus.Pending;await db.SaveChangesAsync();
        }
        Assert.Null(await Ready());
        Assert.Equal(MonthlyLegPlanOutcome.Conflict,(await planner.PrepareAsync(obligationId)).Outcome);
    }

    private static MonthlyLegApprovedTerms Approve(MonthlyLegBaseFacts f)=>
        new(Guid.NewGuid(),f.ObligationId,f.ContractId,f.PlanVersionId,f.RelationshipId,f.BankPartnerId,f.BrokerageId,
            f.TenantPartyId,f.OwnerPartyId,Guid.NewGuid(),f.Month,f.DueAtUtc,f.TermsCapturedAtUtc,f.TermsSourceReference,
            f.OwnerBeneficiaryReference,f.BankBeneficiaryReference,MonthlyLegFundingModel.CollectionOnlyV1,null,
            110_000_000m,110_000_000m,0,90_000_000m,10_000_000m,10_000_000m);
    private static MonthlyLegFundsReservation Reserve(MonthlyPaymentLegPlan p,MonthlyPaymentLeg payout)=>
        new(Guid.NewGuid(),p.PlanId,p.Approval.SettlementPartyId,Guid.NewGuid(),p.Approval.CollectionTotalRial,
            p.Approval.CollectionTotalRial,p.Approval.CollectionTotalRial+1000m,payout.LegId,payout.AmountRial,
            p.Legs.Where(x=>x.Mode==ProviderPaymentMode.GatewayCollection).Select(x=>x.LegId).ToArray(),
            p.Legs.Where(x=>x.Mode==ProviderPaymentMode.AuthorizedTransfer).Select(x=>new MonthlyLegReservedAmount(x.LegId,x.AmountRial)).ToArray());

    internal static async Task<Guid> SeedContractAsync(TestDbFactory dbFactory,DateTimeOffset now)
    {
        var contract=Guid.NewGuid();var tenant=Guid.NewGuid();var owner=Guid.NewGuid();var bank=Guid.NewGuid();
        var brokerage=Guid.NewGuid();var relationship=Guid.NewGuid();var planId=Guid.NewGuid();var planVersion=Guid.NewGuid();var application=Guid.NewGuid();
        var key=$"fixture-lender-{bank:D}";const string version="fixture-v1";
        await using var db=await dbFactory.CreateDbContextAsync();
        db.Users.AddRange(new UserRow{Id=tenant,OidcSubject=$"leg-tenant-{tenant:D}",CreatedAtUtc=now},
            new UserRow{Id=owner,OidcSubject=$"leg-owner-{owner:D}",CreatedAtUtc=now});
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO public.central_bank_directory ("Id","BankId","Name") VALUES({bank},{key},'Fixture bank');
            INSERT INTO public.brokerage_partners ("Id","Name","IsActive") VALUES({brokerage},'Fixture brokerage',true);
            INSERT INTO public.central_bank_brokerage_relationships ("Id","BankPartnerId","BrokerageId","AuthorizedBy","AuthorizedAtUtc")
                VALUES({relationship},{bank},{brokerage},{owner},{now});
            """);
        db.BankLoanPlanVersions.Add(new BankLoanPlanVersionRow{Id=planVersion,PlanId=planId,Version=version,BankId=key,Title="Fixture plan",
            InterestTerms="Fixture terms",Scope=BankLoanPlanScope.Public,Status=BankLoanPlanStatus.Published,TermMonths=12,CreatedAtUtc=now});
        db.CreditApplications.Add(new CreditApplicationRow{Id=application,ApplicantUserId=tenant,Status=CreditApplicationStatus.PropertyContractPending,
            BankLoanPlanId=planId,BankLoanPlanVersion=version,CreatedAtUtc=now,UpdatedAtUtc=now});
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO public.bank_loan_plan_brokerage_bindings ("PlanVersionId","RelationshipId","BankPartnerId","BrokerageId","BoundAtUtc")
                VALUES({planVersion},{relationship},{bank},{brokerage},{now});
            INSERT INTO public.credit_application_brokerage_bindings ("ApplicationId","PlanVersionId","RelationshipId","BankPartnerId","BrokerageId","AcceptedAtUtc")
                VALUES({application},{planVersion},{relationship},{bank},{brokerage},{now});
            """);
        db.LeaseContracts.Add(new LeaseContractRow{Id=contract,TenantUserId=tenant,OwnerUserId=owner,PropertyId=Guid.NewGuid(),
            CreditApplicationId=application,BankLoanPlanId=planId,BankLoanPlanVersion=version,Status=LeaseContractStatus.Active,CreatedAtUtc=now,UpdatedAtUtc=now});
        db.LeaseContractTerms.Add(new LeaseContractTermsRow{ContractId=contract,Calendar="Persian",PersianStartYear=1405,PersianStartMonth=7,
            PersianStartDay=1,TermMonths=12,CashDepositRial=3_000_000_000m,MonthlyRentRial=0,FullDepositEquivalentRial=3_000_000_000m,
            OwnerBeneficiaryId=$"fixture-owner-{owner:D}",BankBeneficiaryId=$"fixture-bank-{bank:D}",SourceReference=$"fixture-terms-{contract:D}",CapturedAtUtc=now});
        for(var month=1;month<=12;month++)
            db.LeaseContractScheduleMonths.Add(new LeaseContractScheduleMonthRow{ContractId=contract,ContractMonthNumber=month,
                DueAtUtc=now.AddDays(5).AddMonths(month-1),OwnerPaymentRial=90_000_000m,BankInterestRial=10_000_000m});
        await db.SaveChangesAsync();
        return contract;
    }

    internal sealed class TestDbFactory(string connection):IDbContextFactory<CharkhooneDbContext>
    {
        public CharkhooneDbContext CreateDbContext()=>new(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(connection).Options);
        public Task<CharkhooneDbContext> CreateDbContextAsync(CancellationToken cancellationToken=default)=>Task.FromResult(CreateDbContext());
    }
    private sealed class FixtureTermsAuthority:IEfMonthlyLegTermsAuthority
    {
        public MonthlyLegBaseFacts? LastFacts {get;set;}
        public MonthlyLegApprovedTerms? Approval {get;set;}
        public Task<MonthlyLegApprovedTerms?> ReadApprovedTermsAsync(CharkhooneDbContext db,MonthlyLegBaseFacts facts,CancellationToken ct){
            Assert.NotNull(db.Database.CurrentTransaction);
            LastFacts=facts;return Task.FromResult(Approval);
        }
    }
    private sealed class FixtureFundsAuthority:IEfMonthlyLegFundsAuthority
    {
        public MonthlyLegFundsReservation? Reservation {get;set;}
        public Task<MonthlyLegFundsReservation?> ReadCurrentReservationAsync(CharkhooneDbContext db,MonthlyPaymentLegPlan plan,Guid payoutLegId,CancellationToken ct){
            Assert.NotNull(db.Database.CurrentTransaction);return Task.FromResult(Reservation);
        }
    }
    internal sealed class FixtureExecutionAuthority(ApprovedPaymentIntent i):IEfApprovedPaymentAuthority
    {
        public Task<ApprovedPaymentIntent?> ReadAuthorizedAsync(CharkhooneDbContext db,Guid id,CancellationToken ct)=>
            Task.FromResult<ApprovedPaymentIntent?>(id==i.InstructionId?i:null);
    }
    internal sealed class FixtureAccounting:IEfApprovedPaymentFinalizer
    {
        public Task<ApprovedPaymentFinalization> FinalizeAsync(CharkhooneDbContext db,ApprovedPaymentIntent intent,
            PaymentExecutionEvidence evidence,DateTimeOffset now,CancellationToken ct)
        {
            var debit=Guid.NewGuid();var credit=Guid.NewGuid();var journal=Guid.NewGuid();
            var prefix="fixture-leg:"+intent.InstructionId.ToString("D");
            db.LedgerAccounts.AddRange(new LedgerAccountRow{Id=debit,Code=prefix+":debit",Name="Fixture debit",Currency="IRR",CreatedAtUtc=now,ContractId=intent.ContractId},
                new LedgerAccountRow{Id=credit,Code=prefix+":credit",Name="Fixture credit",Currency="IRR",CreatedAtUtc=now,ContractId=intent.ContractId});
            db.JournalEntries.Add(new JournalEntryRow{Id=journal,ReferenceType="ApprovedPaymentIntent",ReferenceId=intent.InstructionId,
                IdempotencyKey=EfApprovedPaymentExecutionStore.JournalKey(intent.InstructionId),Description="Fixture-only collection journal",OccurredAtUtc=now,PostedAtUtc=now});
            db.JournalLines.AddRange(new JournalLineRow{Id=Guid.NewGuid(),JournalEntryId=journal,LedgerAccountId=debit,DebitRial=intent.AmountRial},
                new JournalLineRow{Id=Guid.NewGuid(),JournalEntryId=journal,LedgerAccountId=credit,CreditRial=intent.AmountRial});
            return Task.FromResult(new ApprovedPaymentFinalization(true,journal));
        }
    }
}
