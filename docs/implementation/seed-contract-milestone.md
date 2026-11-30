# Versioned backend seed milestone

Status: draft PR [#226](https://github.com/andrew867/CoinLine/pull/226). The implementation at `3f1c05c` passed [focused PostgreSQL and detached Compose acceptance](https://github.com/andrew867/CoinLine/actions/runs/46390939529). The full backend run and an additional startup-repair regression remain pending. No alpha release is authorized by this milestone.

| ID | Acceptance | Status |
| --- | --- | --- |
| SEED-01 | Inventory every startup producer and conditional branch; preserve its existing records and behavior | Inventory below; default, repeat, disabled-demo and expanded branches verified; additional repair regression pending |
| SEED-02 | Versioned apply, export and report commands with stable logical identities and runtime mappings | Verified, including reimport with new runtime GUIDs |
| SEED-03 | Preserve complete owned seed graph and exact table payload bytes, with checked lengths and SHA-256 | Verified, including every expanded-bundle payload digest and corrupted-file refusal |
| SEED-04 | Repeat does not overwrite operator changes, identities, rates, cards, balances, history or assignments; report drift | Verified drift/refusal and unrelated-row isolation |
| SEED-05 | Bind the exact ShadyBank v0.1.0-alpha.1 source/merchant contract; report qualification honestly | Verified metadata binding; no new native payment claim |
| SEED-06 | Only declared interactive operator login may be reset, explicitly and idempotently; revoke old session, protect receipt | Verified in PostgreSQL and detached HTTP controls |
| SEED-07 | Public reports omit credentials, full card identifiers, raw records and connection details | Verified sentinel checks; private exports and receipts remain protected |
| SEED-08 | Actual empty-volume detached Compose startup, login, repeat, export/reimport and old/new credential/session controls | Verified, 209 owned rows and 8 payloads at all four HTTP stages, zero drift |

The implementation preserves `SeedData`, `MaintenanceExampleCatalogue`, `DemoConfigurationSeed` and `OperatorAccountBootstrap`. The ownership boundary is established only on an empty independent database. Runtime data created later is not silently adopted as seed data. Optional native payload bundles remain optional; existing short historical transport fixtures are retained with their qualification limits and do not become complete INSTALL configurations.

CoinLine's supported runtime migration remains A0. Candidate freeze follows A1 after independent contracts stabilize. A2 through A4 and native positive payment settlement remain independently gated; this seed milestone does not close them.

## Startup producer and branch inventory

| Producer | Reachable conditions and effect | Coverage |
| --- | --- | --- |
| Operator bootstrap | Development plus demo creates its development user once; explicit production bootstrap creates the named administrator only when needed; retired credential requires replacement and session revocation | Existing `OperatorSecurityTests`; detached contract uses its declared named operator |
| Protocol catalogue | Empty DLOG registry imports the full registry; a nonempty registry is preserved | First apply, repeat and disabled-demo cases |
| Craft catalogue | Each missing opcode is inserted; existing code metadata is preserved | First apply and repeat |
| Seed session compatibility | Only the legacy active seed session is closed; ordinary sessions are not adopted | Startup-repair regression |
| Maintenance descriptions | Demo-enabled startup adds only missing examples; existing or deliberately cleared descriptions remain | Existing catalogue tests plus startup-repair regression |
| Sample fleet/history | Only demo-enabled startup with no customer rows creates the sample fleet, historical events, published fixture sets, rate plan and sample update job; existing customers skip this path | Complete graph and existing-customer repair controls |
| Rating repair | Existing plan may receive missing version/rules, destination tariffs/time band or missing class catalogue; no plan means no repair | Startup-repair regression and disabled-demo path |
| Card catalogue and balance repair | Missing six product codes and three application-type codes are added; missing balance rows copy existing balances; existing accounts skip lab issuance; no terminal skips account creation | Complete graph, disabled demo and startup-repair controls |
| Lab assignment | No known sample terminal means no action; missing lab set creates the original fixtures; an existing assignment is preserved; otherwise the existing set is assigned | Complete graph, repeat and startup-repair controls |
| Optional demo bundle | Demo off or no directory skips import; initial and expanded manifests validate fully; exact superseded drafts are retained as references, edited/published drafts stay intact and name collisions use the existing import rules | Existing `DemoConfigurationSeedTests`; contract expanded export preserves every validated source digest |

The ownership capture rejects an unreviewed nonempty entity type. Runtime additions appear only as unrelated-row counts. The default eight short payloads are the original host fixtures, with their existing qualification limits; they are not a complete terminal INSTALL dataset. Optional native bundles use their existing profile validation and remain operator-authored configuration drafts.
