using Charkhoone.Application.IdentityMessaging;
using Npgsql;
using NpgsqlTypes;

namespace Charkhoone.Infrastructure.IdentityMessaging;

// Server-only candidate. No runtime registration or public endpoints. A successful committed
// consumption is evidence for the same issuer session only, never a token or authorization grant.
public enum OtpStoreResult { Rejected, Stale, SendRecorded, Incorrect, Exhausted, Expired, ConsumptionCommitted }

public sealed class PostgresOtpChallengeStore(NpgsqlDataSource dataSource, OtpChallengeKernel kernel)
{
    // Plaintext is returned only after insert commits; callers must never send on a null/failed result.
    public Task<IssuedOtpChallenge?> IssueAsync(OtpBinding binding, OtpChallengePolicy policy,
        CancellationToken ct = default) => IssueCoreAsync(binding, policy, null, null, ct);

    // Explicit user-initiated replacement via the trusted issuer, never automatic retry.
    public Task<IssuedOtpChallenge?> ResendAsync(Guid previousId, long expectedRevision,
        OtpBinding binding, OtpChallengePolicy policy, CancellationToken ct = default) =>
        IssueCoreAsync(binding, policy, previousId, expectedRevision, ct);

    private async Task<IssuedOtpChallenge?> IssueCoreAsync(OtpBinding binding, OtpChallengePolicy policy,
        Guid? previousId, long? expectedRevision, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, ct);
        // One persisted policy row serializes all issue admissions across clients,
        // sessions, purposes and replicas. No configured global budget means no issue.
        int globalLimit;
        await using (var readPolicy = new NpgsqlCommand("""
            SELECT global_hourly_limit FROM identity_otp.admission_policy WHERE singleton = true FOR UPDATE
            """, connection, tx))
        {
            if (await readPolicy.ExecuteScalarAsync(ct) is not int limit || limit <= 0)
                return null;
            globalLimit = limit;
        }
        // Owner-approved initial policy. Changes require a versioned, authorized settings contract;
        // never allow an issuer caller to silently choose weaker parameters.
        if (policy.CodeLength != 6 || policy.Lifetime != TimeSpan.FromMinutes(2) || policy.MaxAttempts != 5)
            return null;

        OtpChallenge? previous = null;
        if (previousId is { } oldId)
        {
            previous = await ReadLockedAsync(connection, tx, oldId, ct);
            if (previous is null || previous.Binding != binding || previous.Revision != expectedRevision ||
                previous.State is OtpChallengeState.Consumed or OtpChallengeState.Superseded)
                return null;
        }

