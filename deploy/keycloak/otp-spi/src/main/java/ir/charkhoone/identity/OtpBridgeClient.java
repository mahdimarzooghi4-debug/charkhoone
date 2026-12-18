package ir.charkhoone.identity;

import java.io.IOException;
import java.net.URI;
import java.net.URLEncoder;
import java.net.http.HttpClient;
import java.net.http.HttpRequest;
import java.net.http.HttpResponse;
import java.nio.charset.StandardCharsets;
import java.time.Duration;
import java.util.LinkedHashMap;
import java.util.Map;
import java.util.UUID;
import org.keycloak.util.JsonSerialization;

/** Server-to-server client only; no public endpoint or browser token. */
final class OtpBridgeClient {
    private final URI tokenEndpoint;
    private final URI bridge;
    private final String client;
    private final String secret;
    private final HttpClient http = HttpClient.newBuilder()
            .followRedirects(HttpClient.Redirect.NEVER).connectTimeout(Duration.ofSeconds(5)).build();

    private OtpBridgeClient(URI tokenEndpoint, URI bridge, String client, String secret) {
        this.tokenEndpoint = tokenEndpoint;
        this.bridge = bridge;
        this.client = client;
        this.secret = secret;
    }

    private static URI https(String text) {
        if (text == null || text.isBlank()) throw new IllegalArgumentException("Unconfigured OTP");
        URI uri = URI.create(text);
        if (!"https".equals(uri.getScheme()) || uri.getHost() == null ||
                uri.getUserInfo() != null || uri.getQuery() != null || uri.getFragment() != null)
            throw new IllegalArgumentException("Invalid OTP HTTPS endpoint");
        return uri;
    }

    static OtpBridgeClient configured(String realm) {
        if (!"true".equals(System.getenv("CHARKHOONE_OTP_LOGIN_ENABLED"))) return null;
        try {
            var issuer = https(System.getenv("CHARKHOONE_OTP_LOGIN_ISSUER"));
            var bridge = https(System.getenv("CHARKHOONE_OTP_LOGIN_BRIDGE"));
            var client = System.getenv("CHARKHOONE_OTP_LOGIN_SERVICE_CLIENT");
            var secret = System.getenv("CHARKHOONE_OTP_LOGIN_SERVICE_SECRET");
            if (!issuer.getPath().equals("/realms/" + realm) ||
                    !bridge.getPath().equals("/internal/identity/otp/") ||
                    client == null || client.isBlank() || secret == null || secret.isBlank()) return null;
            return new OtpBridgeClient(URI.create(issuer + "/protocol/openid-connect/token"),
                    bridge, client, secret);
        } catch (IllegalArgumentException ex) { return null; }
    }

    private static String enc(String text) { return URLEncoder.encode(text, StandardCharsets.UTF_8); }

    private Map<?, ?> read(HttpRequest request) throws IOException, InterruptedException {
        var response = http.send(request, HttpResponse.BodyHandlers.ofInputStream());
        try (var stream = response.body()) {
            if (response.statusCode() != 200) return null;
            byte[] data = stream.readNBytes(32769);
            if (data.length > 32768) return null;
            return JsonSerialization.readValue(data, Map.class);
        }
    }

    private String token() throws IOException, InterruptedException {
        var form = "grant_type=client_credentials&client_id=" + enc(client) + "&client_secret=" + enc(secret);
        var payload = read(HttpRequest.newBuilder(tokenEndpoint).timeout(Duration.ofSeconds(10))
                .header("Content-Type", "application/x-www-form-urlencoded")
                .POST(HttpRequest.BodyPublishers.ofString(form)).build());
        if (payload == null || !"Bearer".equalsIgnoreCase(String.valueOf(payload.get("token_type"))) ||
                !(payload.get("access_token") instanceof String value) || value.isBlank()) return null;
        return value;
    }

    private Map<?, ?> call(String operation, ActiveOtpSession.Evidence e, UUID id, long revision, String code)
            throws IOException, InterruptedException {
        return call(operation, e.realm(), e.clientId(), e.handle(), "Login", id, revision, code);
    }

