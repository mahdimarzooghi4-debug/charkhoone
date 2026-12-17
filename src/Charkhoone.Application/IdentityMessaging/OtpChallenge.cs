using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Charkhoone.Application.IdentityMessaging;

// Internal issuer-only security kernel. Never serialize these objects to a client.
// A transition is merely a candidate until committed by an authoritative atomic store.
public enum OtpPurpose { Registration, Login, InitialPassword, PasswordRecovery, PasswordChange }
public enum OtpChallengeState { PendingSend, AwaitingCode, SendUnconfirmed, Consumed, Exhausted, Expired, Superseded }
public enum OtpTransitionResult { Rejected, Stale, SendRecorded, Incorrect, Exhausted, Expired, ConsumeCandidate }

public sealed class OtpChallengePolicy
{
    // Explicit policy inputs; no default lifetime, code length or attempt count.
    // Technical bounds: at least six decimal digits and at most transport's 64.
    public OtpChallengePolicy(int codeLength, TimeSpan lifetime, int maxAttempts)
    {
        if (codeLength is < 6 or > 64 || lifetime <= TimeSpan.Zero || maxAttempts < 1)
            throw new ArgumentOutOfRangeException(nameof(codeLength), "Invalid OTP policy.");
        CodeLength = codeLength;
        Lifetime = lifetime;
        MaxAttempts = maxAttempts;
    }
    public int CodeLength { get; }
    public TimeSpan Lifetime { get; }
    public int MaxAttempts { get; }
}

// The subject must come from a trusted issuer lookup, not a caller's assertion.
// For registration only it is null; this is NOT permission to create or link an account.
public sealed record OtpBinding(string Realm, string ClientId, string AuthenticationSessionId,
    OtpPurpose Purpose, string? Subject, string Mobile);

public sealed class OtpChallenge
{
    internal OtpChallenge(Guid id, OtpBinding binding, DateTimeOffset expiresAt, int codeLength,
        int maxAttempts, string keyId, byte[] digest, OtpChallengeState state, int attempts, long revision)
    {
        Id = id;
        Binding = binding;
        ExpiresAt = expiresAt;
        CodeLength = codeLength;
        MaxAttempts = maxAttempts;
        KeyId = keyId;
        Digest = (byte[])digest.Clone();
        State = state;
        Attempts = attempts;
        Revision = revision;
    }

    public Guid Id { get; }
    public OtpBinding Binding { get; }
    public DateTimeOffset ExpiresAt { get; }
    public int CodeLength { get; }
    public int MaxAttempts { get; }
    public string KeyId { get; }
    internal byte[] Digest { get; }
    public OtpChallengeState State { get; }
    public int Attempts { get; }
    public long Revision { get; }

    internal OtpChallenge Advance(OtpChallengeState state, int attempts) =>
        new(Id, Binding, ExpiresAt, CodeLength, MaxAttempts, KeyId, Digest, state, attempts, checked(Revision + 1));
}

// The plaintext code is only returned at creation for delivery. Avoid record-generated ToString.
public sealed class IssuedOtpChallenge
{
    internal IssuedOtpChallenge(OtpChallenge challenge, string code)
    {
        Challenge = challenge;
        Code = code;
    }
    public OtpChallenge Challenge { get; }
    public string Code { get; }
    public override string ToString() => nameof(IssuedOtpChallenge);
}

public sealed record OtpTransition(OtpTransitionResult Result, OtpChallenge Challenge);

public sealed class OtpChallengeKernel : IDisposable
{
    private readonly byte[] _key;
    private readonly string _keyId;
    private bool _disposed;

