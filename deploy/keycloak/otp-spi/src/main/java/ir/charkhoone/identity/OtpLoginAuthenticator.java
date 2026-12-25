package ir.charkhoone.identity;

import java.io.IOException;
import java.util.Arrays;
import java.util.List;
import java.util.Set;
import java.util.UUID;
import java.util.stream.Collectors;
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
import org.keycloak.models.utils.RoleUtils;
import org.keycloak.provider.ProviderConfigProperty;

/** Candidate required execution for an ordinary customer, either identified
 * by an earlier execution or by the unique verified mobile registry.
 * Disabled by default, not installed in any normal realm flow.
 */
public final class OtpLoginAuthenticator implements Authenticator, AuthenticatorFactory {
    private static final String OWNER = "charkhoone.otp.owner";
    private static final String HANDLE = "charkhoone.otp.handle";
    private static final String ID = "charkhoone.otp.challenge";
    private static final String REV = "charkhoone.otp.revision";
    private static final String PHASE = "charkhoone.otp.phase";
    static final String PHONE_MODE = "charkhoone.otp.phone-mode";
    static final String IDENTIFIED_MOBILE = "charkhoone.otp.identified-mobile";
    static final String RECOVERY_MODE = "charkhoone.otp.recovery-mode";
    static final String STAFF_LOGIN = "charkhoone.otp.staff-login";
    static final String STAFF_RECOVERY_PROVEN = "charkhoone.otp.staff-recovery-proven";
    static final String RECOVERY_PROVEN_SUBJECT = "charkhoone.otp.recovery-proven-subject";
    static final String RECOVERY_PROVEN_MOBILE = "charkhoone.otp.recovery-proven-mobile";

    // Exact customer-only clients; staff/partner clients retain their existing policy.
    static boolean customerOtpOnly(String clientId) {
        return "charkhoone-customer-web".equals(clientId) ||
                "charkhoone-mobile".equals(clientId) || "charkhoone-mobile-stage".equals(clientId);
    }

    static boolean recoveryEnabled(RealmModel realm) {
        return "true".equals(System.getenv("CHARKHOONE_OTP_PASSWORD_RECOVERY_ENABLED")) &&
                ManagedUpdatePassword.enforced(realm);
    }

    private static final String UNRESOLVED = "charkhoone.otp.unresolved";
    private static final String PHONE_BLOCKED = "charkhoone.otp.phone-blocked";
    private static final String PHONE_VERIFY_CLOSED = "charkhoone.otp.phone-verify-closed";
    private static final String SEND_MESSAGE = "در صورت امکان، کد ورود ارسال می‌شود.";
    static final String CUSTOMER_CODE_MESSAGE = "کد تأیید را وارد کنید. اگر پیامک دریافت نکردید، ارسال مجدد را انتخاب کنید.";
    private static final String INVALID_MESSAGE = "کد واردشده معتبر نیست.";


    private boolean phoneEnabled(AuthenticationFlowContext c) {
        var auth = c.getAuthenticationSession();
        var clients = System.getenv("CHARKHOONE_OTP_LOGIN_ALLOWED_CLIENTS");
        return "true".equals(System.getenv("CHARKHOONE_OTP_PHONE_LOGIN_ENABLED")) &&
                auth != null && auth.getClient() != null && auth.getClient().isEnabled() &&
                clients != null && Arrays.asList(clients.split(",")).contains(auth.getClient().getClientId()) &&
                CustomerOfflineAccessPolicy.configuredForRequest(c.getRealm(), auth.getClient().getClientId(), auth.getClientNote("scope")) &&
                OtpBridgeClient.configured(c.getRealm().getName()) != null;
    }

    static boolean permittedUser(RealmModel realm, UserModel user, boolean allowRoleless) {
        return permittedUser(realm, user, allowRoleless, false);
    }

