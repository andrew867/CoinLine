# Producer execution and coverage receipts

Status: full coverage remains planned. The [partial observation tranche](../program/seed-execution-observations.md) records actual console producers and measured row changes. The [artifact source check](../program/seed-artifact-source.md) separately compares the packaged revision and inventory with release inputs. Ordinary bootstrap/reset observations and complete branch/callsite coverage remain open.

## Required behavior

The source inventory detects a changed producer or branch, including writes to an existing entity type. Runtime coverage must separately record which reviewed producer actually ran, why a branch skipped, what changed and which source/input identity applies. A list of possible conditions is not an execution receipt.

Each receipt uses a versioned schema, a run UUID, the seed contract ID, a validated product source identity and the reviewed source-inventory digest. A release build must supply its exact source commit; an absent identity is reported as unverified and cannot pass release intake. No host path, connection string or environment secret belongs in that header.

Every reviewed producer has a stable ID and branch IDs. Actual control-flow points emit exactly one applicable outcome per branch: executed, skipped, repaired or failed. Reasons are controlled enum values. Predicate evidence contains only booleans, bounded counts and approved enums. Never serialize an arbitrary SQL predicate, configuration value, user label, full card identifier or credential.

Executed means the code completed that producer, even if it found no missing data. Repaired means a measured row mutation occurred. Skipped requires the actual predicate and a bounded reason, such as demo disabled, prerequisite absent, existing catalogue preserved or operator-owned variant retained. It must not be inferred from a zero row-count change. Updates such as closing a session require normalized row-hash evidence even when total counts do not change.

Scopes record entity read/write families, before/after counts, stable logical IDs and normalized content digests using the existing graph rules. Credential and session fields remain excluded. Nested scopes attribute a write to the nearest producer and retain the parent relationship; a top-level sample-fleet scope must not claim later card or lab-set writes as its own. A missing reviewed producer or branch is a coverage failure, not an automatic not-applicable result.

## Producer instrumentation

| Producer | Required actual observations |
| --- | --- |
| Interactive provisioner and ordinary bootstrap | Which entrypoint applies, first creation versus explicit credential reconciliation, existing-user preservation and revoked session generation; no password/token values |
| DLOG catalogue | Existing registry predicate, complete inserted membership and unchanged existing rows |
| Craft catalogue | Missing-code membership and preserved existing command metadata |
| Seed-session repair | Matching session predicate and normalized status change, without session payloads |
| Maintenance examples | Demo predicate, inserted membership, existing and deliberately cleared descriptions preserved |
| Sample fleet/history | Demo and existing-customer predicates; complete owned graph when created |
| Rating repair | Plan/version/rule/prefix/time-band/class prerequisites and individual repair outcomes; distinguish fresh fleet construction from a repair call |
| Card catalogue/balance repair | Missing products/types, orphan-balance repairs, existing-account skip, absent terminal/product prerequisite and original lab issuance branch |
| Lab set/assignment | Matching terminal, missing or existing set, existing assignment preservation and actual new assignment |
| Expanded importer | All input digests/overlays; every default, reference, superseded and collision outcome; lifecycle preserved |
| Complete starter extension | Explicit recipe selection, compatible tranches, exact input/derived hashes, separate regional and graphical drafts; no automatic activation |
| Runtime catalogues and fixtures | Complete catalogue membership and fixture-family classification, preserving reference, edge-case, placeholder and test-only distinctions |

The console seed command returns before host listeners and background services start. Its receipt must identify that entrypoint and must not pretend the ordinary API bootstrap path ran. Ordinary API startup keeps its own actual bootstrap/seed receipt if included in the selected product profile. Migration backfills remain distinct from fresh seed producers and require upgrade tests.

## Persistence and preservation

Store the initial receipt with ownership and retain per-run sanitized evidence in protected product storage. Define transactional database ownership and post-commit evidence recovery explicitly. A repeated seed must not replace an earlier run's evidence or create new business rows merely to report execution. Runtime evidence is distinguished from the immutable owned seed graph and from unrelated runtime rows; no undocumented exclusion may make drift disappear.

Exports retain the original owned data, source/input bindings and initial receipt. A restored graph gets a separate import receipt and new runtime mappings while preserving logical IDs, payloads and lifecycle states. Reports distinguish original creation, repeat, import and credential-only reset. Login recovery may change only the declared interactive credential/session fields, with actual old/new authentication checks.

## Acceptance

1. Fresh real PostgreSQL apply accounts for every producer and branch using observed predicates, with no missing coverage IDs or raw secrets.
2. Demo-disabled, existing-customer, complete bundle, partial catalogue and prerequisite-absent cases prove exact skip/repair reasons and preserve unrelated rows.
3. A status-only repair is visible despite unchanged row counts. An existing deliberately cleared description remains cleared.
4. Every one of the 70 bundle inputs and both overlays is covered; all 20 default/reference sets retain their state. A separately versioned corrected operational extension never replaces an earlier frozen reference silently.
5. Reapply preserves identities, data and payloads, emits a new repeat receipt and retains the earlier receipt. Changed owned data fails before repair code can overwrite it.
6. Export/reimport preserves source evidence, complete data and payload hashes, producing a distinct import receipt. An interrupted evidence write can recover from the committed ownership state without repeating a business mutation.
7. Explicit interactive recovery rejects old credentials/sessions, accepts the replacement, and leaves all noncredential rows unchanged.
8. A newly added same-entity producer fails source discovery until its contract, instrumentation and runtime case are deliberately reviewed. Removing an execution event then fails coverage even if the source lock is regenerated.
9. Complete detached Docker startup, repeat, export/reimport and login checks run from released inputs with no sibling checkout, host SDK or manual setup fallback. Native terminal/payment acceptance remains independent.
