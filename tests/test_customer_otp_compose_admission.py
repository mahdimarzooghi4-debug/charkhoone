"""Safety tests for exact-file-stack OTP Docker Compose admission."""
import importlib.util
import tempfile
import unittest
from pathlib import Path

SCRIPT = Path(__file__).resolve().parents[1] / "scripts/identity/customer-otp-compose-admission.py"
spec = importlib.util.spec_from_file_location("customer_otp_compose_admission", SCRIPT)
admission = importlib.util.module_from_spec(spec)
spec.loader.exec_module(admission)


class CustomerOtpComposeAdmissionTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.release = self.file("deploy/compose.release.yaml")
        self.identity = self.file("deploy/keycloak/compose.identity.yaml")
        self.release_override = self.file("runtime/release.override.yaml")
        self.identity_override = self.file("runtime/identity.override.yaml")
        self.release_env = self.file("runtime/release.env")
        self.identity_env = self.file("runtime/identity.env")
        for relative in (
            admission.RELEASE_OVERLAY, admission.IDENTITY_OVERLAY,
            admission.RELEASE_MOBILE_OVERLAY, admission.IDENTITY_MOBILE_OVERLAY,
        ):
            self.file(relative)

    def file(self, relative):
        path = self.root / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text("# test only\n")
        return path

    def commands(self, mobile=True):
        return admission.build_commands(
            self.root, [self.release, self.release_override],
            [self.identity, self.identity_override],
            [self.release_env], [self.identity_env], mobile)

    def test_mobile_appends_both_overlays_after_existing_overrides(self):
        release, identity = self.commands()
        self.assertEqual(["config", "--quiet"], release[-2:])
        self.assertEqual(["config", "--quiet"], identity[-2:])
        self.assertLess(release.index(str(self.release_override)), release.index(
            str(self.root / admission.RELEASE_OVERLAY)))
        self.assertLess(identity.index(str(self.identity_override)), identity.index(
            str(self.root / admission.IDENTITY_OVERLAY)))
        self.assertLess(release.index(str(self.root / admission.RELEASE_OVERLAY)),
                        release.index(str(self.root / admission.RELEASE_MOBILE_OVERLAY)))
        self.assertLess(identity.index(str(self.root / admission.IDENTITY_OVERLAY)),
                        identity.index(str(self.root / admission.IDENTITY_MOBILE_OVERLAY)))
        self.assertEqual(0, release.count("up"))
        self.assertEqual(0, identity.count("restart"))

    def test_web_only_does_not_add_mobile_overlay(self):
        release, identity = self.commands(mobile=False)
        self.assertNotIn(str(self.root / admission.RELEASE_MOBILE_OVERLAY), release)
        self.assertNotIn(str(self.root / admission.IDENTITY_MOBILE_OVERLAY), identity)

    def test_missing_base_or_environment_fails_before_docker(self):
        with self.assertRaises(ValueError):
            admission.build_commands(self.root, [self.release_override],
                [self.identity], [self.release_env], [self.identity_env], False)
        with self.assertRaises(ValueError):
            admission.build_commands(self.root, [self.release],
                [self.identity], [], [self.identity_env], False)
        self.identity_env.unlink()
        with self.assertRaises(ValueError):
            self.commands()

    def test_duplicate_or_preincluded_otp_overlay_fails_closed(self):
        with self.assertRaises(ValueError):
            admission.build_commands(self.root, [self.release, self.release],
                [self.identity], [self.release_env], [self.identity_env], False)
        with self.assertRaises(ValueError):
            admission.build_commands(self.root,
                [self.release, self.root / admission.RELEASE_OVERLAY],
                [self.identity], [self.release_env], [self.identity_env], False)


if __name__ == "__main__":
    unittest.main()
