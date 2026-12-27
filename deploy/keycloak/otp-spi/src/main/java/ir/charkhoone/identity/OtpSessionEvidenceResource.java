package ir.charkhoone.identity;

import java.nio.charset.StandardCharsets;
import java.util.Arrays;
import java.util.Base64;
import java.util.Map;
import java.util.LinkedHashMap;
import java.util.Set;
import jakarta.ws.rs.POST;
import jakarta.ws.rs.Path;
import jakarta.ws.rs.Consumes;
import jakarta.ws.rs.Produces;
import jakarta.ws.rs.core.Response;
import jakarta.ws.rs.ext.Provider;
import org.keycloak.Config;
import org.keycloak.models.KeycloakSession;
import org.keycloak.models.KeycloakSessionFactory;
import org.keycloak.models.utils.RoleUtils;
import org.keycloak.services.managers.AppAuthManager;
import org.keycloak.services.resource.RealmResourceProvider;
import org.keycloak.services.resource.RealmResourceProviderFactory;

/** Read-only, default-disabled issuer resource; never a public login or OTP endpoint. */
@Provider
public final class OtpSessionEvidenceResource implements RealmResourceProvider {
    public static final String PURPOSE_NOTE = "charkhoone.otp.purpose";
    private final KeycloakSession session;
    OtpSessionEvidenceResource(KeycloakSession session) { this.session = session; }

    @Override public Object getResource() { return this; }
    @Override public void close() {}

    private static boolean present(String value) { return value != null && !value.isBlank(); }
    private static Response deny(int status) {
        return Response.status(status).header("Cache-Control", "no-store").build();
    }
    private static Response loginDenied(String reason) {
        org.jboss.logging.Logger.getLogger(OtpSessionEvidenceResource.class)
                .warn("OTP login evidence denied: " + reason);
        return deny(403);
    }

    private static String decode(String encoded) {
        var value = new String(Base64.getUrlDecoder().decode(encoded), StandardCharsets.UTF_8);
        if (!Base64.getUrlEncoder().withoutPadding().encodeToString(value.getBytes(StandardCharsets.UTF_8)).equals(encoded))
            throw new IllegalArgumentException("Invalid handle");
        return value;
    }

    private int authorize() {
        var realm = session.getContext().getRealm();
        var configuredRealm = System.getenv("CHARKHOONE_OTP_EVIDENCE_REALM");
        var serviceId = System.getenv("CHARKHOONE_OTP_EVIDENCE_CLIENT");
        var audience = System.getenv("CHARKHOONE_OTP_EVIDENCE_AUDIENCE");
        var appId = System.getenv("CHARKHOONE_OTP_EVIDENCE_APP_CLIENT");
        var allowed = System.getenv("CHARKHOONE_OTP_EVIDENCE_ALLOWED_CLIENTS");
        if (realm == null || !present(configuredRealm) || !realm.getName().equals(configuredRealm) ||
                !present(serviceId) || !present(audience) || !present(appId) || !present(allowed) ||
                serviceId.equals(appId) || audience.equals(appId) || audience.equals(serviceId))
            return 404;
        var caller = realm.getClientByClientId(serviceId);
        if (caller == null || !caller.isEnabled() || caller.isPublicClient() || !caller.isServiceAccountsEnabled())
            return 401;
        var serviceUser = session.users().getServiceAccount(caller);
        var result = new AppAuthManager.BearerTokenAuthenticator(session).setAudience(audience).authenticate();
        if (result == null || result.token() == null || result.user() == null || result.client() == null ||
                serviceUser == null || !serviceUser.isEnabled() ||
                !serviceUser.getId().equals(result.user().getId()) ||
                !serviceUser.getId().equals(result.token().getSubject()) ||
                !caller.getId().equals(result.client().getId()) ||
                !serviceId.equals(result.token().getIssuedFor()) ||
                !"Bearer".equals(result.token().getType()) ||
                !Arrays.equals(new String[]{audience}, result.token().getAudience()))
            return 401;

        return 0;
    }

