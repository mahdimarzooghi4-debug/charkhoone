package ir.charkhoone.identity;

import jakarta.ws.rs.core.MultivaluedMap;
import jakarta.ws.rs.core.Response;
import org.keycloak.authentication.AuthenticationFlowContext;
import org.keycloak.authentication.AuthenticationFlowError;
import org.keycloak.authentication.Authenticator;
import org.keycloak.authentication.authenticators.browser.UsernamePasswordForm;
import org.keycloak.authentication.authenticators.browser.UsernamePasswordFormFactory;
import org.keycloak.models.KeycloakSession;

/** Exact partner-client presentation of the standard password execution, with a separate
 * existing first-time staff proof action. Never validates passwords itself. */
public final class BankUsernamePasswordForm extends UsernamePasswordForm {
    static final String CLIENT = "charkhoone-bank-web";
    private static final String SETUP = "staff-initial-password";

    public BankUsernamePasswordForm(KeycloakSession session) { super(session); }

    static String categoryForClient(String clientId) {
        if (clientId == null) return null;
        return switch (clientId) {
            case CLIENT -> "bank-manager";
            case "charkhoone-organization-web" -> "organization-manager";
            case "charkhoone-brokerage-web" -> "brokerage-manager";
            default -> null;
        };
    }

    static String label(AuthenticationFlowContext context) {
        var auth = context.getAuthenticationSession();
        if (auth == null || auth.getClient() == null || !auth.getClient().isEnabled()) return null;
        var category = categoryForClient(auth.getClient().getClientId());
        if (category == null) return null;
        return switch (category) {
            case "bank-manager" -> "بانک";
            case "organization-manager" -> "سازمان";
            case "brokerage-manager" -> "کارگزاری";
            default -> null;
        };
    }

    static boolean partner(AuthenticationFlowContext c) { return label(c) != null; }

    private boolean customPage(AuthenticationFlowContext c) {
        // Keep preselected users, passwordless/passkeys and upstream flow
        // conditions in Keycloak's standard UI without weakening their policy.
        return partner(c) && !isUserAlreadySetBeforeUsernamePasswordAuth(c) &&
                !Boolean.parseBoolean(c.getAuthenticationSession().getAuthNote(USERNAME_HIDDEN)) &&
                !isConditionalPasskeysEnabled(c.getUser());
    }

    private boolean setupAvailable(AuthenticationFlowContext c) {
        return customPage(c) && c.getUser() == null && c.getAuthenticationSession().getAuthenticatedUser() == null &&
                StaffInitialPasswordFlow.enabled(c.getRealm(), c.getAuthenticationSession());
    }

    @Override public void authenticate(AuthenticationFlowContext c) {
        if (!partner(c)) { c.failure(AuthenticationFlowError.INVALID_CREDENTIALS); return; }
        // Resume cannot restart or convert an in-progress staff proof into login.
        if (StaffInitialPasswordFlow.active(c)) { c.failure(AuthenticationFlowError.INVALID_CREDENTIALS); return; }
        super.authenticate(c);
    }

    @Override public void action(AuthenticationFlowContext c) {
        if (!partner(c)) { c.failure(AuthenticationFlowError.INVALID_CREDENTIALS); return; }
        if (StaffInitialPasswordFlow.active(c)) { StaffInitialPasswordFlow.action(c); return; }
        var fields = c.getHttpRequest().getDecodedFormParameters();
        var operations = fields.get("operation");
        if (operations != null) {
            if (operations.size() != 1 || !SETUP.equals(operations.getFirst()) ||
                    fields.containsKey("username") || fields.containsKey("password") || !setupAvailable(c)) {
                c.failure(AuthenticationFlowError.INVALID_CREDENTIALS); return;
            }
            StaffInitialPasswordFlow.begin(c);
            return;
        }
        // Keycloak retains password validation, brute-force accounting, disabled
        // user checks, remember-me behavior and all other browser executions.
        super.action(c);
    }

    @Override protected Response challenge(AuthenticationFlowContext c, MultivaluedMap<String, String> fields) {
        if (!customPage(c)) return super.challenge(c, fields);
        var form = c.form().setAttribute("partnerLabel", label(c)).setAttribute("bankSetupEnabled", setupAvailable(c))
                .setAttribute("bankUsername", fields.getFirst("username"))
                .setAttribute("bankRemember", "on".equals(fields.getFirst("rememberMe")));
        // createForm(customTemplate) does not supply Keycloak's usual LoginBean.
        // Only these ordinary non-secret hint values are passed to our template.
        return form.createForm("charkhoone-bank-login.ftl");
    }

    @Override protected Response challenge(AuthenticationFlowContext c, String error, String field) {
        if (!customPage(c)) return super.challenge(c, error, field);
        // This changes only the response body. The caller's forceChallenge /
        // failureChallenge and event still control brute-force accounting.
        return c.form().setExecution(c.getExecution().getId()).setAttribute("partnerLabel", label(c))
                .setAttribute("bankSetupEnabled", setupAvailable(c))
                .setAttribute("bankLoginRejected", error != null)
                .createForm("charkhoone-bank-login.ftl");
    }

    public static final class Factory extends UsernamePasswordFormFactory {
        @Override public String getId() { return "charkhoone-bank-username-password"; }
        @Override public String getDisplayType() { return "CharKhoone Partner Username Password Form"; }
        @Override public String getHelpText() { return "Exact bank, organization and brokerage password execution with gated initial staff setup."; }
        @Override public Authenticator create(KeycloakSession session) { return new BankUsernamePasswordForm(session); }
    }
}
