# Package 2 — External confirmation identity hardening regression

Exact parent SHA `ec3163d3d600b88f192d613226a27a128dc612ac`
passed the five required workflows. This is a targeted addition
to the existing PostgreSQL settlement integration suite.

A provider response with **Confirmed** status and the correct rial
amount but **no external reference** must be treated as Unknown;
no bank settlement journal may be posted and the tenant adapter must
not be called. A later exact response with a valid external reference
may reconcile the same stable bank idempotency key and settle the
contract. A replay after completion must not invoke adapters or
duplicate financial-completion audit.

The test only changes recording adapters in the test fixture,
never provider configuration or production banking behavior. It
extends package 2; browser/device/provider-live acceptance remains
separate and cannot be inferred from this PostgreSQL test.
