"""Offline contract tests for read-only Keycloak OTP client binding admission."""
import importlib.util
import unittest
from pathlib import Path

SCRIPT = Path(__file__).resolve().parents[1] / "scripts/identity/customer-otp-keycloak-admission.py"
spec = importlib.util.spec_from_file_location("customer_otp_keycloak_admission", SCRIPT)
audit = importlib.util.module_from_spec(spec)
spec.loader.exec_module(audit)


def client(client_id, flow="flow-id"):
    redirect, public = audit.CLIENTS[client_id]
    return dict(
        clientId=client_id, enabled=True, protocol="openid-connect",
        publicClient=public, standardFlowEnabled=True,
        implicitFlowEnabled=False, directAccessGrantsEnabled=False,
        serviceAccountsEnabled=False, redirectUris=[redirect],
        attributes={"pkce.code.challenge.method": "S256"},
        authenticationFlowBindingOverrides={"browser": flow}
    )


class KeycloakOtpAdmissionTests(unittest.TestCase):
    def setUp(self):
        self.clients = [client(client_id) for client_id in audit.CLIENTS]
        self.flows = [dict(id="flow-id", alias="customer-otp-only", builtIn=False)]
        self.executions = {
            "customer-otp-only": [dict(providerId=audit.OTP_PROVIDER, requirement="REQUIRED")]
        }

    def check(self):
        return audit.inspect_clients(self.clients, self.flows, self.executions)

    def test_exact_customer_web_and_public_mobile_flow_passes(self):
        self.assertEqual([], self.check())

    def test_missing_mobile_fails_closed(self):
        self.clients.pop()
        self.assertIn("charkhoone-mobile: missing or duplicate", self.check())

    def test_mobile_must_be_public_and_disable_unsafe_grants(self):
        self.clients[1]["publicClient"] = False
        self.clients[1]["directAccessGrantsEnabled"] = True
        self.assertTrue(any("public/confidential type mismatch" in issue for issue in self.check()))
        self.assertTrue(any("unsafe OAuth grant" in issue for issue in self.check()))

    def test_web_cannot_have_wildcard_callback_or_missing_pkce(self):
        self.clients[0]["redirectUris"] = ["https://char-khoone.ir/*"]
        self.clients[0]["attributes"] = {}
        self.assertTrue(any("exact callback" in issue for issue in self.check()))
        self.assertTrue(any("PKCE S256" in issue for issue in self.check()))

    def test_realm_default_browser_flow_is_not_authorized(self):
        self.flows = [dict(id="flow-id", alias="browser", builtIn=True)]
        self.executions = {"browser": self.executions["customer-otp-only"]}
        self.assertTrue(any("default realm browser flow" in issue for issue in self.check()))

    def test_wrong_or_optional_otp_authenticator_fails(self):
        self.executions["customer-otp-only"] = [
            dict(providerId=audit.OTP_PROVIDER, requirement="ALTERNATIVE")
        ]
        self.assertTrue(any("required customer OTP execution missing" in issue for issue in self.check()))

    def test_unbound_browser_flow_fails(self):
        del self.clients[1]["authenticationFlowBindingOverrides"]
        self.assertTrue(any("client-specific browser flow" in issue for issue in self.check()))


if __name__ == "__main__":
    unittest.main()