    @POST @Path("resolve") @Consumes("application/json") @Produces("application/json")
    public Response resolve(Map<String, Object> input) {
        int authorization = authorize();
        if (authorization != 0) return deny(authorization);
        var realm = session.getContext().getRealm();
        var appId = System.getenv("CHARKHOONE_OTP_EVIDENCE_APP_CLIENT");
        var allowed = System.getenv("CHARKHOONE_OTP_EVIDENCE_ALLOWED_CLIENTS");
        if (input == null || !input.keySet().equals(Set.of("realm", "clientId", "sessionId", "purpose")) ||
                !realm.getName().equals(input.get("realm")) ||
                !("Login".equals(input.get("purpose")) ||
                    ("PasswordRecovery".equals(input.get("purpose")) && OtpLoginAuthenticator.recoveryEnabled(realm))) ||
                !(input.get("clientId") instanceof String clientId) ||
                !Arrays.asList(allowed.split(",")).contains(clientId) ||
                !(input.get("sessionId") instanceof String handle) || handle.length() > 2048)
            return loginDenied("request-policy");
        try {
            var parts = handle.split("\\.", -1);
            if (parts.length != 3) return loginDenied("handle-shape");
            var rootId = decode(parts[0]);
            var clientUuid = decode(parts[1]);
            var tabId = decode(parts[2]);
            var client = realm.getClientById(clientUuid);
            if (client == null || !client.isEnabled() || !clientId.equals(client.getClientId())) return loginDenied("client-policy");
            var root = session.authenticationSessions().getRootAuthenticationSession(realm, rootId);
            if (root == null) return loginDenied("root-session-missing");
            var auth = root.getAuthenticationSession(client, tabId);
            if (auth == null || !input.get("purpose").equals(auth.getAuthNote(PURPOSE_NOTE)) ||
                    auth.getAuthenticatedUser() == null ||
                    "true".equals(auth.getAuthNote(OtpLoginAuthenticator.STAFF_LOGIN))) return loginDenied("session-purpose-or-user");
            boolean recovery = "PasswordRecovery".equals(input.get("purpose"));
            if (recovery != "true".equals(auth.getAuthNote(OtpLoginAuthenticator.RECOVERY_MODE)) ||
                    (recovery && !"true".equals(auth.getAuthNote(OtpLoginAuthenticator.PHONE_MODE)))) return loginDenied("recovery-policy");
            var subject = auth.getAuthenticatedUser().getId();
            var e = new ActiveOtpSession.Evidence(realm.getName(), clientId, rootId, clientUuid, tabId, subject);
            if (!handle.equals(e.handle()) || ActiveOtpSession.resolve(session, realm, e) == null) return loginDenied("active-session-mismatch");
            var user = session.users().getUserById(realm, subject);
            var app = realm.getClientByClientId(appId);
            boolean phone = "true".equals(auth.getAuthNote(OtpLoginAuthenticator.PHONE_MODE));
            boolean legacyAction = OtpLoginAuthenticator.legacyPasswordActionAllowed(clientId, phone, recovery);
            if (user == null || user.getServiceAccountClientLink() != null ||
                    user.getRequiredActionsStream().anyMatch(a -> !legacyAction || !"UPDATE_PASSWORD".equals(a)) ||
                    app == null) return loginDenied("account-policy");
            var customer = app.getRole("customer");
            if (customer == null || (!user.hasRole(customer) &&
                    !(phone && CustomerOfflineAccessPolicy.ordinaryRoleless(realm, RoleUtils.getDeepUserRoleMappings(user)))))
                return loginDenied("customer-role-policy");
            var roles = RoleUtils.getDeepUserRoleMappings(user).stream().map(r -> r.getId()).distinct().sorted().toList();
            var evidence = new LinkedHashMap<String, Object>(Map.of("realm", realm.getName(), "clientId", clientId,
                    "sessionId", handle, "purpose", input.get("purpose"), "subject", subject, "customerRoleId", customer.getId(), "roleIds", roles));
            // Only the authenticated reverse service can see this session-bound identifier.
            if ("true".equals(auth.getAuthNote(OtpLoginAuthenticator.PHONE_MODE))) {
                var original = auth.getAuthNote(OtpLoginAuthenticator.IDENTIFIED_MOBILE);
                if (original == null || !original.matches("09[0-9]{9}")) return loginDenied("identified-mobile-missing");
                evidence.put("identifiedMobile", original);
            }
            return Response.ok(evidence).header("Cache-Control", "no-store").build();
        } catch (IllegalArgumentException ex) {
            return loginDenied("invalid-evidence");
        }
    }

    @POST @Path("staff-login") @Consumes("application/json") @Produces("application/json")
    public Response staffLogin(Map<String, Object> input) { return staffSession(input, false); }

    @POST @Path("staff-recovery") @Consumes("application/json") @Produces("application/json")
    public Response staffRecovery(Map<String, Object> input) { return staffSession(input, true); }