    private Map<?, ?> call(String operation, String realm, String clientId, String handle, String purpose,
            UUID id, long revision, String code) throws IOException, InterruptedException {
        var token = token();
        if (token == null) return null;
        var body = new LinkedHashMap<String,Object>();
        body.put("flow", Map.of("realm", realm, "clientId", clientId, "sessionId", handle, "purpose", purpose));
        if (id != null) {
            body.put("challengeId", id.toString());
            if (!"reserve".equals(operation) && !"complete".equals(operation) && !"staff-initial-password/reserve".equals(operation) && !"staff-initial-password/claim-write".equals(operation) && !"staff-initial-password/confirm-password".equals(operation))
                body.put("expectedRevision", revision);
        }
        if ("verify".equals(operation)) body.put("code", code);
        return read(HttpRequest.newBuilder(bridge.resolve(operation)).timeout(Duration.ofSeconds(15))
                .header("Authorization", "Bearer " + token).header("Content-Type", "application/json")
                .POST(HttpRequest.BodyPublishers.ofString(JsonSerialization.writeValueAsString(body))).build());
    }

    String identify(String realm, String clientId, String mobile) throws IOException, InterruptedException {
        return identify("identify", realm, clientId, mobile);
    }

    String identifyStaff(String realm, String clientId, String mobile) throws IOException, InterruptedException {
        return identify("staff-identify", realm, clientId, mobile);
    }

    private String identify(String operation, String realm, String clientId, String mobile) throws IOException, InterruptedException {
        var accessToken = token();
        if (accessToken == null) return null;
        var body = read(HttpRequest.newBuilder(bridge.resolve(operation)).timeout(Duration.ofSeconds(15))
                .header("Authorization", "Bearer " + accessToken).header("Content-Type", "application/json")
                .POST(HttpRequest.BodyPublishers.ofString(JsonSerialization.writeValueAsString(
                        Map.of("realm", realm, "clientId", clientId, "mobile", mobile)))).build());
        if (body == null || !(body.get("subject") instanceof String subject) || subject.isBlank()) return null;
        return subject;
    }

    String staffPhoneClaim(String realm, String clientId, String subject) throws IOException, InterruptedException {
        var accessToken = token();
        if (accessToken == null) return null;
        var body = read(HttpRequest.newBuilder(bridge.resolve("staff-phone-claim")).timeout(Duration.ofSeconds(15))
                .header("Authorization", "Bearer " + accessToken).header("Content-Type", "application/json")
                .POST(HttpRequest.BodyPublishers.ofString(JsonSerialization.writeValueAsString(
                        Map.of("realm", realm, "clientId", clientId, "subject", subject)))).build());
        if (body == null || !subject.equals(body.get("subject")) ||
                !(body.get("mobile") instanceof String mobile) || !mobile.matches("09[0-9]{9}")) return null;
        return mobile;
    }

    String partnerPhoneClaim(String realm, String clientId, String subject, String category) throws IOException, InterruptedException {
        var accessToken = token();
        if (accessToken == null) return null;
        var body = read(HttpRequest.newBuilder(bridge.resolve("partner-phone-claim")).timeout(Duration.ofSeconds(15))
                .header("Authorization", "Bearer " + accessToken).header("Content-Type", "application/json")
                .POST(HttpRequest.BodyPublishers.ofString(JsonSerialization.writeValueAsString(
                        Map.of("realm", realm, "clientId", clientId, "subject", subject, "category", category)))).build());
        if (body == null || !subject.equals(body.get("subject")) ||
                !(body.get("mobile") instanceof String mobile) || !mobile.matches("09[0-9]{9}")) return null;
        return mobile;
    }

    record Receipt(String status, UUID challengeId, long revision) {}

    Receipt send(ActiveOtpSession.Evidence e, UUID id, long revision)
            throws IOException, InterruptedException {
        return receipt(call(id == null ? "issue" : "resend", e, id, revision, null), id);
    }

    Receipt send(ActiveOtpSession.Evidence e, String purpose, UUID id, long revision)
            throws IOException, InterruptedException {
        return receipt(call(id == null ? "issue" : "resend", e.realm(), e.clientId(), e.handle(),
                purpose, id, revision, null), id);
    }

