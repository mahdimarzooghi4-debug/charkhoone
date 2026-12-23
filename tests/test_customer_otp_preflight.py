"""Fail-closed tests for the customer OTP production admission check."""
import base64
import importlib.util
import re
import tempfile
import unittest
import zipfile
from pathlib import Path

SCRIPT = Path(__file__).resolve().parents[1] / "scripts/identity/customer-otp-preflight.py"
spec = importlib.util.spec_from_file_location("customer_otp_preflight", SCRIPT)
preflight = importlib.util.module_from_spec(spec)
spec.loader.exec_module(preflight)


class CustomerOtpPreflightTests(unittest.TestCase):
    def test_required_keys_match_both_compose_overlays(self):
        root = Path(__file__).resolve().parents[1]
        overlays = [
            root / "deploy/compose.customer-otp.yaml",
            root / "deploy/keycloak/compose.customer-otp.yaml",
        ]
        referenced = set()
        for overlay in overlays:
            source = overlay.read_text()
            referenced.update(re.findall(r"\\$\\{(CHARKHOONE_[A-Z0-9_]+):\\?", source))
        self.assertEqual(referenced, set(preflight.REQUIRED))

    def test_missing_bindings_fail_closed(self):
        issues = preflight.validate({})
        self.assertIn("MISSING CHARKHOONE_OTP_BRIDGE_AUDIENCE", issues)
        self.assertIn("MISSING CHARKHOONE_CUSTOMER_WEB_CLIENT_SECRET", issues)

    def test_does_not_disclose_invalid_secrets(self):
        marker = "PRIVATE-SECRET-MUST-NOT-BE-PRINTED"
        issues = preflight.validate({"CHARKHOONE_OTP_MAC_KEY_BASE64": marker})
        self.assertNotIn(marker, " ".join(issues))

    def test_short_mac_and_insecure_urls_block(self):
        issues = preflight.validate({
            "CHARKHOONE_OTP_MAC_KEY_BASE64": base64.b64encode(b"short").decode(),
            "CHARKHOONE_CUSTOMER_OIDC_ISSUER": "http://example.test/realms/charkhoone",
            "CHARKHOONE_OTP_PRIVATE_BRIDGE_URL": "http://example.test/internal/identity/otp/",
        })
        self.assertTrue(any("256 bits" in i for i in issues))
        self.assertTrue(any("OIDC_ISSUER" in i for i in issues))
        self.assertTrue(any("BRIDGE_URL" in i for i in issues))

    def test_complete_config_requires_artifact(self):
        with tempfile.TemporaryDirectory() as tmp:
            jar = Path(tmp) / "otp.jar"
            values = {key: "example" for key in preflight.REQUIRED}
            values.update({
                "CHARKHOONE_CUSTOMER_OIDC_ISSUER": "https://id.example.test/realms/charkhoone",
                "CHARKHOONE_OTP_PRIVATE_BRIDGE_URL": "https://bridge.example.test/internal/identity/otp/",
                "CHARKHOONE_OTP_MAC_KEY_BASE64": base64.b64encode(b"x" * 32).decode(),
                "CHARKHOONE_SMSIR_TEMPLATE_ID": "814274",
                "CHARKHOONE_OTP_PROVIDER_JAR": str(jar),
            })
            self.assertTrue(any("OTP JAR artifact" in i for i in preflight.validate(values)))
            jar.write_bytes(b"not-a-real-jar")
            self.assertTrue(any("INVALID OTP JAR" in i for i in preflight.validate(values)))
            with zipfile.ZipFile(jar, "w") as archive:
                for service in (
                    "META-INF/services/org.keycloak.authentication.AuthenticatorFactory",
                    "META-INF/services/org.keycloak.services.resource.RealmResourceProviderFactory",
                    "META-INF/services/org.keycloak.authentication.RequiredActionFactory",
                    "META-INF/services/org.keycloak.protocol.ProtocolMapper",
                ):
                    archive.writestr(service, "fixture")
                archive.writestr("ir/charkhoone/identity/OtpLoginAuthenticator.class", b"fixture")
            self.assertEqual([], preflight.validate(values))

    def test_mobile_requires_same_issuer_and_public_client(self):
        values = {"CHARKHOONE_CUSTOMER_OIDC_ISSUER": "https://id.example.test/realms/charkhoone"}
        mobile = {
            "EXPO_PUBLIC_CHARKHOONE_API_BASE_URL": "https://char-khoone.ir",
            "EXPO_PUBLIC_CHARKHOONE_OIDC_ISSUER": "https://other.example.test/realms/charkhoone",
            "EXPO_PUBLIC_CHARKHOONE_OIDC_CLIENT_ID": "admin-client",
            "EXPO_PUBLIC_CHARKHOONE_OIDC_AUDIENCE": "charkhoone-api",
        }
        problems = preflight.validate_mobile(values, mobile, [])
        self.assertTrue(any("MISMATCH" in problem for problem in problems))
        self.assertTrue(any("dedicated public client" in problem for problem in problems))
        self.assertTrue(any("mobile overlay" in problem for problem in problems))

    def test_mobile_overlay_allowlists_are_required(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp) / "deploy"
            (root / "keycloak").mkdir(parents=True)
            api = root / "compose.customer-otp-mobile.yaml"
            identity = root / "keycloak" / "compose.customer-otp-mobile.yaml"
            for file in (api, identity):
                file.write_text("clients: charkhoone-customer-web,charkhoone-mobile\\n")
            issuer = "https://id.example.test/realms/charkhoone"
            values = {"CHARKHOONE_CUSTOMER_OIDC_ISSUER": issuer}
            mobile = {
                "EXPO_PUBLIC_CHARKHOONE_API_BASE_URL": "https://char-khoone.ir",
                "EXPO_PUBLIC_CHARKHOONE_OIDC_ISSUER": issuer,
                "EXPO_PUBLIC_CHARKHOONE_OIDC_CLIENT_ID": "charkhoone-mobile",
                "EXPO_PUBLIC_CHARKHOONE_OIDC_AUDIENCE": "charkhoone-api",
            }
            self.assertEqual([], preflight.validate_mobile(values, mobile, [api, identity]))

    def test_env_parsing_never_executes_shell(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "test.env"
            path.write_text("# comment\nexport CHARKHOONE_SMSIR_TEMPLATE_ID='814274'\n")
            self.assertEqual("814274", preflight.parse_env_files([path])["CHARKHOONE_SMSIR_TEMPLATE_ID"])


if __name__ == "__main__":
    unittest.main()
