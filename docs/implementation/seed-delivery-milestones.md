# Backend seed delivery acceptance

This ledger extends the [versioned seed contract milestone](seed-contract-milestone.md). It is not an alpha release declaration. Work proceeds in focused changes; native payment acceptance remains coordinated with the independent terminal owner.

| ID | Required acceptance | State and evidence |
| --- | --- | --- |
| DISC-01 | Detect a new producer or branch even when it writes an already reviewed entity type | Nine focused tests passed locally and in hosted CI |
| DISC-02 | Inventory registration, configuration and disabled branches; reject source drift without exposing literals | Regression cases and committed 462-file inventory passed locally and in hosted CI |
| DISC-03 | Demonstrate rejection against the actual seed source, restore original bytes and reverify | Actual CLI rejected the added conditional Customer write, identified EnsureSeedAsync, restored exact bytes and verified clean locally and in hosted CI |
| DISC-04 | Link the reviewed producer inventory to source revision, predicates, entity operations, stable membership, inputs and runtime execution/skip evidence | Partial producer observation tranche verified with real PG/detached acceptance. Full branch/entrypoint coverage remains open |
| RECIPE-01 | Product-supported noninteractive complete graphical, regional, GPM103 and runtime catalogue recipe | Noninteractive import tranche passed actual packaged PG/Docker workflow; qualified operational activation and remaining catalogues stay separate |
| RECIPE-02 | Preserve every source record, relationship, lifecycle state and payload; stable logical/runtime mapping and repeat apply | Full recipe source/reference preservation, versioned identities, stable repeat and exact export/reimport passed in hosted PostgreSQL |
| RECIPE-03 | Real empty-volume detached login, complete recipe apply, repeat, export and reimport | Actual packaged Docker recipe passed, including API restart/prior session and login-only recovery, with553 owned rows/131 payloads/zero drift |
| BUNDLE-01 | Immutable complete bundle, checked manifest/digests and operator delivery mechanism | Pinned archive committed; real PostgreSQL and detached Docker delivery passed. Alpha/tag promotion remains pending |
| BUNDLE-02 | Public-safe metadata without dropping operational payloads or reference variants | All 166 original files inventoried; 161 byte-identical, five descriptive metadata revisions recorded, all operational bytes retained |
| CATALOGUE-03 | Exhaustive fixture-family classification and runtime catalogue coverage | Record/application fingerprints implemented in recipe source, unverified; fixture-family coverage remains pending |
| PAY-01 | Genuine positive payment selection, authorization, debit and later reconciliation | Pending native acceptance with terminal owner; no claim from this milestone |

The complete input has 70 manifest records, two numbering overlays and 20 default/reference draft sets. The original graph's 209 owned rows and eight short payloads do not represent that complete recipe. Demo must require the complete bundle rather than falling back to a smaller dataset or manual setup.

The [execution observation tranche](../program/seed-execution-observations.md) records actual console producer calls, Boolean predicates and normalized row changes, with transactional per-run receipts and checked export/import retention. Candidate `210ea0fd` passed all 13 seed/evidence cases in the hosted PostgreSQL workflow and both original/complete-input detached console workflows. The missing-private-file recovery control passed through the actual report command with byte-identical restoration. Local compilation and the no-scope refusal case pass; the four database cases explicitly skip locally without PostgreSQL. Full DISC-04 coverage remains open.

Combined candidate `dc2d3631` passed 18 seed/evidence cases, all seven hosted checks and the actual packaged complete-recipe workflow, including explicit graph version 2 observations, unowned runtime preservation and553 owned rows/131 payloads/zero drift. The parent heads were preserved and the dependency order is #226, #227, #228, #230, #229. This closes the current import/observation integration tranche. It does not close the remaining branch/entrypoint, importer-outcome, fixture classification, qualified operational assignment, browser-editor or native payment gates.

Supported runtime migration remains A0. Freeze sequencing, recovery and the remaining release-profile checks remain independently gated. No shared deployment, terminal assignment or emulator execution is authorized by this ledger.

## Complete bundle delivery reproduction

The [bundled input guide](../program/bundled-demo-data.md) gives the Docker-only commands, immutable archive and inventory digests. The [complete-bundle workflow](https://github.com/andrew867/CoinLine/actions/runs/46434026532) passed at `6ba77a3b`: six delivery cases, native import and real PostgreSQL acceptance, plus detached login, repeat, export/reimport and login-only recovery. The independent service reported 477 owned rows, 111 payloads and zero drift at initial, restored and recovered verification. These results close delivery implementation and preservation checks, without closing the complete graphical/regional/GPM103 recipe, producer execution linkage, native payment or alpha release requirements.

## Discovery reproduction

Run the nine focused cases with `dotnet test backend/tools/HostPlatform.Tools.SeedDiscovery.Tests -c Release`. Verify the committed lock using `dotnet run --project backend/tools/HostPlatform.Tools.SeedDiscovery -c Release -- verify . fixtures/seed-discovery/v1.lock.json`. Run the actual-source negative and restoration control with `python scripts/verify-seed-discovery.py`.

All nine focused tests and the final CLI control passed locally with the current compact inventory. The negative control reported only the changed seed source and its fully qualified EnsureSeedAsync method, restored the exact source bytes and verified clean. It did not execute an application, migration or database seed. Windows commands used the required MINGW64 environment.

Candidate `188adc7b` passed the [hosted discovery workflow](https://github.com/andrew867/CoinLine/actions/runs/46425265493), including all nine tests, clean inventory and actual-source negative/restoration control. The inherited [PostgreSQL and detached Compose acceptance](https://github.com/andrew867/CoinLine/actions/runs/46425265175) also passed both jobs. These are source and backend service results, not terminal or complete recipe acceptance. PR [#227](https://github.com/andrew867/CoinLine/pull/227) depends on #226.