    public OtpChallengeKernel(string keyId, ReadOnlySpan<byte> key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyId);
        if (key.Length < 32)
            throw new ArgumentException("OTP MAC key must contain at least 256 bits.", nameof(key));
        _keyId = keyId;
        _key = key.ToArray();
    }

    public IssuedOtpChallenge Issue(OtpBinding binding, OtpChallengePolicy policy, DateTimeOffset now)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(policy);
        if (!Valid(binding)) throw new ArgumentException("Invalid issuer binding.", nameof(binding));

        var id = Guid.NewGuid();
        var expiry = now.ToUniversalTime().Add(policy.Lifetime);
        var code = string.Create(policy.CodeLength, 0, static (span, _) =>
        {
            for (var i = 0; i < span.Length; i++)
                span[i] = (char)('0' + RandomNumberGenerator.GetInt32(10));
        });
        var digest = Compute(id, binding, expiry, policy.CodeLength, policy.MaxAttempts, code);
        var challenge = new OtpChallenge(id, binding, expiry, policy.CodeLength, policy.MaxAttempts,
            _keyId, digest, OtpChallengeState.PendingSend, 0, 0);
        return new IssuedOtpChallenge(challenge, code);
    }

    public OtpTransition RecordSend(OtpChallenge current, long expectedRevision,
        OtpSmsResult acknowledgement, DateTimeOffset now)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(acknowledgement);
        if (current.Revision != expectedRevision) return new(OtpTransitionResult.Stale, current);
        if (current.State != OtpChallengeState.PendingSend || current.KeyId != _keyId)
            return new(OtpTransitionResult.Rejected, current);
        if (now >= current.ExpiresAt)
            return new(OtpTransitionResult.Expired, current.Advance(OtpChallengeState.Expired, current.Attempts));
        var accepted = acknowledgement.Status == OtpSmsStatus.Accepted && acknowledgement.ProviderMessageId > 0;
        return new(OtpTransitionResult.SendRecorded, current.Advance(
            accepted ? OtpChallengeState.AwaitingCode : OtpChallengeState.SendUnconfirmed, current.Attempts));
    }

    public OtpTransition Verify(OtpChallenge current, long expectedRevision,
        OtpBinding binding, string? code, DateTimeOffset now)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(current);
        if (current.Revision != expectedRevision) return new(OtpTransitionResult.Stale, current);
        if (current.State != OtpChallengeState.AwaitingCode || current.KeyId != _keyId ||
            binding != current.Binding || !Valid(binding))
            return new(OtpTransitionResult.Rejected, current);
        if (now >= current.ExpiresAt)
            return new(OtpTransitionResult.Expired, current.Advance(OtpChallengeState.Expired, current.Attempts));
        if (current.Attempts >= current.MaxAttempts)
            return new(OtpTransitionResult.Exhausted, current.Advance(OtpChallengeState.Exhausted, current.Attempts));

        var correct = false;
        if (code is not null && code.Length == current.CodeLength && code.All(char.IsAsciiDigit))
        {
            var computed = Compute(current.Id, binding, current.ExpiresAt, current.CodeLength, current.MaxAttempts, code);
            try { correct = CryptographicOperations.FixedTimeEquals(computed, current.Digest); }
            finally { CryptographicOperations.ZeroMemory(computed); }
        }
        // Incorrect format also consumes an attempt. A valid code never succeeds after exhaustion.
        var attempts = checked(current.Attempts + 1);
        if (correct)
            return new(OtpTransitionResult.ConsumeCandidate, current.Advance(OtpChallengeState.Consumed, attempts));
        var exhausted = attempts >= current.MaxAttempts;
        return new(exhausted ? OtpTransitionResult.Exhausted : OtpTransitionResult.Incorrect,
            current.Advance(exhausted ? OtpChallengeState.Exhausted : OtpChallengeState.AwaitingCode, attempts));
    }

    // Internal persistence-only check. No code or digest is exposed to a client.
    internal bool CanReplaceWithDifferentCode(OtpChallenge prior, string candidate)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (prior.KeyId != _keyId || candidate.Length != prior.CodeLength)
            return false;
        var digest = Compute(prior.Id, prior.Binding, prior.ExpiresAt, prior.CodeLength, prior.MaxAttempts, candidate);
        try { return !CryptographicOperations.FixedTimeEquals(digest, prior.Digest); }
        finally { CryptographicOperations.ZeroMemory(digest); }
    }

    private byte[] Compute(Guid id, OtpBinding binding, DateTimeOffset expiresAt, int codeLength,
        int maxAttempts, string code)
    {
        // Unambiguous ordered encoding, domain separation, bound policy and issuer context.
        var payload = JsonSerializer.SerializeToUtf8Bytes(new object?[]
        {
            "charkhoone-otp-mac-v1", _keyId, id.ToString("D"), binding.Realm, binding.ClientId,
            binding.AuthenticationSessionId, (int)binding.Purpose, binding.Subject, binding.Mobile,
            expiresAt.UtcTicks, codeLength, maxAttempts, code,
        });
        try { return HMACSHA256.HashData(_key, payload); }
        finally { CryptographicOperations.ZeroMemory(payload); }
    }

    private static bool Valid(OtpBinding? b) =>
        b is not null && !string.IsNullOrWhiteSpace(b.Realm) && !string.IsNullOrWhiteSpace(b.ClientId) &&
        !string.IsNullOrWhiteSpace(b.AuthenticationSessionId) && Enum.IsDefined(b.Purpose) &&
        (b.Purpose == OtpPurpose.Registration ? b.Subject is null : !string.IsNullOrWhiteSpace(b.Subject)) &&
        b.Mobile is not null && b.Mobile.Length == 11 && b.Mobile.StartsWith("09", StringComparison.Ordinal) &&
        b.Mobile.All(char.IsAsciiDigit);

    public void Dispose()
    {
        if (_disposed) return;
        CryptographicOperations.ZeroMemory(_key);
        _disposed = true;
    }
}
