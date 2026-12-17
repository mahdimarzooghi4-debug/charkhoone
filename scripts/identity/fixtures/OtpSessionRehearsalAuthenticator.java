package ir.charkhoone.identity;

import java.util.List;
import java.util.Map;
import jakarta.ws.rs.core.Response;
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
import org.keycloak.provider.ProviderConfigProperty;

/** CI-only probe. Never package in a production provider or use as OTP. */
public final class OtpSessionRehearsalAuthenticator implements Authenticator, AuthenticatorFactory {
    @Override public void authenticate(AuthenticationFlowContext context) {
        var e = ActiveOtpSession.capture(context);
        if (e == null) {
            context.failure(AuthenticationFlowError.INTERNAL_ERROR);
            return;
        }
        var realm = context.getRealm();
        var session = context.getSession();
        var wrongTab = new ActiveOtpSession.Evidence(e.realm(), e.clientId(), e.rootId(),
                e.clientUuid(), e.tabId() + "-foreign", e.subject());
        var wrongClient = new ActiveOtpSession.Evidence(e.realm(), e.clientId() + "-foreign",
                e.rootId(), e.clientUuid(), e.tabId(), e.subject());
        var wrongSubject = new ActiveOtpSession.Evidence(e.realm(), e.clientId(), e.rootId(),
                e.clientUuid(), e.tabId(), e.subject() + "-foreign");
        var wrongRoot = new ActiveOtpSession.Evidence(e.realm(), e.clientId(), e.rootId() + "-foreign",
                e.clientUuid(), e.tabId(), e.subject());
        var wrongRealm = new ActiveOtpSession.Evidence(e.realm() + "-foreign", e.clientId(), e.rootId(),
                e.clientUuid(), e.tabId(), e.subject());
        if (ActiveOtpSession.resolve(session, realm, e) == null ||
                ActiveOtpSession.resolve(session, realm, wrongTab) != null ||
                ActiveOtpSession.resolve(session, realm, wrongClient) != null ||
                ActiveOtpSession.resolve(session, realm, wrongSubject) != null ||
                ActiveOtpSession.resolve(session, realm, wrongRoot) != null ||
                ActiveOtpSession.resolve(session, realm, wrongRealm) != null ||
                e.handle().equals(wrongTab.handle())) {
            context.failure(AuthenticationFlowError.INTERNAL_ERROR);
            return;
        }
        // CI-only: keep this authentication session active across a real separate
        // HTTPS request. Never expose the session handle through a production form.
        context.getAuthenticationSession().setAuthNote(OtpSessionEvidenceResource.PURPOSE_NOTE, "Login");
        context.challenge(Response.ok(Map.of("handle", e.handle(),
                "action", context.getActionUrl(context.generateAccessCode()).toString()))
                .type("application/json").header("Cache-Control", "no-store").build());
    }
    @Override public void action(AuthenticationFlowContext context) {
        if (ActiveOtpSession.capture(context) == null ||
                !"Login".equals(context.getAuthenticationSession().getAuthNote(OtpSessionEvidenceResource.PURPOSE_NOTE))) {
            context.failure(AuthenticationFlowError.INTERNAL_ERROR);
            return;
        }
        context.getAuthenticationSession().removeAuthNote(OtpSessionEvidenceResource.PURPOSE_NOTE);
        System.out.println("CHARKHOONE_OTP_SESSION_REHEARSAL_PASS");
        context.success(); // CI-only after mandatory password verification.
    }
    @Override public boolean requiresUser() { return true; }
    @Override public boolean configuredFor(KeycloakSession s, RealmModel r, UserModel u) { return true; }
    @Override public void setRequiredActions(KeycloakSession s, RealmModel r, UserModel u) {}
    @Override public Authenticator create(KeycloakSession session) { return this; }
    @Override public String getId() { return "charkhoone-otp-session-rehearsal"; }
    @Override public String getDisplayType() { return "Charkhoone CI-only session evidence probe"; }
    @Override public String getReferenceCategory() { return null; }
    @Override public boolean isConfigurable() { return false; }
    @Override public boolean isUserSetupAllowed() { return false; }
    @Override public AuthenticationExecutionModel.Requirement[] getRequirementChoices() {
        return new AuthenticationExecutionModel.Requirement[] {
            AuthenticationExecutionModel.Requirement.REQUIRED,
            AuthenticationExecutionModel.Requirement.DISABLED
        };
    }
    @Override public String getHelpText() { return "CI-only; not an OTP authenticator."; }
    @Override public List<ProviderConfigProperty> getConfigProperties() { return List.of(); }
    @Override public void init(Config.Scope config) {}
    @Override public void postInit(KeycloakSessionFactory factory) {}
    @Override public void close() {}
}