    // Only the dedicated phone-login lane may carry this one legacy action.
    // No action/credential is removed until the bridge has consumed a valid OTP
    // and independently re-confirmed the exact binding and subject.
    static boolean legacyPasswordActionAllowed(String clientId, boolean phone, boolean recovery) {
        return phone && !recovery && customerOtpOnly(clientId);
    }

    static boolean permittedUser(RealmModel realm, UserModel user, boolean allowRoleless,
                                 boolean allowLegacyPasswordAction) {
        var appId = System.getenv("CHARKHOONE_OTP_EVIDENCE_APP_CLIENT");
        var roleIds = System.getenv("CHARKHOONE_OTP_LOGIN_ALLOWED_ROLE_IDS");
        if (appId == null || roleIds == null || user == null || !user.isEnabled() ||
                user.getServiceAccountClientLink() != null ||
                user.getRequiredActionsStream().anyMatch(a ->
                        !allowLegacyPasswordAction || !"UPDATE_PASSWORD".equals(a)))
            return false;
        var app = realm.getClientByClientId(appId);
        if (app == null) return false;
        var customer = app.getRole("customer");
        if (customer == null) return false;
        Set<String> allowed = Arrays.stream(roleIds.split(",")).collect(Collectors.toSet());
        var roles = RoleUtils.getDeepUserRoleMappings(user);
        return allowed.contains(customer.getId()) && (user.hasRole(customer) || (allowRoleless && CustomerOfflineAccessPolicy.ordinaryRoleless(realm, roles))) &&
                roles.stream().allMatch(r -> allowed.contains(r.getId()));
    }

    // Keycloak's intrinsic, non-application default account roles are not
    // staff privilege. Check their actual container and names, in addition to
    // the existing configured role-ID allowlist and effective composite check.
    static boolean customerMigrationRole(RealmModel realm, org.keycloak.models.RoleModel customer,
                                                  org.keycloak.models.RoleModel role) {
        if (role.getId().equals(customer.getId())) return true;
        if (!role.isClientRole() && realm.getId().equals(role.getContainerId())) {
            var defaultRole = realm.getDefaultRole();
            return (defaultRole != null && role.getId().equals(defaultRole.getId())) ||
                    Set.of("offline_access", "uma_authorization").contains(role.getName());
        }
        var account = realm.getClientByClientId("account");
        return role.isClientRole() && account != null && account.getId().equals(role.getContainerId()) &&
                Set.of("manage-account", "manage-account-links", "view-profile").contains(role.getName());
    }

    static boolean staffLoginEnabled(RealmModel realm, String clientId) {
        var clients = System.getenv("CHARKHOONE_OTP_STAFF_INITIAL_PASSWORD_CLIENTS");
        return realm != null && !customerOtpOnly(clientId) && "true".equals(System.getenv("CHARKHOONE_OTP_STAFF_LOGIN_ENABLED")) &&
                "true".equals(System.getenv("CHARKHOONE_OTP_STAFF_PHONE_CLAIMS_ENABLED")) &&
                clients != null && Arrays.asList(clients.split(",")).contains(clientId) &&
                OtpBridgeClient.configured(realm.getName()) != null;
    }

    static boolean staffRecoveryEnabled(RealmModel realm, String clientId) {
        return staffLoginEnabled(realm, clientId) && recoveryEnabled(realm) &&
                "true".equals(System.getenv("CHARKHOONE_OTP_STAFF_RECOVERY_ENABLED"));
    }

    static boolean permittedStaff(RealmModel realm, UserModel user) {
        var appId = System.getenv("CHARKHOONE_OTP_EVIDENCE_APP_CLIENT");
        var roleIds = System.getenv("CHARKHOONE_OTP_STAFF_INITIAL_PASSWORD_ROLE_IDS");
        if (appId == null || roleIds == null || user == null || !user.isEnabled() ||
                user.getServiceAccountClientLink() != null || user.getRequiredActionsStream().findAny().isPresent()) return false;
        var app = realm.getClientByClientId(appId);
        if (app == null) return false;
        var roles = Arrays.asList(roleIds.split(","));
        return RoleUtils.getDeepUserRoleMappings(user).stream().allMatch(r ->
                roles.contains(r.getId()) && !app.getId().equals(r.getContainerId()) &&
                !"platform-admin".equals(r.getName()));
    }

