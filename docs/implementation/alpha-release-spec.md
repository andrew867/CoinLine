# CoinLine alpha release specification

This specification defines the release gate for `v0.2.0-alpha.1`. See the [development plan](alpha-release-plan.md) for order, estimates and historical evidence, and the [test plan](alpha-release-test-plan.md) for verification. Requirements beginning with RUNTIME, FREEZE, OPS, NATIVE and RELEASE are alpha blockers unless an explicit, documented scope exclusion applies. They are planned requirements, not claims that their release-candidate tests have passed.

## Runtime foundation (A0)

| ID | Specification |
| --- | --- |
| RUNTIME-01 | All shipping CoinLine .NET projects, tools and tests target `net10.0`. Build and runtime containers use supported .NET 10 LTS images; select a current supported patch at implementation. Align EF Core, the Npgsql EF provider, Microsoft extensions and tools on compatible supported versions. Restore and compile the full solution and any independent project not in it. |
| RUNTIME-02 | Node.js 24 LTS is the supported frontend development, CI and container build runtime. Declare the supported major in the frontend package metadata and make local instructions, CI and the web Dockerfile agree. Preserve reproducible `npm ci` from a reviewed committed lockfile. |
| RUNTIME-03 | Audit every shipped project, workflow, Docker image, deployment helper, tool manifest and generated artifact script for retired target references. Update OpenAPI export paths and tool version compatibility. Review dependency advisories, use existing tests and pin any intentional compatibility constraint with its reason. |
| RUNTIME-04 | Runtime migration must not change NCC/DLOG exchange semantics, table packing or hashes, authentication/authorization, rating amounts, redaction, idempotent accounting or published configuration interpretation. No unrelated schema changes. If dependency maintenance requires a migration, isolate it, review the SQL, verify data preservation and retain a tested rollback approach. |

Implementation starting points, verified at the planning baseline:

| Area | Current references to review |
| --- | --- |
| Backend | `backend/HostPlatform.sln`, all `backend/**/*.csproj`, `backend/.config/dotnet-tools.json`, `backend/NuGet.config`, independent tools under `backend/tools/`, API and worker entry points |
| Container images | `docker/Dockerfile.api`, `docker/Dockerfile.worker`, `docker/Dockerfile.web`, all Compose overlays and deployment manifests |
| CI | `.github/workflows/backend.yml`, `.github/workflows/web.yml`, other applicable workflow files, including independently built tools |
| Docs and scripts | `docs-site/scripts/export-openapi.sh`, `docs-site/scripts/export-openapi.ps1`, current quickstarts, runtime version references, packaging documentation |
| Frontend | `web/package.json`, `web/package-lock.json`, build/test configs and any Node build assumptions; check docs-site frontend tooling if used |

Implementation sequence: capture the current successful baseline, update toolchain and dependency family versions together, update scripts and docs, restore and build, compare migrations and persisted records, run regressions, then build and start the actual Compose images. Failed tests are investigated; test assertions and safety gates must not be weakened simply to accommodate the newer runtime.

## PR disposition and candidate freeze (A1)

| ID | Specification |
| --- | --- |
| FREEZE-01 | Review the remaining open PRs against live `main`. Retain independently justified changes, avoid duplicate incompatible implementations, document each PR's disposition and keep positive native report tests intact when their behavior is unqualified. |
| FREEZE-02 | After ShadyBank's independent BANK-01 contract freeze, pin the CoinLine release candidate commit, three primary profile identifiers, reviewed starter configuration versions, terminal/emulator identifiers and exact artifact digests. Keep privately supplied terminal artifacts outside public release files. Do not substitute a different profile based solely on equal-length records. |
| FREEZE-03 | Create a release scope manifest distinguishing supported workflow/profile combinations, experimental isolated features and excluded/unqualified features. Release fixes after the freeze must be traced to requirements and re-tested against the current candidate. |

## Deployment and data integrity (A2)

