# Graphical service restriction qualification

On 2026-11-28 UTC, an independently installed graphical Multi-Pay terminal was tested using a dedicated loopback NCC listener and separate PostgreSQL database. The shared Manager and its terminal assignments were not used. The test used ordinary panel controls, a saved installed state, and reserved local-only destinations, with no payment input or external call.

## Selected record

The native editor encoded a 26-byte MT58 configured for level 1, free and emergency calls only, starting at 00:00 for 24 hours. All 20 reserved bytes were zero. The record was published in the independent bench and queued as a partial download containing only MT58.

| Evidence | Result |
| --- | --- |
| Encoded record | 26 bytes; SHA-256 `d46ef28e3f88ebe6ab57652cd7fc5fcfaa4a107d53843603f98ce765e6e198bf` |
| Terminal acknowledgement | The original one-record batch completed, item application result ACK, terminal-originated clear recorded, session closed |
| Panel | `Completed 02` after the ordinary Craft force-download |
| Baseline ordinary paid local control | Payment prompt for 25 cents; no coin inserted |
| Restricted ordinary paid local control | `No access to that number`; no completed destination outpulse |
| Baseline and restricted free local control | `Calling...` and one complete local destination outpulse in each condition |

The restriction therefore changed the actual terminal's access decision for the tested paid call without blocking the tested free route. No answer or payment completion is claimed for those free controls. This is native emulator evidence, not a physical telephone qualification.

## Retained-state restoration

A subsequent isolated native run restarted from the normally saved restricted state. Before the selected refresh, the ordinary paid control still displayed `No access to that number`, and the free control still displayed `Calling...`. The disabled record retained the same daily window and reserved bytes; only the restriction level changed to zero.

| Evidence | Result |
| --- | --- |
| Encoded disabled record | 26 bytes; SHA-256 `111928d2a0b35b01dac4f193ffd81b9e468d0f8bf0cc7d1590b667fecf403c9a` |
| Terminal acknowledgement | Original selected batch completed, item application result ACK, one terminal-originated clear, session closed |
| Panel | `Completed 02` following ordinary Craft refresh |
| Restored paid local control | `Please insert card or deposit $0.25`; no payment input and no destination outpulse |
| Free local control | `Calling...` before and after restoration; two complete local destination outpulses across the run |
| Closing state | Returned to the ordinary idle screen and exited normally |

The opt-in test runner encountered a file-sharing error while replacing its progress snapshot. The staged snapshot already recorded the completed acknowledgement and terminal clear. A separate read-only query of the retained PostgreSQL database independently confirmed the exact disabled record digest, completed batch, successful application ACK, closed session and one terminal clear. The evidence writer now retries brief sharing failures with a fixed bound. The native run is not described as a successful xUnit execution; the independent database and panel observations establish the restoration behavior.

## Native daily-window selection and expiry

An independent comparison began with the normally saved disabled MT58 above. The exact disabled record was retained twice, and the same ordinary local control displayed the original 25-cent prompt. The operator selected a level-one restriction from 06:59 for six minutes through the existing native editor, preserving all 20 reserved bytes. The original selected one-record batch received its application acknowledgement, terminal clear, a closed session and **Completed 02**. The terminal accepted an ordinary clock offer and resumed closed service.

| Native observation | Actual measured terminal clock | Paid local control | Free local control |
| --- | --- | --- | --- |
| Disabled reference | Before selected transfer | $0.25 prompt | Prior verified free route |
| Inside selected window | 07:02:23 to 07:02:45 | No access to that number | Calling, complete local outpulse |
| After configured 07:05 expiry | 07:05:42 and later | $0.25 prompt, pixel-identical reference | Calling, complete local outpulse |

The device remained normally on-hook across expiry, with no further configuration transfer or restart between the active and expired observations. The free-control screenshots matched exactly. The final saved record matched the selected 26-byte payload twice, with the disabled record absent. No payment was inserted, the physical coin counters were unchanged and the native process exited normally. No external voice route or answer is claimed. These observations bracket the change in access, not the precise instant at which the terminal reevaluated the window.

