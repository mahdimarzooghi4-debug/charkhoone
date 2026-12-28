#!/usr/bin/env python3
"""Check rendered candidate bank Compose configuration without displaying secrets.

Invoke with docker compose ... config --format json piped to stdin. This is
wiring validation only; it does not connect to a bank, database, or server,
create a worker, enable features, verify account authority or approve release.
"""
import base64
import binascii
import json
import re
import sys
from urllib.parse import urlsplit


def verify(config):
    problems = []
    services = config.get("services", {})
    if not isinstance(services, dict):
        return ["invalid_services"]

    def env(name):
        service = services.get(name)
        if not isinstance(service, dict) or not isinstance(service.get("environment"), dict):
            problems.append(f"{name}_environment_missing")
            return {}
        return service["environment"]

    api, web, worker = env("api"), env("web"), env("worker")

    def require(ok, code):
        if not ok:
            problems.append(code)

    def flag(settings, name):
        value = settings.get(name, "false")
        require(value in ("true", "false"), "invalid_flag_" + name)
        return value == "true"

    def origin(name):
        value = web.get(name, "")
        try:
            u = urlsplit(value)
            ok = u.scheme == "https" and bool(u.hostname) and not u.username and not u.password and not u.query and not u.fragment and not u.path and value == f"https://{u.netloc}"
        except (ValueError, TypeError):
            ok = False
        require(ok, "invalid_origin_" + name)

    directory = flag(api, "CentralPartnerDirectory__BanksEnabled")
    managers = flag(api, "CentralPartnerDirectory__ManagerNominationsEnabled")
    summary = flag(api, "BankReadSummary__RuntimeEnabled")
    summary_web = flag(web, "CHARKHOONE_BANK_READ_WEB_ENABLED")
    ingress = flag(web, "CHARKHOONE_BANK_WEB_INGRESS_ENABLED")
    author = flag(api, "BankPlanAuthoring__RuntimeEnabled")
    author_web = flag(web, "CHARKHOONE_BANK_PLAN_AUTHORING_WEB_ENABLED")
    author_admin = flag(api, "BankPlanAuthoring__GrantAdministrationEnabled")
    binding = flag(api, "BankPlanAuthoring__BrokerageBindingEnabled")
    relationships = flag(api, "BankPlanAuthoring__BrokerageRelationshipAdministrationEnabled")
    if summary_web:
        require(directory and managers and summary and ingress, "summary_web_prerequisite")
    if author:
        require(directory and managers and summary and summary_web and author_web and ingress, "plan_authoring_prerequisite")
    if author_web:
        require(author and summary_web and ingress, "plan_authoring_web_prerequisite")
        origin("CHARKHOONE_BANK_PLAN_AUTHORING_ORIGIN")
    if binding:
        require(author, "brokerage_binding_requires_authoring")
    require(flag(worker, "BankPlanAuthoring__BrokerageBindingEnabled") == binding,
            "brokerage_binding_process_mismatch")
    if relationships:
        require(directory and managers and author_admin, "relationship_administration_prerequisite")
    if flag(web, "CHARKHOONE_ADMIN_BANK_PLAN_BROKERAGE_RELATIONSHIPS_ENABLED"):
        require(relationships and flag(web, "CHARKHOONE_ADMIN_BANK_PLAN_GRANTS_ENABLED"),
                "relationship_web_prerequisite")

    # Structured publication is a candidate catalog feature; operational
    # selection and financial execution are still explicitly unsupported.
    require(not flag(api, "BankPlanAuthoring__StructuredPublicationEnabled"),
            "structured_publication_not_operational_release_ready")

    require(not flag(api, "BankPlanAuthoring__StructuredPublicSelectionEnabled")
            and not flag(web, "CHARKHOONE_STRUCTURED_PUBLIC_SELECTION_WEB_ENABLED"),
            "structured_public_selection_not_operational_release_ready")

    require(not flag(api, "BankPlanAuthoring__StructuredOrganizationalUnderwritingEnabled"),
            "structured_organizational_underwriting_not_operational_release_ready")

    manual = flag(api, "BankManualReview__Enabled")
    correlation = flag(api, "BankManualReview__CorrelationEnabled")
    bound = flag(api, "BankManualReview__BoundPlanReviewEnabled")
    manual_web = flag(web, "CHARKHOONE_BANK_MANUAL_REVIEW_WEB_ENABLED")
    key = api.get("BankManualReview__CorrelationKey", "")
    keys = sorted(k for k in set(api) | set(worker)
                  if re.fullmatch(r"BankManualReview__BankIds__\d+", k))
    ids = [api.get(name) for name in keys if api.get(name)]
    if manual:
        require(directory and managers and correlation and manual_web and summary_web and ingress,
                "manual_review_prerequisite")
    if manual_web:
        require(manual and summary_web and ingress, "manual_review_web_prerequisite")
        origin("CHARKHOONE_BANK_MANUAL_REVIEW_ORIGIN")
    if bound:
        require(binding and manual and correlation, "bound_review_prerequisite")
    if manual or correlation:
        try:
            decoded = base64.b64decode(key, validate=True)
            valid_key = len(decoded) == 32 and any(decoded) and base64.b64encode(decoded).decode("ascii")==key
        except (binascii.Error, ValueError, TypeError):
            valid_key = False
        require(valid_key, "manual_review_correlation_key_invalid")
        valid_ids = all(isinstance(value, str) and value==value.strip() and
                        not value.lower().startswith("central-directory:") and
                        not any(c in value for c in "*?\n\r") for value in ids)
        require(valid_ids and bool(ids) and len(ids)==len(set(ids)), "manual_review_bank_mapping_invalid")
    if manual or correlation or bound or any(api.get(name) or worker.get(name) for name in keys):
        for name in ("CentralPartnerDirectory__BanksEnabled", "CentralPartnerDirectory__ManagerNominationsEnabled",
                     "BankManualReview__Enabled", "BankManualReview__CorrelationEnabled",
                     "BankManualReview__BoundPlanReviewEnabled", "BankManualReview__CorrelationKey", *keys):
            require(api.get(name, "") == worker.get(name, ""), "manual_review_process_mismatch_" + name)
    require(not any("CORRELATION_KEY" in k.upper() or "CORRELATIONKEY" in k.upper() for k in web),
            "manual_review_correlation_key_must_not_reach_web")

    evidence = flag(api, "BankManualFundingEvidence__RuntimeEnabled")
    evidence_admin = flag(api, "BankManualFundingEvidence__GrantAdministrationEnabled")
    evidence_web = flag(web, "CHARKHOONE_BANK_FUNDING_EVIDENCE_WEB_ENABLED")
    if evidence or evidence_admin:
        require(directory and managers and flag(api, "ManualPaymentEvidence__Enabled"),
                "bank_documentary_evidence_prerequisite")
    if evidence:
        require(summary and summary_web and ingress and evidence_web, "bank_documentary_evidence_runtime_prerequisite")
    if evidence_web:
        require(evidence and ingress and summary_web, "bank_documentary_evidence_web_prerequisite")
        origin("CHARKHOONE_BANK_FUNDING_EVIDENCE_ORIGIN")

    for web_flag, backend in (
        ("CHARKHOONE_ADMIN_BANK_PLAN_GRANTS_ENABLED", author_admin),
        ("CHARKHOONE_ADMIN_BANK_MANUAL_REVIEW_GRANTS_ENABLED", flag(api, "BankManualReview__GrantAdministrationEnabled")),
        ("CHARKHOONE_ADMIN_BANK_FUNDING_EVIDENCE_GRANTS_ENABLED", evidence_admin),
    ):
        if flag(web, web_flag):
            require(directory and managers and backend and flag(web, "CHARKHOONE_ADMIN_PARTNER_PEOPLE_ENABLED"),
                    "admin_bank_grant_prerequisite_" + web_flag)
            origin("CHARKHOONE_ADMIN_PARTNER_ORIGIN")
    return problems


def main():
    try:
        config = json.load(sys.stdin)
        if not isinstance(config, dict):
            raise ValueError()
        failures = verify(config)
    except (ValueError, TypeError, KeyError):
        print("BANK_RUNTIME_WIRING_INVALID_INPUT", file=sys.stderr)
        return 1
    if failures:
        for failure in sorted(set(failures)):
            print("BANK_RUNTIME_WIRING_FAILED " + failure, file=sys.stderr)
        return 1
    print("BANK_RUNTIME_WIRING_OK (configuration only; not operational approval)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