| ID | Specification |
| --- | --- |
| OPS-01 | A fresh independent Compose lab starts API, worker, WebUI and PostgreSQL from documented instructions. The database initializes, readiness succeeds, a named operator can sign in, and the profile-specific starter workflow does not require untracked local files. Installing without optional demos must also work. |
| OPS-02 | Secured overlay requires configured signing material and API credentials where required, bootstraps a named administrator without a default secret, never trusts client-supplied role headers, binds external services to loopback by default, honors operator roles and rejects expired/anonymous access as appropriate. Browser sign-out and expiry clear identity, and unrelated requests do not receive credentials. |
| OPS-03 | Backups cover both the PostgreSQL database and persistent payload/artifact storage. Document consistent snapshot procedure, configuration/secrets recovery, checksum verification and restore into an independent data location. Verify the restored database, exact table/artifact digests, assignments, cashbox/CDR and redacted account/audit history. Restore does not overwrite the source deployment. |
| OPS-04 | Upgrade a copy of a populated supported prior database and payload store using the documented migrations and versioned Compose configuration. Verify schema migration history, no lost or duplicated business records, matching hashes, correct readiness and normal sign-in. Prove the prior version can be recovered from the independent pre-upgrade backup if needed; do not claim downgrade compatibility from database migration success. |
| OPS-05 | Default installation does not require external phone calls, payment service, optional code listener, unreviewed starter routes or private artifacts. Experimental integrations are opt-in, scoped to explicitly approved profiles and configured local test services; importing or seeding a draft never sends it to an arbitrary terminal. |

## Native workflow and accounting (A3)

The initial supported test catalogue is the earlier MTR 1.9 Multi-pay standard/two-line profile, later MTR 2.x standard Multi-pay and MTR 2.12-based graphical Multi-pay (type 40). Publish the tested revision and profile IDs individually. A different terminal with matching record lengths is not automatically supported. No physical hardware certification is implied.

| ID | Specification |
| --- | --- |
| NATIVE-01 | From a clean, profile-matched terminal and reviewed complete starter set, perform ordinary registration, mandatory INSTALL, all applicable required exact record receipts, clean session release, service state and independent warm restart. Persisted assignment and stored digests match the published manifest. |
| NATIVE-02 | Through the operator console select a single changed record; on normal terminal contact, the original queued batch is used and no unrelated tables are sent. An initial mandatory full request is never preempted by a pending partial request. A controlled interrupted transfer remains failed or retryable until genuine receipt and completion; no invented acknowledgements. |
| NATIVE-03 | Open a known-good configuration, save it unchanged with matching SHA-256, change one intended field preserving unrelated/reserved data, deliver the original selected record, and observe the corresponding actual terminal behavior. At minimum: earlier text/prompt, later standard ordinary supported configuration and graphical artwork or prompt/menu. Verify normal restart and restore the original configuration where applicable. |
| NATIVE-04 | Ordinary free and paid routing, local whole-call, minute-based and international/host-rated examples obey the explicit reviewed rating plan. An unrecognized or disallowed destination cannot accidentally reach a paid or free route. Pending payment cannot outpulse a paid destination. Distinguish terminal display, actual time/charge terms, payment, outpulse and answer. |
| NATIVE-05 | A calibrated coin paid call supports the intended initial and subsequent charges; denied/abandoned attempts do not collect unexpected funds. Coin policy remains active after restart, with physical-model escrow, collection and refunds independently reconciled with the reported terminal CDR and cashbox values. A missing report is unknown, not a computed collection. |
| NATIVE-06 | Actual field event, routine/status contact, call-record upload and cashbox status/collection process produce readable operator records with matched source terminal, decoded type and distinct outcome. Retry/reconnect preserves one logical CDR or collection event, exact totals and privacy redaction. Preserve the alarm/maintenance identity distinction. |
| NATIVE-07 | The release candidate retains the already qualified remote-update and synthetic magnetic-authorization capability without activating it by default. Remote updates remain limited to explicitly reviewed compatible pairs and approval/cancellation checks. Payment authorization is separate from capture and CDR; unresolved positive native settlement is labeled, not enabled as an automatic charge path. Re-run affected actual native workflows if the candidate changes the relevant code; otherwise retain historical evidence, verify the new opt-in and negative boundaries, and make the candidate-specific test status explicit. |

