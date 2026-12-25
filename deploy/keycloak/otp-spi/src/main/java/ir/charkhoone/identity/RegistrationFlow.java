package ir.charkhoone.identity;

import java.io.IOException;
import java.util.List;
import java.util.UUID;
import org.keycloak.authentication.AuthenticationFlowContext;
import org.keycloak.authentication.AuthenticationFlowError;

/** Optional customer registration inside the existing OTP browser execution. */
final class RegistrationFlow {
    private RegistrationFlow() {}

    static boolean active(AuthenticationFlowContext c) {
        return c.getAuthenticationSession().getAuthNote(RegistrationSession.PHASE) != null;
    }

    static void begin(AuthenticationFlowContext c) {
        var s = c.getAuthenticationSession();
        if (!RegistrationSession.enabled(c.getRealm(), s) || c.getUser() != null ||
                s.getAuthenticatedUser() != null) { deny(c); return; }
        s.setAuthNote(OtpSessionEvidenceResource.PURPOSE_NOTE, "Registration");
        show(c, "phone", "");
    }

    private static void show(AuthenticationFlowContext c, String phase, String message) {
        show(c, phase, message, false);
    }

    private static void show(AuthenticationFlowContext c, String phase, String message, boolean autoSend) {
        c.getAuthenticationSession().setAuthNote(RegistrationSession.PHASE, phase);
        if (NativeOtpResource.nativeSession(c)) { c.challenge(NativeOtpResource.prompt("registration-" + phase, message)); return; }
        c.challenge(c.form().setAttribute("otpCustomer", OtpLoginAuthenticator.customerOtpOnly(c.getAuthenticationSession().getClient().getClientId())).setAttribute("otpPhase", "registration-" + phase)
                .setAttribute("otpAutoSend", autoSend).setAttribute("otpMessage", message).createForm("charkhoone-otp-login.ftl"));
    }

    private static void clear(AuthenticationFlowContext c) {
        var s = c.getAuthenticationSession();
        for (String note : List.of(RegistrationSession.MOBILE, RegistrationSession.PHASE,
                RegistrationSession.SUBJECT, RegistrationSession.LEGACY_PASSWORD, RegistrationSession.ID,
                RegistrationSession.REV, OtpSessionEvidenceResource.PURPOSE_NOTE)) s.removeAuthNote(note);
    }