    private ActiveOtpSession.Evidence eligible(AuthenticationFlowContext context) {
        var e = ActiveOtpSession.capture(context);
        if (e == null || OtpBridgeClient.configured(e.realm()) == null) return null;
        var clients = System.getenv("CHARKHOONE_OTP_LOGIN_ALLOWED_CLIENTS");
        if (clients == null || !Arrays.asList(clients.split(",")).contains(e.clientId())) return null;
        var auth = context.getAuthenticationSession();
        if ("true".equals(auth.getAuthNote(STAFF_LOGIN))) {
            if (!staffLoginEnabled(context.getRealm(), e.clientId()) ||
                    !"true".equals(auth.getAuthNote(PHONE_MODE)) ||
                    ("true".equals(auth.getAuthNote(RECOVERY_MODE)) && !staffRecoveryEnabled(context.getRealm(), e.clientId())) ||
                    !permittedStaff(context.getRealm(), context.getUser())) return null;
        } else if (!permittedUser(context.getRealm(), context.getUser(),
                        "true".equals(auth.getAuthNote(PHONE_MODE)),
                        legacyPasswordActionAllowed(e.clientId(), "true".equals(auth.getAuthNote(PHONE_MODE)),
                                "true".equals(auth.getAuthNote(RECOVERY_MODE))))) return null;
        return e;
    }

    private void clear(AuthenticationFlowContext c) {
        var s = c.getAuthenticationSession();
        for (String note : List.of(OWNER, HANDLE, ID, REV, PHASE, PHONE_MODE, IDENTIFIED_MOBILE, UNRESOLVED, PHONE_BLOCKED, PHONE_VERIFY_CLOSED, RECOVERY_MODE, STAFF_LOGIN,
                OtpSessionEvidenceResource.PURPOSE_NOTE))
            s.removeAuthNote(note);
    }
    private void deny(AuthenticationFlowContext c) {
        clear(c);
        if (c.getAuthenticationSession() != null && c.getAuthenticationSession().getClient() != null &&
                OtpLoginAuthenticator.customerOtpOnly(c.getAuthenticationSession().getClient().getClientId())) {
            if (NativeOtpResource.nativeSession(c)) { c.failure(AuthenticationFlowError.INVALID_CREDENTIALS, NativeOtpResource.prompt("error", "")); return; }
            c.failure(AuthenticationFlowError.INVALID_CREDENTIALS, c.form()
                    .setAttribute("otpCustomer", true).setAttribute("otpPhase", "error")
                    .createForm("charkhoone-otp-login.ftl"));
        } else c.failure(AuthenticationFlowError.INVALID_CREDENTIALS);
    }
    private void show(AuthenticationFlowContext c, String phase, String message) {
        show(c, phase, message, false);
    }

    private void show(AuthenticationFlowContext c, String phase, String message, boolean autoSend) {
        c.getAuthenticationSession().setAuthNote(PHASE, phase);
        if (NativeOtpResource.nativeSession(c)) { c.challenge(NativeOtpResource.prompt(phase, message)); return; }
        c.challenge(c.form().setAttribute("otpCustomer", OtpLoginAuthenticator.customerOtpOnly(c.getAuthenticationSession().getClient().getClientId())).setAttribute("otpPhase", phase).setAttribute("otpMessage", message)
                .setAttribute("otpAutoSend", autoSend)
                .setAttribute("recoveryEnabled", "phone".equals(phase) && !customerOtpOnly(c.getAuthenticationSession().getClient().getClientId()) &&
                        recoveryEnabled(c.getRealm()))
                .setAttribute("recoveryMode", "true".equals(c.getAuthenticationSession().getAuthNote(RECOVERY_MODE)))
                .setAttribute("registrationEnabled", "phone".equals(phase) &&
                        RegistrationSession.enabled(c.getRealm(), c.getAuthenticationSession()))
                .setAttribute("staffInitialPasswordEnabled", "phone".equals(phase) &&
                        StaffInitialPasswordFlow.enabled(c.getRealm(), c.getAuthenticationSession()))
                .createForm("charkhoone-otp-login.ftl"));
    }

