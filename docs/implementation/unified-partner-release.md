# Unified partner administrative release — operator checklist

Baseline production bc94b694: three independent partner login pages verified;
existing customer and admin health retained. The bank manager's exact staff
delegation is active with all three stored permissions. Enable the runtime
and current web transport, not a fictional or blanket additional grant.

Before deployment, verify the exact commit CI, archive and image digests,
new migrations 20261227120000, 120500, 121000, 122000, 123000 and 124000,
backups and runtime-role grants. Apply narrow SQL in the associated deploy
files only for capabilities being enabled. Existing account and partner
directory controls stay in place. Preserve API, web, worker, nginx, proxy
networks, Keycloak clients/secret configuration and existing customer APK.
Do not touch the Mah system or recreate unrelated services.

## Independently gated administrative capability

- Bank request references: BankReadSummary__RequestGrantAdministrationEnabled,
  BankReadSummary__RequestReferencesRuntimeEnabled and
  CHARKHOONE_BANK_REQUEST_REFERENCES_WEB_ENABLED; existing summary/read flags
  and exact independent request-reference manager grant. Use
  bank-read-summary-grants.sql.
- Delegated bank/organization staff: CentralPartnerDirectory__DelegatedStaffRuntimeEnabled,
  CHARKHOONE_DELEGATED_STAFF_WEB_ENABLED and
  CHARKHOONE_DELEGATED_STAFF_WEB_ORIGIN=https://char-khoone.ir. Existing manager
  delegation remains exact. For scoped preparation only, follow
  scoped-partner-staff-provisioning.md, its migration/grants, provider/OTP
  admission checks and CentralAccountProvisioning__PartnerStaffEnabled /
  CHARKHOONE_ADMIN_PARTNER_STAFF_PROVISIONING_ENABLED. Never infer employee
  manager role or finance entitlements from a nomination.
- Bank plan authoring: keep existing scoped authoring/summary flags and
  grant. Apply new structured draft and immutable offer migration/grants.
  StructuredPublicationEnabled stays off until actual lender and operational
  selection, eligibility, capacity, duration, consent, payer and funding
  checks are proven. Draft create/edit is independent of real money.
- Organization roster and acceptance: existing organization read grant and
  separate exact per-current-manager grants, each migration/grants and
  flags/HTTPS origin specified in organization-beneficiary-roster.md and
  organization-plan-acceptance.md. Generate a private, persistent independent
  32-byte base64 HMAC key for roster only once. Membership requires current
  independently verified phone/national-ID evidence, never an operator role.
- Brokerage: preserve active exact broker role/member and scoped active
  agreement grant; BrokerageStaff__Enabled plus BrokeragePortal__Enabled,
  __AgreementReadEnabled, __GrantAdministrationEnabled and corresponding
  CHARKHOONE_BROKERAGE_PORTAL_WEB_ENABLED, CHARKHOONE_BROKERAGE_AGREEMENTS_WEB_ENABLED,
  CHARKHOONE_ADMIN_BROKERAGE_AGREEMENT_GRANTS_ENABLED,
  CHARKHOONE_BROKERAGE_STAFF_WEB_ENABLED and exact origin. Initial manager
  activation requires explicit scoped verified account/role state. No
  financial access inferred from staff/agreements.
- Manual bank review: follow bank-manual-review-candidate.md and least
  privilege SQL; only a verified exact real bank ID, durable signed
  consent-bound reference, current manager grant, approved key/mapping and
  real CI permit opt-in. API and reconciliation worker must share identical
  stable key/mapping, never a placeholder. No proof of actually moving funds
  from an approval.
- Receipt evidence only after exact independent approved allocation/freeze
  evidence grants, protected HTTPS origin, appropriate ingress size limit.
  Preserve PendingReconciliation. No receipt fabrication or ledger effects.
- Status SMS remains disabled pending separately approved template and
  cutoff timestamp. Existing OTP autofill unchanged.

Readiness validation must distinguish persisted permissions from runtime
capabilities and never label unavailable evidence as successful. Verify own
manager workspace and protected actions, no-token/foreign-scope denial,
return login pages, actual provider identity/activation where available,
draft create/edit/reload under exact institution, and authorized organization
roster and acceptance without financial posting. Never enable DevelopmentMock
in production or invent bank/fund/credit/identity provider credentials.

## Additional documentary payment registration (2026-12-27)

- Brokerage and organization documentary records use the existing global manual-payment-evidence queue, with immutable scoped source linkage. The brokerage grant is pinned to current manager, registered issuer/counterparty, direction, per-document cap and approved external reference; the organization grant is exact current appointed manager and own organization. No case/lease/settlement assignment, invoice, ledger write, transfer, payout, or recognition of cash entitlement. Both use `PendingReconciliation`; existing central list uses documentary language. See `brokerage-documentary-evidence.md` and `organization-payment-evidence.md` for exact grants, flags, migration IDs, origin and tests. Do not enable receipt runtime unless the existing ManualPaymentEvidence/PilotOperations infrastructure and ingress limits permit actual bounded upload. All external funding/structured selection prohibitions still apply.
- Android SMS Retriever uses exact app hash from installed APK signer and the explicitly approved SMS.ir template; old text-input autofill hints alone were not successful on user's actual device. See `android-sms-retriever.md`. No real template change or user-device success is assumed; keep manual fallback.
