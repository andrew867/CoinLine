# Authoring visual prompt records

Visual prompts are fixed-position caller and service messages. MT27 and MT28 contain 140 rows, and MT85, MT86, MT98 and MT99 contain 400 rows. Each row contains exactly 20 display cells. The record number and row positions are retained independently of the wording.

Open a draft configuration set, choose **Text and display**, then the required **Visual prompts** language record. If it is missing and the selected target has a confirmed compatible layout, the native configuration editor offers a new worksheet. An untargeted draft may use the documented fixed format; a target with only observed record lengths still requires an independently reviewed matching record.

The worksheet supports direct text entry, search, row navigation, reviewed JSON import and export, and supported Western display glyphs. Companion-language coverage shows which saved positions have text, are blank, or contain unmapped glyphs; it does not expose companion text or claim a correct translation. Import a compatible worksheet from another language record if desired, then review the changed rows. Omitted and null rows start blank; an intentionally empty row also remains blank. Creating a blank draft is an explicit separate button choice. No translated or operational prompt text is invented.

Create the record to save the complete fixed-length packed bytes. The new record opens in the existing native worksheet. Subsequent edits preserve all untouched rows. Creating a record does not publish the set, assign it to a phone or initiate a download. A missing caller prompt can be intentional in a given application, but an incomplete or blank worksheet is not evidence of a working service. Review the required content and companion languages before publication; verify the target's supported record lengths and actual display behavior independently.

The create action requires record-add permission and refuses incompatible layouts, invalid row positions, unsupported glyphs, existing records and published sets.

### Editing existing rows with unmapped glyphs

An imported row containing an unrecognized display glyph has an **Inspect known cells** panel. Its 20 fixed positions distinguish supported characters and blank cells from unmapped glyphs. Edit one recognized cell at a time, or explicitly replace the whole row if that is the intended change. Unknown cells are not editable in the individual-cell view. The saved bytes in all other positions remain intact, including unknown glyphs and zero-versus-space padding. Individual edits and whole-row replacement cannot be combined in one row. Save or undo staged cell edits before importing or exporting a whole-row worksheet.

An optional test accepts an operator-provided manifest through `COINLINE_VISUAL_PROMPT_FIXTURE_MANIFEST`. It verifies the six record types, lengths and SHA-256 digests, saves all readable row values unchanged, and checks a deliberately edited row and an individual recognized cell without logging or publishing the prompt content. A retained six-record set passed this test. Five records were fully readable with the supported character map; MT99 contained 164 rows with unmapped glyphs. Their original bytes remain intact. A complete additional character mapping and target-specific language behavior are not established by this evidence.

Isolated PostgreSQL created every supported fixed format, including an explicitly blank draft. Exact first and last rows, blank padding and accented cells matched independent byte expectations. A new record's unchanged save retained its revision and digest; changing one accent changed only the intended byte. The companion coverage response returned row states without exposing saved companion text. Browser tests verified row authoring, reviewed worksheet import, retained edits after a failed create, companion coverage and read-only permissions. No native or physical terminal acknowledgement or display behavior was established by these authoring tests.

## Native primary graphical prompt qualification

An independent installed graphical Multi-pay terminal received a complete 8,001-byte MT85 primary-language record whose digest matched the reviewed reference manifest. The baseline displayed Deposit coin, insert on the first off-hook line and card or dial number on the second. The native worksheet saved the complete record unchanged, including every other prompt and retained cell.

The worksheet then changed only row 115 to card or dial digits, with its original 20-cell width. All 7,981 bytes outside that row remained unchanged. Both complete records were published and queued as separate isolated MT85-only batches, with matching stored hashes:

| Revision | SHA-256 | Application and panel |
| --- | --- | --- |
| Baseline | `239dceb4fcb9728bddd3a7e0f85d903542a5a2e823b9648a0ce829bf41dacc9a` | MT14 ACK; terminal clear; closed session; Completed 02 |
| Changed row | `95a729fa30f142b1cc4f63b7cdc571c23909fcdb5dbbd098247c929235d90cb2` | MT14 ACK; terminal clear; closed session; Completed 02 |

The baseline returned to service and displayed the expected prompt on physical receiver lift. An independent normal restart repeated the exact baseline screenshot. Following the edited download, the actual off-hook display read Deposit coin, insert and card or dial digits. Comparing the complete native screenshots confined all visual changes to the final word on the lower line. After a further independently restarted session with no Manager listener, the edited off-hook screenshot was byte-identical to the preceding edited screenshot. Each run returned the receiver to its normal on-hook state and exited normally; no number or payment was entered.

The opt-in `NativeVisualPromptBenchTests` and its independent row preservation test passed. For repetition, use fresh isolated PostgreSQL and an empty `COINLINE_NATIVE_VISUAL_PROMPT_RUN_DIR`. Supply an independent fictional `COINLINE_NATIVE_VISUAL_PROMPT_WIRE_ID`, a complete reviewed MT85 in `COINLINE_NATIVE_VISUAL_PROMPT_RECORD`, and its independently obtained `COINLINE_NATIVE_VISUAL_PROMPT_SHA256`. After verifying the first selected batch and actual baseline prompt, place `edit.ready` in the evidence directory. Each original selected batch must receive its own verified application ACK and terminal clear. The panel and retained behavior checks are separate from the host observer.