    @Override public void authenticate(AuthenticationFlowContext c) {
        var s = c.getAuthenticationSession();
        if (s.getAuthNote(PHASE) != null) { deny(c); return; }
        if (c.getUser() == null) {
            if (!phoneEnabled(c) || s.getAuthenticatedUser() != null) { deny(c); return; }
            s.setAuthNote(PHONE_MODE, "true");
            show(c, "phone", "");
            return;
        }
        var e = eligible(c);
        if (e == null) { deny(c); return; }
        // Don't automatically send when starting or re-entering this execution.
        // Persist the purpose note before a separate browser action: the reverse
        // callback must see committed Keycloak session state.
        if (s.getAuthNote(PHASE) != null) { deny(c); return; }
        s.setAuthNote(OWNER, e.subject());
        s.setAuthNote(HANDLE, e.handle());
        s.setAuthNote(OtpSessionEvidenceResource.PURPOSE_NOTE, "Login");
        show(c, "start", "");
    }

    @Override public void action(AuthenticationFlowContext c) {
        var s = c.getAuthenticationSession();
        if (StaffInitialPasswordFlow.active(c)) {
            StaffInitialPasswordFlow.action(c);
            return;
        }
        if (RegistrationFlow.active(c)) {
            RegistrationFlow.action(c, () -> clear(c));
            return;
        }
        if ("true".equals(s.getAuthNote(PHONE_MODE))) {
            if (!phoneEnabled(c)) { deny(c); return; }
            if ("phone".equals(s.getAuthNote(PHASE))) {
                var operations = c.getHttpRequest().getDecodedFormParameters().get("operation");
                if (operations != null && operations.size() == 1 && "staff-initial-password".equals(operations.getFirst())) {
                    StaffInitialPasswordFlow.begin(c); return;
                }
                if (operations != null && operations.size() == 1 && "register".equals(operations.getFirst())) {
                    RegistrationFlow.begin(c); return;
                }
                identify(c); return;
            }
            phoneAction(c);
            return;
        }
        var e = eligible(c);
        if (e == null || !e.subject().equals(s.getAuthNote(OWNER)) || !e.handle().equals(s.getAuthNote(HANDLE)) ||
                !"Login".equals(s.getAuthNote(OtpSessionEvidenceResource.PURPOSE_NOTE))) {
            deny(c); return;
        }
        var phase = s.getAuthNote(PHASE);
        var fields = c.getHttpRequest().getDecodedFormParameters();
        var operation = fields.getFirst("operation");
        if (fields.get("operation") == null || fields.get("operation").size() != 1) { deny(c); return; }
        try {
            var bridge = OtpBridgeClient.configured(e.realm());
            if (bridge == null) { deny(c); return; }
            if ("send".equals(operation) && "start".equals(phase)) {
                if (s.getAuthNote(ID) != null) { deny(c); return; }
                deliver(c, bridge.send(e, null, 0), false);
                return;
            }
            if (!"code".equals(phase) && !"resend".equals(phase)) { deny(c); return; }
            var id = UUID.fromString(s.getAuthNote(ID));
            var revision = Long.parseLong(s.getAuthNote(REV));
            if (revision < 1) { deny(c); return; }
            if ("resend".equals(operation)) {
                deliver(c, bridge.send(e, id, revision), true);
                return;
            }
            if (!"verify".equals(operation) || !"code".equals(phase)) { deny(c); return; }
            // Invalid digits still count at the backend; never echo or log the code.
            var code = fields.getFirst("code");
            if (fields.get("code") != null && fields.get("code").size() != 1) { deny(c); return; }
            if (code != null && code.length() > 64) code = null;
            var result = bridge.verify(e, id, revision, code);
            if ("ConsumptionCommitted".equals(result)) {
                // A new local check is required; no retry on uncertain acknowledgement.
                var current = eligible(c);
                if (!e.equals(current)) { deny(c); return; }
                clear(c);
                c.success();
                return;
            }
            if ("Incorrect".equals(result)) {
                s.setAuthNote(REV, Long.toString(Math.addExact(revision, 1)));
                show(c, "code", "کد واردشده معتبر نیست.");
                return;
            }
            if ("Expired".equals(result) || "Exhausted".equals(result)) {
                s.setAuthNote(REV, Long.toString(Math.addExact(revision, 1)));
                show(c, "resend", "کد قبلی قابل استفاده نیست. ارسال مجدد را انتخاب کنید.");
                return;
            }
            // Stale, rejected, unknown or ambiguous result cannot authenticate.
            deny(c);
        } catch (InterruptedException ex) {
            Thread.currentThread().interrupt();
            deny(c);
        } catch (IOException | RuntimeException ex) {
            deny(c);
        }
    }