    private static void deny(AuthenticationFlowContext c) {
        clear(c);
        if (c.getAuthenticationSession() != null && c.getAuthenticationSession().getClient() != null &&
                OtpLoginAuthenticator.customerOtpOnly(c.getAuthenticationSession().getClient().getClientId())) {
            c.failure(AuthenticationFlowError.INVALID_CREDENTIALS, c.form()
                    .setAttribute("otpCustomer", true).setAttribute("otpPhase", "error")
                    .createForm("charkhoone-otp-login.ftl"));
        } else c.failure(AuthenticationFlowError.INVALID_CREDENTIALS);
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

    static void action(AuthenticationFlowContext c, Runnable clearLogin) {
        var s = c.getAuthenticationSession();
        var fields = c.getHttpRequest().getDecodedFormParameters();
        var phase = s.getAuthNote(RegistrationSession.PHASE);
        var operations = fields.get("operation");
        if (!RegistrationSession.enabled(c.getRealm(), s) || operations == null || operations.size() != 1 ||
                !"Registration".equals(s.getAuthNote(OtpSessionEvidenceResource.PURPOSE_NOTE))) {
            deny(c); return;
        }
        String op = operations.getFirst();
        if ("phone".equals(phase)) {
            if (!"identify".equals(op) || c.getUser() != null || s.getAuthenticatedUser() != null ||
                    fields.get("mobile") == null || fields.get("mobile").size() != 1) { deny(c); return; }
            String mobile = digits(fields.getFirst("mobile"));
            if (mobile == null || !mobile.matches("09[0-9]{9}")) {
                show(c, "phone", "شماره موبایل را به صورت ۱۱ رقم وارد کنید."); return;
            }
            s.setAuthNote(RegistrationSession.MOBILE, mobile);
            // Commit the normalized number before the browser POSTs the
            // existing session-bound send action. NotAdmitted/resend responses
            // deliberately do not auto-submit, which would form a retry loop.
            show(c, "start", "", OtpLoginAuthenticator.customerOtpOnly(s.getClient().getClientId()));
            return;
        }
        var handle = RegistrationSession.capture(s, c.getRealm());
        var bridge = OtpBridgeClient.configured(c.getRealm().getName());
        if (handle == null || bridge == null) { deny(c); return; }
        try {
            if ("created".equals(phase)) {
                String subject = s.getAuthNote(RegistrationSession.SUBJECT);
                var user = c.getUser();
                if (!"finish".equals(op) || subject == null || user == null || !subject.equals(user.getId()) ||
                        !OtpLoginAuthenticator.permittedUser(c.getRealm(), user, true) ||
                        !bridge.complete(handle, UUID.fromString(s.getAuthNote(RegistrationSession.ID)))) {
                    deny(c); return;
                }
                if (!CustomerOfflineAccessPolicy.grantAfterVerified(c.getRealm(), s.getClient().getClientId(), s.getClientNote("scope"), user)) {
                    deny(c); return;
                }
                clear(c);
                clearLogin.run();
                c.success();
                return;
            }
            if (c.getUser() != null || s.getAuthenticatedUser() != null ||
                    s.getAuthNote(RegistrationSession.SUBJECT) != null) { deny(c); return; }
            String rawId = s.getAuthNote(RegistrationSession.ID);
            UUID id = rawId == null ? null : UUID.fromString(rawId);
            long revision = id == null ? 0 : Long.parseLong(s.getAuthNote(RegistrationSession.REV));
            boolean send = ("start".equals(phase) && "send".equals(op)) ||
                    (("code".equals(phase) || "resend".equals(phase)) && "resend".equals(op));
            if (send) {
                var receipt = bridge.sendRegistration(handle, id, revision);
                if (receipt == null) { deny(c); return; }
                if (!"NotAdmitted".equals(receipt.status())) {
                    s.setAuthNote(RegistrationSession.ID, receipt.challengeId().toString());
                    s.setAuthNote(RegistrationSession.REV, Long.toString(receipt.revision()));
                    if (!"AwaitingCode".equals(receipt.status())) {
                        show(c, "resend", "ارسال کد تأیید نشد."); return;
                    }
                }
                boolean needsRetry = id == null && "NotAdmitted".equals(receipt.status());
                String message = OtpLoginAuthenticator.customerOtpOnly(s.getClient().getClientId())
                        ? (needsRetry ? "برای دریافت کد دوباره تلاش کنید." : OtpLoginAuthenticator.CUSTOMER_CODE_MESSAGE)
                        : "در صورت امکان، کد ارسال می‌شود.";
                show(c, needsRetry ? "start" : "code", message);
                return;
            }
            if (!"code".equals(phase) || !"verify".equals(op) || id == null ||
                    (fields.get("code") != null && fields.get("code").size() != 1)) {
                deny(c); return;
            }
            String result = bridge.verifyRegistration(handle, id, revision, digits(fields.getFirst("code")));
            if ("Incorrect".equals(result) || "Expired".equals(result) || "Exhausted".equals(result)) {
                s.setAuthNote(RegistrationSession.REV, Long.toString(Math.addExact(revision, 1)));
                show(c, "Incorrect".equals(result) ? "code" : "resend", "کد واردشده معتبر نیست."); return;
            }
            if (!"ConsumptionCommitted".equals(result)) { deny(c); return; }
            // A new server-generated subject is returned only for a newly committed reservation.
            // Never adopt an existing Keycloak account, even if a collision occurs.
            String subject = bridge.reserve(handle, id);
            if (subject == null || !UUID.fromString(subject).toString().equals(subject) ||
                    c.getSession().users().getUserById(c.getRealm(), subject) != null) { deny(c); return; }
            // Identity creation grants no roles or default required actions.
            String mobile = s.getAuthNote(RegistrationSession.MOBILE);
            if (mobile == null || !mobile.matches("09[0-9]{9}")) { deny(c); return; }
            // The verified number is also the Keycloak username for its native
            // password form. A collision fails creation without linking accounts.
            var user = c.getSession().users().addUser(c.getRealm(), subject, mobile, false, false);
            user.setEnabled(true);
            if (!OtpLoginAuthenticator.permittedUser(c.getRealm(), user, true)) { deny(c); return; }
            s.setAuthNote(RegistrationSession.SUBJECT, subject);
            // Ignore any legacy/forged setPassword parameter. Customer registration is OTP-only.
            s.removeAuthNote(RegistrationSession.LEGACY_PASSWORD);
            c.setUser(user);
            // A new HTTP action lets Keycloak commit the account and session before binding.
            show(c, "created", "");
        } catch (InterruptedException ex) {
            Thread.currentThread().interrupt(); deny(c);
        } catch (IOException | RuntimeException ex) {
            // An uncertain reservation or creation is never replayed or linked automatically.
            deny(c);
        }
    }
}
