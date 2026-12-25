package ir.charkhoone.identity;

import jakarta.ws.rs.Consumes;
import jakarta.ws.rs.POST;
import jakarta.ws.rs.Path;
import jakarta.ws.rs.Produces;
import jakarta.ws.rs.core.MultivaluedMap;
import jakarta.ws.rs.core.Response;
import jakarta.ws.rs.ext.Provider;
import java.net.URI;
import java.net.URLDecoder;
import java.nio.charset.StandardCharsets;
import java.security.SecureRandom;
import java.util.Base64;
import java.util.HashMap;
import java.util.Map;
import java.util.Set;
import org.keycloak.Config;
import org.keycloak.authentication.AuthenticationFlowContext;
import org.keycloak.authentication.AuthenticationProcessor;
import org.keycloak.events.EventBuilder;
import org.keycloak.events.EventType;
import org.keycloak.models.AuthenticationExecutionModel;
import org.keycloak.models.AuthenticationFlowModel;
import org.keycloak.models.ClientModel;
import org.keycloak.models.KeycloakSession;
import org.keycloak.models.KeycloakSessionFactory;
import org.keycloak.protocol.LoginProtocol;
import org.keycloak.protocol.oidc.endpoints.AuthorizationEndpoint;
import org.keycloak.services.Urls;
import org.keycloak.services.resource.RealmResourceProvider;
import org.keycloak.services.resource.RealmResourceProviderFactory;
import org.keycloak.services.resources.LoginActionsService;
import org.keycloak.sessions.AuthenticationSessionModel;

/**
 * First-party native challenge adapter. Off by default. The existing required
 * authenticator remains the only OTP/registration/role admission authority.
 * The standard authorization endpoint validates the initial request and the
 * standard token endpoint redeems the PKCE-bound code. No passwords, token
 * impersonation, HTML scraping, browser cookies, or service credentials in the
 * app. Opaque one-use continuation capabilities replace browser action URLs.
 */
@Provider
public final class NativeOtpResource implements RealmResourceProvider {
    static final String MARKER = "charkhoone.native-otp.started";
    static final String CLIENT = "charkhoone-mobile";
    static final String CALLBACK = "charkhoone://auth/callback";
    static final String SCOPE = "openid profile offline_access";
    static final String PREFIX = "charkhoone-native-otp:";
    static final long LIFETIME = 600;
    private static final org.jboss.logging.Logger LOG = org.jboss.logging.Logger.getLogger(NativeOtpResource.class);
    private static final SecureRandom RANDOM = new SecureRandom();
    private final KeycloakSession session;
    NativeOtpResource(KeycloakSession session) { this.session = session; }
    @Override public Object getResource() { return this; }
    @Override public void close() {}