    private void identify(AuthenticationFlowContext c) {
        var s = c.getAuthenticationSession();
        var fields = c.getHttpRequest().getDecodedFormParameters();
        if (c.getUser() != null || s.getAuthenticatedUser() != null ||
                fields.get("operation") == null || fields.get("operation").size() != 1 ||
                !("identify".equals(fields.getFirst("operation")) ||
                    ("recover".equals(fields.getFirst("operation")) &&
                        !customerOtpOnly(s.getClient().getClientId()) && recoveryEnabled(c.getRealm()))) ||
                fields.get("mobile") == null || fields.get("mobile").size() != 1) {
            deny(c); return;
        }
        var mobile = fields.getFirst("mobile");
        // Persian and Arabic-Indic digit normalization, no guessed country code.
        if (mobile != null) {
            var normalized = new StringBuilder();
            for (int i = 0; i < mobile.length(); i++) {
                char ch = mobile.charAt(i);
                if (ch >= '\u06f0' && ch <= '\u06f9') ch = (char)('0' + ch - '\u06f0');
                if (ch >= '\u0660' && ch <= '\u0669') ch = (char)('0' + ch - '\u0660');
                normalized.append(ch);
            }
            mobile = normalized.toString();
        }
        if (mobile == null || !mobile.matches("09[0-9]{9}")) {
            show(c, "phone", "شماره موبایل را به صورت ۱۱ رقم وارد کنید.");
            return;
        }
        boolean recovery = "recover".equals(fields.getFirst("operation"));
        if (recovery) s.setAuthNote(RECOVERY_MODE, "true");
        UserModel user = null;
        boolean staff = false;
        try {
            var bridge = OtpBridgeClient.configured(c.getRealm().getName());
            var subject = bridge == null ? null : bridge.identify(c.getRealm().getName(),
                    s.getClient().getClientId(), mobile);
            if (subject == null && bridge != null &&
                    (recovery ? staffRecoveryEnabled(c.getRealm(), s.getClient().getClientId()) :
                        staffLoginEnabled(c.getRealm(), s.getClient().getClientId()))) {
                subject = bridge.identifyStaff(c.getRealm().getName(), s.getClient().getClientId(), mobile);
                staff = subject != null;
            }
            if (subject != null) user = c.getSession().users().getUserById(c.getRealm(), subject);
        } catch (InterruptedException ex) {
            Thread.currentThread().interrupt();
        } catch (IOException | RuntimeException ex) {
            // Generic response, never log the number or reveal account existence.
        }
        if (staff ? permittedStaff(c.getRealm(), user) : permittedUser(c.getRealm(), user, true,
                legacyPasswordActionAllowed(s.getClient().getClientId(), true, recovery))) {
            if (staff) s.setAuthNote(STAFF_LOGIN, "true");
            // Server-owned, normalized identifier for this authentication session only.
            // Never expose it to the browser or logs; clear it with the other OTP notes.
            s.setAuthNote(IDENTIFIED_MOBILE, mobile);
            c.setUser(user);
            var e = eligible(c);
            if (e == null) {
                s.setAuthNote(PHONE_BLOCKED, "true");
                s.removeAuthNote(IDENTIFIED_MOBILE);
                showAfterIdentify(c, recovery);
                return;
            }
            s.setAuthNote(OWNER, e.subject());
            s.setAuthNote(HANDLE, e.handle());
            s.setAuthNote(OtpSessionEvidenceResource.PURPOSE_NOTE, recovery ? "PasswordRecovery" : "Login");
        } else {
            // No fake account, challenge, or SMS. A generic form is displayed
            // without a subject; this path can never authenticate.
            s.setAuthNote(UNRESOLVED, "true");
        }
        showAfterIdentify(c, recovery);
    }

