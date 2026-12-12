# Verified Khodnevis financing claim

The PDF review is local and is not evidence verification. It must not create a financing claim, and the financing API does not accept a code from the applicant. The production evidence adapter is still unavailable; the development mock and generic evidence providers do not participate.

A future authoritative adapter must identify itself and its confirmed response with the reserved `khodnevis` provider identity. It must pass an independently verified, application-bound code in `VerifiedKhodnevisTrackingCode`. Its separate `ExternalReference` remains an opaque provider reference; do not copy the tracking code or personal IDs into it.

PostgreSQL atomically binds the normalized code digest to one application in the transaction that prepares the verified lease snapshot. The same application can replay; a different application gets the existing generic conflict and no information about the original application. The same application cannot change codes after the claim. A temporary failure after that transaction does not release the claim; the original app can retry. No automatic release on cancellation, rejection or expiration is introduced.

Migration adds an empty registry: earlier generic verification records do not have a dedicated authoritative tracking code and must not be inferred or backfilled. If official claims are discovered in an installation before enabling an adapter, review authoritative backfill and any collisions explicitly before rollout. Rolling back the registry destroys claim history and requires a separate data/reconciliation decision.
