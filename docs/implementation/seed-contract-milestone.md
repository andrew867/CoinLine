# Versioned backend seed milestone

Status: verified implementation in PR [#226](https://github.com/andrew867/CoinLine/pull/226). Candidate `77cf4d7e61ab9faf8bdcf45a6bfb1f2daf1dcee9` passed all eight [focused PostgreSQL tests and detached Compose acceptance](https://github.com/andrew867/CoinLine/actions/runs/46391946183). The [full backend run](https://github.com/andrew867/CoinLine/actions/runs/46391946286) passed: 1,379 passed, 40 skipped, zero failed. The skipped cases require separately supplied native bench, private fixture, real-bank or other opt-in inputs; they are not counted as verified here. No alpha release is authorized by this milestone.

| ID | Acceptance | Status |
| --- | --- | --- |
| SEED-01 | Inventory every startup producer and conditional branch; preserve its existing records and behavior | Inventory below; default, repeat, disabled-demo, expanded, repair and existing-customer skip cases verified |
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

The seed apply command uses the ordinary baseline-history guard. A connection-scoped advisory lock covers that guard and migrations before the existing import transaction and transaction-scoped lock. Migrations retain their own transaction handling. Foreign migration histories refuse before schema changes. Imported `DateTime` values must use canonical UTC strings ending in `Z`, including on repeat apply; explicit offsets such as `+00:00`, missing zones and malformed values refuse with the entity and field name before mutating import SQL. Input JSON and its digest are preserved rather than normalized.

Only the seed apply context sets a maximum batch size of 100 modification commands. Imports retain one transaction and the two dependency-ordered saves needed for the published-rate reference. Ordinary API contexts keep their existing provider settings. Binary export checks the length and SHA-256 of every existing digest-named payload before reuse. New payloads are flushed in private temporary files and published by a same-directory rename without overwriting an existing file. A failed publication preserves existing data and removes only its own temporary file.

These corrections are under qualification in [PR #246](https://github.com/andrew867/CoinLine/pull/246); the earlier milestone results above retain their original source scope.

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

Repeat export is also covered in the current PR's PostgreSQL and detached checks: an identical existing package returns successfully without rewriting files, while changed data or corrupted payloads are refused. Use the [current PR checks](https://github.com/andrew867/CoinLine/pull/226/checks) for this follow-up beyond the recorded initial candidate.

## Reproduction and retained results

The focused workflow runs `dotnet test backend/tests/HostPlatform.Tests.Integration/HostPlatform.Tests.Integration.csproj -c Release --filter FullyQualifiedName~SeedContractTests` against an independent PostgreSQL 16 service. The full backend workflow restores tools, builds `HostPlatform.sln` and runs every included test project with the PostgreSQL integration connection configured.

The detached workflow uses `docker compose -f docker/compose.seed-contract.yml up -d --build`, then the actual HTTP verifier. It repeats apply, exports, restores into a second empty database with an independent signing key, signs in, resets the original declared login twice with the same request ID, rejects its earlier password and JWT and verifies the new login. Linux receipt permissions are checked directly. Every stage reports 209 owned rows, eight payloads and zero drift. Only the independent CI containers are stopped; no shared deployment or emulator is used.

The full run comprises 18 golden passes, 108 protocol passes with one skip, five SIP/modem component passes, 767 unit passes with two skips, and 481 integration passes with 37 opt-in skips. These are automated backend and service results. The native positive-payment gate, supported-runtime migration, deployment recovery and remaining release-profile acceptance remain separate work.