    static boolean enabled(KeycloakSession s) {
        var realm = s.getContext().getRealm();
        return realm != null && realm.isEnabled() &&
                realm.getName().equals(System.getenv("CHARKHOONE_OTP_EVIDENCE_REALM")) &&
                "true".equals(System.getenv("CHARKHOONE_NATIVE_OTP_ENABLED"));
    }
    static boolean nativeSession(AuthenticationFlowContext c) {
        var auth = c.getAuthenticationSession();
        return auth != null && auth.getClient() != null &&
                CLIENT.equals(auth.getClient().getClientId()) &&
                auth.getAuthNote(MARKER) != null && enabled(c.getSession());
    }
    record Prompt(String step, String message) {}
    static Response prompt(String step, String message) {
        // Typed response is consumed only by this resource. No root/tab IDs,
        // evidence, user information, action URLs, credentials or form HTML.
        return Response.status(200).entity(new Prompt(step, message)).build();
    }
    private static Response output(int status, Map<String, ?> value) {
        return Response.status(status).type("application/json").entity(value)
                .header("Cache-Control", "no-store").header("Pragma", "no-cache").build();
    }
    private static Response denied(int status) {
        return output(status, Map.of("error", "native_auth_unavailable"));
    }
    private static String random() {
        byte[] bytes = new byte[32]; RANDOM.nextBytes(bytes);
        return Base64.getUrlEncoder().withoutPadding().encodeToString(bytes);
    }
    private static boolean validFields(MultivaluedMap<String, String> f) {
        return f.size() <= 9 && f.values().stream().allMatch(v ->
                v.size() == 1 && v.getFirst() != null && v.getFirst().length() <= 512);
    }
    private AuthenticationFlowModel flow(ClientModel client) {
        var realm = session.getContext().getRealm();
        if (client == null || !CLIENT.equals(client.getClientId()) || !client.isEnabled() ||
                !client.isPublicClient() || !client.isStandardFlowEnabled() ||
                client.isDirectAccessGrantsEnabled() || client.isImplicitFlowEnabled() ||
                client.isServiceAccountsEnabled() || client.isConsentRequired() ||
                !"openid-connect".equals(client.getProtocol()) ||
                !Set.of(CALLBACK).equals(client.getRedirectUris()) ||
                !"S256".equals(client.getAttribute("pkce.code.challenge.method"))) return null;
        var id = client.getAuthenticationFlowBindingOverride("browser");
        var flow = id == null ? null : realm.getAuthenticationFlowById(id);
        if (flow == null) return null;
        var execs = realm.getAuthenticationExecutionsStream(flow.getId()).toList();
        return execs.size() == 1 &&
                execs.getFirst().getRequirement() == AuthenticationExecutionModel.Requirement.REQUIRED &&
                "charkhoone-otp-login-candidate".equals(execs.getFirst().getAuthenticator()) ? flow : null;
    }
    @POST @Path("authorization-challenge")
    @Consumes("application/x-www-form-urlencoded") @Produces("application/json")
    public Response challenge() {
        if (!enabled(session)) return denied(404);
        var context = session.getContext();
        var realm = context.getRealm();
        // Native route never accepts browser or existing Bearer credentials.
        if (context.getRequestHeaders().getHeaderString("Authorization") != null ||
                context.getRequestHeaders().getHeaderString("Cookie") != null ||
                realm.getSslRequired().isRequired(context.getConnection()) &&
                        !"https".equals(context.getUri().getBaseUri().getScheme())) return denied(403);
        var fields = context.getHttpRequest().getDecodedFormParameters();
        if (!validFields(fields)) return denied(400);
        var client = realm.getClientByClientId(CLIENT);
        var flow = flow(client);
        if (flow == null) return denied(404);
        var event = new EventBuilder(realm, session, context.getConnection()).event(EventType.LOGIN);
        try {
            if (!fields.containsKey("auth_session")) {
                if (!fields.keySet().equals(Set.of("client_id", "redirect_uri", "response_type",
                        "scope", "state", "code_challenge", "code_challenge_method", "prompt")) ||
                        !CLIENT.equals(fields.getFirst("client_id")) ||
                        !CALLBACK.equals(fields.getFirst("redirect_uri")) ||
                        !"code".equals(fields.getFirst("response_type")) ||
                        !SCOPE.equals(fields.getFirst("scope")) ||
                        !"login".equals(fields.getFirst("prompt")) ||
                        !"S256".equals(fields.getFirst("code_challenge_method")) ||
                        !fields.getFirst("code_challenge").matches("[A-Za-z0-9_-]{43}") ||
                        !fields.getFirst("state").matches("[A-Za-z0-9_-]{43}")) return denied(400);
                // Run the real authorization endpoint checks (client policies,
                // redirect, scope, PKCE). Only replace the cookie/session and
                // presentation transport, not authorization or authentication.
                var endpoint = new AuthorizationEndpoint(session, event) {
                    @Override protected AuthenticationSessionModel createAuthenticationSession(ClientModel selected, String state) {
                        var root = NativeOtpResource.this.session.authenticationSessions().createRootAuthenticationSession(realm);
                        var auth = root.createAuthenticationSession(selected);
                        context.setAuthenticationSession(auth);
                        auth.setAuthNote(MARKER, Long.toString(System.currentTimeMillis() / 1000));
                        return auth;
                    }
                    @Override protected Response handleBrowserAuthenticationRequest(AuthenticationSessionModel auth,
                            LoginProtocol protocol, boolean passive, boolean redirect) {
                        if (passive || redirect || NativeOtpResource.this.flow(auth.getClient()) == null)
                            return denied(400);
                        return createProcessor(auth, flow.getId(), LoginActionsService.AUTHENTICATE_PATH).authenticate();
                    }
                };
                var response = endpoint.buildPost();
                var auth = context.getAuthenticationSession();
                return auth == null ? denied(400) : respond(auth, response, auth.getAuthNote(MARKER), auth.getClientNote("state"));
            }
            String capability = fields.getFirst("auth_session");
            String operation = fields.getFirst("operation");
            if (capability == null || !capability.matches("[A-Za-z0-9_-]{43}") || operation == null)
                return denied(400);
            Set<String> expected = switch (operation) {
                case "identify" -> Set.of("auth_session", "operation", "mobile");
                case "verify" -> Set.of("auth_session", "operation", "code");
                case "register", "send", "resend", "finish" -> Set.of("auth_session", "operation");
                default -> Set.of();
            };
            if (!fields.keySet().equals(expected)) return denied(400);
            // Atomically consume before looking up or advancing the state. An
            // uncertain request is never silently replayed; a new attempt is needed.
            var saved = session.singleUseObjects().remove(PREFIX + capability);
            if (saved == null || !realm.getId().equals(saved.get("realm")) ||
                    !client.getId().equals(saved.get("client"))) return denied(400);
            var auth = RegistrationSession.resolve(session, realm, CLIENT, saved.get("handle"));
            if (auth == null || !validTime(auth) || !operationAllowed(saved.get("step"), operation)) return denied(400);
            context.setClient(client);
            context.setAuthenticationSession(auth);
            String current = auth.getAuthNote(AuthenticationProcessor.CURRENT_AUTHENTICATION_EXECUTION);
            if (current == null || !realm.getAuthenticationExecutionsStream(flow.getId())
                    .anyMatch(x -> current.equals(x.getId()))) return denied(400);
            var processor = new AuthenticationProcessor().setAuthenticationSession(auth)
                    .setFlowPath(LoginActionsService.AUTHENTICATE_PATH).setFlowId(flow.getId())
                    .setBrowserFlow(true).setConnection(context.getConnection()).setEventBuilder(event)
                    .setRealm(realm).setSession(session).setUriInfo(context.getUri()).setRequest(context.getHttpRequest());
            // Keycloak removes the authentication tab after successful code issuance.
            // Capture validated request bindings before the standard flow consumes it.
            String started = auth.getAuthNote(MARKER), expectedState = auth.getClientNote("state");
            return respond(auth, processor.authenticationAction(current), started, expectedState);
        } catch (RuntimeException ex) {
            // Don't expose request values, challenge credentials or session handles.
            LOG.debug("Native OTP authentication rejected: " + ex.getClass().getSimpleName());
            return denied(400);
        }
    }

