# CoinLine alpha release test plan

This is the acceptance checklist corresponding to the [alpha release specification](alpha-release-spec.md). Historical observations are inputs; each case below starts pending until a result is captured on the current release candidate. Do not use a passing fixture or a previously tested configuration to mark an unobserved native path complete.

## 1. Environment and isolation

- Check out the release candidate in an isolated workspace, separate from any active emulator, shared server or deployment.
- Use a newly named Compose project with independent database and payload locations. Before any migration or restore, verify the resolved target and connection identity. Keep the source backup and all earlier acceptance runs unchanged.
- Native acceptance uses a separate fictional terminal identity for each profile, an approved compatible image, fresh normally initialized terminal storage and an isolated NCC route. Test local voice answers and synthetic payment services only, with no external calls or production card data. Keep licensed artifacts and private traces outside the public repository.
- Record exact candidate commit, runtime and dependency versions, container digests, platform, terminal profile and revision, record-set ID/revision and payload SHA-256. Record whether a test ran on a host fixture, native emulator or physical device.
- Preserve exact original bytes for reversible editor tests, the captured native observations and database evidence for retries. Do not alter terminal memory to manufacture success.

## 2. Automation baseline and runtime migration (A0)

| Test ID | Requirements | Procedure and expected evidence |
| --- | --- | --- |
| T00 | RUNTIME-01, RUNTIME-02 | Capture the current green CI baseline, dependency resolution, supported SDK/Node versions and build commands. After migration verify the actual .NET 10 and Node.js 24 versions in local tooling, CI and built images, not only edited config strings. |
| T01 | RUNTIME-01, RUNTIME-03 | Restore pinned tools and dependencies, build all backend projects, tools and tests in Release mode. Check independently built projects not covered by the solution and both OpenAPI export scripts. Inventory remaining retired runtime references; historical release notes may retain date-scoped versions. |
| T02 | RUNTIME-02, RUNTIME-03 | From a clean checkout perform `npm ci`, build, type-check, Vitest and full existing Chromium workflow. Verify reproducibility of committed lockfile and supported engines. |
| T03 | RUNTIME-04 | Run complete backend tests against real isolated PostgreSQL (including golden, protocol, persistence, migration, auth, card-redaction and accounting regressions). Compare expected wire fixtures, table hashes and serialization before/after. Check for unintended model or migration changes; if an intended migration is required, test upgrade and restoration separately. |
| T04 | RUNTIME-01, RUNTIME-02, RUNTIME-04 | Build actual API, worker and web Compose images under the new runtime, start them on independent persistent paths, verify health/readiness, login and an ordinary NCC smoke exchange. Check runtime/dependency advisory review and record intentional follow-ups. |

Backend reference commands, from `backend/`:

```bash
dotnet --info
dotnet tool restore
dotnet restore HostPlatform.sln
dotnet build HostPlatform.sln --configuration Release --no-restore
dotnet test HostPlatform.sln --configuration Release --no-build --logger trx
```

For PostgreSQL-dependent integration tests, supply `COINLINE_POSTGRES_AUTH_TEST_CONNECTION` via the independent test environment and confirm the test database is not shared with the running Manager. Tests requiring separate opt-in native observation are not expected to run in ordinary CI.

Frontend reference commands, from `web/`:

```bash
node --version
npm ci
npm run build
npm run test
npx playwright install --with-deps chromium
```

Run the entire checked-in `.github/workflows/web.yml` browser manifest on the release candidate, preserving existing trace/report artifacts on failure. The deterministic browser fixtures do not require any emulator, ROM, bank account, hardware or external telephone service.

## 3. Candidate freeze and operations (A1, A2)

| Test ID | Requirements | Procedure and expected evidence |
| --- | --- | --- |
| T05 | FREEZE-01 | Confirm the recorded PR dispositions against exact current `main`: #175, #177 and #186 merged, #196 retained as an unqualified reporting draft outside alpha. Review new PRs if any. The resulting candidate has no conflicting duplicate production path or falsely promoted native test. Re-run the clock and bounded request retry regressions in A0; freeze the candidate before calling this case complete. |
| T06 | FREEZE-02, FREEZE-03 | Confirm the independent ShadyBank release and frozen BANK-01 contract. Record the exact CoinLine candidate digest and three separate profile/record manifest IDs. Review the list of supported and experimental combinations; a starter draft never overrides a site's identity or an unrelated terminal's assignment. |
| T07 | OPS-01, OPS-05 | On a new Linux or equivalent Docker host power up documented base Compose instructions with distinct storage. Confirm all services healthy, first named operator login, starter draft import and published table-set workflow. Repeat without demo seeding; no implicit bank, code receiver or external route dependencies. |
| T08 | OPS-02 | Start the production overlay with a fresh database and private generated secrets. Verify admin can list safe accounts; signed-in non-admin cannot access admin operations; anonymous/expired sessions fail as required. Validate non-admin login, logout, browser redirect after 401, no credential forwarding to unrelated URLs, invalid deployment secret refusal, default loopback publication and authenticated API access through the web proxy. |
| T09 | OPS-03 | In an isolated populated instance record counts/IDs and payload hashes; take database plus artifact/payload backup using the documented snapshot boundary. Restore into separately named database and storage. Verify readiness, sign-in, same published/assigned set, matching stored hashes, cashbox/CDR totals and redacted audit/provider rows. The backup is not complete unless both data stores restore successfully. |
| T10 | OPS-04 | Restore a copy of the supported previous release into an independent project, retain verified pre-upgrade backup, migrate to the candidate, compare migration history and all expected business records/hashes. Test independent recovery of the old version from its pre-upgrade backup, including successful login and matching selection. Record durations only from actual timestamps. |
| T11 | OPS-05, NATIVE-07 | Negative/default tests: experimental payment capture and code delivery are not automatically enabled; unauthorized/unsupported updates or unselected records cannot execute; default routing is local, unassigned starter drafts do not initiate downloads. No external connection occurs during CI or default installer checks. |

