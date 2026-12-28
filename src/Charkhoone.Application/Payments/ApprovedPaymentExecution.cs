using System.Security.Cryptography;
using System.Text;

namespace Charkhoone.Application.Payments;

// Canonical directions approved in the acceptance workshop. CharKhooneSettlement
// denotes a verified, segregated settlement account, not platform revenue.
public enum PaymentPartyKind { Tenant, Organization, Bank, Brokerage, Owner, CharKhooneSettlement, CharKhooneRevenue }
public enum ApprovedPaymentPurpose
{
    TenantContribution, TenantMonthly, OrganizationShare, BankFunding,
    OwnerPayout, BankRemittance, BrokeragePlacement, BrokerageReturn, MembershipFee,
    BrokerageMonthlyProfitReturn, BrokeragePlatformRevenue,
}
public enum ProviderPaymentMode { GatewayCollection, AuthorizedTransfer }
public sealed record PaymentPartyBinding(PaymentPartyKind Kind, Guid PartyId, Guid VerifiedAccountBindingId);
public sealed record ApprovedPaymentIntent(
    Guid InstructionId, Guid ApprovalId, Guid? ContractId, ApprovedPaymentPurpose Purpose,
    PaymentPartyBinding Source, PaymentPartyBinding Destination, decimal AmountRial,
    string Currency, string Provider, ProviderPaymentMode Mode);

public static class ApprovedPaymentRouting
{
    public static bool IsValid(ApprovedPaymentIntent i)
    {
        if(i.InstructionId==Guid.Empty||i.ApprovalId==Guid.Empty||i.Source.PartyId==Guid.Empty||
            i.Destination.PartyId==Guid.Empty||i.Source.VerifiedAccountBindingId==Guid.Empty||
            i.Destination.VerifiedAccountBindingId==Guid.Empty||i.Source.VerifiedAccountBindingId==i.Destination.VerifiedAccountBindingId||
            i.AmountRial<=0||i.AmountRial!=decimal.Truncate(i.AmountRial)||i.Currency!="IRR"||
            string.IsNullOrWhiteSpace(i.Provider)||i.Provider.Length>128||
            string.Equals(i.Provider,"unavailable",StringComparison.OrdinalIgnoreCase)||
            string.Equals(i.Provider,"development-mock",StringComparison.OrdinalIgnoreCase)||
            (i.Purpose is ApprovedPaymentPurpose.BrokerageMonthlyProfitReturn or ApprovedPaymentPurpose.BrokeragePlatformRevenue
                ?i.ContractId is not null||i.ApprovalId==i.InstructionId
                :i.Purpose!=ApprovedPaymentPurpose.MembershipFee&&(i.ContractId is null||i.ContractId==Guid.Empty)))return false;
        var route=(i.Source.Kind,i.Destination.Kind,i.Mode);
        return i.Purpose switch
        {
            ApprovedPaymentPurpose.TenantContribution or ApprovedPaymentPurpose.TenantMonthly =>
                route==(PaymentPartyKind.Tenant,PaymentPartyKind.CharKhooneSettlement,ProviderPaymentMode.GatewayCollection),
            ApprovedPaymentPurpose.OrganizationShare =>
                route==(PaymentPartyKind.Organization,PaymentPartyKind.CharKhooneSettlement,ProviderPaymentMode.GatewayCollection),
            ApprovedPaymentPurpose.BankFunding =>
                route==(PaymentPartyKind.Bank,PaymentPartyKind.Brokerage,ProviderPaymentMode.AuthorizedTransfer),
            ApprovedPaymentPurpose.OwnerPayout =>
                route==(PaymentPartyKind.CharKhooneSettlement,PaymentPartyKind.Owner,ProviderPaymentMode.AuthorizedTransfer),
            ApprovedPaymentPurpose.BankRemittance =>
                route==(PaymentPartyKind.CharKhooneSettlement,PaymentPartyKind.Bank,ProviderPaymentMode.AuthorizedTransfer),
            ApprovedPaymentPurpose.BrokeragePlacement =>
                route==(PaymentPartyKind.CharKhooneSettlement,PaymentPartyKind.Brokerage,ProviderPaymentMode.AuthorizedTransfer),
            ApprovedPaymentPurpose.BrokerageReturn or ApprovedPaymentPurpose.BrokerageMonthlyProfitReturn =>
                route==(PaymentPartyKind.Brokerage,PaymentPartyKind.CharKhooneSettlement,ProviderPaymentMode.AuthorizedTransfer),
            ApprovedPaymentPurpose.BrokeragePlatformRevenue =>
                route==(PaymentPartyKind.Brokerage,PaymentPartyKind.CharKhooneRevenue,ProviderPaymentMode.GatewayCollection),
            ApprovedPaymentPurpose.MembershipFee =>
                route==(PaymentPartyKind.Tenant,PaymentPartyKind.CharKhooneRevenue,ProviderPaymentMode.GatewayCollection),
            _=>false,
        };
    }

    // One stable external key for one canonical persisted instruction. No caller
    // can create a replacement key by changing the amount or panel.
    public static string IdempotencyKey(Guid instructionId)
    {
        if(instructionId==Guid.Empty)throw new ArgumentException("Canonical instruction is required.",nameof(instructionId));
        return "ck-payment-v1-"+Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(instructionId.ToString("D")))).ToLowerInvariant();
    }
}