    private boolean validTime(AuthenticationSessionModel auth) {
        return validTime(auth.getAuthNote(MARKER));
    }
    private boolean validTime(String started) {
        try {
            long elapsed = System.currentTimeMillis() / 1000 - Long.parseLong(started);
            return elapsed >= 0 && elapsed < LIFETIME;
        } catch (RuntimeException ex) { return false; }
    }
    private static boolean operationAllowed(String step, String op) {
        if (step == null) return false;
        return switch (step) {
            case "phone" -> Set.of("identify", "register").contains(op);
            case "registration-phone" -> "identify".equals(op);
            case "start", "registration-start" -> "send".equals(op);
            case "code", "registration-code" -> Set.of("verify", "resend").contains(op);
            case "registration-resend", "resend" -> "resend".equals(op);
            case "registration-created" -> "finish".equals(op);
            default -> false;
        };
    }
    private Response respond(AuthenticationSessionModel auth, Response response, String started, String expectedState) {
        var realm = session.getContext().getRealm();
        if (!validTime(started) || response == null) { LOG.debug("Native OTP response expired or missing"); return denied(400); }
        if (response.getEntity() instanceof Prompt p) {
            if (!Set.of("phone", "start", "code", "resend", "registration-phone",
                    "registration-start", "registration-code", "registration-resend", "registration-created").contains(p.step()))
                return denied(400);
            var handle = RegistrationSession.capture(auth, realm);
            if (handle == null) return denied(400);
            String token = random();
            session.singleUseObjects().put(PREFIX + token, LIFETIME,
                    Map.of("realm", realm.getId(), "client", auth.getClient().getId(),
                           "handle", handle.value(), "step", p.step()));
            return output(200, Map.of("auth_session", token, "step", p.step(), "message", p.message()));
        }
        // Only a genuine successful OIDC completion to the registered callback
        // is translated to JSON. Never follow or forward other redirects.
        URI location = response.getLocation();
        if (response.getStatus() != 302 && response.getStatus() != 303 || location == null ||
                !CALLBACK.equals(location.getScheme() + "://" + location.getRawAuthority() + location.getRawPath()) ||
                location.getRawFragment() != null || location.getRawQuery() == null) { LOG.debug("Native OTP completion did not return expected callback (status " + response.getStatus() + ")"); return denied(400); }
        Map<String, String> q = new HashMap<>();
        for (String part : location.getRawQuery().split("&")) {
            String[] pair = part.split("=", 2);
            if (pair.length != 2 || q.putIfAbsent(URLDecoder.decode(pair[0], StandardCharsets.UTF_8),
                    URLDecoder.decode(pair[1], StandardCharsets.UTF_8)) != null) return denied(400);
        }
        String state = expectedState, code = q.get("code");
        if (!Set.of("state", "code", "session_state", "iss").containsAll(q.keySet()) ||
                state == null || !state.equals(q.get("state")) || code == null || code.isBlank() ||
                code.length() > 4096 ||
                q.containsKey("iss") && !Urls.realmIssuer(session.getContext().getUri().getBaseUri(), realm.getName()).equals(q.get("iss")))
            { LOG.debug("Native OTP completion binding mismatch"); return denied(400); }
        return output(200, Map.of("code", code, "state", state));
    }

    public static final class Factory implements RealmResourceProviderFactory {
        @Override public RealmResourceProvider create(KeycloakSession session) { return new NativeOtpResource(session); }
        @Override public String getId() { return "charkhoone-native-otp"; }
        @Override public void init(Config.Scope config) {}
        @Override public void postInit(KeycloakSessionFactory factory) {}
        @Override public void close() {}
    }
}