For backup/restore, use the existing scripts and deployment documentation as the starting point, but verify coverage of both stores: `scripts/backup-postgres.sh`, `scripts/restore-postgres.sh`, their PowerShell equivalents, `docker/README.md`, and the [operations backup guide](../../docs-site/docs/operations/backups-restore.md). A database SQL dump alone does not restore the complete payload/artifact store.

## 4. Native release candidate matrix (A3)

Use the three independent profiles below and the review-approved compatible set for each. Exact required counts come from the current selected profile catalogue and its published manifest, not a fixed count copied from a prior trial. Include per-record receipt types and versions when reporting results.

| Profile | Baseline evidence | Minimum final candidate observations |
| --- | --- | --- |
| Earlier MTR 1.9 Multi-pay standard/two-line | Cold install, free/rated service, all six on-hook text display modes, English/French prompt changes, timer restoration, retained technician report | Cold and warm service; selected exact text/prompt record editor; free/paid/blocked rating controls; genuine local charged call, upload and deduplicated accounting where supported. |
| Later MTR 2.x standard Multi-pay | Twelve-record install observation, warm service, synthetic stripe approval and local connected call | Cold and warm service; selected record change and clear; free/paid/blocked controls and appropriate genuine uploaded record. Card behavior remains opt-in synthetic, not settlement. |
| Later type-40 graphical Multi-pay | Native ACK evidence across all 45 registered types, one complete 43-record transfer, exact graphical artwork/menu, native pricing and quarter collection | Cold and warm service; visual/graphical record edit and display; ordinary and selected schedule, regional policy and metering, native CDR/cashbox and denial/refund controls. |

### Delivery, editor and service tests

| Test ID | Requirements | Expected observations |
| --- | --- | --- |
| T12 | NATIVE-01 | Each profile begins with normal blank terminal storage and ordinary installation. Required published record inventory, exact payload SHA-256, individual MT14, terminal clear and normal transport completion match the original batch. Complete panel/service checks and restart the same naturally saved state independently; observe service and hook transitions. |
| T13 | NATIVE-02 | Queue one reviewed selected table via the console, then normal terminal contact. Verify original batch ID, exactly one selected record transfer/receipt, no unrelated transfer and a completed terminal state. For a separate cold INSTALL with an outstanding partial, verify mandatory full delivery and correct retention or retirement of the pending exact partial. |
| T14 | NATIVE-02 | Interrupt a controlled isolated download, verify failure reason/record identity, no false completion and no acknowledgement for undelivered data. Retry through ordinary native workflow; final expected digests and original/linked retry receipts agree. |
| T15 | NATIVE-03 | No-op save matches known-good hash. A single intended field edit changes only its asserted byte/bit range. Actual selected send, matching MT14 and clear, observable changed display or timing and unaffected companion control. Restart disconnected from Manager and repeat the observed behavior; restore original where applicable and verify both digest and behavior. Record if byte readback is unavailable as a distinct limitation. |

### Rating, coin and accounting tests

