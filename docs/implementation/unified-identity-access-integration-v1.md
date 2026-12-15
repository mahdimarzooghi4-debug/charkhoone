# Unified identity and access integration candidate

Status: Draft, no merge into main, no deployment, no feature activation. Current main base: 75946e2fd862594fe4189d769ed183d2a3ff8693. Source brokerage draft PR #229: bf5f9ac9e0d551c6f14d966686b34d78218609f2, all five exact-head workflows successful (49515047724, 49515047674, 49515047904, 49515047669, 49515047673).

This independent integration branch carries forward the existing ten added files from PR #229 byte-for-byte, and applies its two Program.cs registration lines to the current main version, retaining the existing Keycloak user-management registrations and all other main changes. The integration commit retains both source parents for traceability. The original PR remains open; it is not a second feature to merge independently of this integration candidate. The separate admin-session PR #248 is not included in this branch and remains separate.

There is no new business authority. The brokerage API and Web flags remain disabled by default; real role claim mapping, approved transport, migration rehearsal and first-manager provisioning remain unresolved. Owners and tenants remain resource relationships on the existing mapped identity; see unified-identity-login-policy-v1.md for approved login direction and required self-service password lifecycle. Neither OTP nor credential recovery is implemented here.

Verification: require exact-head CI on this integrated tree, compare the ten carried blobs to the source draft, and confirm only the two expected registrations in Program.cs relative to main. Before enabling or promoting, review real identity claims, domain identity binding, authorization, schema and runtime role grants, and reconcile independent release work. No SMS provider or new roles, bank or organization rules, financial authority, Stage/QA, release, or production activity in this slice.

Next: define and implement the smallest central provisioning/registry contract supported by approved sources, separating identity accounts, partner membership and resource ownership. No guessed permissions or provider credentials.
