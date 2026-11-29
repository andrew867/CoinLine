# Authoring operational parameter records

When a draft lacks feature and call options (MT26), user interface parameters (MT30), installation and servicing parameters (MT31), modem parameters (MT33), or numbering and display formatting (MT62), the native editor can create the missing record from explicitly entered settings. Use an independently reviewed compatible record copy instead when actual operating values are already known; the authoring form does not supply a substitute for a validated terminal configuration. The reference catalogue also identifies the independently supported management-access and visual-prompt authoring layouts, as well as the specialized text advertising editor. Their presence is distinct from a generic blank template or a device behavior claim.

An inventory regression checks every listed native editor layout for either a blank template or explicit authoring. The two currently listed editor layouts that require a compatible existing record are MT21 at 40 bytes and MT49 at 199 bytes. Their unverified regions are preserved on edit and no new default is inferred. This inventory does not include unrecognized wire layouts or establish that every documented optional configuration group has an implementation.

Table definitions and the retained-record editor distinguish these partial layouts from blank-template and explicit-authoring layouts. The MT21 editor leaves 14 bytes at offsets 26 through 39 unmapped. The MT49 editor leaves 66 bytes unmapped and preserves the unidentified upper five bits of each of the 16 pattern control bytes. The review lists byte positions and retained bit masks, not their contents. Offsets include the message type at zero. A server-side guard prevents a typed edit changing bits outside the identified field masks. These are editor-coverage measurements, not a verified complete layout or evidence that either record belongs to a registered target. Synthetic record, API and browser tests check the exact coverage, unchanged save and isolated field edits, not terminal acknowledgement or behavior.

In **Table definitions**, select a target reference profile to see its recorded message types, confirmed matching native layouts, records that can be authored and separate emulator acknowledgement count. The counts cover the registered profile, not the current text search or a mandatory download list. Profiles supported only by observed lengths do not receive native layout or authoring credit merely because the same-length generic editor exists. An incomplete profile does not imply that unlisted records are unsupported.

The reference record catalogue labels these confirmed layouts as **explicit authoring (no default template)**, independently of the observed firmware acknowledgement and behavior columns. It also recognizes the existing dedicated twenty-slot MT29 text advertising creation workflow. An observed record length alone does not establish a usable authoring layout.

1. Open the relevant configuration panel in an unpublished set and select the missing record. A registered target with a confirmed layout offers that exact profile. An untargeted draft offers a deliberate choice among the identified layouts. Observed-length-only targets and unsupported formats remain import workflows.
2. Complete the settings section by section. Required choice fields and switches initially have no selected value. Numeric fields retain their documented units and limits. Use **Set unentered switches to Off** only when that is the intended setting; it never replaces a switch already set explicitly.
3. Optionally paste a JSON object keyed by the named fields. Review the supplied values and their effects on entered settings before applying them. Unknown keys or values outside the supported ranges are rejected. Unspecified fields stay as entered and remain required if unset. Use quoted keypad strings and explicitly choose **Use no digits** for an empty predial. Do not paste protected configuration values into the review JSON; MT31 has separate password fields for these.
4. Create the record once all known non-spare settings have explicit valid values. The form saves a new draft record and opens the existing native editor. Unassigned bits and spare bytes in a newly created record start at zero. Review any applicable spare values using the ordinary editor.

The earlier and later MT26 and MT33 layouts remain distinct, including language and modem timer fields with different meanings at the same offsets. MT30 uses its identified 68-byte layout for both supported families. A profile choice does not convert entered settings to another layout; values are kept separately while the form is open.

MT31 uses separate 37-byte earlier and later layouts. The later profile exposes cashbox querying, deferred Craft reporting, packet-data predial and the analog mode prefix; the earlier profile retains the corresponding spare positions. Explicitly enter the required configured access and key-card values in their own fields, even when copying other settings from a review. Creation has no prior credential to preserve and does not invent a disabled value. The ordinary typed record view continues to return no protected value. A blank edit of an existing protected field is not needed to preserve it; leave it unchanged.

MT62 uses the identified 353-byte layouts. Enter digit collection, payment classification, rate-response mapping and other named settings independently of the rules. The earlier profile exposes currency display and voice settings, with 132 bytes available for display-format rules. The later profile has 140 bytes for those rules and does not expose the earlier currency tail. Both have 180 bytes for dialing rules. Use the linked-rule editor to create at least one complete dialing rule, then create display-format rules or deliberately choose **Leave display formatting empty**. A new graph rejects unknown digit codes, unassigned classifications, broken or circular links, and rules that exceed the target's packed space. A reviewed existing imported record is still edited through the existing preservation-aware workflow rather than re-created from defaults. The key-card configuration value is entered separately, not in reviewed JSON.

