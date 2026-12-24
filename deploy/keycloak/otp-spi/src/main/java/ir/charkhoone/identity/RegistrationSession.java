package ir.charkhoone.identity;

import java.nio.charset.StandardCharsets;
import java.util.Base64;
import org.keycloak.models.KeycloakSession;
import org.keycloak.models.RealmModel;
import org.keycloak.sessions.AuthenticationSessionModel;

/** Server-owned registration state. No browser-supplied subject or session handle. */
final class RegistrationSession {
    static final String MOBILE = "charkhoone.registration.mobile";
    static final String PHASE = "charkhoone.registration.phase";
    static final String SUBJECT = "charkhoone.registration.created-subject";
    // Clean up the old note even for browser sessions created before the upgrade.
    static final String LEGACY_PASSWORD = "charkhoone.registration.set-password";
    static final String ID = "charkhoone.registration.challenge";
    static final String REV = "charkhoone.registration.revision";

    record Handle(String realm, String clientId, String root, String clientUuid, String tab) {
        String value() { return encode(root) + "." + encode(clientUuid) + "." + encode(tab); }
    }

    private static String encode(String s) {
        return Base64.getUrlEncoder().withoutPadding().encodeToString(s.getBytes(StandardCharsets.UTF_8));
    }
    private static String decode(String s) {
        String value = new String(Base64.getUrlDecoder().decode(s), StandardCharsets.UTF_8);
        if (!encode(value).equals(s)) throw new IllegalArgumentException("Invalid handle");
        return value;
    }
    static Handle capture(AuthenticationSessionModel auth, RealmModel realm) {
        if (auth == null || realm == null || auth.getParentSession() == null ||
                auth.getParentSession().getRealm() == null || auth.getClient() == null ||
                !realm.getId().equals(auth.getParentSession().getRealm().getId()) ||
                !auth.getClient().isEnabled() || auth.getTabId() == null ||
                auth.getParentSession().getId() == null) return null;
        return new Handle(realm.getName(), auth.getClient().getClientId(), auth.getParentSession().getId(),
                auth.getClient().getId(), auth.getTabId());
    }
    static AuthenticationSessionModel resolve(KeycloakSession session, RealmModel realm, String clientId, String handle) {
        if (handle == null || handle.length() > 2048) return null;
        try {
            String[] parts = handle.split("\\.", -1);
            if (parts.length != 3) return null;
            var client = realm.getClientById(decode(parts[1]));
            if (client == null || !client.isEnabled() || !clientId.equals(client.getClientId())) return null;
            var root = session.authenticationSessions().getRootAuthenticationSession(realm, decode(parts[0]));
            if (root == null || root.getRealm() == null || !realm.getId().equals(root.getRealm().getId())) return null;
            var auth = root.getAuthenticationSession(client, decode(parts[2]));
            var current = capture(auth, realm);
            return current != null && handle.equals(current.value()) ? auth : null;
        } catch (IllegalArgumentException ex) { return null; }
    }
    static boolean enabled(RealmModel realm, AuthenticationSessionModel auth) {
        String clients = System.getenv("CHARKHOONE_OTP_LOGIN_ALLOWED_CLIENTS");
        return realm != null && auth != null && auth.getClient() != null && auth.getClient().isEnabled() &&
                OtpLoginAuthenticator.customerOtpOnly(auth.getClient().getClientId()) &&
                "true".equals(System.getenv("CHARKHOONE_OTP_REGISTRATION_ENABLED")) && clients != null &&
                java.util.Arrays.asList(clients.split(",")).contains(auth.getClient().getClientId()) &&
                OtpBridgeClient.configured(realm.getName()) != null;
    }
}
