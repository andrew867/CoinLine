# Observed seed producers

The console seed command records actual producer calls and measured normalized row changes. Each successful apply, repeat or graph import commits a new `seed-execution` audit receipt in the same transaction as its work. Receipts contain a run UUID, console entrypoint, assembly source commit when available, embedded reviewed source-inventory digest, producer IDs, Boolean predicate observations and logical row identities with before/after hashes. They contain no raw field values, credentials, connection strings or payload bytes.

The initial scopes cover DLOG and Craft catalogues, seed-session closure, maintenance examples, sample fleet/history, rating repair, card catalogue/balance repair, lab install set/assignment, the optional expanded importer, interactive provisioning and graph import. Conditions observed inside the methods distinguish existing data, absent prerequisites and missing rows. A status-only session repair is visible through a changed fingerprint even when its row count is unchanged. An unchanged producer is reported as `executed-unchanged`, which does not imply it was skipped.

## Preservation and recovery

Execution receipts are operational metadata, separate from the owned business graph. The graph explicitly excludes only its ownership marker and these versioned receipts from business identity/fingerprint accounting. Reports still enumerate the receipts. Exports retain them under a separate checked digest; a restored graph keeps the original receipts and adds its own import receipt. Repeated seed execution preserves earlier receipts and business mappings, and adds a distinct repeat observation.

Console commands recover missing private execution files from committed database receipts before writing the aggregate report. Files live under the protected receipt directory in `executions/<run-uuid>.json`. An existing different file is refused rather than overwritten. This allows a console retry after a post-commit file-write interruption to retain the original execution evidence. No new account, balance or transaction is created to record a receipt.

## Coverage remains partial

`coverageStatus` is deliberately `partial-producer-observations`. `unobservedProducers` lists declared producers that were not called in that run; it does not mean their predicates were evaluated or that an omitted entrypoint ran. The console command returns before ordinary API bootstrap and listeners. It does not claim to have run `OperatorAccountBootstrap`.

These observations do not yet close DISC-04. Full source-symbol/branch-to-contract linkage, guarded calls not reached, importer collision/reference outcomes, runtime catalogue and fixture classification, ordinary bootstrap and explicit credential-reset observations, branch coverage enforcement and the complete recipe matrix remain required. A regenerated source lock cannot substitute for those cases. Native terminal and payment behavior remain separate gates.

## Verification

Run `dotnet test backend/tests/HostPlatform.Tests.Integration/HostPlatform.Tests.Integration.csproj -c Release --filter FullyQualifiedName~SeedExecutionEvidenceTests` with an isolated PostgreSQL connection in `COINLINE_POSTGRES_AUTH_TEST_CONNECTION`. The cases exercise fresh/repeat data, a same-count session status repair, orphan balance restoration, deliberately cleared descriptions, demo-disabled prerequisites and export/import receipt retention. Without PostgreSQL the four database cases explicitly skip; that result is not acceptance. The existing detached Docker workflows cover the actual console path and HTTP login.

Candidate `210ea0fd` passed the [PostgreSQL and detached acceptance workflow](https://github.com/andrew867/CoinLine/actions/runs/46439391170): all 13 seed/evidence cases without skips, including all four new database cases, plus actual console login/repeat/export/reimport and credential-only recovery with 209 owned rows, eight payloads and zero drift. The detached missing-file control retained an original receipt under a distinct name, invoked the actual report command without dependency restarts, and verified byte-identical recovery. The [complete-bundle workflow](https://github.com/andrew867/CoinLine/actions/runs/46439391181) also passed both PostgreSQL cases and detached acceptance with 477 owned rows, 111 payloads and zero drift. These results qualify the observed-producer tranche, while the full coverage requirements above remain open.
