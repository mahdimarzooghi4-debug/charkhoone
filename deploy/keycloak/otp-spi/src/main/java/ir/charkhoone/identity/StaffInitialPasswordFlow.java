package ir.charkhoone.identity;

import java.io.IOException;
import java.util.Arrays;
import java.util.List;
import java.util.UUID;
import org.keycloak.authentication.AuthenticationFlowContext;
import org.keycloak.authentication.AuthenticationFlowError;
import org.keycloak.models.RealmModel;
import org.keycloak.models.UserModel;
import org.keycloak.models.UserCredentialModel;
import org.keycloak.policy.PasswordPolicyManagerProvider;
import org.keycloak.models.utils.RoleUtils;
import org.keycloak.sessions.AuthenticationSessionModel;

/** Staff phone proof and private initial credential setup. Never binds an
 * authenticated user, succeeds the login execution, or enables the account. */
final class StaffInitialPasswordFlow {
    private static final String PHASE = OtpSessionEvidenceResource.STAFF_PHASE;
    private static final String SUBJECT = OtpSessionEvidenceResource.STAFF_SUBJECT;
    private static final String MOBILE = OtpSessionEvidenceResource.STAFF_MOBILE;
    private static final String ID = "charkhoone.staff.initial.challenge";
    private static final String REV = "charkhoone.staff.initial.revision";
    private static final String BLOCKED = "charkhoone.staff.initial.blocked";
    private static final String CLOSED = "charkhoone.staff.initial.closed";
    private static final String SEND = "در صورت امکان، کد تأیید ارسال می‌شود.";
    private static final String INVALID = "کد واردشده معتبر نیست.";
    private StaffInitialPasswordFlow() {}

    static boolean enabled(RealmModel realm, AuthenticationSessionModel auth) {
        var clients = System.getenv("CHARKHOONE_OTP_STAFF_INITIAL_PASSWORD_CLIENTS");
        return realm != null && auth != null && auth.getClient() != null && auth.getClient().isEnabled() &&
                "true".equals(System.getenv("CHARKHOONE_OTP_STAFF_INITIAL_PASSWORD_ENABLED")) &&
                clients != null && Arrays.asList(clients.split(",")).contains(auth.getClient().getClientId()) &&
                System.getenv("CHARKHOONE_OTP_STAFF_INITIAL_PASSWORD_ROLE_IDS") != null &&
                OtpBridgeClient.configured(realm.getName()) != null;
    }

    static boolean eligible(RealmModel realm, UserModel user) {
        return eligible(realm, user, false);
    }

    static boolean eligible(RealmModel realm, UserModel user, boolean passwordWritten) {
        var policy = System.getenv("CHARKHOONE_OTP_STAFF_INITIAL_PASSWORD_ROLE_IDS");
        var appId = System.getenv("CHARKHOONE_OTP_EVIDENCE_APP_CLIENT");
        if (policy == null || appId == null || user == null || user.isEnabled() ||
                user.getServiceAccountClientLink() != null || user.getRequiredActionsStream().findAny().isPresent()) return false;
        var credentials = user.credentialManager().getStoredCredentialsStream().toList();
        if (passwordWritten ? credentials.size() != 1 || !"password".equals(credentials.getFirst().getType())
                            : !credentials.isEmpty()) return false;
        var app = realm.getClientByClientId(appId);
        if (app == null || app.getRole("customer") == null || user.hasRole(app.getRole("customer"))) return false;
        var roles = Arrays.asList(policy.split(","));
        return RoleUtils.getDeepUserRoleMappings(user).stream().allMatch(r -> roles.contains(r.getId()));
    }

    static boolean active(AuthenticationFlowContext c) {
        return c.getAuthenticationSession().getAuthNote(PHASE) != null;
    }

    static void begin(AuthenticationFlowContext c) {
        var s = c.getAuthenticationSession();
        if (!enabled(c.getRealm(), s) || c.getUser() != null || s.getAuthenticatedUser() != null) {
            deny(c); return;
        }
        s.setAuthNote(OtpSessionEvidenceResource.PURPOSE_NOTE, "InitialPassword");
        show(c, "phone", "");
    }

    private static void show(AuthenticationFlowContext c, String phase, String message) {
        c.getAuthenticationSession().setAuthNote(PHASE, phase);
        var form = c.form().setAttribute("otpPhase", "staff-" + phase).setAttribute("otpMessage", message);
        if (BankUsernamePasswordForm.partner(c)) {
            form.setAttribute("partnerLabel", BankUsernamePasswordForm.label(c));
            c.challenge(form.createForm("charkhoone-bank-staff.ftl"));
        } else {
            c.challenge(form.createForm("charkhoone-otp-login.ftl"));
        }
    }