An independent disconnected restart from that actual saved state reported the same date at 07:07. It repeated the restored paid prompt and free-route screenshot pixel-for-pixel, outpulsed the free local destination, retained the exact enabled window twice, left the coin counters unchanged and exited normally. The real isolated PostgreSQL and exact editor tests both passed, with no skips.

## Native level-two coin access and restoration

A separate comparison started from the exact retained disabled record. The local paid control displayed 25 cents, and a single simulated dime reduced the remaining amount to 15 cents. Hangup refunded the dime. The existing editor changed just the restriction level from zero to two, retaining the all-day window and all 20 reserved bytes. The selected revision received MT14, terminal clear, a closed session and **Completed 02**.

| Actual native observation | Disabled reference | Level two | Restart under level two | Disabled restoration |
| --- | --- | --- | --- | --- |
| Paid local prompt | $0.25 | Card-only insertion prompt | Same card-only prompt | $0.25, exact reference |
| After one dime | $0.15 remaining | Unchanged card-only prompt | Unchanged card-only prompt | $0.15, exact reference |
| Free local route | Previously verified | Complete local outpulse | Complete local outpulse | Complete local outpulse |

The first normal shutdown retained the exact level-two record twice. An independent restart repeated the card-only prompt and no displayed coin credit, without another selected transfer. The terminal then acknowledged a separate byte-exact disabled restoration and returned to the original payment prompt and dime credit. All three free-control screenshots matched exactly. Both native runs exited normally; the final saved record matched the original disabled payload twice and the level-two payload was absent.

The physical coin accounting recorded only the two unrestricted dimes returned on hangup. The restricted dimes did not produce accounted credit or escrow, and nothing was collected. This establishes coin suppression and restoration, not physical coin mechanics, card acceptance, authorization or stored-value behavior. No card was inserted, and no external voice route or answer is claimed. The real isolated PostgreSQL and exact editor tests passed (two passed, none skipped).

## Native level-four permitted free key

An independent isolated graphical terminal comparison used one previously verified free Quick Access Key (QAK) at position ten and the exact disabled MT58 reference. The later-profile editor retained the 571-byte MT55 record, changed only the restriction marker on that key, and preserved all other bytes. MT58 level four differed from the disabled 26-byte record by only its restriction byte.

| Selected transfer | SHA-256 | Actual application result |
| --- | --- | --- |
| Unmarked MT55 reference | `254f9d168d10a954d0dd6252ee3dcbb9b8830ff3a4b76258d76422d49aa68049` | ACK, terminal clear, Completed 02 |
| All-day level-four MT58 | `d52e827360f9cadd4db1bdc106949c6c39e0e3f639754cf0f2680239d763e662` | ACK, terminal clear, Completed 02 |
| One-bit marked MT55 | `f79e68eb12101e5f4c8bbcbafd414c991f693fed19ff7f268e6eaa93aba715ac` | ACK, terminal clear, Completed 02 |
| Exact unmarked MT55 and disabled MT58 restoration | Original reference digests | Both ACK, terminal clear, Completed 02 |

| Observed native control | Result |
| --- | --- |
| Disabled restriction, unmarked key | Complete local destination outpulse |
| Level four, same unmarked key | No access prompt; zero outgoing digits |
| Independent restart, level four and unmarked key | Identical denial screenshot; zero outgoing digits |
| Level four, marked key | One complete local destination outpulse |
| Independent restart, level four and marked key | One complete local destination outpulse |
| Exact disabled and unmarked restoration | One complete local destination outpulse |

All observations used the same ordinary keypad position and local-only route. An initial reference attempt was ended before the full destination completed; a subsequent unchanged reference attempt recorded the complete outpulse. The denied controls used the same full observation window as the successful controls. Normally saved state retained the exact unmarked and restricted records, then the marked and restricted records, and finally the original unmarked and disabled records with the edited records absent. Coin counters did not change. No card, coin, external voice route or answer was involved. The exact editor comparison and actual isolated PostgreSQL/native selected-transfer gate both passed, two tests, no failures or skips.

