# Native two-version update acceptance

This procedure verifies a terminal-executed update using the actual incoming Manager code server. It is scoped to an independently reviewed graphical MTR 2.x source and distinct compatible target. It does not establish compatibility for other terminal families or physical equipment.

## Prepare an independent trial

Use a dedicated PostgreSQL database, one terminal with a fictional lab identity, and independent loopback NCC and code-server routes. Do not use a fleet terminal or its assigned configuration. The source and target must each be registered, approved, complete images with independently verified SHA-256 digests and distinct controller identities. Keep image bytes, retained terminal storage and protected fields outside the public repository.

The opt-in integration test `NativeIncomingUpgradeBenchTests` accepts private source and target configuration records. Its configuration bundle contains `wireId`, `number`, `sha256` and `payloadHex` for each previously reviewed configuration record. The current graphical trial expects separate 18-record source and target inventories, plus reviewed MT35, MT85 and MT86 companion records. The target retains the source terminal's own MT21 access record; the ordinary MT35 recurring-contact timing is prepared through the existing native table editor. All supplied record and image digests are checked before use.

Set the existing PostgreSQL integration connection variable and the following private `COINLINE_NATIVE_UPGRADE_*` settings:

| Suffix | Purpose |
|---|---|
| `DIR` | Empty private evidence directory |
| `WIRE_ID`, `TARGET_BUNDLE_ID` | Independent source and target configuration inventory identifiers |
| `SOURCE_ROM`, `SOURCE_SOFTWARE`, `TARGET_ROM`, `TARGET_SOFTWARE`, `TARGET_APPLICATION` | Reviewed source and target version metadata |
| `SOURCE_ARTIFACT`, `TARGET_ARTIFACT`, `SOURCE_SHA256`, `TARGET_SHA256` | Local private approved image paths and checked digests |
| `BUNDLE`, `SUPPLEMENTS`, `MT35_SHA256`, `MT85_SHA256`, `MT86_SHA256` | Verified private configuration input paths and companion record digests |
| `CODE_SERVER_NUMBER` | Independent code-server destination used by the site's approved local modem routing |
| `MAXIMUM_ATTEMPTS` | Reviewed number of permitted incoming attempts, including the initial attempt |

Run `dotnet test tests/HostPlatform.Tests.Integration/HostPlatform.Tests.Integration.csproj --filter FullyQualifiedName~NativeIncomingUpgradeBenchTests` from `backend/` with the dedicated environment. The test is skipped when not explicitly configured. Production policy settings remain unchanged.

The test starts the independent actual NCC and code-server listeners and writes `ready-source.json` with their ports. Route only the isolated terminal to them. Complete a native source INSTALL or normal full refresh and observe the source version, all source application acknowledgements and a closed session. After that receipt, the test stages the exact target configuration, publishes MT94 with every changed program block selected, registers the matching primary artifact, adds the explicit source compatibility rule, and approves the actual incoming job. It never calls the simulation endpoint.

## Collect each acceptance observation

| Evidence | Required observation |
|---|---|
| `source-acknowledged.json` | Actual matched source version and full source table batch acknowledged |
| `ready-schedule.json`, `upgrade-progress.json` | Published, approved exact MT94, genuine terminal receipt, independent call and durable code delivery claim |
| Retained job transport result and native receive trace | Complete data transfer and observed application response if present; interrupted attempts remain separate |
| Retained program storage from normal device shutdown | Independently compare the delivered active program with the registered target, including any device-maintained metadata differences |
| `target-acknowledged.json` | Actual matched target controller report, exact full target configuration receipt and corroborating job and NCC session API evidence |
| Independent native restart | Boot from the original source seed plus the normally saved delivered storage, not from a replacement target seed; observe normal service |
| `fresh-contact.json` | New closed matched NCC contact after the independent restart, with the new report recorded separately when present |

After complete target receipt, the Manager remains listening. Shut the native terminal down normally, independently verify the saved active program, and use that saved storage for the restart. Place the private `restart.ready` file in the evidence directory immediately before starting the independent warm run. The host waits for an actual fresh matched NCC contact. Independently observe idle service, receiver lift and return to idle. A host test cannot prove those terminal observations by itself.

## Continue a retained incomplete trial

An interrupted transfer with a known incomplete packet count may admit an exact reviewed repeat within the original attempt budget; an uncertain or completed transfer must be reconciled instead. Stop the isolated terminal normally and preserve its retained storage. Leave the original dedicated database, artifact storage, approved job and schedule unchanged. Do not supply a target seed or create another approval merely to resume the same attempt.

The separately opt-in `NativeIncomingUpgradeResumeBenchTests` starts the same NCC and code-server ports against that retained database. Set the existing PostgreSQL integration connection variable and these private `COINLINE_NATIVE_UPGRADE_RESUME_*` settings:

| Suffix | Purpose |
|---|---|
| `DIR`, `PAYLOAD_ROOT` | New empty evidence directory and the original approved artifact storage root |
| `JOB` | Existing incomplete, retry-eligible approved job identifier |
| `NCC_PORT`, `CODE_PORT` | Original isolated loopback listener ports |
| `TARGET_ROM`, `TARGET_SOFTWARE`, `TARGET_SHA256`, `TARGET_RECORDS` | Independently reviewed target identity, artifact hash and expected complete table count |

Run the integration test filtered to `NativeIncomingUpgradeResumeBenchTests`. Once `ready-resume.json` is written, resume the terminal normally using its saved storage and original source seed. The test waits for actual cumulative transport completion, a new matched target report, exact target configuration acknowledgement and an independent fresh restarted contact. If that contact carries another version report, it must match the target. Inspect `resume-progress.json` for the original bounded attempt count and retained transport evidence. Complete the independent program storage and native service observations as above.

Do not declare completion if any required observation is missing, failed or only inferred. Preserve the failed run, job history and private evidence. A generated one-block target, unchanged reported part, or simulated transport does not qualify a two-version update.