    private Response staffSession(Map<String, Object> input, boolean recovery) {
        int authorization = authorize();
        if (authorization != 0) return deny(authorization);
        var realm = session.getContext().getRealm();
        var allowed = System.getenv("CHARKHOONE_OTP_EVIDENCE_ALLOWED_CLIENTS");
        var purpose = recovery ? "PasswordRecovery" : "Login";
        if (input == null || !input.keySet().equals(Set.of("realm", "clientId", "sessionId", "purpose")) ||
                !realm.getName().equals(input.get("realm")) || !purpose.equals(input.get("purpose")) ||
                !(input.get("clientId") instanceof String clientId) ||
                !Arrays.asList(allowed.split(",")).contains(clientId) ||
                !(recovery ? OtpLoginAuthenticator.staffRecoveryEnabled(realm, clientId) : OtpLoginAuthenticator.staffLoginEnabled(realm, clientId)) ||
                !(input.get("sessionId") instanceof String handle)) return deny(403);
        var auth = RegistrationSession.resolve(session, realm, clientId, handle);
        if (auth == null || !purpose.equals(auth.getAuthNote(PURPOSE_NOTE)) ||
                !"true".equals(auth.getAuthNote(OtpLoginAuthenticator.STAFF_LOGIN)) ||
                !"true".equals(auth.getAuthNote(OtpLoginAuthenticator.PHONE_MODE)) ||
                recovery != "true".equals(auth.getAuthNote(OtpLoginAuthenticator.RECOVERY_MODE)) ||
                auth.getAuthenticatedUser() == null) return deny(403);
        var subject = auth.getAuthenticatedUser().getId();
        var current = session.users().getUserById(realm, subject);
        var mobile = auth.getAuthNote(OtpLoginAuthenticator.IDENTIFIED_MOBILE);
        if (!OtpLoginAuthenticator.permittedStaff(realm, current) ||
                mobile == null || !mobile.matches("09[0-9]{9}")) return deny(403);
        var roles = RoleUtils.getDeepUserRoleMappings(current).stream().map(r -> r.getId()).distinct().sorted().toList();
        return Response.ok(Map.of("realm", realm.getName(), "clientId", clientId, "sessionId", handle,
                "purpose", purpose, "subject", subject, "mobile", mobile, "roleIds", roles))
                .header("Cache-Control", "no-store").build();
    }

    @POST @Path("registration") @Consumes("application/json") @Produces("application/json")
    public Response registration(Map<String, Object> input) {
        int authorization = authorize();
        if (authorization != 0) return deny(authorization);
        var realm = session.getContext().getRealm();
        var allowed = System.getenv("CHARKHOONE_OTP_EVIDENCE_ALLOWED_CLIENTS");
        if (input == null || !input.keySet().equals(Set.of("realm", "clientId", "sessionId", "purpose")) ||
                !realm.getName().equals(input.get("realm")) || !"Registration".equals(input.get("purpose")) ||
                !(input.get("clientId") instanceof String clientId) ||
                !Arrays.asList(allowed.split(",")).contains(clientId) ||
                !(input.get("sessionId") instanceof String handle)) return deny(403);
        var auth = RegistrationSession.resolve(session, realm, clientId, handle);
        if (!RegistrationSession.enabled(realm, auth) ||
                !"Registration".equals(auth.getAuthNote(PURPOSE_NOTE))) return deny(403);
        var mobile = auth.getAuthNote(RegistrationSession.MOBILE);
        var phase = auth.getAuthNote(RegistrationSession.PHASE);
        if (mobile == null || !mobile.matches("09[0-9]{9}") ||
                !Set.of("start", "code", "resend", "created").contains(phase == null ? "" : phase)) return deny(403);
        var evidence = new LinkedHashMap<String, Object>(Map.of("realm", realm.getName(), "clientId", clientId,
                "sessionId", handle, "purpose", "Registration", "mobile", mobile));
        if ("created".equals(phase)) {
            var subject = auth.getAuthNote(RegistrationSession.SUBJECT);
            var user = auth.getAuthenticatedUser();
            if (subject == null || user == null || !subject.equals(user.getId()) ||
                    !mobile.equals(user.getUsername()) ||
                    !OtpLoginAuthenticator.permittedUser(realm, user, true)) return deny(403);
            var current = session.users().getUserById(realm, subject);
            if (current == null || !subject.equals(current.getId()) ||
                    !mobile.equals(current.getUsername()) ||
                    !OtpLoginAuthenticator.permittedUser(realm, current, true)) return deny(403);
            evidence.put("createdSubject", subject);
        } else if (auth.getAuthenticatedUser() != null ||
                auth.getAuthNote(RegistrationSession.SUBJECT) != null) return deny(403);
        return Response.ok(evidence).header("Cache-Control", "no-store").build();
    }

