using Charkhoone.Application.IdentityMessaging;

namespace Charkhoone.Infrastructure.IdentityMessaging;

// Server-only response to the trusted issuer, not a public API contract.
// Provider acceptance is not handset delivery, phone ownership or successful login.
public enum OtpDeliveryStatus { NotAdmitted, AwaitingCode, SendUnconfirmed, Expired, StateUnconfirmed }
public sealed record OtpDeliveryReceipt(OtpDeliveryStatus Status, Guid? ChallengeId = null, long? Revision = null);

// Deliberately not registered in DI or exposed as an endpoint. Only an authenticated
// issuer adapter may supply a binding resolved from its own session and identity lookup.
public sealed class OtpDeliveryCoordinator(PostgresOtpChallengeStore store, IOtpSmsTransport transport)
{
    private static readonly OtpChallengePolicy Policy = new(6, TimeSpan.FromMinutes(2), 5);

    public async Task<OtpDeliveryReceipt> IssueAsync(OtpBinding issuerBinding, CancellationToken ct = default)
    {
        var issued = await store.IssueAsync(issuerBinding, Policy, ct);
        return await DeliverAsync(issued, ct);
    }

    public async Task<OtpDeliveryReceipt> ResendAsync(Guid previousId, long expectedRevision,
        OtpBinding issuerBinding, CancellationToken ct = default)
    {
        var issued = await store.ResendAsync(previousId, expectedRevision, issuerBinding, Policy, ct);
        return await DeliverAsync(issued, ct);
    }

    private async Task<OtpDeliveryReceipt> DeliverAsync(IssuedOtpChallenge? issued, CancellationToken ct)
    {
        // A failed/uncertain issue commit never reaches this point with a code.
        if (issued is null) return new(OtpDeliveryStatus.NotAdmitted);

        var challenge = issued.Challenge;
        // No retry, even after cancellation, exception or lost provider acknowledgement.
        // On interruption the persisted PendingSend row remains unverifiable.
        var acknowledgement = await transport.SendAsync(challenge.Binding.Mobile, issued.Code, ct);
        var recorded = await store.RecordSendAsync(challenge.Id, challenge.Binding,
            challenge.Revision, acknowledgement, ct);

        return recorded switch
        {
            OtpStoreResult.SendRecorded when acknowledgement.Status == OtpSmsStatus.Accepted
                && acknowledgement.ProviderMessageId > 0 =>
                new(OtpDeliveryStatus.AwaitingCode, challenge.Id, challenge.Revision + 1),
            OtpStoreResult.SendRecorded =>
                new(OtpDeliveryStatus.SendUnconfirmed, challenge.Id, challenge.Revision + 1),
            OtpStoreResult.Expired =>
                new(OtpDeliveryStatus.Expired, challenge.Id, challenge.Revision + 1),
            _ => new(OtpDeliveryStatus.StateUnconfirmed),
        };
    }

    // ConsumptionCommitted is only server-side evidence. The issuer must revalidate
    // the same session, account and purpose and handle its own finalization safely.
    public Task<OtpStoreResult> VerifyAsync(Guid challengeId, long expectedRevision,
        OtpBinding issuerBinding, string? code, CancellationToken ct = default) =>
        store.VerifyAsync(challengeId, issuerBinding, expectedRevision, code, ct);
}