This qualifies the marked free QAK behavior on the tested graphical terminal.

## Native level-four permitted free screening route

A separate comparison tested the ordinary manually dialed route rather than the quick-access key. It started from the normally saved, unmarked 3,061-byte MT92 record and disabled MT58 reference. The typed editor changed only the configurable restriction bit in screening position 74. An unchanged save and removal of that bit reproduce the original bytes. A synthetic reserved-field regression additionally retained unrelated bits and spare data.

| Selected transfer | SHA-256 | Actual application result |
| --- | --- | --- |
| Original screening MT92 | `e32a68b888a8833ce5b2f5e0ab8f485ebadcafd5f29b04ab214acb2fda651dec` | ACK, terminal clear, Completed 02 |
| All-day level-four MT58 | `d52e827360f9cadd4db1bdc106949c6c39e0e3f639754cf0f2680239d763e662` | ACK, terminal clear, Completed 02 |
| One-bit marked MT92 | `09b1eebc4cf57454439382b07c119ed7278f0b328fbf0c5f10e92c41e7427922` | ACK, terminal clear, Completed 02 |
| Exact original MT92 and disabled MT58 restoration | Original reference digests | Both ACK, terminal clear, Completed 02 |

| Actual manual keypad control | Result |
| --- | --- |
| Unmarked under disabled restriction | Complete local destination outpulse |
| Unmarked under level four | No access prompt, zero outgoing digits |
| Independent retained restart, unmarked under level four | Identical denial screenshot, zero outgoing digits |
| Marked under level four | Complete local destination outpulse |
| Independent retained restart, marked under level four | Complete local destination outpulse |
| Original unmarked and disabled restoration | Complete local destination outpulse |

All three native runs exited normally. The exact retained screening and restriction records were verified after each run, with original and edited alternatives absent where expected. Coin counters remained unchanged. No payment, external route, answer or physical hardware is claimed. The real isolated PostgreSQL/native and reserved-field editor tests passed, two tests with zero failures and zero skips.

The tested level-four free screening and QAK routes are qualified separately.

## Native level-four permitted mixed-panel graphical choice

The existing graphical starter menu was extended with one free local-only choice at panel 1, key 3. The native editor retained the other menu and rotation fields. The selected reference comprised MT131, MT132, MT133 and disabled MT58, all individually acknowledged, with terminal clear and **Completed 02**. All four payloads matched the normally saved state. Marking the choice subsequently changed one bit in MT133, with the entire remaining 9,223 bytes and other bits unchanged.

| Selected transfer | SHA-256 | Actual application result |
| --- | --- | --- |
| Reference MT131 | `5992b9534571aee05ff1332ec6eb08d65b6ebe80ee90d7666b6f5154eee20004` | ACK |
| Reference MT132 | `4e0570c81fa7d326ebeb5d0e8f71aaffc150e26febeafdb39cbea629ae91071c` | ACK |
| Reference unmarked MT133 | `ec4f3cd62f8201485a7c121ff222dfe662d31426a90be85dc67a398cd9b30f55` | ACK |
| Reference disabled MT58 | `111928d2a0b35b01dac4f193ffd81b9e468d0f8bf0cc7d1590b667fecf403c9a` | ACK |
| Selected all-day level-four MT58 | `d52e827360f9cadd4db1bdc106949c6c39e0e3f639754cf0f2680239d763e662` | ACK, terminal clear, Completed 02 |
| Selected one-bit marked MT133 | `c6b11c0ba90dc07c6ce8d64748a72bb5d16042c7f691b9811606e45e9c38a374` | ACK, terminal clear, Completed 02 |
| Exact unmarked MT133 and disabled MT58 restoration | Original reference digests | Both ACK, terminal clear, Completed 02 |

The initial independent warm observation used a delayed first receiver lift and displayed ordinary dial and payment prompts instead of the authored menu. It sent no destination. No positive gate was released. Repeating from the same normally saved reference with the prior known first-hook timing rendered the authored menu and the free choice. The remaining controls used the same first-hook timing and physical side key, not a manually substituted dialed destination.

