"""Offline-only synthetic fixtures for rendered bank runtime configuration."""
import base64
import pathlib
import runpy
import unittest

verify = runpy.run_path(str(pathlib.Path(__file__).with_name("verify-bank-runtime-wiring.py")), run_name="bank_wiring_fixture")["verify"]


def fixture(enabled=False):
    api = {}
    web = {}
    worker = {}
    if enabled:
        common = {
            "CentralPartnerDirectory__BanksEnabled": "true",
            "CentralPartnerDirectory__ManagerNominationsEnabled": "true",
            "BankPlanAuthoring__BrokerageBindingEnabled": "true",
            "BankManualReview__Enabled": "true",
            "BankManualReview__CorrelationEnabled": "true",
            "BankManualReview__BoundPlanReviewEnabled": "true",
            "BankManualReview__BankIds__0": "reviewed-synthetic-bank",
            "BankManualReview__CorrelationKey": base64.b64encode(bytes(range(32))).decode("ascii"),
        }
        api.update(common)
        worker.update(common)
        for key in ("BankReadSummary__RuntimeEnabled", "BankPlanAuthoring__RuntimeEnabled",
                    "BankPlanAuthoring__GrantAdministrationEnabled",
                    "BankPlanAuthoring__BrokerageRelationshipAdministrationEnabled",
                    "BankManualReview__GrantAdministrationEnabled", "ManualPaymentEvidence__Enabled",
                    "BankManualFundingEvidence__RuntimeEnabled", "BankManualFundingEvidence__GrantAdministrationEnabled"):
            api[key] = "true"
        for key in ("CHARKHOONE_BANK_READ_WEB_ENABLED", "CHARKHOONE_BANK_WEB_INGRESS_ENABLED",
                    "CHARKHOONE_BANK_PLAN_AUTHORING_WEB_ENABLED", "CHARKHOONE_BANK_MANUAL_REVIEW_WEB_ENABLED",
                    "CHARKHOONE_BANK_FUNDING_EVIDENCE_WEB_ENABLED", "CHARKHOONE_ADMIN_PARTNER_PEOPLE_ENABLED",
                    "CHARKHOONE_ADMIN_BANK_PLAN_GRANTS_ENABLED", "CHARKHOONE_ADMIN_BANK_PLAN_BROKERAGE_RELATIONSHIPS_ENABLED",
                    "CHARKHOONE_ADMIN_BANK_MANUAL_REVIEW_GRANTS_ENABLED", "CHARKHOONE_ADMIN_BANK_FUNDING_EVIDENCE_GRANTS_ENABLED"):
            web[key] = "true"
        for key in ("CHARKHOONE_BANK_PLAN_AUTHORING_ORIGIN", "CHARKHOONE_BANK_MANUAL_REVIEW_ORIGIN",
                    "CHARKHOONE_BANK_FUNDING_EVIDENCE_ORIGIN", "CHARKHOONE_ADMIN_PARTNER_ORIGIN"):
            web[key] = "https://example.invalid"
    return {"services": {name: {"environment": values} for name, values in
                         (("api", api), ("web", web), ("worker", worker))}}


class TestBankWiring(unittest.TestCase):
    def test_default_off_and_coherent_synthetic_opt_in(self):
        self.assertEqual([], verify(fixture()))
        self.assertEqual([], verify(fixture(True)))

    def test_bound_and_legacy_modes_cannot_be_mixed(self):
        data = fixture(True)
        data["services"]["worker"]["environment"]["BankPlanAuthoring__BrokerageBindingEnabled"] = "false"
        self.assertIn("brokerage_binding_process_mismatch", verify(data))
        data["services"]["api"]["environment"]["BankManualReview__Enabled"] = "false"
        self.assertIn("bound_review_prerequisite", verify(data))

    def test_no_placeholder_or_wildcard_bank_key(self):
        for value in ("central-directory:123", "*", "  ", ""):
            with self.subTest(value=value):
                data = fixture(True)
                data["services"]["api"]["environment"]["BankManualReview__BankIds__0"] = value
                data["services"]["worker"]["environment"]["BankManualReview__BankIds__0"] = value
                self.assertIn("manual_review_bank_mapping_invalid", verify(data))

    def test_key_and_exact_origin_and_no_browser_secret(self):
        data = fixture(True)
        api = data["services"]["api"]["environment"]
        web = data["services"]["web"]["environment"]
        api["BankManualReview__CorrelationKey"] = "INVALID-SYNTHETIC-VALUE"
        web["CHARKHOONE_BANK_MANUAL_REVIEW_CORRELATION_KEY"] = "MUST-NOT-BE-LOGGED"
        web["CHARKHOONE_BANK_MANUAL_REVIEW_ORIGIN"] = "http://example.invalid"
        failures = verify(data)
        self.assertIn("manual_review_correlation_key_invalid", failures)
        self.assertIn("manual_review_correlation_key_must_not_reach_web", failures)
        self.assertIn("invalid_origin_CHARKHOONE_BANK_MANUAL_REVIEW_ORIGIN", failures)
        self.assertNotIn("INVALID-SYNTHETIC-VALUE", str(failures))
        self.assertNotIn("MUST-NOT-BE-LOGGED", str(failures))

    def test_catalog_only_publication_not_promoted_to_operation(self):
        data = fixture()
        data["services"]["api"]["environment"]["BankPlanAuthoring__StructuredPublicationEnabled"] = "true"
        self.assertIn("structured_publication_not_operational_release_ready", verify(data))

    def test_structured_public_selection_stays_off(self):
        for service,key in (("api","BankPlanAuthoring__StructuredPublicSelectionEnabled"),
                            ("web","CHARKHOONE_STRUCTURED_PUBLIC_SELECTION_WEB_ENABLED")):
            data=fixture()
            data["services"][service]["environment"][key]="true"
            self.assertIn("structured_public_selection_not_operational_release_ready",verify(data))

    def test_structured_organizational_underwriting_stays_off(self):
        data=fixture()
        data["services"]["api"]["environment"]["BankPlanAuthoring__StructuredOrganizationalUnderwritingEnabled"]="true"
        self.assertIn("structured_organizational_underwriting_not_operational_release_ready",verify(data))

    def test_missing_authority_or_api_switch_denies_feature(self):
        data = fixture(True)
        data["services"]["api"]["environment"]["BankManualFundingEvidence__RuntimeEnabled"] = "false"
        self.assertIn("bank_documentary_evidence_web_prerequisite", verify(data))
        data["services"]["api"]["environment"]["BankPlanAuthoring__RuntimeEnabled"] = "false"
        self.assertIn("brokerage_binding_requires_authoring", verify(data))


if __name__ == "__main__":
    unittest.main()