A separate disconnected warm control began with the same edited primary-language screenshot. The ordinary language key changed the actual display to French (Insérez votre carte / sous le clavier); pressing it again restored the original edited screenshot byte for byte. The terminal returned on-hook and exited normally. This establishes the tested two-language key sequence, not the exact identity or editing behavior of the secondary-language record.

This qualifies one ordinary primary-language prompt edit and the observed language switch on the tested graphical profile.

## Native secondary graphical prompt qualification

The same independent graphical profile subsequently received a complete reviewed 8,001-byte MT86 secondary-language record as a separate selected batch. The physical language key displayed Insérez votre carte / sous le clavier, and a second press restored the exact previously qualified edited primary-language display. The secondary baseline also persisted after an independent normal restart.

The same native worksheet saved MT86 unchanged, then replaced only row 117 with sous le clavier ici. Row 116, including its accented character, and all other 7,981 bytes outside row 117 remained unchanged. The verified baseline and eventual edited transfer used these exact digests:

| Revision | SHA-256 | Application and panel |
| --- | --- | --- |
| Baseline | `090c2ebc5991f30f22d9cb7e99ec573cb9279d3818635e3119d01beffb864fb6` | MT14 ACK; terminal clear; closed session; Completed 02 |
| Changed row, separate successful retry | `80c994a4a4e69d7e8d8fab38e840b139cffd63de3c5bea9ae4941a246e9fa47d` | MT14 ACK; terminal clear; closed session; Completed 02 |

The first edit attempt did not complete. The 12-minute bench observer closed while the large record was still transmitting, and the terminal displayed Failed 23. The retained database recorded a failed item with a missing link acknowledgement and no terminal clear. This attempt was not counted as a successful transfer. A fresh isolated edited-only retry from the normally saved successful baseline used a 24-minute bounded observer and the same application, clear and digest assertions. The actual terminal completed the selected revision. The production transport policy was not changed.

On the successful retry, the normal language key displayed the exact new lower-line wording. Comparing the full native screenshots confined the changed pixels to the appended word; the upper line and primary language were unchanged. Switching back restored the primary screenshot byte for byte. Another independent normal restart with no Manager listener reproduced both edited-language screenshots and the ordinary switch back. The native process returned on-hook and exited normally. No voice call or payment was attempted.

The expanded opt-in `NativeVisualPromptBenchTests` accepts a verified MT85 or MT86 input with its matching digest. Set `COINLINE_NATIVE_VISUAL_PROMPT_PHASE` to `baseline` or `edited` for an independent single-stage bench, using the previously verified corresponding terminal state for the latter. The default remains `both`. The retry integration run passed three tests, including both independent row preservation checks and the actual edited-only receipt. The initial failed run remains separate evidence.

Both primary and secondary edited off-hook prompts and normal two-language switching are qualified on this graphical profile. Additional languages, other message states and display profiles, and physical equipment remain distinct acceptance requirements.

## Native earlier two-line prompt qualification

The same worksheet and selected-record observer were extended to the complete 2,801-byte MT27 and MT28 layouts. Independent baseline records matched their reviewed manifests. Both unchanged saves retained every byte, and each edited revision changed only one 20-cell row, preserving all other 2,781 bytes:

- MT27 row 115: changed OR dial the number to OR dial the digits, preserving the leading space and the complete upper line.
- MT28 row 117: changed sous le clavier to sous le clavier ici, preserving the upper line and its accented character.

| Record and revision | Exact stored SHA-256 | Native application and panel |
| --- | --- | --- |
| MT27 baseline | `2c33ff87b430213bb96254574eefc30d167d113a06d70d7fcf5caf2864c25a85` | MT14 ACK, terminal clear, closed session, Completed 02 |
| MT27 edited | `9be254ff6f22eacb91901362d332f3446767e276f9251741bf438a1ecfa7b389` | MT14 ACK, terminal clear, closed session, Completed 02 |
| MT28 baseline | `80a51141007efacbcc37f99bdb63c70f7343e89d6c35066123b70c11340058e9` | MT14 ACK, terminal clear, closed session, Completed 02 |
| MT28 edited | `efd6d5026da622e98b0245dd320b41ca536fbb9a1ffaec4ed97488aff449bab0` | MT14 ACK, terminal clear, closed session, Completed 02 |

Each original batch contained its selected record only. The actual two-line Multi-pay terminal displayed the expected baseline after receipt, then the exact independently edited wording. Comparing the native screenshots confined the visual changes to the lower-line edited word. MT27 did not change the French screenshot, and MT28 did not change the previously edited English screenshot. The ordinary language key switched between the two screens and back.

A separate warm restart without a Manager listener reproduced both edited-language screenshots and the return to English byte for byte. Raw display cells independently matched both complete padded lines, including the retained French accent. All five native runs returned on-hook and exited normally, with no number or payment entered and no voice call placed.

The opt-in `NativeVisualPromptBenchTests` now selects the exact earlier or later target layout from the validated record type. Run separately against a fresh isolated database for each record with its corresponding matching digest, using the same gates described above. Both earlier host runs passed five tests each, including the four independent earlier/later row-preservation tests and the actual two-stage selected receipt observer.

The two primary display families now have independent English and French selected-edit, normal language-switch and disconnected-retention evidence. This does not establish other messages, additional languages, untested target profiles or physical equipment.
