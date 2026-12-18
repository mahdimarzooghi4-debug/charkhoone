# Settings operational audit

The seven tab links already existed. General settings did not read an operational source; all save/access controls were disabled. Six specialty tabs presented hard-coded design data and editor routes, including placeholder fallback records. None of their save/publish/test controls was connected.

This slice preserves the preview, RTL tabs, shared styles and general page. Live mode now:
- Readiness refresh: API response, host environment, PostgreSQL and RabbitMQ readiness (disabled is not healthy); no provider data, maintenance inference or credential disclosure.
- Calculator test: actual domain FullDepositCalculator, nonnegative whole rial only, no financial mutations. Rule management/version publishing not implemented.
- Financial products: authoritative paged read of bank plan versions, not a financial approval or publishing workflow. No inferred bank association or interest terms exposed.
- Other specialty tabs and all old editor/detail routes explicitly unavailable in live mode; samples are preview-only. Support fields, maintenance, access restrictions, website CMS, SMS test/template control, provider connector controls and membership writes require their own persistent models/enforcement and reviewed provider workflows. Do not treat disabled controls as passing functional tests.
- New endpoints inherit exact pilot subject + platform admin and sensitive rate limits. No external SMS, payment, service switch or production mutation performed. No new migration.
- Tests: unauthorized/pilot-only, readiness result, real calculation including flooring and rejected invalid amounts, persisted plan list, no transactions/audits, no POST; web regression of navigation/actions and preview boundaries.
