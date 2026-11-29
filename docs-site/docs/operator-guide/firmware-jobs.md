# Firmware jobs

Firmware jobs is the place to prepare and review a proposed device update. A simulated job, a terminal's acknowledgement of a code schedule, a completed code transfer and a verified new installed version are different outcomes.

The page reports the actual execution policy for this host. Public defaults keep both live switches disabled. When an operator enables them, the page identifies whether the independent incoming code server is listening. A listening endpoint does not by itself establish approval, terminal compatibility or a successful transfer.

In **Prepare a firmware job**, select the registered phone, package and stored artifact, then choose **Prepare live update**. When live preparation is disabled, the form does not create a simulated substitute. Preparation does not call the terminal or transfer code. Complete the separate schedule, configuration transition and rollback review in the job detail before choosing **Approve live update**. A scheduled live approval does not require a simulation.

### Register and store the exact artifact

1. In **Firmware packages**, register a package with its independently checked SHA-256 and exact byte size (up to 50 MB).
2. Open the package and, as an administrator, choose **Upload primary artifact**. The uploaded bytes must match both registered values. Manager stores the verified file under its content digest in the configured payload storage. Repeating the same upload reuses the identical file and registry entry. A different file cannot replace it.
3. In **Firmware jobs**, select the phone, package and matching stored artifact. Metadata-only entries and missing files are not offered. The complete file is verified again before the job is claimed.

File presence in the package list identifies a stored path of the expected length, not a fresh digest verification. Registering or uploading a file does not initiate a terminal connection, authorize a job, or establish compatibility.

## Review a change of firmware version

1. Register the installed and proposed versions with their matching table profiles in the firmware registry.
2. In **Firmware jobs**, open **Review a firmware transition**. Select the phone and the target version. Compare the installed assignment first, or select a separate configuration set explicitly targeted to the proposed version.
3. Resolve records that need new lengths, source features that have no verified target equivalent, same-length layout warnings and outstanding management work. An acknowledged target record is evidence of delivery, not proof that its feature is mandatory or works.
4. Preserve the installed source assignment. Keep the proposed version's configuration separate until the actual device transition is qualified.

