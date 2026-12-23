"""Fail-closed tests for the customer OTP production admission check."""
import base64
import importlib.util
import tempfile
import unittest
from pathlib import Path

SCRIPT = Path(__file__).resolve().parents[2] / "scripts/identity/customer-otp-preflight.py"
spec = importlib.util.spec_from_file_location("customer_otp_preflight", SCRIPT)
preflight = importlib.util.module_from_spec(spec)
spec.loader.exec_module(preflight)


class CustomerOtpPreflightTests(unittest.TestCase):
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
            jar.write_bytes(b"test-artifact-not-a-real-jar")
            self.assertEqual([], preflight.validate(values))

    def test_env_parsing_never_executes_shell(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "test.env"
            path.write_text("# comment\nexport CHARKHOONE_SMSIR_TEMPLATE_ID='814274'\n")
            self.assertEqual("814274", preflight.parse_env_files([path])["CHARKHOONE_SMSIR_TEMPLATE_ID"])


if __name__ == "__main__":
    unittest.main()
