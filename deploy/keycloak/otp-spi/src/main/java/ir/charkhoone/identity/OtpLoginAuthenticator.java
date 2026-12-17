package ir.charkhoone.identity;

import java.io.IOException;
import java.util.Arrays;
import java.util.List;
import java.util.Set;
import java.util.UUID;
import java.util.stream.Collectors;
import org.keycloak.Config;
import org.keycloak.authentication.AuthenticationFlowContext;
import org.keycloak.authentication.AuthenticationFlowError;
import org.keycloak.authentication.Authenticator;
import org.keycloak.authentication.AuthenticatorFactory;
import org.keycloak.models.AuthenticationExecutionModel;
import org.keycloak.models.KeycloakSession;
import org.keycloak.models.KeycloakSessionFactory;
import org.keycloak.models.RealmModel;
import org.keycloak.models.UserModel;
import org.keycloak.models.utils.RoleUtils;
import org.keycloak.provider.ProviderConfigProperty;

/** Candidate required execution for an already identified customer.
 * Disabled by default, not installed in any normal realm flow.
 */
public final class OtpLoginAuthenticator implements Authenticator, AuthenticatorFactory {
    private static final String OWNER = "charkhoone.otp.owner";
    private static final String HANDLE = "charkhoone.otp.handle";
    private static final String ID = "charkhoone.otp.challenge";
    private static final String REV = "charkhoone.otp.revision";
    private static final String PHASE = "charkhoone.otp.phase";

    private ActiveOtpSession.Evidence eligible(AuthenticationFlowContext context) {
        var e = ActiveOtpSession.capture(context);
        if (e == null || OtpBridgeClient.configured(e.realm()) == null) return null;
        var clients = System.getenv("CHARKHOONE_OTP_LOGIN_ALLOWED_CLIENTS");
        var appId = System.getenv("CHARKHOONE_OTP_EVIDENCE_APP_CLIENT");
        var roleIds = System.getenv("CHARKHOONE_OTP_LOGIN_ALLOWED_ROLE_IDS");
        if (clients == null || appId == null || roleIds == null ||
                !Arrays.asList(clients.split(",")).contains(e.clientId())) return null;
        var app = context.getRealm().getClientByClientId(appId);
        var user = context.getUser();
        if (app == null || user == null || user.getServiceAccountClientLink() != null ||
                user.getRequiredActionsStream().findAny().isPresent()) return null;
        var customer = app.getRole("customer");
        if (customer == null || !user.hasRole(customer)) return null;
        Set<String> allowed = Arrays.stream(roleIds.split(",")).collect(Collectors.toSet());
        if (!allowed.contains(customer.getId())) return null;
        if (RoleUtils.getDeepUserRoleMappings(user).stream().anyMatch(r -> !allowed.contains(r.getId())))
            return null;
        return e;
    }

    private void clear(AuthenticationFlowContext c) {
        var s = c.getAuthenticationSession();
        for (String note : List.of(OWNER, HANDLE, ID, REV, PHASE, OtpSessionEvidenceResource.PURPOSE_NOTE))
            s.removeAuthNote(note);
    }
    private void deny(AuthenticationFlowContext c) {
        clear(c);
        c.failure(AuthenticationFlowError.INVALID_CREDENTIALS);
    }
    private void show(AuthenticationFlowContext c, String phase, String message) {
        c.getAuthenticationSession().setAuthNote(PHASE, phase);
        c.challenge(c.form().setAttribute("otpPhase", phase).setAttribute("otpMessage", message)
                .createForm("charkhoone-otp-login.ftl"));
    }

    @Override public void authenticate(AuthenticationFlowContext c) {
        var e = eligible(c);
        if (e == null) { deny(c); return; }
        var s = c.getAuthenticationSession();
        // Don't automatically send when starting or re-entering this execution.
        // Persist the purpose note before a separate browser action: the reverse
        // callback must see committed Keycloak session state.
        if (s.getAuthNote(PHASE) != null) { deny(c); return; }
        s.setAuthNote(OWNER, e.subject());
        s.setAuthNote(HANDLE, e.handle());
        s.setAuthNote(OtpSessionEvidenceResource.PURPOSE_NOTE, "Login");
        show(c, "start", "");
    }