| Actual native choice control | Result |
| --- | --- |
| Disabled, unmarked mixed-panel choice | Complete local destination outpulse |
| Level four, unmarked choice | Visible authored menu, No access, zero outgoing digits |
| Separate restart, level four and unmarked choice | Identical denial screenshot, zero outgoing digits |
| Level four, marked choice | Visible authored menu, complete local destination outpulse |
| Separate restart, level four and marked choice | Complete local destination outpulse |
| Original unmarked and disabled restoration, restart | Complete local destination outpulse |

The exact marked and restricted records were retained following the selected change, and the exact original records were retained after restoration and the final independent restart, with the edited alternatives absent. Coin counters remained unchanged. All native runs exited normally; no payment input, external voice destination or answer occurred. The real isolated PostgreSQL/native gate and exact editor test both passed, two tests with zero failures and zero skips.

Together these comparisons qualify the tested free QAK, ordinary screening and mixed-panel choice options, not every graphical screen type, marked paid routes, level three, cover override, other terminal profiles or physical equipment. The timing-dependent menu observation remains specific to the tested setup.

## Native overnight carry and next-day expiry

An independent comparison started from the normally saved unrestricted reference. The typed MT58 editor selected level one with a recurring start at 23:58 and a duration of 10 hours 35 minutes, ending at 10:33 the next day. The selected record SHA-256 was `83e5af70c09bf544e691bf0b976da37b1494e4b8e519208d520118b430d406a0`. It received an application ACK, terminal clear and **Completed 02**; the terminal accepted the ordinary clock offer. No device clock was altered to arrange the comparison.

| Native observation | Measured terminal time, November 29 UTC | Paid local control | Free local control |
| --- | --- | --- | --- |
| Disabled reference | Before selected transfer | $0.25 prompt | Previously verified free route |
| Inside the carried next-day interval | 10:28:24 and 10:28:53 | No access | Complete local outpulse |
| After the configured 10:33 expiry | 10:34:07 and 10:34:34 | $0.25, exact reference image | Complete local outpulse |
| Disconnected restart after expiry | 10:35:21 and 10:35:49 | $0.25, exact reference image | Complete local outpulse |

The device remained normally on hook across expiry without another download or restart between the active and expired observations. The selected 26-byte record was retained exactly in both the ordinary and disconnected saved states, with the disabled record absent. An additional ordinary selected restoration of the original disabled record received its own ACK and terminal clear, displayed Completed 02, retained the original bytes and repeated the exact paid prompt and free outpulse. All three native runs exited normally and the coin counters remained unchanged. There was no payment input, external voice route or answer.

This verifies active after-midnight carry and ordinary next-day expiry for the tested schedule, not an observed activation on the preceding evening or uninterrupted traversal of midnight. The isolated PostgreSQL/native comparison and three exact duration editor regressions passed, four tests with zero failures or skips. Other overnight boundaries and physical hardware remain open.

## Repeating the host bench

The opt-in `NativeServiceRestrictionBenchTests` integration test requires a fresh isolated PostgreSQL database, a new empty evidence directory supplied as `COINLINE_NATIVE_RESTRICTION_RUN_DIR`, and a fictional independent wire identity supplied as `COINLINE_NATIVE_RESTRICTION_WIRE_ID`. The test creates a loopback listener on an available port and writes `ready-enabled.json` with the selected batch and digest. After observing the first acknowledgement, the operator can release the separate disabled batch by placing `disable.ready` in the evidence directory. Set `COINLINE_NATIVE_RESTRICTION_PHASE` to `enabled` or `disabled` for a single-stage bench; the default is `both`. A `stop.ready` file terminates a waiting bench without claiming the unfinished stage. The test does not start an emulator, modify the shared Manager, send media or call an external service. It is skipped in normal CI.

