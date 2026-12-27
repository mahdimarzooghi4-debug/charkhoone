package ir.charkhoone.identity;

import java.io.IOException;
import java.util.Arrays;
import java.util.List;
import org.keycloak.models.ClientSessionContext;
import org.keycloak.models.KeycloakSession;
import org.keycloak.models.ProtocolMapperModel;
import org.keycloak.models.UserSessionModel;
import org.keycloak.models.utils.RoleUtils;
import org.keycloak.protocol.oidc.mappers.AbstractOIDCProtocolMapper;
import org.keycloak.protocol.oidc.mappers.OIDCAccessTokenMapper;
import org.keycloak.provider.ProviderConfigProperty;
import org.keycloak.representations.IDToken;

/** Access-token-only phone evidence from the authoritative registry. Never
 * reads user profile attributes or sets authentication strength or roles. */
public final class StaffVerifiedPhoneMapper extends AbstractOIDCProtocolMapper implements OIDCAccessTokenMapper {
    @Override public String getId() { return "charkhoone-staff-verified-phone"; }
    @Override public String getDisplayType() { return "Charkhoone verified staff phone"; }
    @Override public String getDisplayCategory() { return "Token mapper"; }
    @Override public String getHelpText() { return "Registry-backed internal staff phone evidence, not authentication strength."; }
    @Override public List<ProviderConfigProperty> getConfigProperties() { return List.of(); }

    @Override protected void setClaim(IDToken token, ProtocolMapperModel model, UserSessionModel userSession,
            KeycloakSession session, ClientSessionContext clientSession) {
        if (!"true".equals(System.getenv("CHARKHOONE_OTP_STAFF_PHONE_CLAIMS_ENABLED")) ||
                userSession == null || clientSession == null) return;
        var realm = session.getContext().getRealm();
        var user = userSession.getUser();
        var client = clientSession.getClientSession().getClient();
        var allowedClients = System.getenv("CHARKHOONE_OTP_STAFF_INITIAL_PASSWORD_CLIENTS");
        var allowedRoles = System.getenv("CHARKHOONE_OTP_STAFF_INITIAL_PASSWORD_ROLE_IDS");
        var appId = System.getenv("CHARKHOONE_OTP_EVIDENCE_APP_CLIENT");
        if (realm == null || user == null || !user.isEnabled() || user.getServiceAccountClientLink() != null ||
                user.getRequiredActionsStream().findAny().isPresent() ||
                client == null || !client.isEnabled() || allowedClients == null || allowedRoles == null || appId == null ||
                !Arrays.asList(allowedClients.split(",")).contains(client.getClientId())) return;
        var app = realm.getClientByClientId(appId);
        if (app == null) return;
        var roles = Arrays.asList(allowedRoles.split(","));
        var effective = RoleUtils.getDeepUserRoleMappings(user);
        if (effective.stream().anyMatch(r -> "platform-admin".equals(r.getName()) ||
                (!app.getId().equals(r.getContainerId()) && !roles.contains(r.getId())))) return;
        var appRoles = effective.stream().filter(r -> app.getId().equals(r.getContainerId())).toList();
        String category = null;
        if (appRoles.size() == 1 && "internal-staff".equals(appRoles.getFirst().getName())) {
            var internalRole = appRoles.getFirst();
            if (!"true".equals(System.getenv("CHARKHOONE_OTP_INTERNAL_STAFF_ROLE_PHONE_CLAIMS_ENABLED")) ||
                    !"charkhoone-admin-web".equals(client.getClientId()) ||
                    !"charkhoone-api".equals(app.getClientId()) ||
                    !app.getId().equals(System.getenv("CHARKHOONE_OTP_INTERNAL_STAFF_ROLE_CLIENT_UUID")) ||
                    !internalRole.getId().equals(System.getenv("CHARKHOONE_OTP_INTERNAL_STAFF_ROLE_UUID")) ||
                    internalRole.isComposite()) return;
            // Null category deliberately uses the existing exact internal provisioning bridge.
        } else if (!appRoles.isEmpty()) {
            if (!"true".equals(System.getenv("CHARKHOONE_OTP_PARTNER_PHONE_CLAIMS_ENABLED")) ||
                    appRoles.size() != 1) return;
            category = switch (appRoles.getFirst().getName()) {
                case "bank-staff" -> "bank-manager";
                case "organization-staff" -> "organization-manager";
                case "brokerage-staff-manager" -> "brokerage-manager";
                case "brokerage-staff" -> "true".equals(System.getenv("CHARKHOONE_OTP_BROKERAGE_EMPLOYEE_PHONE_CLAIMS_ENABLED")) ? "brokerage-staff" : null;
                case "bank-staff-employee" -> "true".equals(System.getenv("CHARKHOONE_OTP_BANK_EMPLOYEE_PHONE_CLAIMS_ENABLED")) ? "bank-staff" : null;
                case "organization-staff-employee" -> "true".equals(System.getenv("CHARKHOONE_OTP_ORGANIZATION_EMPLOYEE_PHONE_CLAIMS_ENABLED")) ? "organization-staff" : null;
                default -> null;
            };
            if (category == null) return;
        }
        // A bank token cannot receive organization/brokerage (or internal staff)
        // evidence, even if a different application role exists at the issuer.
        var expectedCategory = BankUsernamePasswordForm.categoryForClient(client.getClientId());
        if (expectedCategory != null && !expectedCategory.equals(category) &&
                !("brokerage-manager".equals(expectedCategory) && "brokerage-staff".equals(category)) &&
                !("bank-manager".equals(expectedCategory) && "bank-staff".equals(category)) &&
                !("organization-manager".equals(expectedCategory) && "organization-staff".equals(category))) return;
        if ("brokerage-staff".equals(category) && !"charkhoone-brokerage-web".equals(client.getClientId())) return;
        if ("bank-staff".equals(category) && !"charkhoone-bank-web".equals(client.getClientId())) return;
        if ("organization-staff".equals(category) && !"charkhoone-organization-web".equals(client.getClientId())) return;
        try {
            var bridge = OtpBridgeClient.configured(realm.getName());
            var mobile = bridge == null ? null : category == null
                    ? bridge.staffPhoneClaim(realm.getName(), client.getClientId(), user.getId())
                    : bridge.partnerPhoneClaim(realm.getName(), client.getClientId(), user.getId(), category);
            if (mobile != null) {
                token.getOtherClaims().put("phone_number", mobile);
                token.getOtherClaims().put("phone_number_verified", true);
            }
        } catch (InterruptedException ex) {
            Thread.currentThread().interrupt();
        } catch (IOException | RuntimeException ex) {
            // No evidence, no claims. Do not retry or fall back to user attributes.
        }
    }
}
