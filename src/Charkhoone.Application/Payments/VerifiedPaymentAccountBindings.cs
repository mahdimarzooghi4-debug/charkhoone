namespace Charkhoone.Application.Payments;

// Identity and capability are distinct from a bank/account identifier. A
// verified collection merchant cannot be substituted for an authorized debit
// account, and platform revenue is not a settlement/custody account.
public enum ProviderPaymentAccountUse { CollectionPayer, CollectionMerchant, TransferDebit, TransferCredit }

public sealed record ProviderAccountEnrollment(
    Guid BindingId, Guid AuthorizationId, PaymentPartyKind PartyKind, Guid PartyId,
    string Provider, ProviderPaymentAccountUse Use, string AccountAlias, string VerificationQueryReference,
    DateTimeOffset AuthorizedAtUtc, DateTimeOffset AuthorizationExpiresAtUtc);

public sealed record ProviderAccountVerificationProof(
    bool Confirmed, bool OwnershipVerified,
    Guid BindingId, Guid AuthorizationId, PaymentPartyKind PartyKind, Guid PartyId,
    string Provider, ProviderPaymentAccountUse Use, string AccountAlias, string VerificationQueryReference,
    string EvidenceReference, DateTimeOffset VerifiedAtUtc, DateTimeOffset EvidenceExpiresAtUtc);

public sealed record ProviderAccountRevocation(
    Guid BindingId, Guid DecisionId, Guid PartyId, PaymentPartyKind PartyKind, string Provider);

public sealed record VerifiedProviderAccountBinding(
    Guid BindingId, PaymentPartyKind PartyKind, Guid PartyId, string Provider,
    ProviderPaymentAccountUse Use, DateTimeOffset VerifiedAtUtc, DateTimeOffset ExpiresAtUtc);

public enum ProviderAccountBindingOutcome { Blocked, Indeterminate, Verified, Existing }

/// <summary>
/// A real implementation queries previously issued verification evidence via
/// an authenticated provider channel (verified signature/server-to-server API)
/// and independently verifies legal ownership and allowed account use. It
/// never creates a paid verification, collects bank credentials from the user,
/// invents a proof from a supplied account string or initiates a payment.
/// No production adapter is supplied by this slice.
/// </summary>
public interface IProviderAccountVerificationAdapter
{
    string Provider { get; }
    bool GuaranteesAuthenticatedReadOnlyQuery { get; }
    Task<ProviderAccountVerificationProof> QueryVerifiedAsync(ProviderAccountEnrollment exactEnrollment, CancellationToken ct);
}

public static class ProviderAccountBindingPolicy
{
    public static bool IsAllowedUse(PaymentPartyKind party, ProviderPaymentAccountUse use) => (party,use) switch
    {
        (PaymentPartyKind.Tenant or PaymentPartyKind.Organization, ProviderPaymentAccountUse.CollectionPayer) => true,
        (PaymentPartyKind.CharKhooneRevenue or PaymentPartyKind.CharKhooneSettlement, ProviderPaymentAccountUse.CollectionMerchant) => true,
        (PaymentPartyKind.CharKhooneSettlement or PaymentPartyKind.Bank or PaymentPartyKind.Brokerage, ProviderPaymentAccountUse.TransferDebit or ProviderPaymentAccountUse.TransferCredit) => true,
        (PaymentPartyKind.Owner, ProviderPaymentAccountUse.TransferCredit) => true,
        _ => false,
    };

    public static (ProviderPaymentAccountUse Source,ProviderPaymentAccountUse Destination)? UsesFor(ApprovedPaymentIntent intent)
    {
        if (!ApprovedPaymentRouting.IsValid(intent)) return null;
        return intent.Mode switch
        {
            ProviderPaymentMode.GatewayCollection => (ProviderPaymentAccountUse.CollectionPayer,ProviderPaymentAccountUse.CollectionMerchant),
            ProviderPaymentMode.AuthorizedTransfer => (ProviderPaymentAccountUse.TransferDebit,ProviderPaymentAccountUse.TransferCredit),
            _ => null,
        };
    }

    public static bool ValidProvider(string? value) => value is {Length: > 0 and <=128} &&
        value.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_' or '.') &&
        !string.Equals(value,"unavailable",StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(value,"development-mock",StringComparison.OrdinalIgnoreCase);

    // Registry receives opaque provider aliases, never plaintext account/card
    // numbers or credentials. Persist only domain-separated HMACs. Provider-specific
    // formats must be reviewed before a real adapter is enabled.
    public static bool ValidAccountAlias(string? value) => ValidOpaqueReference(value) &&
        !value!.All(char.IsAsciiDigit) &&
        !(value.Length==26 && value.StartsWith("IR",StringComparison.OrdinalIgnoreCase) && value[2..].All(char.IsAsciiDigit));

    public static bool ValidOpaqueReference(string? value) => value is { Length: >=8 and <=256 } &&
        value.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_' or '.' or ':');

    public static bool ValidEnrollment(ProviderAccountEnrollment enrollment, DateTimeOffset now) =>
        enrollment.BindingId != Guid.Empty && enrollment.AuthorizationId != Guid.Empty && enrollment.PartyId != Guid.Empty &&
        ValidProvider(enrollment.Provider) && IsAllowedUse(enrollment.PartyKind,enrollment.Use) &&
        ValidAccountAlias(enrollment.AccountAlias) && ValidOpaqueReference(enrollment.VerificationQueryReference) &&
        enrollment.AuthorizedAtUtc <= now && now < enrollment.AuthorizationExpiresAtUtc &&
        enrollment.AuthorizationExpiresAtUtc > enrollment.AuthorizedAtUtc;

    public static DateTimeOffset? ExactProofExpiry(ProviderAccountEnrollment e, ProviderAccountVerificationProof? p, DateTimeOffset now)
    {
        if (!ValidEnrollment(e,now) || p is null || !p.Confirmed || !p.OwnershipVerified ||
            p.BindingId != e.BindingId || p.AuthorizationId != e.AuthorizationId ||
            p.PartyKind != e.PartyKind || p.PartyId != e.PartyId || p.Provider != e.Provider || p.Use != e.Use ||
            p.AccountAlias != e.AccountAlias || p.VerificationQueryReference != e.VerificationQueryReference ||
            !ValidOpaqueReference(p.EvidenceReference) || p.VerifiedAtUtc < e.AuthorizedAtUtc ||
            p.VerifiedAtUtc > now || p.EvidenceExpiresAtUtc <= now || p.EvidenceExpiresAtUtc <= p.VerifiedAtUtc)
            return null;
        return p.EvidenceExpiresAtUtc < e.AuthorizationExpiresAtUtc ? p.EvidenceExpiresAtUtc : e.AuthorizationExpiresAtUtc;
    }
}