For the independent daily-window comparison, `NativeServiceRestrictionWindowBenchTests` instead uses `COINLINE_NATIVE_RESTRICT_WINDOW_RUN_DIR` and `COINLINE_NATIVE_RESTRICT_WINDOW_WIRE_ID`. Starting from the exact disabled record, wait for the actual terminal's ordinary download prompt before writing `window.json` with integer `hour`, `minute` and `durationMinutes` (four to ten minutes, without crossing midnight), then create `window.ready`. The listener reports the exact selected digest and batch in `ready-window.json`. Measure the terminal's own clock and both paid/free controls before and after expiry. Release `observed.ready` only after the independent observations meet the expected gates. This short bench limit is not an editor restriction; ordinary supported schedules retain their documented duration range.

The level-two comparison uses `NativeServiceRestrictionLevelTwoBenchTests`, `COINLINE_NATIVE_RESTRICT_LEVEL_TWO_RUN_DIR` and `COINLINE_NATIVE_RESTRICT_LEVEL_TWO_WIRE_ID`. The listener writes `ready-level-two.json`. Verify the ordinary disabled reference, selected level-two receipt, actual coin access and independent retained restart before releasing `observed-level-two.ready`. The listener then writes `ready-restored.json` for the exact original record. After the normal restoration and repeated coin and free controls, release `observed-restored.ready`. No card or payment provider is required by this coin-only test.

The level-four comparison uses `NativeServiceRestrictionLevelFourBenchTests`, `COINLINE_NATIVE_RESTRICT_LEVEL_FOUR_RUN_DIR` and `COINLINE_NATIVE_RESTRICT_LEVEL_FOUR_WIRE_ID`. Follow `ready-reference.json`, `ready-restricted.json`, `ready-marked.json` and `ready-restored.json` in sequence. Independently verify the exact reference, denial and retained denial, marked free route and retained marked route, and final restoration before releasing the corresponding `observed-reference.ready`, `observed-restricted.ready`, `observed-marked.ready` and `observed-restored.ready` gates. Never release a positive gate for an unobserved behavior. The last batch contains the two original records only.
The ordinary screening comparison uses `NativeServiceRestrictionScreeningBenchTests`, `COINLINE_NATIVE_RESTRICT_SCREENING_RUN_DIR`, `COINLINE_NATIVE_RESTRICT_SCREENING_WIRE_ID` and `COINLINE_NATIVE_RESTRICT_SCREENING_REFERENCE`. The reference path must contain the reviewed synthetic 3,061-byte MT92 record matching the recorded digest, not a live or customer table. The separate synthetic editor regression does not require this file. Use the same four ready and observed gates as the key comparison, but manually enter the local-only destination; the final selected restore contains MT92 and MT58. Only release a gate after the corresponding actual behavior and retained-state observations.
The mixed-panel graphical choice comparison uses `NativeServiceRestrictionGraphicalChoiceBenchTests`, `COINLINE_NATIVE_RESTRICT_GRAPHICAL_RUN_DIR` and `COINLINE_NATIVE_RESTRICT_GRAPHICAL_WIRE_ID`. The first selected batch contains three graphical records and disabled MT58. Observe all four acknowledgements and a normal retained restart. Verify that the authored menu and exact free local choice genuinely function before releasing the reference gate. The next selected batches contain only MT58 and MT133 respectively. Repeat each control from normally saved state with matched first-hook timing. Restore only the exact original MT58 and MT133 and repeat the original choice after restart. No payment or external voice service is necessary.
The overnight comparison uses `NativeServiceRestrictionOvernightBenchTests`, `COINLINE_NATIVE_RESTRICT_OVERNIGHT_RUN_DIR` and `COINLINE_NATIVE_RESTRICT_OVERNIGHT_WIRE_ID`. Start from the exact disabled record and verify the ordinary paid baseline. After `ready-listener.json`, select an upcoming next-day `endHour` and `endMinute` in `window.json` and release `window.ready`. The test fixes the preceding daily start at 23:58, calculates the exact duration, rejects a full-day or non-crossing interval and reports the selected record digest. Independently observe the native clock and active/expired paid and free controls without another transfer. After a disconnected retained restart, release `observed-window.ready` to receive the exact original disabled restoration. Release `observed-restored.ready` only after its separate actual ACK, final controls and retained bytes have been checked.