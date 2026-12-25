package ir.charkhoone.identity;

import java.util.Arrays;
import java.util.Set;
import java.util.UUID;
import org.keycloak.models.RealmModel;
import org.keycloak.models.RoleModel;
import org.keycloak.models.UserModel;
import org.keycloak.models.utils.RoleUtils;

/** Optional, customer-mobile-only refresh permission. Never a default role. */
final class CustomerOfflineAccessPolicy {
    private static final String ROLE_ID = "CHARKHOONE_OTP_CUSTOMER_OFFLINE_ROLE_ID";
    private CustomerOfflineAccessPolicy() {}

    private static String configuredId() {
        return System.getenv(ROLE_ID);
    }

    static RoleModel reviewedRole(RealmModel realm) {
        String id = configuredId();
        if (realm == null || id == null || id.isBlank()) return null;
        try {
            if (!UUID.fromString(id).toString().equals(id)) return null;
        } catch (IllegalArgumentException ex) { return null; }
        var allowed = System.getenv("CHARKHOONE_OTP_LOGIN_ALLOWED_ROLE_IDS");
        if (allowed == null || !Arrays.asList(allowed.split(",")).contains(id)) return null;
        var role = realm.getRole("offline_access");
        if (role == null || !id.equals(role.getId()) || !"offline_access".equals(role.getName()) ||
                role.isClientRole() || !realm.getId().equals(role.getContainerId()) || role.isComposite() ||
                role.getCompositesStream().findAny().isPresent()) return null;
        return role;
    }

    // Empty remains the legacy roleless state. The only optional equivalent is
    // this exact reviewed intrinsic realm role; the API still independently
    // proves provisioning and the two-way mobile binding for either case.
    static boolean ordinaryRoleless(RealmModel realm, Set<RoleModel> roles) {
        if (roles.isEmpty()) return true;
        var role = reviewedRole(realm);
        return role != null && roles.size() == 1 && roles.iterator().next().getId().equals(role.getId());
    }

    static boolean requested(String clientId, String scope) {
        return "charkhoone-mobile".equals(clientId) && scope != null &&
                Arrays.asList(scope.split(" ")).contains("offline_access");
    }

    static boolean configuredForRequest(RealmModel realm, String clientId, String scope) {
        String id = configuredId();
        return !requested(clientId, scope) || id == null || id.isBlank() || reviewedRole(realm) != null;
    }

    // Caller MUST already have either a committed login consumption + exact
    // mobile re-identification or a completed registration registry binding.
    static boolean grantAfterVerified(RealmModel realm, String clientId, String scope, UserModel user) {
        if (!requested(clientId, scope)) return true;
        String id = configuredId();
        if (id == null || id.isBlank()) return true; // default off
        var role = reviewedRole(realm);
        if (role == null || user == null || !OtpLoginAuthenticator.permittedUser(realm, user, true)) return false;
        var appId = System.getenv("CHARKHOONE_OTP_EVIDENCE_APP_CLIENT");
        var app = appId == null ? null : realm.getClientByClientId(appId);
        var customer = app == null ? null : app.getRole("customer");
        if (customer == null || customer.getId().equals(role.getId())) return false;
        // Never grant offline access through this path to a user with any staff,
        // application-admin or other privileged role, even if a broad allowlist
        // was misconfigured. Only customer and the existing vetted intrinsic
        // account roles may accompany this dedicated permission.
        if (RoleUtils.getDeepUserRoleMappings(user).stream().anyMatch(r ->
                !OtpLoginAuthenticator.customerMigrationRole(realm, customer, r))) return false;
        if (!user.hasRole(role)) user.grantRole(role);
        return user.hasRole(role);
    }
}