    // Auto-continuation is presentation only: the browser must POST the same
    // session-bound send action after the identify transaction commits. The
    // reverse evidence endpoint cannot resolve uncommitted notes. Always mark
    // syntactically valid customer identifiers alike, including unknown and
    // blocked numbers, to avoid revealing account/delivery state. Re-entry and
    // resend never set this one-response presentation flag.
    private void showAfterIdentify(AuthenticationFlowContext c, boolean recovery) {
        show(c, "start", "", !recovery && customerOtpOnly(c.getAuthenticationSession().getClient().getClientId()));
    }

    // Phone-only public state is deliberately independent of lookup and delivery
    // outcomes. The real store remains the sole admission/attempt authority.
    // Unknown numbers never acquire a user, real challenge, or SMS.
    private void phoneAction(AuthenticationFlowContext c) {
        var s = c.getAuthenticationSession();
        var fields = c.getHttpRequest().getDecodedFormParameters();
        var phase = s.getAuthNote(PHASE);
        var op = fields.getFirst("operation");
        if (fields.get("operation") == null || fields.get("operation").size() != 1) { deny(c); return; }
        boolean sending = ("start".equals(phase) && "send".equals(op)) ||
                ("code".equals(phase) && "resend".equals(op));
        boolean verifying = "code".equals(phase) && "verify".equals(op);
        if (!sending && !verifying || (verifying && fields.get("code") != null &&
                fields.get("code").size() != 1)) { deny(c); return; }
        boolean recovery = "true".equals(s.getAuthNote(RECOVERY_MODE));
        String purpose = recovery ? "PasswordRecovery" : "Login";
        if (recovery && (customerOtpOnly(s.getClient().getClientId()) || !recoveryEnabled(c.getRealm()))) { deny(c); return; }
        String message = sending
                ? (customerOtpOnly(s.getClient().getClientId()) ? CUSTOMER_CODE_MESSAGE : SEND_MESSAGE)
                : INVALID_MESSAGE;
        if ("true".equals(s.getAuthNote(UNRESOLVED)) || "true".equals(s.getAuthNote(PHONE_BLOCKED))) {
            show(c, "code", message);
            return;
        }
        try {
            var e = eligible(c);
            if (e == null || !e.subject().equals(s.getAuthNote(OWNER)) || !e.handle().equals(s.getAuthNote(HANDLE)) ||
                    !purpose.equals(s.getAuthNote(OtpSessionEvidenceResource.PURPOSE_NOTE))) {
                blockPhone(c, message); return;
            }
            var bridge = OtpBridgeClient.configured(e.realm());
            if (bridge == null) { blockPhone(c, message); return; }
            var idNote = s.getAuthNote(ID);
            var id = idNote == null ? null : UUID.fromString(idNote);
            long revision = id == null ? 0 : Long.parseLong(s.getAuthNote(REV));
            if (id != null && revision < 1) { blockPhone(c, message); return; }
            if (sending) {
                if ("send".equals(op) && id != null) { blockPhone(c, message); return; }
                var receipt = bridge.send(e, purpose, id, revision);
                // No replay or new issue following ambiguous acknowledgement.
                if (receipt == null) { blockPhone(c, message); return; }
                if (!"NotAdmitted".equals(receipt.status())) {
                    s.setAuthNote(ID, receipt.challengeId().toString());
                    s.setAuthNote(REV, Long.toString(receipt.revision()));
                    if ("AwaitingCode".equals(receipt.status())) s.removeAuthNote(PHONE_VERIFY_CLOSED);
                    else s.setAuthNote(PHONE_VERIFY_CLOSED, "true");
                }
            } else if (id != null && !"true".equals(s.getAuthNote(PHONE_VERIFY_CLOSED))) {
                var code = fields.getFirst("code");
                if (code != null && code.length() > 64) code = null;
                var result = bridge.verify(e, purpose, id, revision, code);
                if ("ConsumptionCommitted".equals(result)) {
                    var current = eligible(c);
                    var originalMobile = s.getAuthNote(IDENTIFIED_MOBILE);
                    if (!e.equals(current) || originalMobile == null ||
                            !originalMobile.matches("09[0-9]{9}") ||
                            !e.subject().equals("true".equals(s.getAuthNote(STAFF_LOGIN))
                                ? bridge.identifyStaff(e.realm(), e.clientId(), originalMobile)
                                : bridge.identify(e.realm(), e.clientId(), originalMobile))) {
                        blockPhone(c, message); return;
                    }
                    boolean staffRecovery = recovery && "true".equals(s.getAuthNote(STAFF_LOGIN));
                    if (customerOtpOnly(e.clientId()) && !recovery && !"true".equals(s.getAuthNote(STAFF_LOGIN))) {
                        var user = c.getUser();
                        // Remove ONLY the obsolete user action, after the verified login.
                        // Any other action remains a denial; never alter staff accounts.
                        if (user == null || !permittedUser(c.getRealm(), user, true, true)) {
                            blockPhone(c, message); return;
                        }
                        // Only an exclusively customer/roleless identity is eligible
                        // for credential migration, even if a broad allowlist exists.
                        var app = c.getRealm().getClientByClientId(System.getenv("CHARKHOONE_OTP_EVIDENCE_APP_CLIENT"));
                        var customer = app == null ? null : app.getRole("customer");
                        var passwords = user.credentialManager().getStoredCredentialsByTypeStream("password").toList();
                        if (customer == null || ((!passwords.isEmpty() || user.getRequiredActionsStream().findAny().isPresent()) &&
                                RoleUtils.getDeepUserRoleMappings(user).stream().anyMatch(role ->
                                        !customerMigrationRole(c.getRealm(), customer, role)))) {
                            blockPhone(c, message); return;
                        }
                        for (var password : passwords) {
                            if (!user.credentialManager().removeStoredCredentialById(password.getId())) {
                                blockPhone(c, message); return;
                            }
                        }
                        user.removeRequiredAction(UserModel.RequiredAction.UPDATE_PASSWORD);
                        if (!CustomerOfflineAccessPolicy.grantAfterVerified(c.getRealm(), e.clientId(), s.getClientNote("scope"), user)) {
                            blockPhone(c, message); return;
                        }
                        if (!passwords.isEmpty())
                            org.jboss.logging.Logger.getLogger(OtpLoginAuthenticator.class)
                                    .info("Obsolete customer password removed after verified OTP");
                    }
                    clear(c);
                    if (recovery) {
                        var action = c.getRealm().getRequiredActionProviderByAlias("UPDATE_PASSWORD");
                        if (!recoveryEnabled(c.getRealm()) || action == null || !action.isEnabled()) { deny(c); return; }
                        s.setAuthNote(RECOVERY_PROVEN_SUBJECT, e.subject());
                        s.setAuthNote(RECOVERY_PROVEN_MOBILE, originalMobile);
                        if (staffRecovery) s.setAuthNote(STAFF_RECOVERY_PROVEN, "true");
                        s.addRequiredAction("UPDATE_PASSWORD");
                        s.setAuthNote(org.keycloak.services.managers.AuthenticationManager.END_AFTER_REQUIRED_ACTIONS, "true");
                    }
                    c.success();
                    return;
                }
                if ("Incorrect".equals(result) || "Expired".equals(result) || "Exhausted".equals(result)) {
                    s.setAuthNote(REV, Long.toString(Math.addExact(revision, 1)));
                    if (!"Incorrect".equals(result)) s.setAuthNote(PHONE_VERIFY_CLOSED, "true");
                } else {
                    blockPhone(c, message); return;
                }
            }
            show(c, "code", message);
        } catch (InterruptedException ex) {
            Thread.currentThread().interrupt();
            blockPhone(c, message);
        } catch (IOException | RuntimeException ex) {
            blockPhone(c, message);
        }
    }

