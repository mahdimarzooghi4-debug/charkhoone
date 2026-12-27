using Charkhoone.Application.IdentityMessaging;
using Npgsql;

namespace Charkhoone.Infrastructure.IdentityMessaging;

// Candidate issuer-only registry. Not registered in DI, no endpoint or migration.
// A reservation is not an account, login permission or phone ownership proof.
public sealed record DashboardIdentitySummary(long RegisteredCustomers, long UnconfirmedOtpSends);

public sealed class PostgresVerifiedMobileRegistry(NpgsqlDataSource dataSource)
{
    // Aggregate committed registration bindings and currently unconfirmed OTP sends.
    // No mobile, subject, code or provider message identifier leaves the store.
    public async Task<DashboardIdentitySummary> ReadDashboardSummaryAsync(string realm,
        DateTimeOffset start, DateTimeOffset end, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            SELECT
              (SELECT count(DISTINCT subject) FROM identity_otp.mobile_bindings
                WHERE realm = @realm AND state = 'Bound' AND binding_purpose = 'Registration'
                  AND reserved_subject = subject),
              (SELECT count(*) FROM identity_otp.challenges
                WHERE realm = @realm AND state = 'SendUnconfirmed'
                  AND issued_utc_ticks >= @start AND issued_utc_ticks < @end)
            """, connection);
        cmd.Parameters.AddWithValue("realm", realm);
        cmd.Parameters.AddWithValue("start", start.UtcTicks);
        cmd.Parameters.AddWithValue("end", end.UtcTicks);
        await using var row = await cmd.ExecuteReaderAsync(ct);
        if (!await row.ReadAsync(ct)) throw new InvalidOperationException("Dashboard aggregate missing.");
        return new(row.GetInt64(0), row.GetInt64(1));
    }

    // Only a freshly consumed Registration challenge can reserve a new number.
    // True means NEW reservation committed, never a replay authorization to create a user.
    // A caller losing the acknowledgement must not create another issuer account.
    public async Task<bool> ReserveNewRegistrationAsync(Guid challengeId, OtpBinding registration,
        CancellationToken ct = default) => await ReserveAsync(challengeId, registration, null, ct);

    // The subject is generated here and committed with the reservation. Only a
    // newly committed reservation returns it; a lost acknowledgement is never retried.
    public async Task<string?> ReserveProvisioningAsync(Guid challengeId, OtpBinding registration,
        CancellationToken ct = default)
    {
        var subject = Guid.NewGuid().ToString("D");
        return await ReserveAsync(challengeId, registration, subject, ct) ? subject : null;
    }

    private async Task<bool> ReserveAsync(Guid challengeId, OtpBinding registration, string? subject,
        CancellationToken ct)
    {
        if (!ValidRegistration(registration) || challengeId == Guid.Empty) return false;
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        if (!await LockConsumedRegistrationAsync(connection, tx, challengeId, registration, ct))
            return false;
        var now = await ClockAsync(connection, tx, ct);
        await using var insert = new NpgsqlCommand("""
            INSERT INTO identity_otp.mobile_bindings
                (realm, mobile, registration_challenge_id, client_id, auth_session_id, state, reserved_subject)
            SELECT realm, mobile, id, client_id, auth_session_id, 'Reserved', @subject
            FROM identity_otp.challenges
            WHERE id = @id AND expires_utc_ticks > @now
            ON CONFLICT DO NOTHING
            """, connection, tx);
        insert.Parameters.AddWithValue("id", challengeId);
        insert.Parameters.AddWithValue("now", now.UtcTicks);
        insert.Parameters.Add("subject", NpgsqlTypes.NpgsqlDbType.Text).Value = (object?)subject ?? DBNull.Value;
        if (await insert.ExecuteNonQueryAsync(ct) != 1) return false;
        await tx.CommitAsync(ct);
        return true;
    }

    // Only the trusted issuer orchestrator may call after independently proving
    // this subject is the NEW account created for this reservation, never an old
    // account selected by phone/email or a subject supplied by a browser.
    // That cross-system provisioning proof is NOT implemented here.
    // No success replay, reassignment, override, phone change or recovery.
    public async Task<bool> CompleteNewRegistrationAsync(Guid challengeId, OtpBinding registration,
        string issuerCreatedSubject, CancellationToken ct = default) =>
        await CompleteAsync(challengeId, registration, issuerCreatedSubject, false, ct);

    // Called only after the reverse issuer channel confirms the committed new
    // account for this session. A legacy reservation cannot use this path.
    public async Task<bool> CompleteProvisioningAsync(Guid challengeId, OtpBinding registration,
        string issuerCreatedSubject, CancellationToken ct = default) =>
        await CompleteAsync(challengeId, registration, issuerCreatedSubject, true, ct);

    private async Task<bool> CompleteAsync(Guid challengeId, OtpBinding registration,
        string issuerCreatedSubject, bool provisioned, CancellationToken ct)
    {
        if (!ValidRegistration(registration) || challengeId == Guid.Empty ||
            string.IsNullOrWhiteSpace(issuerCreatedSubject)) return false;
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        if (!await LockConsumedRegistrationAsync(connection, tx, challengeId, registration, ct))
            return false;
        var now = await ClockAsync(connection, tx, ct);
        await using var update = new NpgsqlCommand("""
            UPDATE identity_otp.mobile_bindings b
            SET state = 'Bound', subject = @subject
            FROM identity_otp.challenges c
            WHERE b.registration_challenge_id = @id AND c.id = b.registration_challenge_id
              AND b.realm = c.realm AND b.mobile = c.mobile
              AND b.client_id = c.client_id AND b.auth_session_id = c.auth_session_id
              AND b.state = 'Reserved' AND b.binding_purpose = 'Registration' AND c.expires_utc_ticks > @now
              AND ((@provisioned AND b.reserved_subject = @subject) OR
                   (NOT @provisioned AND b.reserved_subject IS NULL))
            """, connection, tx);
        update.Parameters.AddWithValue("id", challengeId);
        update.Parameters.AddWithValue("subject", issuerCreatedSubject);
        update.Parameters.AddWithValue("now", now.UtcTicks);
        update.Parameters.AddWithValue("provisioned", provisioned);
        try
        {
            if (await update.ExecuteNonQueryAsync(ct) != 1) return false;
            await tx.CommitAsync(ct);
            return true;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            // Another number already belongs to that subject. Do not reassign either.
            return false;
        }
    }

    // Internal candidate: caller must first attest the exact staff issuer session
    // and match the confirmed, immutable central provisioning request. The
    // challenge is consumed by the ordinary OTP kernel, not by an admin.
    // Shares the SAME unique realm/mobile and reserved-subject constraints as
    // customer registration. No login binding, password action or activation.
    public async Task<bool> ReserveStaffInitialPasswordAsync(Guid challengeId, OtpBinding binding,
        CancellationToken ct = default)
    {
        if (challengeId == Guid.Empty || binding.Purpose != OtpPurpose.InitialPassword ||
            !Guid.TryParseExact(binding.Subject, "D", out var subject) || subject == Guid.Empty ||
            binding.Subject != subject.ToString("D") || !ValidMobile(binding.Mobile) ||
            string.IsNullOrWhiteSpace(binding.Realm) || string.IsNullOrWhiteSpace(binding.ClientId) ||
            string.IsNullOrWhiteSpace(binding.AuthenticationSessionId)) return false;
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        await using var locked = new NpgsqlCommand("""
            SELECT id FROM identity_otp.challenges
            WHERE id = @id AND realm = @realm AND client_id = @client AND auth_session_id = @session
              AND mobile = @mobile AND purpose = 'InitialPassword' AND subject = @subject AND state = 'Consumed'
            FOR UPDATE
            """, connection, tx);
        locked.Parameters.AddWithValue("id", challengeId);
        locked.Parameters.AddWithValue("realm", binding.Realm);
        locked.Parameters.AddWithValue("client", binding.ClientId);
        locked.Parameters.AddWithValue("session", binding.AuthenticationSessionId);
        locked.Parameters.AddWithValue("mobile", binding.Mobile);
        locked.Parameters.AddWithValue("subject", subject.ToString("D"));
        if (await locked.ExecuteScalarAsync(ct) is not Guid stored || stored != challengeId) return false;
        var now = await ClockAsync(connection, tx, ct);
        await using var insert = new NpgsqlCommand("""
            INSERT INTO identity_otp.mobile_bindings AS b
                (realm, mobile, registration_challenge_id, binding_purpose, client_id, auth_session_id, state, reserved_subject)
            SELECT realm, mobile, id, 'InitialPassword', client_id, auth_session_id, 'Reserved', subject
            FROM identity_otp.challenges
            WHERE id = @id AND expires_utc_ticks > @now
            ON CONFLICT (realm, mobile) DO UPDATE
                SET registration_challenge_id = EXCLUDED.registration_challenge_id,
                    auth_session_id = EXCLUDED.auth_session_id
            WHERE b.state = 'Reserved' AND b.binding_purpose = 'InitialPassword'
              AND b.subject IS NULL AND b.reserved_subject = EXCLUDED.reserved_subject
              AND b.client_id = EXCLUDED.client_id AND b.auth_session_id <> EXCLUDED.auth_session_id
              AND NOT b.password_write_claimed AND NOT b.password_confirmed
              AND EXISTS (SELECT 1 FROM identity_otp.challenges old
                  WHERE old.id = b.registration_challenge_id AND old.realm = b.realm
                    AND old.mobile = b.mobile AND old.subject = b.reserved_subject
                    AND old.client_id = b.client_id AND old.auth_session_id = b.auth_session_id
                    AND old.purpose = 'InitialPassword' AND old.state = 'Consumed'
                    AND old.expires_utc_ticks <= @now)
            """, connection, tx);
        insert.Parameters.AddWithValue("id", challengeId);
        insert.Parameters.AddWithValue("now", now.UtcTicks);
        try
        {
            // A new consumed proof may replace only this exact expired, unclaimed
            // staff reservation. The previous challenge remains historical evidence.
            if (await insert.ExecuteNonQueryAsync(ct) != 1) return false;
            await tx.CommitAsync(ct);
            return true;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            // A different mobile/identity still occupies a unique slot.
            return false;
        }
    }

    // Only one credential-write attempt may be admitted for this exact consumed
    // proof. The claim is not evidence that Keycloak committed a credential.
    public async Task<bool> ClaimStaffPasswordWriteAsync(Guid challengeId, OtpBinding binding,
        CancellationToken ct = default)
    {
        if (challengeId == Guid.Empty || binding.Purpose != OtpPurpose.InitialPassword ||
            !Guid.TryParseExact(binding.Subject, "D", out var subject) || subject == Guid.Empty ||
            binding.Subject != subject.ToString("D") || !ValidMobile(binding.Mobile) ||
            string.IsNullOrWhiteSpace(binding.Realm) || string.IsNullOrWhiteSpace(binding.ClientId) ||
            string.IsNullOrWhiteSpace(binding.AuthenticationSessionId)) return false;
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        var now = await ClockAsync(connection, tx, ct);
        await using var cmd = new NpgsqlCommand("""
            UPDATE identity_otp.mobile_bindings b SET password_write_claimed = true
            FROM identity_otp.challenges c
            WHERE b.registration_challenge_id = @id AND c.id = b.registration_challenge_id
              AND b.realm = @realm AND b.client_id = @client AND b.auth_session_id = @session
              AND b.mobile = @mobile AND b.reserved_subject = @subject AND b.subject IS NULL
              AND b.state = 'Reserved' AND b.binding_purpose = 'InitialPassword' AND NOT b.password_write_claimed
              AND c.realm = b.realm AND c.client_id = b.client_id AND c.auth_session_id = b.auth_session_id
              AND c.mobile = b.mobile AND c.subject = b.reserved_subject
              AND c.purpose = 'InitialPassword' AND c.state = 'Consumed' AND c.expires_utc_ticks > @now
            """, connection, tx);
        cmd.Parameters.AddWithValue("id", challengeId);
        cmd.Parameters.AddWithValue("realm", binding.Realm);
        cmd.Parameters.AddWithValue("client", binding.ClientId);
        cmd.Parameters.AddWithValue("session", binding.AuthenticationSessionId);
        cmd.Parameters.AddWithValue("mobile", binding.Mobile);
        cmd.Parameters.AddWithValue("subject", subject.ToString("D"));
        cmd.Parameters.AddWithValue("now", now.UtcTicks);
        if (await cmd.ExecuteNonQueryAsync(ct) != 1) return false;
        await tx.CommitAsync(ct);
        return true;
    }

    // Only the independently re-read issuer credential in the original tab can
    // complete this proof. No credential identifier, secret or hash is stored.
    public async Task<bool> ConfirmStaffPasswordAsync(Guid challengeId, OtpBinding binding,
        CancellationToken ct = default)
    {
        if (challengeId == Guid.Empty || binding.Purpose != OtpPurpose.InitialPassword ||
            !Guid.TryParseExact(binding.Subject, "D", out var subject) || subject == Guid.Empty ||
            binding.Subject != subject.ToString("D") || !ValidMobile(binding.Mobile) ||
            string.IsNullOrWhiteSpace(binding.Realm) || string.IsNullOrWhiteSpace(binding.ClientId) ||
            string.IsNullOrWhiteSpace(binding.AuthenticationSessionId)) return false;
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            UPDATE identity_otp.mobile_bindings b SET password_confirmed = true
            FROM identity_otp.challenges c
            WHERE b.registration_challenge_id = @id AND c.id = b.registration_challenge_id
              AND b.realm = @realm AND b.client_id = @client AND b.auth_session_id = @session
              AND b.mobile = @mobile AND b.reserved_subject = @subject AND b.subject IS NULL
              AND b.state = 'Reserved' AND b.binding_purpose = 'InitialPassword' AND b.password_write_claimed
              AND c.realm = b.realm AND c.client_id = b.client_id AND c.auth_session_id = b.auth_session_id
              AND c.mobile = b.mobile AND c.subject = b.reserved_subject
              AND c.purpose = 'InitialPassword' AND c.state = 'Consumed'
            """, connection, tx);
        cmd.Parameters.AddWithValue("id", challengeId);
        cmd.Parameters.AddWithValue("realm", binding.Realm);
        cmd.Parameters.AddWithValue("client", binding.ClientId);
        cmd.Parameters.AddWithValue("session", binding.AuthenticationSessionId);
        cmd.Parameters.AddWithValue("mobile", binding.Mobile);
        cmd.Parameters.AddWithValue("subject", subject.ToString("D"));
        if (await cmd.ExecuteNonQueryAsync(ct) != 1) return false;
        await tx.CommitAsync(ct);
        return true;
    }

    // Historical completion evidence only, not current issuer state or a login grant.
    public async Task<bool> HasConfirmedStaffPasswordAsync(string realm, string mobile, string subject,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(realm) || !ValidMobile(mobile) || string.IsNullOrWhiteSpace(subject)) return false;
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var command = new NpgsqlCommand("""
            SELECT EXISTS (SELECT 1 FROM identity_otp.mobile_bindings b
                JOIN identity_otp.challenges c ON c.id = b.registration_challenge_id
                WHERE b.realm = @realm AND b.mobile = @mobile AND b.reserved_subject = @subject
                  AND b.state = 'Reserved' AND b.binding_purpose = 'InitialPassword'
                  AND b.password_write_claimed AND b.password_confirmed
                  AND c.realm = b.realm AND c.mobile = b.mobile AND c.subject = b.reserved_subject
                  AND c.client_id = b.client_id AND c.auth_session_id = b.auth_session_id
                  AND c.purpose = 'InitialPassword' AND c.state = 'Consumed')
            """, connection);
        command.Parameters.AddWithValue("realm", realm);
        command.Parameters.AddWithValue("mobile", mobile);
        command.Parameters.AddWithValue("subject", subject);
        return await command.ExecuteScalarAsync(ct) is true;
    }

    // Advisory admission check before any SMS; the later reservation INSERT is
    // authoritative and protects against a concurrent customer or staff claim.
    public async Task<bool> IsInitialPasswordIdentityAvailableAsync(string realm, string mobile, string subject,
        string clientId, string sessionId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(realm) || !ValidMobile(mobile) || string.IsNullOrWhiteSpace(subject) ||
            string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(sessionId)) return false;
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var command = new NpgsqlCommand("""
            SELECT NOT EXISTS (SELECT 1 FROM identity_otp.mobile_bindings b
                WHERE b.realm = @realm AND (b.mobile = @mobile OR COALESCE(b.subject, b.reserved_subject) = @subject)
                  AND (b.mobile = @mobile AND b.reserved_subject = @subject AND b.subject IS NULL
                    AND b.binding_purpose = 'InitialPassword' AND b.state = 'Reserved'
                    AND b.client_id = @client AND b.auth_session_id <> @session
                    AND NOT b.password_write_claimed AND NOT b.password_confirmed
                    AND EXISTS (SELECT 1 FROM identity_otp.challenges old
                        WHERE old.id = b.registration_challenge_id AND old.realm = b.realm
                          AND old.mobile = b.mobile AND old.subject = b.reserved_subject
                          AND old.client_id = b.client_id AND old.auth_session_id = b.auth_session_id
                          AND old.purpose = 'InitialPassword' AND old.state = 'Consumed'
                          AND old.expires_utc_ticks <=
                              ((extract(epoch FROM clock_timestamp()) * 10000000)::bigint + 621355968000000000))
                  ) IS NOT TRUE)
            """, connection);
        command.Parameters.AddWithValue("realm", realm);
        command.Parameters.AddWithValue("mobile", mobile);
        command.Parameters.AddWithValue("subject", subject);
        command.Parameters.AddWithValue("client", clientId);
        command.Parameters.AddWithValue("session", sessionId);
        return await command.ExecuteScalarAsync(ct) is true;
    }

    // Internal lookup only. No account existence or phone details may be exposed
    // to an unauthenticated user. The issuer must independently check account status,
    // privilege restrictions and current authentication session before use.
    public Task<string?> FindBoundSubjectAsync(string realm, string mobile, CancellationToken ct = default) =>
        string.IsNullOrWhiteSpace(realm) || !ValidMobile(mobile)
            ? Task.FromResult<string?>(null)
            : LookupAsync(realm, mobile, byMobile: true, ct);

    public Task<string?> FindBoundMobileAsync(string realm, string subject, CancellationToken ct = default) =>
        string.IsNullOrWhiteSpace(realm) || string.IsNullOrWhiteSpace(subject)
            ? Task.FromResult<string?>(null)
            : LookupAsync(realm, subject, byMobile: false, ct);

    // Distinguishes an account created by the verified registration protocol
    // from a legacy binding. It grants no application role or resource access.
    public async Task<bool> IsProvisionedSubjectAsync(string realm, string subject, CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var command = new NpgsqlCommand("""
            SELECT EXISTS (SELECT 1 FROM identity_otp.mobile_bindings
              WHERE realm = @realm AND subject = @subject AND reserved_subject = subject AND state = 'Bound' AND binding_purpose = 'Registration')
            """, connection);
        command.Parameters.AddWithValue("realm", realm);
        command.Parameters.AddWithValue("subject", subject);
        return await command.ExecuteScalarAsync(ct) is true;
    }

    // Status notices use only completed customer registration bindings, never
    // a staff password claim, an uncommitted reservation, or browser data.
    public async Task<string?> FindRegisteredCustomerMobileAsync(string realm, string subject, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(realm) || string.IsNullOrWhiteSpace(subject)) return null;
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var command = new NpgsqlCommand("""
            SELECT mobile FROM identity_otp.mobile_bindings
            WHERE realm = @realm AND subject = @subject AND state = 'Bound'
              AND binding_purpose = 'Registration' AND reserved_subject = subject
            """, connection);
        command.Parameters.AddWithValue("realm", realm);
        command.Parameters.AddWithValue("subject", subject);
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        var mobile = reader.GetString(0);
        return !await reader.ReadAsync(ct) && ValidMobile(mobile) ? mobile : null;
    }

    private async Task<string?> LookupAsync(string realm, string value, bool byMobile, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var command = new NpgsqlCommand(byMobile
            ? "SELECT subject FROM identity_otp.mobile_bindings WHERE realm = @realm AND mobile = @value AND state = 'Bound'"
            : "SELECT mobile FROM identity_otp.mobile_bindings WHERE realm = @realm AND subject = @value AND state = 'Bound'",
            connection);
        command.Parameters.AddWithValue("realm", realm);
        command.Parameters.AddWithValue("value", value);
        return await command.ExecuteScalarAsync(ct) as string;
    }

    private static async Task<bool> LockConsumedRegistrationAsync(NpgsqlConnection connection,
        NpgsqlTransaction tx, Guid id, OtpBinding binding, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            SELECT id FROM identity_otp.challenges
            WHERE id = @id AND realm = @realm AND client_id = @client AND auth_session_id = @session
              AND mobile = @mobile AND purpose = 'Registration' AND subject IS NULL AND state = 'Consumed'
            FOR UPDATE
            """, connection, tx);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("realm", binding.Realm);
        command.Parameters.AddWithValue("client", binding.ClientId);
        command.Parameters.AddWithValue("session", binding.AuthenticationSessionId);
        command.Parameters.AddWithValue("mobile", binding.Mobile);
        return await command.ExecuteScalarAsync(ct) is Guid stored && stored == id;
    }

    private static async Task<DateTimeOffset> ClockAsync(NpgsqlConnection connection,
        NpgsqlTransaction tx, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("SELECT clock_timestamp()", connection, tx);
        var value = await command.ExecuteScalarAsync(ct);
        if (value is not DateTime utc || utc.Kind != DateTimeKind.Utc)
            throw new InvalidOperationException("OTP database clock unavailable.");
        return new DateTimeOffset(utc);
    }

    private static bool ValidRegistration(OtpBinding? binding) =>
        binding is not null && binding.Purpose == OtpPurpose.Registration && binding.Subject is null &&
        !string.IsNullOrWhiteSpace(binding.Realm) && !string.IsNullOrWhiteSpace(binding.ClientId) &&
        !string.IsNullOrWhiteSpace(binding.AuthenticationSessionId) && ValidMobile(binding.Mobile);

    private static bool ValidMobile(string? mobile) =>
        mobile is not null && mobile.Length == 11 && mobile.StartsWith("09", StringComparison.Ordinal) &&
        mobile.All(char.IsAsciiDigit);
}
