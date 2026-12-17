package ir.charkhoone.identity;

import java.nio.charset.StandardCharsets;
import java.util.Base64;
import org.keycloak.authentication.AuthenticationFlowContext;
import org.keycloak.models.ClientModel;
import org.keycloak.models.KeycloakSession;
import org.keycloak.models.RealmModel;
import org.keycloak.models.UserModel;
import org.keycloak.sessions.AuthenticationSessionModel;
import org.keycloak.sessions.RootAuthenticationSessionModel;

/**
 * Issuer-side session evidence only. Not a credential, phone proof, OTP
 * verifier, or authorization grant. Never expose the handle to a browser.
 * Only for an already identified, enabled user in an active Keycloak flow.
 */
public final class ActiveOtpSession {
    private ActiveOtpSession() {}

    public record Evidence(String realm, String clientId, String rootId,
                           String clientUuid, String tabId, String subject) {
        public String handle() {
            return encode(rootId) + "." + encode(clientUuid) + "." + encode(tabId);
        }

        // Do not leak authentication session identifiers or subject into logs.
        @Override public String toString() { return "ActiveOtpSession.Evidence"; }
    }

    private static String encode(String value) {
        return Base64.getUrlEncoder().withoutPadding()
                .encodeToString(value.getBytes(StandardCharsets.UTF_8));
    }

    private static boolean present(String value) {
        return value != null && !value.isBlank();
    }

    public static Evidence capture(AuthenticationFlowContext context) {
        if (context == null || context.getRealm() == null) return null;
        var auth = context.getAuthenticationSession();
        var user = context.getUser();
        if (auth == null || user == null || !user.isEnabled() ||
                auth.getParentSession() == null || auth.getClient() == null ||
                auth.getAuthenticatedUser() == null ||
                !user.getId().equals(auth.getAuthenticatedUser().getId())) return null;
        var realm = context.getRealm();
        var client = auth.getClient();
        var parent = auth.getParentSession();
        if (parent.getRealm() == null || !realm.getId().equals(parent.getRealm().getId()) ||
                !client.isEnabled() || !present(parent.getId()) || !present(client.getId()) ||
                !present(client.getClientId()) || !present(auth.getTabId()) ||
                !present(user.getId())) return null;
        var evidence = new Evidence(realm.getName(), client.getClientId(), parent.getId(),
                client.getId(), auth.getTabId(), user.getId());
        return resolve(context.getSession(), realm, evidence) != null ? evidence : null;
    }

    // Re-resolve the exact server-owned root/client/tab and current account.
    // The caller must separately authenticate and authorize the actual operation.
    public static AuthenticationSessionModel resolve(KeycloakSession session, RealmModel realm, Evidence evidence) {
        if (session == null || realm == null || evidence == null ||
                !realm.getName().equals(evidence.realm()) || !present(evidence.rootId()) ||
                !present(evidence.clientUuid()) || !present(evidence.clientId()) ||
                !present(evidence.tabId()) || !present(evidence.subject())) return null;
        ClientModel client = realm.getClientById(evidence.clientUuid());
        if (client == null || !client.isEnabled() ||
                !client.getClientId().equals(evidence.clientId())) return null;
        RootAuthenticationSessionModel root = session.authenticationSessions()
                .getRootAuthenticationSession(realm, evidence.rootId());
        if (root == null || root.getRealm() == null ||
                !realm.getId().equals(root.getRealm().getId())) return null;
        AuthenticationSessionModel auth = root.getAuthenticationSession(client, evidence.tabId());
        if (auth == null || auth.getClient() == null ||
                !client.getId().equals(auth.getClient().getId()) ||
                !evidence.tabId().equals(auth.getTabId())) return null;
        UserModel bound = auth.getAuthenticatedUser();
        if (bound == null || !bound.isEnabled() || !bound.getId().equals(evidence.subject())) return null;
        UserModel current = session.users().getUserById(realm, evidence.subject());
        if (current == null || !current.isEnabled()) return null;
        return auth;
    }
}