    private Receipt receipt(Map<?, ?> body, UUID id) {
        if (body == null || !(body.get("status") instanceof String status)) return null;
        if ("NotAdmitted".equals(status)) return new Receipt(status, null, -1);
        if (!"AwaitingCode".equals(status) && !"SendUnconfirmed".equals(status) && !"Expired".equals(status))
            return null;
        if (!(body.get("challengeId") instanceof String raw) ||
                !(body.get("revision") instanceof Number rev) || rev.longValue() != 1L) return null;
        var challenge = UUID.fromString(raw);
        if (challenge.equals(new UUID(0, 0)) || challenge.equals(id)) return null;
        return new Receipt(status, challenge, rev.longValue());
    }

    Receipt sendRegistration(RegistrationSession.Handle h, UUID id, long revision)
            throws IOException, InterruptedException {
        return receipt(call(id == null ? "issue" : "resend", h.realm(), h.clientId(), h.value(),
                "Registration", id, revision, null), id);
    }

    Receipt sendStaffInitialPassword(RegistrationSession.Handle h, UUID id, long revision)
            throws IOException, InterruptedException {
        return receipt(call(id == null ? "issue" : "resend", h.realm(), h.clientId(), h.value(),
                "InitialPassword", id, revision, null), id);
    }

    String verifyStaffInitialPassword(RegistrationSession.Handle h, UUID id, long revision, String code)
            throws IOException, InterruptedException {
        var body = call("verify", h.realm(), h.clientId(), h.value(), "InitialPassword", id, revision, code);
        return body != null && body.get("result") instanceof String result ? result : null;
    }

    boolean reserveStaffInitialPassword(RegistrationSession.Handle h, UUID id) throws IOException, InterruptedException {
        var body = call("staff-initial-password/reserve", h.realm(), h.clientId(), h.value(), "InitialPassword", id, 0, null);
        return body != null && Boolean.TRUE.equals(body.get("reserved"));
    }

    boolean claimStaffPasswordWrite(RegistrationSession.Handle h, UUID id) throws IOException, InterruptedException {
        var body = call("staff-initial-password/claim-write", h.realm(), h.clientId(), h.value(), "InitialPassword", id, 0, null);
        return body != null && Boolean.TRUE.equals(body.get("claimed"));
    }

    boolean confirmStaffPassword(RegistrationSession.Handle h, UUID id) throws IOException, InterruptedException {
        var body = call("staff-initial-password/confirm-password", h.realm(), h.clientId(), h.value(), "InitialPassword", id, 0, null);
        return body != null && Boolean.TRUE.equals(body.get("confirmed"));
    }

    String verifyRegistration(RegistrationSession.Handle h, UUID id, long revision, String code)
            throws IOException, InterruptedException {
        var body = call("verify", h.realm(), h.clientId(), h.value(), "Registration", id, revision, code);
        return body != null && body.get("result") instanceof String result ? result : null;
    }

    String reserve(RegistrationSession.Handle h, UUID id) throws IOException, InterruptedException {
        var body = call("reserve", h.realm(), h.clientId(), h.value(), "Registration", id, 0, null);
        return body != null && body.get("subject") instanceof String subject ? subject : null;
    }

    boolean complete(RegistrationSession.Handle h, UUID id) throws IOException, InterruptedException {
        var body = call("complete", h.realm(), h.clientId(), h.value(), "Registration", id, 0, null);
        return body != null && Boolean.TRUE.equals(body.get("completed"));
    }

    String verify(ActiveOtpSession.Evidence e, String purpose, UUID id, long revision, String code)
            throws IOException, InterruptedException {
        var body = call("verify", e.realm(), e.clientId(), e.handle(), purpose, id, revision, code);
        return body != null && body.get("result") instanceof String result ? result : null;
    }

    String verify(ActiveOtpSession.Evidence e, UUID id, long revision, String code)
            throws IOException, InterruptedException {
        var body = call("verify", e, id, revision, code);
        return body != null && body.get("result") instanceof String result ? result : null;
    }
}
