"""No-network tests for the customer OTP staging edge smoke contract."""
import importlib.util
import unittest
from pathlib import Path

SCRIPT = Path(__file__).resolve().parents[1] / "scripts/identity/customer-otp-edge-smoke.py"
spec = importlib.util.spec_from_file_location("customer_otp_edge_smoke", SCRIPT)
smoke = importlib.util.module_from_spec(spec)
spec.loader.exec_module(smoke)
ISSUER = "https://auth.example.test/realms/charkhoone"


class CustomerOtpEdgeSmokeTests(unittest.TestCase):
    def test_login_requires_public_page(self):
        self.assertIsNone(smoke.check_response("/login", 200, None, ISSUER))
        self.assertIsNotNone(smoke.check_response("/login", 503, None, ISSUER))

    def test_public_auth_probe_is_blocked(self):
        self.assertIsNone(smoke.check_response("/customer-auth/auth", 404, None, ISSUER))
        self.assertIsNotNone(smoke.check_response("/customer-auth/auth", 200, None, ISSUER))
        self.assertIsNotNone(smoke.check_response("/customer-auth/auth", 401, None, ISSUER))

    def test_unauthenticated_panel_redirects_to_login(self):
        self.assertIsNone(smoke.check_response(
            "/user/home", 302, "/customer-auth/start?rd=%2Fuser%2Fhome", ISSUER))
        self.assertIsNotNone(smoke.check_response("/user/home", 200, None, ISSUER))

    def test_start_redirects_only_to_trusted_issuer_or_own_gateway(self):
        path = "/customer-auth/start?rd=%2Fuser%2Fhome"
        self.assertIsNone(smoke.check_response(
            path, 302, "https://auth.example.test/realms/charkhoone/protocol/openid-connect/auth?client_id=charkhoone-customer-web", ISSUER))
        self.assertIsNone(smoke.check_response(path, 302, "/customer-auth/sign_in", ISSUER))
        self.assertIsNotNone(smoke.check_response(
            path, 302, "https://evil.example/steal", ISSUER))
        self.assertIsNotNone(smoke.check_response(path, 302, "//evil.example/steal", ISSUER))
        self.assertIsNotNone(smoke.check_response(path, 302, "/admin", ISSUER))
        self.assertIsNotNone(smoke.check_response(path, 302, None, ISSUER))
        self.assertIsNotNone(smoke.check_response(path, 404, None, ISSUER))


if __name__ == "__main__":
    unittest.main()