The comparison is read-only. It does not create a job, change an assignment, move the registered installed version, schedule a transfer or certify compatibility. See the [configuration transition review and qualification sequence](https://github.com/andrew867/CoinLine/blob/main/docs/program/firmware-configuration-transition.md) for the earlier MTR 2.0 and MTR 2.11-class example.

### Prepare target terminal tariffs

For the identified earlier 200-entry and later 180-entry terminal families, **Prepare phone-specific terminal tariffs** reviews the common 128-row MT73 tariff layout. All identical source tuples share a target definition, including invalid and unavailable rates. Existing exact tuples are reused. For a missing tuple, the tool proposes an empty invalid or unavailable target row outside 0 through 3, provided no included candidate record references that index. A nonzero invalid/unavailable tuple is not treated as empty. Active target tariffs are never replaced.

Review the source indexes, classification, exact periods and charges, proposed target position and allocation action. Open **Protected target indexes** to see the relevant included record types. This review conservatively protects numeric fields even where a feature may be disabled. Unreviewed candidate records prevent all new allocation; missing companion records are identified for future review. Choose another eligible position if needed, preview again and confirm a separate draft. The target effective date and reserved header remain unchanged. Use the displayed source-to-target indexes when preparing screening and local exchanges; this tool does not automatically translate those references or establish device rating behavior.

### Prepare the target management-access configuration

When the source and selected target set both contain an identified 18- or 48-byte MT21, the review offers **Prepare phone-specific management access**. Enter a name for a new draft and preview the carry-forward. The tool retains the source phone's registered wire ID and primary and alternate manager numbers, preserving the candidate's ADSI identifiers and remaining target fields. It does not display the access digits in the preview. The shorter target layout must fit both numbers; a malformed or ambiguous source is rejected rather than truncated.

Confirm to create a separate, unassigned draft. All other candidate records retain their bytes. Open the new draft and review the remaining source-to-target feature differences before publication. This step does not automatically migrate screening, card configuration, local exchanges, tariffs or other records, and does not create the upgrade job.

### Prepare the target screening configuration

When the source and candidate have the identified 200-entry and 180-entry MT92 records, **Prepare phone-specific screening rules** carries the source list into a separate target draft. It replaces the common fields and host descriptions at positions 1 through 180, including vacant and blanked entries; it never moves a rule to a different position. Candidate reserved bytes are retained. Source reserved data is not treated as later flags. If a changed candidate row has a later-only flag, resolve the conflict in the candidate before staging. Source entries, reserved bytes, descriptions or identified companion references beyond position 180 block the preview rather than disappearing.

For a source tariff reference, the preview offers only target MT73 rows with the identical shared classification, time periods and charges. An exact same index or a unique exact match is selected automatically; choose among multiple equivalent rows if needed. If none match, prepare the target tariff first. Carrier references are distinct from tariff indexes; choose a unique existing target carrier identifier and independently review its routing and acceptance settings. Free unrated calls retain their 255 sentinel.

Review the changed-position count, reference selections and findings, then confirm the new draft. Changing a reference requires a fresh preview. Other candidate records remain byte-for-byte unchanged, so review their pointers to screening positions, numbering rules, time discounts and the tariff effective date before publishing. Use the resulting draft as the next target candidate to continue preparation. This feature neither transfers a record to the phone nor qualifies the upgrade.

### Prepare local dialing areas for the later layout

The earlier single-compressed MT101 to MT115 segments contain 800 exchange codes using four bits per exchange. Later MT136 to MT149, MT154 and MT155 contain the same exchange count using two bits. **Prepare phone-specific local dialing areas** is available when both registered layouts and the source/candidate tariff records are identified.

Review the exact source rate tuples and the four target MT73 local rate positions. If any used source tariff has no equal target tuple, first prepare the target tariffs with the ordinary tariff editor and review the effect on their existing references. The carry-forward does not rewrite any MT73 price. The preview maps each active source area to the existing same-area segment or an included completely blank target segment; it will not overwrite a different active area, retained disabled bytes or an omitted record. It shows changed exchange codes separately from changed rate tuples. Duplicate areas, unrepresentable rates and unavailable capacity block the draft.

Choose alternate exact matches or vacant segments if desired, preview again, and confirm the listed changes to create a separate unassigned draft. All unrelated target areas, tariffs and other records remain unchanged. This is structural preparation, not proof of stock-device call classification or compatibility.

## Schedule and approve an incoming update

1. Verify an explicit compatibility rule for the installed source and the registered target package. Prepare and publish the target configuration separately from the source assignment.
2. Publish the code-only MT94 schedule with the correct target revision, permitted blocks, authenticated code-server destination and start window. Stage the reviewed target configuration transition for that phone and schedule.
3. Prepare the live job, open its detail, select the matching staged transition under **Delivery configuration**, review rollback notes and the maximum incoming attempts, then approve. No simulated transfer is required.
4. Wait for the phone's normal management contact to acknowledge the exact MT94. The phone, not the job creation form, initiates the separate code-server call when the schedule becomes due.
5. Review the job's distinct transport outcome, optional application response, actual target version reported over NCC and target configuration acknowledgements. Host update verification requires completed delivery, the matched target report and the exact acknowledged configuration. Confirm persistent restart and service on the terminal separately.

A live job is claimed after its registered artifact and exact schedule have been verified. A failed artifact check before the claim does not consume the approval. A concurrent connection cannot reuse the same claim. Only a confirmed incomplete transfer may use the separately approved repeat budget. The job remains Running if the host loses the outcome before recording a final state; do not treat that as a safe retry. Inspect the retained evidence and reconcile the terminal before approving another delivery.

Cancellation of Manager approval does not remove an MT94 already stored by the phone. Use the separate scheduler cancellation workflow and verify its terminal acknowledgement. To abandon a delivered schedule after an unattempted cancellation or confirmed incomplete transfer, revoke any remaining repeat approval, wait for the exact disabled MT94 receipt and a fresh matched source-version report, and then cancel the unactivated configuration transition. Its retained job outcome remains visible. Do not use this process to abandon an uncertain or completed transfer. Legacy simulation records are retained for historical review, not used as an acceptance prerequisite or substitute.
