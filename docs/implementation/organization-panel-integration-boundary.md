# Organization panel integration boundary

Personnel listing and dashboard figures use fixtures. They do not represent real eligibilities, referrals or API synchronization. Do not collect real personal data, tokens, or upload rosters in the preview.

Before enabling production actions:
- Authenticate and bind the organization and authorized operator from the server session; scope every read/write to that tenant and exercise tenant isolation tests.
- Agree the partner contract: targeted eligibility query or plan-specific single-person referral, eligibility response semantics, and environment credentials. Never ingest a general beneficiary roster for this path.
- Require explicit operator permissions and record status changes plus minimal audit references without exposing full IDs or secrets to logs.
- Enable real writes only after a sandbox round trip. Separate no match/ineligible, pending and service unavailable, and require explicit consent/authority before sharing identity details.

For a lighter dashboard: keep the introduction entry point, eligibility/status requiring action, and a short recent activity list. Move the sample breakdown by employment source, repeated personnel totals and plans/payment tables to their dedicated screens. Keep the approved policy and audit/access boundaries, and show counts only when sourced.
