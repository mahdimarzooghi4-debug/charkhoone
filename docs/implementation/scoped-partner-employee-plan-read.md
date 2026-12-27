# Scoped bank and organization employee published-plan read

A manager with active exact staff delegation and current independent plan-read authority can explicitly authorize a single activated employee nomination whose dedicated signed employee-role issuance is confirmed. Bank manager requires current summary and plan authoring grants; organization manager requires current organization read grant. The permission is read-only, scoped to the exact bank directory or exact organization published plan allowances, and never enables cases, roster, financial evidence, settlement or plan changes. The UI offers an individual grant/revoke action and the employee workspace displays a paged list only after API checks.

Each history row pins employee and manager nominations, provisioning identifiers, subjects, users, and upstream grant timestamps. Changes in any referenced authority, nomination cancellation, or explicit revocation deny subsequent reads. Old manager or employee-role tokens do not become general manager access. The API separately checks role, verified phone, exact scope and assigned role issuance. No production config modifications are included.

Migration 20261227160000 and deploy/scoped-partner-employee-plan-grants.sql are additive; the runtime role can read/insert grants and update revocation fields only. Candidate flags in compose.scoped-partner-employee-plan-read.yaml remain off initially. The candidate does not grant, publish, mutate financial terms or issue transfers.

Security followup: the registry-confirmed Node 22.23.4 Alpine 3.24 index keeps immutable image pinning; the official Alpine 3.24 main index confirms zlib 1.4-r0, now required in the build/runtime stages. New scan and runtime images must be verified before release.