## Earlier MT62 currency display comparison

An independent earlier Multi-pay terminal received three selected 353-byte MT62 revisions through ordinary Craft download. Each original queued batch received MT14, terminal clear and peer closure; the terminal reported Completed 02. The reference's currency tail was zero. The typed editor configured a dollar symbol, spoken currency selector 6, minimum width 4, precision 2 and the custom-format flag. A third revision changed only the symbol to C$. The unchanged reference save reproduced every byte; offsets 0 through 344 were identical in all three versions, and only offsets 345 and 346 changed between the two custom records.

| Selected revision | Observed initial local price |
| --- | --- |
| Reference | $0.25 |
| Custom dollar | $0.25 |
| Custom C$ | $0.25 |
| Custom C$, disconnected restart | $0.25 |

The payment prompt remained the same, and no payment or voice call was made. Retained record bytes could not be identified conclusively in the saved state. Both native runs exited normally. The positive device-observation gate was stopped deliberately; the exact packing test passed, but the native behavior test did not. Restoration was withheld by that gate and the isolated copies were discarded from service, not deleted. The result does not establish whether the fields are unused in this particular terminal, require another condition or are not retained. Keep the typed editor available for compatible records without presenting custom currency display or voice as qualified. The original reference and independent service configuration were not modified.

For ordinary paid service, review the payment class of broad destination rules as well as the rate table. A broad local or toll rule marked **No payment** can allow calls without collecting the intended tariff. The editor and configuration review flag that combination, including an entirely unset host-rate response map, as advisory findings. A free-only service may intentionally use that classification. Do not use broad free classifications as a substitute for exact free-service screening entries; validate regular paid calls independently of free calls.

Creating an operational record does not register a terminal, assign a set, publish it or initiate a download. A structurally valid record does not demonstrate workable call timing, payment behavior or modem supervision. Review the actual site configuration and dependencies before publication and retain separate terminal acknowledgement and behavior evidence.

Isolated PostgreSQL tests created all five records for both supported target profiles and matched independent byte expectations. Unchanged modem, installation and numbering saves retained their revisions and digests; edited answer-removal, retry and response payment settings changed only the intended bytes. Earlier spare positions and protected values remained independent. The typed response did not disclose protected values, and creation rejected credentials mixed into ordinary settings. No assignments or download batches were created. Browser tests verified reviewed named settings, explicit switch and blank-digit choices, profile isolation, required values, failed-create recovery, separate protected input, complete graph and formatting decisions, and read-only access. These are host-side authoring and encoding results, not new terminal acknowledgement or behavior evidence.

## Native MT30 inactivity timing qualification

An independently installed graphical Multi-pay terminal received the complete reviewed 68-byte MT30 with a caller inactivity timeout of 3,000 ticks (30 seconds). An unchanged editor save retained every byte. A second selected revision changed only the two-byte inactivity field at offset 11 to 1,000 ticks (10 seconds); the other 66 bytes remained identical.

| Revision | Exact stored SHA-256 | Native application and panel |
| --- | --- | --- |
| 30-second baseline | `e0b1cff16a09fc20cc24781a5fafa1b1003b7f391ca317ee26eb849f0bd7cf5f` | MT14 ACK, terminal clear, closed session, Completed 02 |
| 10-second revision | `9d70a81627bde7f63e24129a05d8c79011353ec034d9251e4389bfe93963865b` | MT14 ACK, terminal clear, closed session, Completed 02 |

Both original selected batches contained MT30 only. After each receipt, the same actual receiver and no-input sequence was exercised. Snapshot timing was calculated from recorded panel frame events at 60 frames per emulated second, relative to the physical receiver-lift event, not wall-clock run duration.

| Emulated time after lift | 30-second baseline | 10-second revision | Disconnected restart of 10-second revision |
| --- | --- | --- | --- |
| 8.6 seconds | Ordinary caller prompt or hint | Ordinary caller hint | Ordinary caller hint |
| 13.7 seconds | Ordinary caller entry prompt | Please hang up and start again | Please hang up and start again |
| 25.8 seconds | Ordinary caller hint | Hang-up prompt already reached | Hang-up prompt already reached |
| 32.9 seconds | Please hang up and start again | Hang-up prompt already reached | Hang-up prompt already reached |

The observed change brackets the baseline transition between 25.8 and 32.9 seconds and the edited transition between 8.6 and 13.7 seconds. The screenshots at 8.6 and 13.7 seconds were byte-identical between the edited run and the independent disconnected restart. These are observation brackets, not measurements of the exact transition instant. No number or payment was entered, no voice call was placed, and the terminal returned to normal idle and exited normally.