public enum PaymentExecutionClaimKind { MissingOrUnauthorized, FirstSubmission, QueryExisting, Terminal }
public enum ProviderExecutionStatus { Pending, Confirmed, DefinitiveFailure, Indeterminate }
public enum PaymentExecutionOutcome { Blocked, Pending, Reconciled, Failed }
public sealed record PaymentExecutionClaim(PaymentExecutionClaimKind Kind, ApprovedPaymentIntent? Intent,
    PaymentExecutionOutcome? TerminalOutcome=null);
public sealed record ProviderPaymentRequest(ApprovedPaymentIntent Intent,string IdempotencyKey);
public sealed record ProviderPaymentResult(ProviderExecutionStatus Status,string Provider,string? IdempotencyKey,
    Guid? SourceAccountBindingId,Guid? DestinationAccountBindingId,decimal? AmountRial,string? Currency,string? ExternalReference);
public sealed record PaymentExecutionEvidence(Guid InstructionId,string IdempotencyKey,ProviderExecutionStatus Status,
    string Provider,string? ExternalReference);

// The durable implementation must atomically lock the already-authorized
// canonical instruction, validate live capabilities + binding and reserve
// first submission only for the given configured provider and supported mode before returning it. Replays always query, never create
// a second transfer. It is not authoritative to accept arbitrary amounts from
// HTTP. Completion must atomically persist provider confirmation and the
// existing balanced accounting transaction/outbox, not a second ledger.
public interface IApprovedPaymentExecutionStore
{
    Task<PaymentExecutionClaim> ClaimAsync(Guid instructionId,string configuredProvider,IReadOnlySet<ProviderPaymentMode> supportedModes,CancellationToken ct);
    Task<bool> RecordAsync(ApprovedPaymentIntent expected,PaymentExecutionEvidence evidence,CancellationToken ct);
}

public interface IApprovedPaymentProvider
{
    string Provider {get;}
    bool GuaranteesIdempotentSubmission {get;}
    bool Supports(ProviderPaymentMode mode);
    Task<ProviderPaymentResult> SubmitAsync(ProviderPaymentRequest request,CancellationToken ct);
    Task<ProviderPaymentResult> QueryAsync(ProviderPaymentRequest request,CancellationToken ct);
}

// No public endpoint or provider is registered by this foundation. The
// production store and provider adapters must be separately verified.
public sealed class ApprovedPaymentExecutionService(IApprovedPaymentExecutionStore store,IApprovedPaymentProvider provider)
{
    public async Task<PaymentExecutionOutcome> ExecuteAsync(Guid instructionId,CancellationToken ct=default)
    {
        if(instructionId==Guid.Empty||!provider.GuaranteesIdempotentSubmission||string.IsNullOrWhiteSpace(provider.Provider))return PaymentExecutionOutcome.Blocked;
        var supported=Enum.GetValues<ProviderPaymentMode>().Where(provider.Supports).ToHashSet();
        if(supported.Count==0)return PaymentExecutionOutcome.Blocked;
        var claim=await store.ClaimAsync(instructionId,provider.Provider,supported,ct);
        if(claim.Intent is not { } intent||intent.InstructionId!=instructionId||!ApprovedPaymentRouting.IsValid(intent)||
            claim.Kind==PaymentExecutionClaimKind.MissingOrUnauthorized)return PaymentExecutionOutcome.Blocked;
        if(claim.Kind==PaymentExecutionClaimKind.Terminal)
            return claim.TerminalOutcome is PaymentExecutionOutcome.Reconciled or PaymentExecutionOutcome.Failed
                ?claim.TerminalOutcome.Value:PaymentExecutionOutcome.Blocked;
        if(claim.Kind is not (PaymentExecutionClaimKind.FirstSubmission or PaymentExecutionClaimKind.QueryExisting)||
            provider.Provider!=intent.Provider||!provider.GuaranteesIdempotentSubmission||!provider.Supports(intent.Mode))
            return PaymentExecutionOutcome.Blocked;
        var key=ApprovedPaymentRouting.IdempotencyKey(instructionId);
        ProviderPaymentResult? response=null;
        try{
            var request=new ProviderPaymentRequest(intent,key);
            response=claim.Kind==PaymentExecutionClaimKind.FirstSubmission
                ?await provider.SubmitAsync(request,ct):await provider.QueryAsync(request,ct);
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(Exception){/* uncertain provider call: persisted claim is query-only on retry */}
        var exact=response is not null&&response.Provider==intent.Provider&&response.IdempotencyKey==key&&
            response.SourceAccountBindingId==intent.Source.VerifiedAccountBindingId&&
            response.DestinationAccountBindingId==intent.Destination.VerifiedAccountBindingId&&
            response.AmountRial==intent.AmountRial&&response.Currency==intent.Currency&&
            !string.IsNullOrWhiteSpace(response.ExternalReference)&&response.ExternalReference.Length<=256;
        var status=exact&&response!.Status is ProviderExecutionStatus.Confirmed or ProviderExecutionStatus.DefinitiveFailure
            ?response!.Status:ProviderExecutionStatus.Indeterminate;
        var evidence=new PaymentExecutionEvidence(instructionId,key,status,intent.Provider,exact?response!.ExternalReference:null);
        // Recording false (concurrency, unavailable ledger, changed authorization)
        // cannot become success; the same original intent remains query-only.
        if(!await store.RecordAsync(intent,evidence,ct))return PaymentExecutionOutcome.Pending;
        return status switch{
            ProviderExecutionStatus.Confirmed=>PaymentExecutionOutcome.Reconciled,
            ProviderExecutionStatus.DefinitiveFailure=>PaymentExecutionOutcome.Failed,
            _=>PaymentExecutionOutcome.Pending,
        };
    }
}