    private void blockPhone(AuthenticationFlowContext c, String message) {
        // Irrecoverable/uncertain state cannot authenticate or dispatch again.
        // Leave the public form generic; a new login session is required.
        var s = c.getAuthenticationSession();
        s.setAuthNote(PHONE_BLOCKED, "true");
        s.removeAuthNote(OtpSessionEvidenceResource.PURPOSE_NOTE);
        s.removeAuthNote(IDENTIFIED_MOBILE);
        show(c, "code", message);
    }

    private void deliver(AuthenticationFlowContext c, OtpBridgeClient.Receipt receipt, boolean replacing) {
        if (receipt == null) { deny(c); return; }
        var s = c.getAuthenticationSession();
        if ("NotAdmitted".equals(receipt.status())) {
            show(c, replacing ? s.getAuthNote(PHASE) : "start", "درخواست ارسال در حال حاضر پذیرفته نشد.");
            return;
        }
        s.setAuthNote(ID, receipt.challengeId().toString());
        s.setAuthNote(REV, Long.toString(receipt.revision()));
        if ("AwaitingCode".equals(receipt.status())) show(c, "code", "");
        else show(c, "resend", customerOtpOnly(s.getClient().getClientId())
                ? "برای دریافت کد، ارسال مجدد را انتخاب کنید."
                : "ارسال کد تأیید نشد. در صورت امکان دوباره درخواست دهید.");
    }