    private static void clear(AuthenticationFlowContext c) {
        var s = c.getAuthenticationSession();
        for (String note : List.of(PHASE, SUBJECT, MOBILE, ID, REV, BLOCKED, CLOSED,
                OtpSessionEvidenceResource.PURPOSE_NOTE)) s.removeAuthNote(note);
    }

    private static void deny(AuthenticationFlowContext c) {
        clear(c);
        c.failure(AuthenticationFlowError.INVALID_CREDENTIALS);
    }

    private static void block(AuthenticationFlowContext c, String message) {
        var s = c.getAuthenticationSession();
        s.setAuthNote(BLOCKED, "true");
        s.removeAuthNote(SUBJECT);
        s.removeAuthNote(MOBILE);
        show(c, "code", message);
    }

    private static String digits(String value) {
        if (value == null || value.length() > 64) return null;
        var result = new StringBuilder();
        for (char ch : value.toCharArray()) {
            if (ch >= '\u06f0' && ch <= '\u06f9') ch = (char)('0' + ch - '\u06f0');
            if (ch >= '\u0660' && ch <= '\u0669') ch = (char)('0' + ch - '\u0660');
            result.append(ch);
        }
        return result.toString();
    }

    static void action(AuthenticationFlowContext c) {
        var s = c.getAuthenticationSession();
        var fields = c.getHttpRequest().getDecodedFormParameters();
        var phase = s.getAuthNote(PHASE);
        var ops = fields.get("operation");
        if (!enabled(c.getRealm(), s) || c.getUser() != null || s.getAuthenticatedUser() != null ||
                !"InitialPassword".equals(s.getAuthNote(OtpSessionEvidenceResource.PURPOSE_NOTE)) ||
                ops == null || ops.size() != 1) { deny(c); return; }
        var op = ops.getFirst();
        if ("phone".equals(phase)) {
            if (!"identify".equals(op) || fields.get("username") == null || fields.get("username").size() != 1 ||
                    fields.get("mobile") == null || fields.get("mobile").size() != 1) { deny(c); return; }
            var name = fields.getFirst("username");
            var mobile = digits(fields.getFirst("mobile"));
            if (name == null || !name.matches("[A-Za-z0-9._@+\\-]{3,120}") ||
                    mobile == null || !mobile.matches("09[0-9]{9}")) {
                show(c, "phone", "نام کاربری و شماره موبایل ثبت‌شده را وارد کنید."); return;
            }
            try {
                var user = c.getSession().users().getUserByUsername(c.getRealm(), name);
                if (eligible(c.getRealm(), user)) {
                    s.setAuthNote(SUBJECT, user.getId());
                    s.setAuthNote(MOBILE, mobile);
                } else s.setAuthNote(BLOCKED, "true");
            } catch (RuntimeException ex) { s.setAuthNote(BLOCKED, "true"); }
            show(c, "start", "");
            return;
        }
        if ("verified".equals(phase)) {
            if (!"set-password".equals(op) || fields.get("password-new") == null ||
                    fields.get("password-new").size() != 1 || fields.get("password-confirm") == null ||
                    fields.get("password-confirm").size() != 1) { deny(c); return; }
            var password = fields.getFirst("password-new");
            if (password == null || password.isBlank() || !password.equals(fields.getFirst("password-confirm"))) {
                show(c, "verified", "رمز عبور و تکرار آن باید یکسان باشند."); return;
            }
            try {
                var subject = s.getAuthNote(SUBJECT);
                var user = subject == null ? null : c.getSession().users().getUserById(c.getRealm(), subject);
                var handle = RegistrationSession.capture(s, c.getRealm());
                var client = OtpBridgeClient.configured(c.getRealm().getName());
                if (handle == null || client == null || !eligible(c.getRealm(), user)) { deny(c); return; }
                // Validate the configured realm policy before spending the proof.
                // No credential, password or password-derived data leaves Keycloak.
                var policy = c.getSession().getProvider(PasswordPolicyManagerProvider.class);
                if (policy == null) { deny(c); return; }
                if (policy.validate(c.getRealm(), user, password) != null) {
                    show(c, "verified", "رمز عبور با سیاست امنیتی سامانه سازگار نیست."); return;
                }
                var challenge = UUID.fromString(s.getAuthNote(ID));
                if (!client.claimStaffPasswordWrite(handle, challenge) || !eligible(c.getRealm(), user)) {
                    deny(c); return;
                }
                // Keycloak's own credential manager applies its password policy and hashing.
                // Do not temporarily enable the user or create any authentication session.
                if (!user.credentialManager().updateCredential(UserCredentialModel.password(password, false))) {
                    deny(c); return;
                }
                s.setAuthNote(PHASE, "password-written");
                show(c, "password-written", "");
            } catch (InterruptedException ex) {
                Thread.currentThread().interrupt(); deny(c);
            } catch (IOException | RuntimeException ex) { deny(c); }
            return;
        }
        if ("password-written".equals(phase)) {
            if (!"finish-password".equals(op)) { deny(c); return; }
            var subject = s.getAuthNote(SUBJECT);
            var user = subject == null ? null : c.getSession().users().getUserById(c.getRealm(), subject);
            // Separate HTTP transaction and independent reverse read of the issuer.
            try {
                var handle = RegistrationSession.capture(s, c.getRealm());
                var client = OtpBridgeClient.configured(c.getRealm().getName());
                if (handle == null || client == null || !eligible(c.getRealm(), user, true) ||
                        !client.confirmStaffPassword(handle, UUID.fromString(s.getAuthNote(ID)))) {
                    deny(c); return;
                }
            } catch (InterruptedException ex) {
                Thread.currentThread().interrupt(); deny(c); return;
            } catch (IOException | RuntimeException ex) { deny(c); return; }
            clear(c);
            s.setAuthNote(OtpSessionEvidenceResource.PURPOSE_NOTE, "InitialPassword");
            show(c, "password-confirmed", "");
            return;
        }
        boolean sending = ("start".equals(phase) && "send".equals(op)) ||
                ("code".equals(phase) && "resend".equals(op));
        boolean verifying = "code".equals(phase) && "verify".equals(op);
        if ((!sending && !verifying) || (verifying && fields.get("code") != null &&
                fields.get("code").size() != 1)) { deny(c); return; }
        var message = sending ? SEND : INVALID;
        if ("true".equals(s.getAuthNote(BLOCKED))) { show(c, "code", message); return; }
        try {
            var handle = RegistrationSession.capture(s, c.getRealm());
            var client = OtpBridgeClient.configured(c.getRealm().getName());
            var subject = s.getAuthNote(SUBJECT);
            var user = subject == null ? null : c.getSession().users().getUserById(c.getRealm(), subject);
            if (handle == null || client == null || !eligible(c.getRealm(), user)) { block(c, message); return; }
            var raw = s.getAuthNote(ID);
            var id = raw == null ? null : UUID.fromString(raw);
            long revision = id == null ? 0 : Long.parseLong(s.getAuthNote(REV));
            if (id != null && revision < 1) { block(c, message); return; }
            if (sending) {
                if ("send".equals(op) && id != null) { block(c, message); return; }
                var receipt = client.sendStaffInitialPassword(handle, id, revision);
                if (receipt == null) { block(c, message); return; }
                if (!"NotAdmitted".equals(receipt.status())) {
                    s.setAuthNote(ID, receipt.challengeId().toString());
                    s.setAuthNote(REV, Long.toString(receipt.revision()));
                    if ("AwaitingCode".equals(receipt.status())) s.removeAuthNote(CLOSED);
                    else s.setAuthNote(CLOSED, "true");
                }
            } else if (id != null && !"true".equals(s.getAuthNote(CLOSED))) {
                var result = client.verifyStaffInitialPassword(handle, id, revision, digits(fields.getFirst("code")));
                if ("ConsumptionCommitted".equals(result)) {
                    // The backend independently re-resolves this exact session,
                    // subject, registered mobile and fresh consumed evidence.
                    if (!eligible(c.getRealm(), user) || !client.reserveStaffInitialPassword(handle, id)) {
                        block(c, message); return;
                    }
                    // Keep exact server-owned subject, mobile and challenge
                    // for the one-time password-write claim in the next request.
                    show(c, "verified", "");
                    return;
                }
                if ("Incorrect".equals(result) || "Expired".equals(result) || "Exhausted".equals(result)) {
                    s.setAuthNote(REV, Long.toString(Math.addExact(revision, 1)));
                    if (!"Incorrect".equals(result)) s.setAuthNote(CLOSED, "true");
                } else { block(c, message); return; }
            }
            show(c, "code", message);
        } catch (InterruptedException ex) {
            Thread.currentThread().interrupt(); block(c, message);
        } catch (IOException | RuntimeException ex) { block(c, message); }
    }
}