To repeat the host bench, supply fresh isolated PostgreSQL and an empty `COINLINE_NATIVE_INTERFACE_RUN_DIR`, an independent fictional `COINLINE_NATIVE_INTERFACE_WIRE_ID`, the complete reviewed baseline in `COINLINE_NATIVE_INTERFACE_RECORD`, and its independent `COINLINE_NATIVE_INTERFACE_SHA256`. The opt-in `NativeInterfaceTimingBenchTests` creates the baseline and the one-word edit through the existing codec. Place `edit.ready` in its evidence directory after actual baseline observation to queue the separate edited revision. The optional `COINLINE_NATIVE_INTERFACE_PHASE` selects one or both stages. Both the isolated real receipt observer and independent byte-preservation test passed; actual panel timing was separately inspected.

An independent earlier two-line Multi-pay comparison used the same complete 68-byte candidate as a selected reference, not as assumed evidence of matching behavior. The reference, single-word 10-second edit and exact original 30-second restoration all received individual application acknowledgements, terminal clear, closed sessions and Completed 02 on the terminal. The receiver was lifted without entering digits or inserting payment. Each observation used the same recorded frame offsets at 60 frames per emulated second.

| Earlier terminal observation | 8.6 s | 13.7 s | 25.8 s | 32.9 s |
| --- | --- | --- | --- | --- |
| Selected 30-second reference | Card insertion hint | Caller prompt | Card insertion hint | Hang-up prompt |
| Selected 10-second edit | Card insertion hint | Hang-up prompt | Hang-up prompt | Hang-up state |
| Disconnected restart with edit | Card insertion hint | Hang-up prompt | Hang-up prompt | Hang-up state |
| Exact selected 30-second restoration | Card insertion hint | Caller prompt | Card insertion hint | Hang-up prompt |

The decisive native images at 8.6 and 13.7 seconds were byte-identical between the edited and disconnected restart observations. The 25.8 and 32.9-second images were byte-identical between the reference and restoration observations. The no-input runs returned the handset normally, sent no outgoing voice digits, and ended successfully. The exact 68-byte retained record was not independently located in the saved memory; retention here means observed behavior after restart, not a byte-for-byte memory readback. The focused PostgreSQL/native and packing tests passed without skips.

This qualifies the inactivity timer on the two independently tested earlier and graphical Multi-pay profiles. Other prompt and scroll timers, other terminal profiles, and physical equipment remain separate acceptance requirements.

## Native MT33 modem line-seizure timing qualification

The later packed editor opened an exact known retained 36-byte MT33. An unchanged save preserved every byte. The selected edit changed only the little-endian line-seizure delay word at offset 2, from 10 to 200 ten-millisecond ticks (0.10 to 2.00 seconds). The other 34 bytes were unchanged, including all detector settings, carrier-loss configuration and reserved fields.

Three separate selected MT33-only batches were acknowledged and cleared normally: the unchanged reference, the edited transition, and an unchanged repeat of the edited record. Each displayed **Completed 02**. The transition call started under the already active reference setting; the subsequent call started under the edited setting. Both used the same ordinary Craft force-download sequence and isolated management route.

| Observed native timing | Transition call, prior reference active | Repeat call, edited setting active |
| --- | ---: | ---: |
| Relay seizure timestamp (emulated seconds) | 116.909584 | 179.230904 |
| First dial-tone detector read (emulated seconds) | 117.034467 | 181.292467 |
| Relay to detector read | 0.124883 s | 2.061563 s |
| Management TCP connection | 120.456467 | 184.703467 |

The observed delay increased by 1.936680 seconds, consistent with the 1.90-second programmed change plus normal detector polling. Each observation was extracted from the unique connected native call in a marked physical control window; the host test required ordered timestamps and a real connection, rather than treating the settings value as a measurement. The real selected-batch and timing assertions passed, along with the two focused encoder and evidence-parser checks (three passed, none skipped).

After normal closed service and exit, the exact edited MT33 digest `7bb009f4ff3b4220322275ffb218ea7097620df4f5a1efa70ab091bd8c453c78` was present and the original digest was absent. No outgoing voice or payment occurred. A later local maintenance attempt was still in progress at exit; it was not counted as one of the three completed selected sessions. An independent disconnected warm start returned to normal service, retained the same exact bytes and showed a 2.019550-second relay-to-detector read in a local management attempt. This restart did not establish another successful management connection. This qualifies the tested line-seizure delay and persistence, not all MT33 detector settings or physical modem timing.
