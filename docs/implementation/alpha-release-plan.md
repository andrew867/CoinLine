# CoinLine alpha release development plan

**Planning baseline:** 2026-11-29, merged `main` at `e658f286d1b58a3ff9ea8f14aa4643a1174bec92`.

**Most recent PR review:** 2026-11-29, `main` at `f2abf6c584179aa2ac26c1d0e220ada38a89b0e0`. The residual non-draft implementation PRs have been merged; the native MT37 reporting draft remains intentionally open. This does not change the historical native acceptance baseline.

**Target:** `v0.2.0-alpha.1`, proposed public, emulator-first release for hobbyists, laboratories and integration developers. The release must be installable and usable without relying on the maintainer's running deployment or private files. It is not a certification of every terminal, payment system or telephone network.

**Priority decision:** move to .NET 10 LTS and Node.js 24 LTS before adding further features. This is the first engineering tranche and a release blocker.

**Integration sequencing:** ShadyBank established its independent bank-service contract in [v0.1.0-alpha.1](https://github.com/andrew867/shadybank/releases/tag/v0.1.0-alpha.1), satisfying the bank-side BANK-01 gate within its stated scope. CoinLine is not feature-frozen now; necessary integration changes continue until the bank and other independent contracts are stable. The later A1 freeze is a release-candidate scope freeze, not a prohibition on integration work before that gate. Physical card acceptance and native positive settlement remain separate B1 requirements.

This plan supersedes the ordering in the historical [remaining work sequence](remaining-work-sequence.md). The [parity verification matrix](../program/parity-verification-matrix.md) remains the source of individual configuration and terminal evidence. Use the following accompanying documents for execution:

- [Alpha release specification](alpha-release-spec.md): numbered requirements, release scope and decision rules.
- [Alpha release test plan](alpha-release-test-plan.md): traceability, fixtures, exact acceptance observations and evidence recording.
- [Post-alpha development plan](post-alpha-development-plan.md): prioritized, bounded feature and qualification work following the release.
- [Public release checklist](../../docs-site/docs/release/public-release-checklist.md): publication, operations and documentation gates.

## 1. Starting position

This is an evidence inventory at the planning baseline, not a fresh end-to-end run of the entire release candidate. The current merged tree passed all four main-branch CI workflows after stack #223. The separate native observations below were made during earlier isolated acceptance trials.

| Area | Established at baseline | Remaining release consideration |
| --- | --- | --- |
| Fleet and configuration | Named operators, customer/site/group management, profile-aware editor catalogue, versioned draft/publish/assign workflow, selected and full download scheduling, failure detail, portable settings and rate-plan packages | Repeat a release-candidate browser-to-terminal workflow and use a clean install to exercise the starter configuration and permissions. |
| Terminal delivery | Earlier standard Multi-pay, later standard Multi-pay and graphical Multi-pay installation/service observations. Graphical catalogue has native acknowledgement evidence for all 45 registered record types across transfers, including a 43-record complete transfer. | Three fresh profile-specific acceptance runs, including selected record isolation, terminal clear and ordinary restart. |
| Text and graphical display | All six earlier on-hook text modes, a non-ASCII cell edit, retained English/French prompt changes, graphical bitmap rotation and mixed-menu navigation observed. | Representative native edit and retention on the release candidate; other display modes, languages and timing remain separately qualified. |
| Calling and rating | Earlier whole-call and minute-based prices, later local quarter call, national initial prices and international destination/default/reject/host fallback observed. | Resolve or clearly exclude 711/811 discrepancies, premature seven-digit payment prompt and later subsequent-period behavior; no undercharging of ordinary allowed paid routes. |
| Field operations | Native maintenance report attribution, alarms/status, genuine call records and cashbox collection/replacement; routine schedule, full CDR logging and selected restriction behavior observed. | Verify release-candidate upload deduplication and totals, retained coin acceptance, and preserve the difference between reported and unknown status. |
| Payments | Synthetic native magnetic authorization and local connected call; independent bank reservation, void and capture contract tested. | Native positive charged-card CDR and posted matching bank receipt not established. Do not enable capture by default or present card settlement as complete. |
| Remote updates | One complete graphical source/target pair NLA1X08 to NLA1X09, with actual transfer, bounded recovery, target version report, 21 target acknowledgements and persistent restarted service. | Supported-pair allowlist and explicit opt-in. Other pairs, rollback and physical operation remain unqualified. |
| Services and reporting | Graphical service/menu and local Audio-Gram service components; routine communications and carrier reports received in separate observations. | Changed MT37 policy, MT153 collection, full Audio-Gram terminal workflow, more native ADSI cases and physical modem services are post-alpha unless explicitly added to the supported release scope. |

## 2. Release sequence

Estimates are engineering effort for one focused contributor using an available isolated emulator bench, not elapsed wall time or commitments. Test execution and bug discovery may extend them. The baseline estimate is 5 to 9 working days, excluding the separate post-alpha programme and hardware availability.

| Tranche | Priority | Deliverable | Dependency | Estimate | Status |
| --- | --- | --- | --- | --- | --- |
| A0 | P0, first | Supported .NET and Node.js runtimes, dependency alignment, unchanged protocol/data behavior | None | 1 to 2 days | Planned |
| A1 | P0 | PR dispositions recorded; freeze release candidate scope and fixtures | A0; ShadyBank BANK-01 contract freeze; review completed independently | 0.5 to 1 day | Partially complete: PR cleanup done, candidate freeze pending |
| A2 | P0 | Clean Docker Compose installation, production-overlay security, database and payload backup/restore, previous-version upgrade rehearsal | A0, A1 | 1 to 2 days | Planned |
| A3 | P0 | Three-profile native release acceptance, rated/free controls, coin and accounting reliability | A0, A1, A2 | 2 to 3 days | Planned |
| A4 | P0 | Accurate public docs, reproducible release package, acceptance review, release candidate tag | A0 through A3 | 0.5 to 1 day | Planned |
| **Total** | | | | **5 to 9 days** | |

The release is blocked by an unmet P0 requirement. Work beyond scope must not delay A4 merely because a parity item is unfinished. If a known behavior is incorrect on a profile, it must either be fixed and tested or excluded from that profile's advertised alpha support and default configuration. Exclusion is not a substitute for fixing a regression in a supported workflow.

### A0: supported runtimes first

Upgrade the .NET solution, API and worker containers, repository tools, OpenAPI export scripts and CI to .NET 10 LTS. Upgrade the frontend toolchain and build container to Node.js 24 LTS. Align dependency versions and lockfiles, preserving the PostgreSQL data model, existing public API semantics and exact wire records. Use current supported patch versions at implementation time, not the versions of a historical screenshot. See requirements RUNTIME-01 through RUNTIME-04 in the [specification](alpha-release-spec.md#runtime-foundation-a0).

Microsoft lists .NET 9 as out of support since November 10, 2026, and .NET 10 as an LTS release. Node.js lists version 20 as end-of-life and version 24 as supported LTS. Official references: [Microsoft .NET support policy](https://dotnet.microsoft.com/en-us/platform/support/policy), [Node.js release lifecycle](https://nodejs.org/en/about/previous-releases). Do not publish the next public alpha on the retired runtime stack.

### A1: PR disposition and freeze

The residual implementation PR review is complete at the latest review baseline. Recheck live PR state before the candidate freeze; the following dispositions preserve the reason and evidence for each decision rather than scheduling already merged work again.

| PR | Disposition | Remaining acceptance |
| --- | --- | --- |
| [#175](https://github.com/andrew867/CoinLine/pull/175) | Merged: standalone bounded diagnostic endpoint. | Retain as a diagnostic tool, separate from approved production delivery. Include applicable tool tests in A0. |
| [#177](https://github.com/andrew867/CoinLine/pull/177) | Merged after reconciliation: the already-qualified Manager path remains in place. The useful unanswered-request retry regression was ported; the alternate listener and unrelated automatic account-reset changes were not merged. Focused 18 tests and full backend, docs and language checks passed. | Re-run existing coverage under A0. No additional native update pair is claimed by this PR. |
| [#186](https://github.com/andrew867/CoinLine/pull/186) | Merged: configured UTC clock provider and original-offer retry regression. | Re-run clock and ordinary dialogue tests on the supported runtime. |
| [#196](https://github.com/andrew867/CoinLine/pull/196) | Conflict-free draft on `main`; full automated checks green, original native positive-report assertions preserved. | Genuine MT37 report under the edited collection policy remains unobserved. Defer to B3; do not block the scoped alpha or promote the negative native attempts to a pass. |

The active release documentation PR is [#224](https://github.com/andrew867/CoinLine/pull/224). After its review/merge, A0 and the independent ShadyBank BANK-01 contract freeze, freeze the supported profile list, starter configuration manifests, candidate digests and test run identifiers before A3. After the freeze, only release fixes, documentation and evidence changes enter the release candidate. A1 stays open until that freeze is recorded; a green PR is not candidate acceptance.

### A2: repeatable operations

Rehearse development and secured deployment from clean, isolated Compose projects. Test a backup and restore of PostgreSQL plus payload files, including table set digests and stored artifact metadata. Perform an upgrade of a copied supported database using the documented migration history; never reset an existing data volume. Verify the actual reverse-proxied web login, operator permissions, session expiry and service readiness.

The shared lab instance stays untouched during acceptance. A later separately authorized deployment uses the verified backup and rollback runbook.

### A3: qualify the release as a system

Coordinate the terminal bench with the emulator maintainer. Reuse the existing opt-in native acceptance tools and profile records. Test actual running Manager and emulator connections, not reconstructed acknowledgements. Exercise cold and warm operation, selected changes and accounting across the primary three profiles. Resolve the rate and coin regressions required by the release scope. A positive display result is not a paid or collected call unless the terminal's actual behavior and accounting support that conclusion.

The full [test plan](alpha-release-test-plan.md#native-release-candidate-matrix-a3) identifies the observations required for each profile and workflow.

### A4: publish only the verified result

Update the README, canonical changelog, compatibility table, known limitations, security and installation documentation against one release candidate. Regenerate public API artifacts and confirm the package can be built and installed from a clean checkout without private files. Create versioned artifacts and checksums, then publish a prerelease only after the final review is complete. An alpha is not an unrestricted field or payment certification.

## 3. Execution and reporting rules

1. Use focused branches and commits. Each PR names the requirement IDs, actual tests, skipped tests and evidence limitations.
2. Every requirement has a spec, test case and acceptance artifact. Record results as **verified**, **partially verified**, **failed**, **blocked**, **untested** or **not applicable**, with the qualifying profile and scope.
3. Distinguish an editor, serialized bytes, genuine application acknowledgement, terminal-observed behavior and physical-terminal evidence. None is interchangeable with another.
4. Do not alter a failing assertion or create a passing acknowledgement to hide an unverified behavior. Reproduce failures, isolate the cause and re-run the relevant workflow.
5. Preserve existing data and normally written terminal state. Use an isolated database, reserved lab identity, local call routes and separate bench storage. Never expose credentials, real card data or private artifacts in CI, public docs or PRs.
6. On a new release-candidate commit, rerun affected tests and the complete release smoke workflow. A documented earlier pass is useful evidence but is not a fresh run.
7. If a blocker requires equipment or an external dependency, record the exact gate and remaining experiment, then advance independent work. Do not claim the blocked feature is qualified.

## 4. Release sign-off

Complete A0 through A4 in the [test plan](alpha-release-test-plan.md), and record the candidate commit, artifacts, CI runs, native profile receipts, backup/restore evidence, open severity and compatibility exceptions. Release only when there is no unresolved defect that breaks a supported alpha workflow or threatens rates, accounting, security, installation or data recovery.

The proposed alpha contains the core management platform and supported emulator workflows, optional card authorization lab features, and an explicitly scoped graphical remote-update experiment. It does not claim stock hardware certification, bank settlement on native calls, universal upgrades, all optional services or complete Maximizer parity. Expand those claims only as the [post-alpha programme](post-alpha-development-plan.md) earns new evidence.