    @Override public void action(AuthenticationFlowContext c) {
        var e = eligible(c);
        var s = c.getAuthenticationSession();
        if (e == null || !e.subject().equals(s.getAuthNote(OWNER)) || !e.handle().equals(s.getAuthNote(HANDLE)) ||
                !"Login".equals(s.getAuthNote(OtpSessionEvidenceResource.PURPOSE_NOTE))) {
            deny(c); return;
        }
        var phase = s.getAuthNote(PHASE);
        var fields = c.getHttpRequest().getDecodedFormParameters();
        var operation = fields.getFirst("operation");
        if (fields.get("operation") == null || fields.get("operation").size() != 1) { deny(c); return; }
        try {
            var bridge = OtpBridgeClient.configured(e.realm());
            if (bridge == null) { deny(c); return; }
            if ("send".equals(operation) && "start".equals(phase)) {
                if (s.getAuthNote(ID) != null) { deny(c); return; }
                deliver(c, bridge.send(e, null, 0), false);
                return;
            }
            if (!"code".equals(phase) && !"resend".equals(phase)) { deny(c); return; }
            var id = UUID.fromString(s.getAuthNote(ID));
            var revision = Long.parseLong(s.getAuthNote(REV));
            if (revision < 1) { deny(c); return; }
            if ("resend".equals(operation)) {
                deliver(c, bridge.send(e, id, revision), true);
                return;
            }
            if (!"verify".equals(operation) || !"code".equals(phase)) { deny(c); return; }
            // Invalid digits still count at the backend; never echo or log the code.
            var code = fields.getFirst("code");
            if (fields.get("code") != null && fields.get("code").size() != 1) { deny(c); return; }
            if (code != null && code.length() > 64) code = null;
            var result = bridge.verify(e, id, revision, code);
            if ("ConsumptionCommitted".equals(result)) {
                // A new local check is required; no retry on uncertain acknowledgement.
                var current = eligible(c);
                if (!e.equals(current)) { deny(c); return; }
                clear(c);
                c.success();
                return;
            }
            if ("Incorrect".equals(result)) {
                s.setAuthNote(REV, Long.toString(Math.addExact(revision, 1)));
                show(c, "code", "کد واردشده معتبر نیست.");
                return;
            }
            if ("Expired".equals(result) || "Exhausted".equals(result)) {
                s.setAuthNote(REV, Long.toString(Math.addExact(revision, 1)));
                show(c, "resend", "کد قبلی قابل استفاده نیست. ارسال مجدد را انتخاب کنید.");
                return;
            }
            // Stale, rejected, unknown or ambiguous result cannot authenticate.
            deny(c);
        } catch (InterruptedException ex) {
            Thread.currentThread().interrupt();
            deny(c);
        } catch (IOException | RuntimeException ex) {
            deny(c);
        }
    }

    private void deliver(AuthenticationFlowContext c, OtpBridgeClient.Receipt receipt, boolean replacing) {
        if (receipt == null) { deny(c); return; }
        var s = c.getAuthenticationSession();
        if ("NotAdmitted".equals(receipt.status())) {
            show(c, replacing ? s.getAuthNote(PHASE) : "start", "درخواست ارسال در حال حاضر پذیرفته نشد.");
            return;
        }
        s.setAuthNote(ID, receipt.challengeId().toString());
        s.setAuthNote(REV, Long.toString(receipt.revision()));
        if ("AwaitingCode".equals(receipt.status())) show(c, "code", "");
        else show(c, "resend", "ارسال کد تأیید نشد. در صورت امکان دوباره درخواست دهید.");
    }

    @Override public boolean requiresUser() { return true; }
    @Override public boolean configuredFor(KeycloakSession s, RealmModel r, UserModel u) { return true; }
    @Override public void setRequiredActions(KeycloakSession s, RealmModel r, UserModel u) {}
    @Override public Authenticator create(KeycloakSession session) { return this; }
    @Override public String getId() { return "charkhoone-otp-login-candidate"; }
    @Override public String getDisplayType() { return "Charkhoone OTP login (candidate)"; }
    @Override public String getReferenceCategory() { return null; }
    @Override public boolean isConfigurable() { return false; }
    @Override public boolean isUserSetupAllowed() { return false; }
    @Override public AuthenticationExecutionModel.Requirement[] getRequirementChoices() {
        return new AuthenticationExecutionModel.Requirement[] {
            AuthenticationExecutionModel.Requirement.REQUIRED, AuthenticationExecutionModel.Requirement.DISABLED
        };
    }
    @Override public String getHelpText() { return "Requires an identified customer and configured OTP bridge."; }
    @Override public List<ProviderConfigProperty> getConfigProperties() { return List.of(); }
    @Override public void init(Config.Scope config) {}
    @Override public void postInit(KeycloakSessionFactory factory) {}
    @Override public void close() {}
}
