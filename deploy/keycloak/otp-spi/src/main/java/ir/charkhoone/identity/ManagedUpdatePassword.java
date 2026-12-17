package ir.charkhoone.identity;

import org.keycloak.authentication.RequiredActionContext;
import org.keycloak.authentication.RequiredActionProvider;
import org.keycloak.authentication.requiredactions.UpdatePassword;
import org.keycloak.models.KeycloakSession;
import org.keycloak.models.RealmModel;

/**
 * Opt-in policy on the native password action. All credential validation,
 * storage and session invalidation remain in Keycloak. Never handle passwords
 * outside the inherited action, and preserve the original behavior elsewhere.
 */
public final class ManagedUpdatePassword extends UpdatePassword {
    private static boolean enforced(RealmModel realm) {
        return realm != null &&
                "true".equals(System.getenv("CHARKHOONE_PASSWORD_REVOKE_OTHER_SESSIONS")) &&
                realm.getName().equals(System.getenv("CHARKHOONE_PASSWORD_POLICY_REALM"));
    }

    // Same native provider ID and action semantics; higher factory order is
    // Keycloak's documented way to select an override.
    @Override public int order() { return 100; }

    @Override public RequiredActionProvider create(KeycloakSession session) {
        return new ManagedUpdatePassword();
    }

    @Override public int getMaxAuthAge(KeycloakSession session) {
        if (session != null && enforced(session.getContext().getRealm())) return 0;
        return super.getMaxAuthAge(session);
    }

    @Override public void processAction(RequiredActionContext context) {
        if (enforced(context.getRealm())) {
            // The browser may omit or uncheck this option. Policy is issuer-owned.
            context.getHttpRequest().getDecodedFormParameters().putSingle("logout-sessions", "on");
        }
        super.processAction(context);
    }
}