        // Lock order: global admission row, then prior challenge. Verification locks only the challenge.
        var now = await ReadClockAsync(connection, tx, ct);
        // An in-flight send cannot be replaced before its validity period ends.
        if (previous?.State == OtpChallengeState.PendingSend && now < previous.ExpiresAt)
            return null;
        var issued = kernel.Issue(binding, policy, now);
        await using (var budget = new NpgsqlCommand("""
            SELECT count(*), count(*) FILTER (WHERE mobile = @mobile),
                   max(issued_utc_ticks) FILTER (WHERE mobile = @mobile)
            FROM identity_otp.challenges
            WHERE issued_utc_ticks > @hour_start
            """, connection, tx))
        {
            budget.Parameters.AddWithValue("mobile", binding.Mobile);
            budget.Parameters.AddWithValue("hour_start", now.UtcTicks - TimeSpan.TicksPerHour);
            await using var reader = await budget.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct)) throw new InvalidOperationException("OTP admission evidence unavailable.");
            if (reader.GetInt64(0) >= globalLimit || reader.GetInt64(1) >= 5 ||
                (!reader.IsDBNull(2) && now.UtcTicks - reader.GetInt64(2) < TimeSpan.TicksPerMinute))
                return null;
        }
        if (previous is not null)
        {
            // Do not reuse any earlier numeric code for this exact issuer flow, even by chance.
            // A key rotation requires a fresh authentication session instead of guessing old digests.
            await using (var history = new NpgsqlCommand("""
                SELECT id, realm, client_id, auth_session_id, purpose, subject, mobile,
                       expires_utc_ticks, code_length, max_attempts, key_id, digest, state, attempts, revision
                FROM identity_otp.challenges
                WHERE realm = @realm AND client_id = @client AND auth_session_id = @session AND purpose = @purpose
                """, connection, tx))
            {
                history.Parameters.AddWithValue("realm", binding.Realm);
                history.Parameters.AddWithValue("client", binding.ClientId);
                history.Parameters.AddWithValue("session", binding.AuthenticationSessionId);
                history.Parameters.AddWithValue("purpose", binding.Purpose.ToString());
                await using var reader = await history.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    var prior = ReadChallenge(reader.GetGuid(0), reader, 1);
                    if (prior.Binding != binding || !kernel.CanReplaceWithDifferentCode(prior, issued.Code))
                        return null;
                }
            }

            await using var supersede = new NpgsqlCommand("""
                UPDATE identity_otp.challenges
                   SET state = 'Superseded', revision = revision + 1
                 WHERE id = @id AND revision = @expected
                """, connection, tx);
            supersede.Parameters.AddWithValue("id", previous.Id);
            supersede.Parameters.AddWithValue("expected", previous.Revision);
            if (await supersede.ExecuteNonQueryAsync(ct) != 1)
                throw new InvalidOperationException("OTP replacement lost its locked revision.");
        }

        var c = issued.Challenge;
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO identity_otp.challenges
            (id, realm, client_id, auth_session_id, purpose, subject, mobile, issued_utc_ticks, expires_utc_ticks,
             code_length, max_attempts, key_id, digest, state, attempts, revision, supersedes_id)
            VALUES (@id,@realm,@client,@session,@purpose,@subject,@mobile,@issued,@expiry,@length,@max,@key,@digest,@state,0,0,@previous)
            ON CONFLICT (realm, client_id, auth_session_id, purpose) WHERE state <> 'Superseded' DO NOTHING
            """, connection, tx);
        cmd.Parameters.AddWithValue("id", c.Id);
        cmd.Parameters.AddWithValue("realm", binding.Realm);
        cmd.Parameters.AddWithValue("client", binding.ClientId);
        cmd.Parameters.AddWithValue("session", binding.AuthenticationSessionId);
        cmd.Parameters.AddWithValue("purpose", binding.Purpose.ToString());
        cmd.Parameters.Add("subject", NpgsqlDbType.Text).Value = (object?)binding.Subject ?? DBNull.Value;
        cmd.Parameters.AddWithValue("mobile", binding.Mobile);
        cmd.Parameters.AddWithValue("issued", now.UtcTicks);
        cmd.Parameters.AddWithValue("expiry", c.ExpiresAt.UtcTicks);
        cmd.Parameters.AddWithValue("length", c.CodeLength);
        cmd.Parameters.AddWithValue("max", c.MaxAttempts);
        cmd.Parameters.AddWithValue("key", c.KeyId);
        cmd.Parameters.AddWithValue("digest", c.Digest);
        cmd.Parameters.AddWithValue("state", c.State.ToString());
        cmd.Parameters.Add("previous", NpgsqlDbType.Uuid).Value = (object?)previousId ?? DBNull.Value;
        var inserted = await cmd.ExecuteNonQueryAsync(ct);
        if (inserted != 1) return null; // disposal rolls back supersession too
        await tx.CommitAsync(ct);
        return issued;
    }

    public Task<OtpStoreResult> RecordSendAsync(Guid id, OtpBinding binding, long expectedRevision,
        OtpSmsResult acknowledgement, CancellationToken ct = default) =>
        TransitionAsync(id, binding, (c, now) => kernel.RecordSend(c, expectedRevision, acknowledgement, now), ct);

    public Task<OtpStoreResult> VerifyAsync(Guid id, OtpBinding binding, long expectedRevision,
        string? code, CancellationToken ct = default) =>
        TransitionAsync(id, binding, (c, now) => kernel.Verify(c, expectedRevision, binding, code, now), ct);

    private async Task<OtpStoreResult> TransitionAsync(Guid id, OtpBinding binding,
        Func<OtpChallenge, DateTimeOffset, OtpTransition> transition, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        var current = await ReadLockedAsync(connection, tx, id, ct);

        if (current is null || current.Binding != binding)
        {
            await tx.RollbackAsync(ct);
            return OtpStoreResult.Rejected;
        }

        // Database clock AFTER the row lock; a waiting transaction cannot use a stale pre-lock time.
        var candidate = transition(current, await ReadClockAsync(connection, tx, ct));
        if (candidate.Result is OtpTransitionResult.Rejected or OtpTransitionResult.Stale)
        {
            await tx.RollbackAsync(ct);
            return candidate.Result == OtpTransitionResult.Stale ? OtpStoreResult.Stale : OtpStoreResult.Rejected;
        }
        var next = candidate.Challenge;
        if (next.Id != id || next.Revision != checked(current.Revision + 1))
            throw new InvalidOperationException("Invalid OTP transition revision.");

        await using var update = new NpgsqlCommand("""
            UPDATE identity_otp.challenges
               SET state = @state, attempts = @attempts, revision = @next
             WHERE id = @id AND revision = @expected
            """, connection, tx);
        update.Parameters.AddWithValue("state", next.State.ToString());
        update.Parameters.AddWithValue("attempts", next.Attempts);
        update.Parameters.AddWithValue("next", next.Revision);
        update.Parameters.AddWithValue("id", id);
        update.Parameters.AddWithValue("expected", current.Revision);
        if (await update.ExecuteNonQueryAsync(ct) != 1)
            throw new InvalidOperationException("OTP transition lost its locked revision.");
        // Do not return positive evidence if commit fails or its acknowledgement is uncertain.
        // A retry re-reads terminal state and cannot mint another successful consumption.
        await tx.CommitAsync(ct);
        return candidate.Result switch
        {
            OtpTransitionResult.ConsumeCandidate => OtpStoreResult.ConsumptionCommitted,
            OtpTransitionResult.SendRecorded => OtpStoreResult.SendRecorded,
            OtpTransitionResult.Incorrect => OtpStoreResult.Incorrect,
            OtpTransitionResult.Exhausted => OtpStoreResult.Exhausted,
            OtpTransitionResult.Expired => OtpStoreResult.Expired,
            _ => throw new InvalidOperationException("Unexpected OTP transition."),
        };
    }

    private static async Task<OtpChallenge?> ReadLockedAsync(NpgsqlConnection connection,
        NpgsqlTransaction tx, Guid id, CancellationToken ct)
    {
        await using var read = new NpgsqlCommand("""
            SELECT realm, client_id, auth_session_id, purpose, subject, mobile,
                   expires_utc_ticks, code_length, max_attempts, key_id, digest, state, attempts, revision
            FROM identity_otp.challenges WHERE id = @id FOR UPDATE
            """, connection, tx);
        read.Parameters.AddWithValue("id", id);
        await using var reader = await read.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? ReadChallenge(id, reader, 0) : null;
    }

    private static OtpChallenge ReadChallenge(Guid id, NpgsqlDataReader reader, int offset)
    {
        var binding = new OtpBinding(reader.GetString(offset), reader.GetString(offset + 1),
            reader.GetString(offset + 2), Enum.Parse<OtpPurpose>(reader.GetString(offset + 3)),
            reader.IsDBNull(offset + 4) ? null : reader.GetString(offset + 4), reader.GetString(offset + 5));
        return new OtpChallenge(id, binding, new DateTimeOffset(reader.GetInt64(offset + 6), TimeSpan.Zero),
            reader.GetInt32(offset + 7), reader.GetInt32(offset + 8), reader.GetString(offset + 9),
            reader.GetFieldValue<byte[]>(offset + 10), Enum.Parse<OtpChallengeState>(reader.GetString(offset + 11)),
            reader.GetInt32(offset + 12), reader.GetInt64(offset + 13));
    }

    private static async Task<DateTimeOffset> ReadClockAsync(NpgsqlConnection connection,
        NpgsqlTransaction tx, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("SELECT clock_timestamp()", connection, tx);
        var result = await cmd.ExecuteScalarAsync(ct);
        if (result is not DateTime utc || utc.Kind != DateTimeKind.Utc)
            throw new InvalidOperationException("OTP database clock is unavailable.");
        return new DateTimeOffset(utc);
    }
}