    // Separate purpose; never accepts ordinary customer login/registration notes.
    // The staff browser authenticator owns these notes. No endpoint writes them.
    static final String STAFF_SUBJECT = "charkhoone.staff.initial.subject";
    static final String STAFF_MOBILE = "charkhoone.staff.initial.mobile";
    static final String STAFF_PHASE = "charkhoone.staff.initial.phase";

    @POST @Path("staff-initial-password") @Consumes("application/json") @Produces("application/json")
    public Response staffInitialPassword(Map<String, Object> input) {
        return staffInitialPasswordEvidence(input, 0);
    }

    @POST @Path("staff-initial-password-write") @Consumes("application/json") @Produces("application/json")
    public Response staffInitialPasswordWrite(Map<String, Object> input) {
        return staffInitialPasswordEvidence(input, 1);
    }

    @POST @Path("staff-initial-password-confirm") @Consumes("application/json") @Produces("application/json")
    public Response staffInitialPasswordConfirm(Map<String, Object> input) {
        return staffInitialPasswordEvidence(input, 2);
    }

    private Response staffInitialPasswordEvidence(Map<String, Object> input, int phase) {
        int authorization = authorize();
        if (authorization != 0) return deny(authorization);
        var realm = session.getContext().getRealm();
        var clients = System.getenv("CHARKHOONE_OTP_STAFF_INITIAL_PASSWORD_CLIENTS");
        var allowed = System.getenv("CHARKHOONE_OTP_EVIDENCE_ALLOWED_CLIENTS");
        var rolePolicy = System.getenv("CHARKHOONE_OTP_STAFF_INITIAL_PASSWORD_ROLE_IDS");
        if (!"true".equals(System.getenv("CHARKHOONE_OTP_STAFF_INITIAL_PASSWORD_ENABLED")) ||
                clients == null || rolePolicy == null) return deny(404);
        if (input == null || !input.keySet().equals(Set.of("realm", "clientId", "sessionId", "purpose")) ||
                !realm.getName().equals(input.get("realm")) || !"InitialPassword".equals(input.get("purpose")) ||
                !(input.get("clientId") instanceof String clientId) ||
                !Arrays.asList(clients.split(",")).contains(clientId) ||
                !Arrays.asList(allowed.split(",")).contains(clientId) ||
                !(input.get("sessionId") instanceof String handle)) return deny(403);
        var auth = RegistrationSession.resolve(session, realm, clientId, handle);
        if (auth == null || auth.getAuthenticatedUser() != null ||
                !"InitialPassword".equals(auth.getAuthNote(PURPOSE_NOTE)) ||
                !(phase == 2 ? Set.of("password-written") : phase == 1 ? Set.of("verified") : Set.of("start", "code", "resend"))
                    .contains(java.util.Objects.toString(auth.getAuthNote(STAFF_PHASE), "")))
            return deny(403);
        var subject = auth.getAuthNote(STAFF_SUBJECT);
        var mobile = auth.getAuthNote(STAFF_MOBILE);
        if (subject == null || mobile == null || !mobile.matches("09[0-9]{9}")) return deny(403);
        try {
            if (!java.util.UUID.fromString(subject).toString().equals(subject)) return deny(403);
        } catch (IllegalArgumentException ex) { return deny(403); }
        var user = session.users().getUserById(realm, subject);
        if (!StaffInitialPasswordFlow.eligible(realm, user, phase == 2)) return deny(403);
        var roles = RoleUtils.getDeepUserRoleMappings(user).stream().map(r -> r.getId()).distinct().sorted().toList();
        return Response.ok(Map.of("realm", realm.getName(), "clientId", clientId, "sessionId", handle,
                "purpose", "InitialPassword", "subject", subject, "mobile", mobile, "disabled", true,
                "roleIds", roles)).header("Cache-Control", "no-store").build();
    }