    @Override public boolean requiresUser() { return false; }
    @Override public boolean configuredFor(KeycloakSession s, RealmModel r, UserModel u) { return true; }
    @Override public void setRequiredActions(KeycloakSession s, RealmModel r, UserModel u) {}
    @Override public Authenticator create(KeycloakSession session) { return this; }
    @Override public String getId() { return "charkhoone-otp-login-candidate"; }
    @Override public String getDisplayType() { return "Charkhoone OTP login (candidate)"; }
    @Override public String getReferenceCategory() { return null; }
    @Override public boolean isConfigurable() { return false; }
    @Override public boolean isUserSetupAllowed() { return false; }
    @Override public AuthenticationExecutionModel.Requirement[] getRequirementChoices() {
        return new AuthenticationExecutionModel.Requirement[] {
            AuthenticationExecutionModel.Requirement.REQUIRED, AuthenticationExecutionModel.Requirement.DISABLED
        };
    }
    @Override public String getHelpText() { return "Requires a verified mobile binding or identified customer and configured OTP bridge."; }
    @Override public List<ProviderConfigProperty> getConfigProperties() { return List.of(); }
    @Override public void init(Config.Scope config) {}
    @Override public void postInit(KeycloakSessionFactory factory) {}
    @Override public void close() {}
}
