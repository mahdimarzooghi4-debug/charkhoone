namespace Charkhoone.Application.IdentityMessaging;

// Transport-only result: Accepted is provider acknowledgement, not delivery, verification or login.
public enum OtpSmsStatus { Unavailable, InvalidInput, Unconfirmed, Accepted }

public sealed record OtpSmsResult(OtpSmsStatus Status, long? ProviderMessageId = null);

public interface IOtpSmsTransport
{
    // Only an authenticated server-side challenge orchestrator may call this contract.
    // The transport does not generate codes, grant access, or decide retry policy.
    Task<OtpSmsResult> SendAsync(string mobile, string code, CancellationToken cancellationToken = default);
}