    // Fresh read-only preflight for an explicitly admitted central activation.
    // No browser session, credential data or account mutation is exposed.
    @POST @Path("staff-activation") @Consumes("application/json") @Produces("application/json")
    public Response staffActivation(Map<String, Object> input) {
        int authorization = authorize();
        if (authorization != 0) return deny(authorization);
        var realm = session.getContext().getRealm();
        if (!"true".equals(System.getenv("CHARKHOONE_OTP_STAFF_INITIAL_PASSWORD_ENABLED")) ||
                !"true".equals(System.getenv("CHARKHOONE_STAFF_ACTIVATION_ENABLED"))) return deny(404);
        if (input == null || !input.keySet().equals(Set.of("realm", "subject")) ||
                !realm.getName().equals(input.get("realm")) ||
                !(input.get("subject") instanceof String subject)) return deny(403);
        try {
            if (!java.util.UUID.fromString(subject).toString().equals(subject)) return deny(403);
        } catch (IllegalArgumentException ex) { return deny(403); }
        var user = session.users().getUserById(realm, subject);
        if (!StaffInitialPasswordFlow.eligible(realm, user, true)) return deny(403);
        var app = realm.getClientByClientId(System.getenv("CHARKHOONE_OTP_EVIDENCE_APP_CLIENT"));
        var effective = RoleUtils.getDeepUserRoleMappings(user);
        // Initial account activation is not a role grant. Never admit an
        // account already carrying application roles or realm platform-admin.
        if (app == null || effective.stream().anyMatch(r ->
                app.getId().equals(r.getContainerId()) || "platform-admin".equals(r.getName())))
            return deny(403);
        return Response.ok(Map.of("realm", realm.getName(), "subject", subject,
                "username", user.getUsername(), "disabled", true,
                "roleIds", effective.stream().map(r -> r.getId()).distinct().sorted().toList()))
                .header("Cache-Control", "no-store").build();
    }

    // Exact read-only brokerage manager evidence, using the existing isolated
    // reverse channel rather than granting the admin service realm-wide client access.
    @POST @Path("brokerage-manager-role") @Consumes("application/json") @Produces("application/json")
    public Response brokerageManagerRole(Map<String, Object> input) {
        int authorization = authorize();
        if (authorization != 0) return deny(authorization);
        var realm = session.getContext().getRealm();
        var clients = System.getenv("CHARKHOONE_OTP_STAFF_INITIAL_PASSWORD_CLIENTS");
        if (!"true".equals(System.getenv("CHARKHOONE_OTP_BROKERAGE_ROLE_EVIDENCE_ENABLED")) ||
                !"true".equals(System.getenv("CHARKHOONE_STAFF_ACTIVATION_ENABLED")) ||
                clients == null || !Arrays.asList(clients.split(",")).contains("charkhoone-brokerage-web"))
            return deny(404);
        if (input == null || !input.keySet().equals(Set.of("realm", "subject")) ||
                !realm.getName().equals(input.get("realm")) ||
                !(input.get("subject") instanceof String subject)) return deny(403);
        try {
            if (!java.util.UUID.fromString(subject).toString().equals(subject)) return deny(403);
        } catch (IllegalArgumentException ex) { return deny(403); }
        var user = session.users().getUserById(realm, subject);
        var app = realm.getClientByClientId(System.getenv("CHARKHOONE_OTP_EVIDENCE_APP_CLIENT"));
        var client = realm.getClientByClientId("charkhoone-brokerage-web");
        if (user == null || !user.isEnabled() || user.getServiceAccountClientLink() != null ||
                user.getRequiredActionsStream().findAny().isPresent() ||
                app == null || client == null || !client.isEnabled()) return deny(403);
        var role = app.getRole("brokerage-staff-manager");
        if (role == null) return deny(403);
        var effective = RoleUtils.getDeepUserRoleMappings(user);
        if (effective.stream().anyMatch(r -> "platform-admin".equals(r.getName()) ||
                (app.getId().equals(r.getContainerId()) && !role.getId().equals(r.getId()))))
            return deny(403);
        boolean assigned = effective.stream().anyMatch(r -> role.getId().equals(r.getId()));
        return Response.ok(Map.of("realm", realm.getName(), "subject", subject,
                "roleState", assigned ? "assigned" : "not_assigned"))
                .header("Cache-Control", "no-store").build();
    }

    public static final class Factory implements RealmResourceProviderFactory {
        @Override public RealmResourceProvider create(KeycloakSession session) {
            return new OtpSessionEvidenceResource(session);
        }
        @Override public String getId() { return "charkhoone-otp-evidence"; }
        @Override public void init(Config.Scope config) {}
        @Override public void postInit(KeycloakSessionFactory factory) {}
        @Override public void close() {}
    }
}
