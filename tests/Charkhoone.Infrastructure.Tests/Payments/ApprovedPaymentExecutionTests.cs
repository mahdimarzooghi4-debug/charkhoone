using Charkhoone.Application.Payments;
using Xunit;

namespace Charkhoone.Infrastructure.Tests.Payments;

public sealed class ApprovedPaymentExecutionTests
{
    private static ApprovedPaymentIntent Intent(ApprovedPaymentPurpose purpose,PaymentPartyKind from,PaymentPartyKind to,ProviderPaymentMode mode)=>
        new(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),purpose,new(from,Guid.NewGuid(),Guid.NewGuid()),new(to,Guid.NewGuid(),Guid.NewGuid()),120000m,"IRR","fixture-provider",mode);
    [Theory]
    [InlineData(ApprovedPaymentPurpose.TenantContribution,PaymentPartyKind.Tenant,PaymentPartyKind.CharKhooneSettlement,ProviderPaymentMode.GatewayCollection)]
    [InlineData(ApprovedPaymentPurpose.TenantMonthly,PaymentPartyKind.Tenant,PaymentPartyKind.CharKhooneSettlement,ProviderPaymentMode.GatewayCollection)]
    [InlineData(ApprovedPaymentPurpose.OrganizationShare,PaymentPartyKind.Organization,PaymentPartyKind.CharKhooneSettlement,ProviderPaymentMode.GatewayCollection)]
    [InlineData(ApprovedPaymentPurpose.BankFunding,PaymentPartyKind.Bank,PaymentPartyKind.Brokerage,ProviderPaymentMode.AuthorizedTransfer)]
    [InlineData(ApprovedPaymentPurpose.OwnerPayout,PaymentPartyKind.CharKhooneSettlement,PaymentPartyKind.Owner,ProviderPaymentMode.AuthorizedTransfer)]
    [InlineData(ApprovedPaymentPurpose.BankRemittance,PaymentPartyKind.CharKhooneSettlement,PaymentPartyKind.Bank,ProviderPaymentMode.AuthorizedTransfer)]
    [InlineData(ApprovedPaymentPurpose.BrokeragePlacement,PaymentPartyKind.CharKhooneSettlement,PaymentPartyKind.Brokerage,ProviderPaymentMode.AuthorizedTransfer)]
    [InlineData(ApprovedPaymentPurpose.BrokerageReturn,PaymentPartyKind.Brokerage,PaymentPartyKind.CharKhooneSettlement,ProviderPaymentMode.AuthorizedTransfer)]
    [InlineData(ApprovedPaymentPurpose.MembershipFee,PaymentPartyKind.Tenant,PaymentPartyKind.CharKhooneRevenue,ProviderPaymentMode.GatewayCollection)]
    public void Approved_routes_are_exact(ApprovedPaymentPurpose purpose,PaymentPartyKind from,PaymentPartyKind to,ProviderPaymentMode mode){
        var i=Intent(purpose,from,to,mode);
        Assert.True(ApprovedPaymentRouting.IsValid(i));
        Assert.False(ApprovedPaymentRouting.IsValid(i with{Destination=i.Destination with{Kind=from}}));
        Assert.False(ApprovedPaymentRouting.IsValid(i with{AmountRial=1.5m}));
        Assert.False(ApprovedPaymentRouting.IsValid(i with{ApprovalId=Guid.Empty}));
        Assert.False(ApprovedPaymentRouting.IsValid(i with{Currency="USD"}));
        Assert.False(ApprovedPaymentRouting.IsValid(i with{Provider="development-mock"}));
    }

    [Fact]
    public void Aggregate_profit_has_its_own_route_and_no_lease_contract(){
        var perContract=Intent(ApprovedPaymentPurpose.BrokerageReturn,PaymentPartyKind.Brokerage,PaymentPartyKind.CharKhooneSettlement,ProviderPaymentMode.AuthorizedTransfer);
        var aggregate=perContract with{Purpose=ApprovedPaymentPurpose.BrokerageMonthlyProfitReturn,ContractId=null};
        Assert.True(ApprovedPaymentRouting.IsValid(perContract));
        Assert.False(ApprovedPaymentRouting.IsValid(perContract with{ContractId=null}));
        Assert.True(ApprovedPaymentRouting.IsValid(aggregate));
        Assert.False(ApprovedPaymentRouting.IsValid(aggregate with{ContractId=perContract.ContractId}));
        Assert.False(ApprovedPaymentRouting.IsValid(aggregate with{ContractId=Guid.Empty}));
        Assert.False(ApprovedPaymentRouting.IsValid(aggregate with{ApprovalId=aggregate.InstructionId}));
        Assert.False(ApprovedPaymentRouting.IsValid(aggregate with{Source=aggregate.Source with{Kind=PaymentPartyKind.Bank}}));
        Assert.False(ApprovedPaymentRouting.IsValid(aggregate with{Destination=aggregate.Destination with{Kind=PaymentPartyKind.CharKhooneRevenue}}));
        Assert.False(ApprovedPaymentRouting.IsValid(aggregate with{Mode=ProviderPaymentMode.GatewayCollection}));
        Assert.False(ApprovedPaymentRouting.IsValid(aggregate with{AmountRial=0}));
        Assert.Equal((ProviderPaymentAccountUse.TransferDebit,ProviderPaymentAccountUse.TransferCredit),ProviderAccountBindingPolicy.UsesFor(aggregate));
    }

    [Fact]
    public async Task First_submission_uncertain_then_query_never_resends_and_only_exact_confirmation_posts(){
        var i=Intent(ApprovedPaymentPurpose.BankFunding,PaymentPartyKind.Bank,PaymentPartyKind.Brokerage,ProviderPaymentMode.AuthorizedTransfer);
        var store=new FixtureStore(i);var provider=new FixtureProvider{WrongDestination=true};
        var service=new ApprovedPaymentExecutionService(store,provider);
        Assert.Equal(PaymentExecutionOutcome.Pending,await service.ExecuteAsync(i.InstructionId));
        Assert.Equal(1,provider.Submissions);Assert.Equal(0,store.Postings);
        provider.WrongDestination=false;store.CanRecord=false;
        Assert.Equal(PaymentExecutionOutcome.Pending,await service.ExecuteAsync(i.InstructionId));
        Assert.Equal(1,provider.Submissions);Assert.Equal(1,provider.Queries);Assert.Equal(0,store.Postings);
        store.CanRecord=true;
        Assert.Equal(PaymentExecutionOutcome.Reconciled,await service.ExecuteAsync(i.InstructionId));
        Assert.Equal(PaymentExecutionOutcome.Reconciled,await service.ExecuteAsync(i.InstructionId));
        Assert.Equal(1,provider.Submissions);Assert.Equal(2,provider.Queries);Assert.Equal(1,store.Postings);
        Assert.All(provider.Keys,k=>Assert.Equal(ApprovedPaymentRouting.IdempotencyKey(i.InstructionId),k));
    }

    [Fact]
    public async Task Invalid_route_or_unverified_adapter_blocks_without_provider_call(){
        var i=Intent(ApprovedPaymentPurpose.BankFunding,PaymentPartyKind.Bank,PaymentPartyKind.CharKhooneSettlement,ProviderPaymentMode.AuthorizedTransfer);
        var provider=new FixtureProvider();
        Assert.Equal(PaymentExecutionOutcome.Blocked,await new ApprovedPaymentExecutionService(new FixtureStore(i),provider).ExecuteAsync(i.InstructionId));
        i=i with{Destination=i.Destination with{Kind=PaymentPartyKind.Brokerage}};provider.Idempotent=false;
        Assert.Equal(PaymentExecutionOutcome.Blocked,await new ApprovedPaymentExecutionService(new FixtureStore(i),provider).ExecuteAsync(i.InstructionId));
        Assert.Equal(0,provider.Submissions);
    }

    private sealed class FixtureStore(ApprovedPaymentIntent intent):IApprovedPaymentExecutionStore{
        private bool _claimed;private bool _terminal;
        public bool CanRecord=true;public int Postings;
        public Task<PaymentExecutionClaim> ClaimAsync(Guid id,string configuredProvider,IReadOnlySet<ProviderPaymentMode> supportedModes,CancellationToken ct){
            if(id!=intent.InstructionId||configuredProvider!=intent.Provider||!supportedModes.Contains(intent.Mode)||!ApprovedPaymentRouting.IsValid(intent))return Task.FromResult(new PaymentExecutionClaim(PaymentExecutionClaimKind.MissingOrUnauthorized,null));
            if(_terminal)return Task.FromResult(new PaymentExecutionClaim(PaymentExecutionClaimKind.Terminal,intent,PaymentExecutionOutcome.Reconciled));
            var kind=_claimed?PaymentExecutionClaimKind.QueryExisting:PaymentExecutionClaimKind.FirstSubmission;_claimed=true;
            return Task.FromResult(new PaymentExecutionClaim(kind,intent));
        }
        public Task<bool> RecordAsync(ApprovedPaymentIntent expected,PaymentExecutionEvidence evidence,CancellationToken ct){
            Assert.Equal(intent,expected);
            if(!CanRecord)return Task.FromResult(false);
            if(evidence.Status==ProviderExecutionStatus.Confirmed){Postings++;_terminal=true;}
            return Task.FromResult(true);
        }
    }
    private sealed class FixtureProvider:IApprovedPaymentProvider{
        public string Provider=>"fixture-provider";public bool Idempotent=true;public bool GuaranteesIdempotentSubmission=>Idempotent;
        public bool WrongDestination;public int Submissions,Queries;public List<string> Keys=[];
        public bool Supports(ProviderPaymentMode mode)=>true;
        private ProviderPaymentResult Result(ProviderPaymentRequest r){
            Keys.Add(r.IdempotencyKey);return new(ProviderExecutionStatus.Confirmed,Provider,r.IdempotencyKey,
                r.Intent.Source.VerifiedAccountBindingId,WrongDestination?Guid.NewGuid():r.Intent.Destination.VerifiedAccountBindingId,r.Intent.AmountRial,r.Intent.Currency,"fixture-reference");
        }
        public Task<ProviderPaymentResult> SubmitAsync(ProviderPaymentRequest request,CancellationToken ct){Submissions++;return Task.FromResult(Result(request));}
        public Task<ProviderPaymentResult> QueryAsync(ProviderPaymentRequest request,CancellationToken ct){Queries++;return Task.FromResult(Result(request));}
    }
}