These tests use the [reference rating profile](alpha-release-spec.md#alpha-reference-rating-profile). Use fictional local destinations; avoid external call routing even for N11 cases. Repeat on each profile to which the feature applies; do not transfer a later layout to an earlier profile.

| Test ID | Requirements | Expected observations |
| --- | --- | --- |
| T16 | NATIVE-04 | Ordinary ten-digit 709 whole-call, 1+709, another active Canadian area, active US area, 411 and 711. Verify exact first/following terms and observed payment prompt; for each permitted paid control no voice outpulse before payment. Distinguish internal vs host-rated calls and host response terms as appropriate. |
| T17 | NATIVE-04, NATIVE-05 | Complete ordinary local 25-cent paid call using the physical coin model and deterministic local answer. Observe continued service beyond two emulated minutes without an additional local charge, then ordinary hangup, collected amount and actual CDR. Separate measured calls cross at least one subsequent-minute boundary and demonstrate the configured increment or prompt. No extrapolation from an initial quote. |
| T18 | NATIVE-04 | Toll-free and free N11/service aliases permitted with zero payment and controlled local outpulse; verify no unintended host charge. Unsupported/inactive area, seven-digit and ten-digit nonlocal destinations blocked without premature payment request or collection. Specifically retest the graphical 711/811 cases, using local-only endpoints, and compare exact classification/amount outcomes. Record any unsupported profile exclusion explicitly. |
| T19 | NATIVE-05 | With known calibrated coin slots: verify nickel/dime/quarter credit, independent escrow/refund and collection. Disable the complete relevant same-denomination acceptance policy, confirm no unwanted credit immediately and after ordinary restart; preserve other enabled denomination. Restore exact reference and observe original behavior. Do not confuse a stored record hash with active validator policy. |
| T20 | NATIVE-06 | Generate one normal paid and one abandoned/zero-charge call in a supported profile. Use genuine normal upload; verify correct MT53 identity, amount/duration/payment data, acknowledgement and no duplicate after retries or reconnect. Confirm the terminal no longer reports pending records for the acknowledged upload. |
| T21 | NATIVE-05, NATIVE-06 | Record a known empty or actual previously reported box baseline, perform one actual collected quarter, ordinary collection and replacement. Verify physical-model accounting and reported MT38/MT51 are separate, no negative or invented value, replacement correct and replay count unchanged. A missing status must remain unknown. |
| T22 | NATIVE-06 | Generate a genuine normal status/alarm and routine or maintenance contact; verify operator-visible decoded event, original code and phone, receipt and clear. If a known lab technician is used, verify attribution without exposing the reported identifier. No inference that an alarm was fixed solely from adjacent activity. |
| T23 | NATIVE-07 | Confirm unqualified payment capture/update features are not enabled by default. On a separately configured synthetic authorization bench verify accepted/declined response, separate reservation/void and redacted history. For a release-candidate change affecting the previously qualified graphical update path, repeat the approved compatible native update acceptance using its existing harness; otherwise record prior evidence, exact unchanged-path checks and the current candidate scope. Native positive bank settlement and additional version-pair approval remain later gates. |

## 5. Release packaging and final review (A4)

| Test ID | Requirements | Expected evidence |
| --- | --- | --- |
| T24 | RELEASE-01 | Review current README, setup, canonical release notes, profile-specific compatibility, limitations and recovery instructions against actual T00 through T23 outcomes. Remove outdated present-tense claims while retaining historical proof as dated evidence. |
| T25 | RELEASE-02 | Regenerate and review committed OpenAPI JSON/YAML, observe running health/ready and authentication behavior, confirm configuration and migration docs match the actual package. |
| T26 | RELEASE-03 | Build versioned package from clean checkout. Verify checksum manifest and artifact inventory; ensure no real identities, protected keys/secrets, raw private captures, closed terminal artifacts or machine paths. Reviewed public synthetic fixtures remain explicitly labeled. Install the actual package in an independent environment. |
| T27 | RELEASE-04, RELEASE-05 | Final candidate backend, web, docs and public-language CI succeeded; release smoke tests and native profile results reviewed. Every required row is verified, scope-excluded with explicit rationale, or release-blocking. Public release checklist completed and release owner approves prerelease publication. |

Documentation validation:

```bash
cd docs-site
mkdocs build --strict
```

Run `tools/test-public-docs-sanitize.sh` and the existing public-language workflow. Maintainer-specific policy configuration remains external to the repository. Do not print sensitive matcher rules or raw traces in public test evidence.

## 6. Acceptance ledger template

Keep the latest release candidate ledger under the chosen private evidence location and publish only a redacted summary. Repeat one entry per case and profile. Do not use a single aggregate "passed" label for unrelated stages.

| Case ID | Candidate commit/digest | Profile/context | Expected result | Actually observed | Evidence reference | Result | Remaining gate |
| --- | --- | --- | --- | --- | --- | --- | --- |
| T12 | To record | Native earlier | Manifest receipts, clear, cold and warm service | Not yet run on release candidate | Pending | Untested | Run isolated native workflow |

Native table-specific entries additionally record the exact version/digest, no-op save, changed bytes, actual application receipt, terminal completion, observed effect, independent restart and physical qualification separately. Test results that are unavailable or intentionally skipped remain visible. A failure log for an earlier attempt stays part of the record even if an independent retry passes.

Final release decision: all in-scope blockers have affirmative evidence and no unresolved known critical data, payment, authorization, routing or availability regression. A failed optional case cannot be promoted by changing its assertion; exclude the specific unsupported behavior transparently or defer the release if it violates the supported scope.
