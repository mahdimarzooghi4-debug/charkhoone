-- CANDIDATE ONLY. Integration-test disposable database; not an EF migration or deployment script.
-- Dedicated restricted identity schema. Production ownership, grants and retention require review.
CREATE SCHEMA identity_otp;
-- No seed row: global hourly budget must be explicitly configured.
CREATE TABLE identity_otp.admission_policy (
    singleton boolean PRIMARY KEY CHECK (singleton),
    global_hourly_limit integer NOT NULL CHECK (global_hourly_limit > 0)
);
CREATE TABLE identity_otp.challenges (
    id uuid PRIMARY KEY,
    realm text NOT NULL CHECK (length(btrim(realm)) > 0),
    client_id text NOT NULL CHECK (length(btrim(client_id)) > 0),
    auth_session_id text NOT NULL CHECK (length(btrim(auth_session_id)) > 0),
    purpose text NOT NULL CHECK (purpose IN ('Registration','Login','InitialPassword','PasswordRecovery','PasswordChange')),
    subject text NULL,
    mobile text NOT NULL CHECK (mobile ~ '^09[0-9]{9}$'),
    issued_utc_ticks bigint NOT NULL CHECK (issued_utc_ticks > 0),
    expires_utc_ticks bigint NOT NULL CHECK (expires_utc_ticks > 0 AND expires_utc_ticks <= 3155378975999999999),
    code_length integer NOT NULL CHECK (code_length BETWEEN 6 AND 64),
    max_attempts integer NOT NULL CHECK (max_attempts > 0),
    key_id text NOT NULL CHECK (length(btrim(key_id)) > 0),
    digest bytea NOT NULL CHECK (octet_length(digest) = 32),
    state text NOT NULL CHECK (state IN ('PendingSend','AwaitingCode','SendUnconfirmed','Consumed','Exhausted','Expired','Superseded')),
    attempts integer NOT NULL CHECK (attempts BETWEEN 0 AND max_attempts),
    revision bigint NOT NULL CHECK (revision >= 0),
    CHECK ((purpose = 'Registration' AND subject IS NULL) OR
           (purpose <> 'Registration' AND subject IS NOT NULL AND length(btrim(subject)) > 0)),
    CHECK ((state = 'PendingSend' AND revision = 0 AND attempts = 0) OR
           (state <> 'PendingSend' AND revision > 0)),
    CHECK (state <> 'AwaitingCode' OR attempts < max_attempts),
    CHECK (state <> 'Exhausted' OR attempts = max_attempts),
    CHECK (state <> 'Consumed' OR attempts > 0),
    CHECK (expires_utc_ticks > issued_utc_ticks),
    supersedes_id uuid NULL UNIQUE REFERENCES identity_otp.challenges(id),
    CHECK (supersedes_id IS NULL OR supersedes_id <> id)
);
CREATE UNIQUE INDEX otp_challenges_current_flow
    ON identity_otp.challenges (realm, client_id, auth_session_id, purpose)
    WHERE state <> 'Superseded';
CREATE INDEX otp_challenges_issue_time ON identity_otp.challenges (issued_utc_ticks);
CREATE INDEX otp_challenges_mobile_issue_time ON identity_otp.challenges (mobile, issued_utc_ticks);

-- Registration reservation is deliberately separate from Keycloak account creation.
-- An unresolved reservation blocks duplicate provisioning and is not a verified binding.
CREATE TABLE identity_otp.mobile_bindings (
    realm text NOT NULL CHECK (length(btrim(realm)) > 0),
    mobile text NOT NULL CHECK (mobile ~ '^09[0-9]{9}$'),
    registration_challenge_id uuid NOT NULL UNIQUE REFERENCES identity_otp.challenges(id),
    binding_purpose text NOT NULL DEFAULT 'Registration' CHECK (binding_purpose IN ('Registration','InitialPassword')),
    password_write_claimed boolean NOT NULL DEFAULT false CHECK (NOT password_write_claimed OR binding_purpose = 'InitialPassword'),
    password_confirmed boolean NOT NULL DEFAULT false CHECK (NOT password_confirmed OR password_write_claimed),
    client_id text NOT NULL CHECK (length(btrim(client_id)) > 0),
    auth_session_id text NOT NULL CHECK (length(btrim(auth_session_id)) > 0),
    state text NOT NULL CHECK (state IN ('Reserved','Bound')),
    subject text NULL,
    reserved_subject text NULL CHECK (reserved_subject IS NULL OR length(btrim(reserved_subject)) > 0),
    PRIMARY KEY (realm, mobile),
    UNIQUE (realm, subject),
    UNIQUE (realm, reserved_subject),
    CHECK (state <> 'Bound' OR reserved_subject IS NULL OR subject = reserved_subject),
    -- Initial-password proof is reservation only until the separate issuer onboarding contract is admitted.
    CHECK (binding_purpose <> 'InitialPassword' OR (state = 'Reserved' AND reserved_subject IS NOT NULL)),
    CHECK ((state = 'Reserved' AND subject IS NULL) OR
           (state = 'Bound' AND subject IS NOT NULL AND length(btrim(subject)) > 0))
);
-- A reserved subject and a bound legacy subject occupy one shared identity slot.
CREATE UNIQUE INDEX otp_mobile_bindings_identity ON identity_otp.mobile_bindings
    (realm, COALESCE(subject, reserved_subject)) WHERE COALESCE(subject, reserved_subject) IS NOT NULL;