### Alpha reference rating profile

Use the reviewed regional test profile, not an assertion that all installations must use these prices. Rates are configured in USD for this fixture. Use reserved test destinations and local line outcomes. Do not dial real public emergency services or external networks during acceptance. Service code behavior may be tested using a controlled local destination only.

| Dial category | Expected result |
| --- | --- |
| Ten-digit 709 local destination | 25 cents for the whole answered call; no additional charge in the observation interval. Retain ten-digit outpulse where applicable. |
| `1` plus 709 national | 50 cents first minute, 25 cents subsequent minute. |
| `1` plus another active Canadian area | 100 cents first minute, 25 cents subsequent minute. |
| `1` plus an active US area | 150 cents first minute, 50 cents subsequent minute. |
| Ten-digit non-709, seven-digit, unsupported/inactive area or blocked number | No permitted outpulse, no collection; no misleading payment prompt for the seven-digit unsupported case. |
| Supported toll-free patterns and explicitly allowed local service aliases | No payment required; no unintended host charge or ordinary paid-prefix overlap. |
| 211, 311, 511, 611, 811, 911 | Free in the approved test plan; no actual public service call in acceptance. |
| 411 | 100 cents whole-call charge. |
| 711 | 25 cents per minute. |

By baseline, earlier regional controls passed and later graphical ordinary initial charges and toll-free controls passed; graphical 711/811, seven-digit prepayment display and later continuation remain outstanding. These are not to be silently marked complete. If release support excludes a particular service code or tariff feature, it must be explicitly disclosed for that profile and the supplied starter policy must not suggest it is operational. Ordinary permitted paid/free routing and correctness of accounting are not waivable.

## Release artifacts and documentation (A4)

| ID | Specification |
| --- | --- |
| RELEASE-01 | Main README, setup walkthrough, canonical changelog, current known limitations, profile compatibility table and versioned release notes agree. Remove obsolete current-status claims, while keeping historical observations date-scoped. Include a concise first-terminal workflow, how to interpret failures, supported features and known exclusions. |
| RELEASE-02 | Regenerate OpenAPI JSON/YAML through the current supported tools. Compare against actual running API contracts; document intentionally omitted minimal probe routes and test their behavior. Align migration and environment references with the shipped release. |
| RELEASE-03 | Public release uses versioned source or documented reproducible container artifacts, checksums and consistent build instructions. A clean checkout must not need private files, machine-specific paths, commercial credentials, closed device artifacts or historical raw customer data. Retain the license and review third-party dependency information as appropriate. |
| RELEASE-04 | All required automated tests pass on the final candidate, including real PostgreSQL integrations, full browser workflow, strict docs and language review, and all release-profile native acceptance gates meet their stated scope. Any skipped opt-in case is listed as such. Record candidate commit, test results, artifact digests, exceptions, prerequisites and recovery evidence. |
| RELEASE-05 | Publish as a prerelease only after the release review verifies A0 through A4. Do not publish artifacts or perform a shared deployment as part of a documentation-only change. Keep broader compatibility/reconciliation and physical acceptance in the separate post-alpha plan. |

## Definition of a blocking defect

A supported workflow that fails to install, start, authenticate, download, acknowledge, retain safe settings, correctly rate/collect, preserve data, reconcile known records or recover from an ordinary failed transfer is blocking. A security or privacy regression is also blocking. Optional reporting/feature behavior outside the advertised scope can remain open with a precise limitation and owner. A passed transport fixture, mocked API test or source review alone cannot establish a native or physical pass.
