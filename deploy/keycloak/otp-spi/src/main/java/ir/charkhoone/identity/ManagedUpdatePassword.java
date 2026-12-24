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
    static boolean enforced(RealmModel realm) {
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

    private static boolean customerClient(RequiredActionContext context) {
        var auth = context.getAuthenticationSession();
        return auth != null && auth.getClient() != null &&
                OtpLoginAuthenticator.customerOtpOnly(auth.getClient().getClientId());
    }

    @Override public void requiredActionChallenge(RequiredActionContext context) {
        if (customerClient(context)) { context.failure(); return; }
        super.requiredActionChallenge(context);
    }

    @Override public void processAction(RequiredActionContext context) {
        if (customerClient(context)) { context.failure(); return; }
        var auth = context.getAuthenticationSession();
        var subject = auth.getAuthNote(OtpLoginAuthenticator.RECOVERY_PROVEN_SUBJECT);
        var mobile = auth.getAuthNote(OtpLoginAuthenticator.RECOVERY_PROVEN_MOBILE);
        boolean staff = "true".equals(auth.getAuthNote(OtpLoginAuthenticator.STAFF_RECOVERY_PROVEN));
        if (subject != null || mobile != null || staff) {
            var user = context.getUser();
            if (!OtpLoginAuthenticator.recoveryEnabled(context.getRealm()) ||
                    subject == null || mobile == null || user == null || !subject.equals(user.getId()) ||
                    !(staff ? OtpLoginAuthenticator.staffRecoveryEnabled(context.getRealm(), auth.getClient().getClientId()) &&
                        OtpLoginAuthenticator.permittedStaff(context.getRealm(), user) :
                        OtpLoginAuthenticator.permittedUser(context.getRealm(), user, true)) ||
                    !"true".equals(auth.getAuthNote(org.keycloak.services.managers.AuthenticationManager.END_AFTER_REQUIRED_ACTIONS))) {
                context.failure(); return;
            }
            try {
                var bridge = OtpBridgeClient.configured(context.getRealm().getName());
                if (bridge == null || !subject.equals(staff ? bridge.identifyStaff(context.getRealm().getName(),
                        auth.getClient().getClientId(), mobile) : bridge.identify(context.getRealm().getName(),
                        auth.getClient().getClientId(), mobile))) { context.failure(); return; }
            } catch (InterruptedException ex) {
                Thread.currentThread().interrupt(); context.failure(); return;
            } catch (java.io.IOException | RuntimeException ex) { context.failure(); return; }
        }
        if (enforced(context.getRealm())) {
            // The browser may omit or uncheck this option. Policy is issuer-owned.
            context.getHttpRequest().getDecodedFormParameters().putSingle("logout-sessions", "on");
        }
        super.processAction(context);
    }
}
