"""Offline fixture tests for the acceptance release manifest. No network or production server."""
import json
import pathlib
import runpy
import subprocess
import tempfile
import unittest

MODULE = runpy.run_path(str(pathlib.Path(__file__).with_name("acceptance-release-manifest.py")),
                        run_name="acceptance_release_manifest_fixture")
Invalid = MODULE["Invalid"]
ROOT = MODULE["MIGRATION_ROOT"]
WORKFLOWS = MODULE["WORKFLOWS"]
REPO = MODULE["REPOSITORY"]


class ManifestTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.repo = pathlib.Path(self.tmp.name)
        self.git("init", "-q")
        self.git("config", "user.name", "CI fixture")
        self.git("config", "user.email", "fixture@invalid.example")
        self.put(ROOT + "20260101000000_Initial.cs", 'public class Initial {}')
        self.put(ROOT + "20260101000000_Initial.Designer.cs",
                 '[Migration("20260101000000_Initial")]\npublic class Initial {}')
        self.put(ROOT + "20260102000000_Second.cs", '[Migration("20260102000000_Second")]')
        self.put("deploy/test-grants.sql", 'GRANT SELECT ON public.fixture TO :"app_role";\n')
        self.baseline = self.commit("synthetic baseline")
        self.put(ROOT + "20260103000000_Third.cs", '[Migration("20260103000000_Third")]')
        self.put("deploy/test-grants.sql", 'GRANT SELECT, INSERT ON public.fixture TO :"app_role";\n')
        self.put("src/example.cs", 'config.GetValue<bool>("Test:Gate");')
        self.candidate = self.commit("synthetic candidate")

    def tearDown(self):
        self.tmp.cleanup()

    def git(self, *args):
        return subprocess.check_output(["git", "-C", str(self.repo), *args], text=True).strip()

    def put(self, relative, content):
        path = self.repo / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(content, encoding="utf-8")
        return path

    def commit(self, message):
        self.git("add", "-A")
        self.git("commit", "-qm", message)
        return self.git("rev-parse", "HEAD")

    def manifest(self, head=None):
        return MODULE["build_source_manifest"](self.repo, self.baseline, head or self.candidate, 2)

    def test_source_exact_ancestry_migration_history_and_grant_inventory(self):
        result = self.manifest()
        h = result["migration_history"]
        self.assertEqual(2, h["baseline_count"])
        self.assertEqual(3, h["candidate_count"])
        self.assertEqual(["20260103000000_Third"], [x["id"] for x in h["delta"]])
        self.assertEqual(1, len(result["changed_grants"]))
        self.assertEqual("deploy/test-grants.sql", result["changed_grants"][0]["path"])
        self.assertEqual(["Test:Gate"], result["config_names_observed_in_changed_source_not_complete_or_approved"]["added"])
        self.assertEqual("none", result["deployment_authorization"])

    def test_historical_migration_mutation_rejected(self):
        self.put(ROOT + "20260101000000_Initial.cs", 'changed old schema')
        with self.assertRaisesRegex(Invalid, "already applied"):
            self.manifest(self.commit("historical mutation"))

    def test_migration_attribute_missing_rejected(self):
        self.put(ROOT + "20260104000000_Missing.cs", 'no migration attribute')
        with self.assertRaisesRegex(Invalid, "migration attribute"):
            self.manifest(self.commit("invalid attribute"))

    def test_insert_before_live_baseline_rejected(self):
        self.put(ROOT + "20260101100000_Inserted.cs", '[Migration("20260101100000_Inserted")]')
        with self.assertRaisesRegex(Invalid, "already applied"):
            self.manifest(self.commit("illegal insertion"))

    def test_broad_grant_rejected(self):
        self.put("deploy/test-grants.sql", 'GRANT ALL ON ALL TABLES IN SCHEMA public TO :"app_role";')
        with self.assertRaisesRegex(Invalid, "prohibited"):
            self.manifest(self.commit("broad grant"))
        with self.assertRaisesRegex(Invalid, "app_role"):
            MODULE["review_grant_sql"]("GRANT SELECT ON public.foo TO arbitrary_role;")

    def test_applied_history_requires_exact_ids_not_count(self):
        expected = self.manifest()["migration_history"]["baseline_ids"]
        good = self.put("history.tsv", "\n".join(expected) + "\n")
        self.assertEqual("exact_match", MODULE["verify_history"](good, expected)["status"])
        bad = self.put("history.tsv", "fake1\nfake2\n")
        with self.assertRaises(Invalid):
            MODULE["verify_history"](bad, expected)

    def test_role_audit_and_case_marker_exact(self):
        zero = "".join(f"{code}\t0\n" for code in sorted(MODULE["RUNTIME_CODES"]))
        self.assertEqual("all_zero", MODULE["verify_zero_audit"](self.put("runtime.tsv", zero), MODULE["RUNTIME_CODES"])["status"])
        with self.assertRaises(Invalid):
            MODULE["verify_zero_audit"](self.put("runtime.tsv", zero.replace("role_superuser\t0", "role_superuser\t1")), MODULE["RUNTIME_CODES"])
        grants = "".join(f"{code}\t0\n" for code in sorted(MODULE["GRANT_CODES"]))
        absent = self.put("grant.tsv", grants + "case_consent_present\t0\n")
        self.assertFalse(MODULE["verify_grant_audit"](absent, False)["case_consent_present"])
        with self.assertRaisesRegex(Invalid, "presence"):
            MODULE["verify_grant_audit"](absent, True)
        present = self.put("grant.tsv", grants + "case_consent_present\t1\n")
        self.assertTrue(MODULE["verify_grant_audit"](present, True)["case_consent_present"])

    def test_case_migration_select_grant_discovered_from_exact_candidate(self):
        self.put(ROOT + "20261227144700_AddOrganizationCasePlanConsent.cs",
                 '[Migration("20261227144700_AddOrganizationCasePlanConsent")]')
        self.put("deploy/organization-case-plan-consent-grants.sql",
                 'GRANT SELECT, INSERT ON TABLE public.organization_case_plan_consents TO :"app_role";\n'
                 'GRANT UPDATE ("WithdrawnAtUtc") ON TABLE public.organization_case_plan_consents TO :"app_role";\n')
        result = self.manifest(self.commit("case consent mandatory metadata reads"))
        self.assertTrue(result["mandatory_case_consent_runtime_access"]["required"])
        self.assertIn("deploy/organization-case-plan-consent-grants.sql", [x["path"] for x in result["changed_grants"]])

    def test_ci_exact_candidate_workflow_and_latest_result(self):
        def run(name, i, branch="feature/acceptance", event="push", sha=None, result="success", repository=REPO):
            return dict(name=name,id=i,head_sha=sha or self.candidate,head_branch=branch,event=event,
                        status="completed",conclusion=result,head_repository={"full_name":repository})
        rows = [run(name, i + 1) for i, name in enumerate(WORKFLOWS)]
        path = self.put("runs.json", json.dumps(rows))
        self.assertTrue(MODULE["assess_ci"](path,self.candidate,"feature/acceptance")["all_required_success"])
        rows += [run("ci",99,result="failure"), run("ci",100,sha=self.baseline),
                 run("ci",101,repository="other/repo"), run("ci",102,event="pull_request")]
        path = self.put("runs.json", json.dumps(rows))
        result = MODULE["assess_ci"](path,self.candidate,"feature/acceptance")
        self.assertFalse(result["all_required_success"])
        self.assertEqual(99,result["runs"]["ci"]["id"])
        manual_main = [run(name,i+1,branch="main",event="workflow_dispatch") for i,name in enumerate(WORKFLOWS)]
        self.assertFalse(MODULE["assess_ci"](self.put("runs.json",json.dumps(manual_main)),self.candidate,"main")["all_required_success"])

    def test_sha_must_be_full_exact(self):
        with self.assertRaisesRegex(Invalid, "40-character"):
            self.manifest(self.candidate[:8])


if __name__ == "__main__":
    unittest.main()
