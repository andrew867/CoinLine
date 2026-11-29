# Two-line text advertising qualification

An independently installed MTR 1.9 Multi-pay terminal received two separately queued, selected MT29 records through ordinary Craft force downloads. The record editor and distribution path used the same 481-byte format as the console. The shared Manager and its assigned terminals were not used.

## Record and application results

| Evidence | Baseline | Single-cell edit |
| --- | --- | --- |
| First advertisement | Cafe CoinLine | Café CoinLine |
| Second advertisement | Welcome | Welcome |
| Static duration per slot | 500 ticks | 500 ticks |
| Encoded SHA-256 | `0ae78a54096ba4b1a9c6d2fc3434d42651e0eaad9f16b84d5a2539c5d5aa397f` | `a80b534834494c42668c9228d2a2b1320a43dd367c6ae139ccff329d6c7f92f0` |
| Native application result | MT14 ACK; terminal clear; closed session | MT14 ACK; terminal clear; closed session |
| Panel result | Completed 02 | Completed 02 |

The editor read and saved each complete record unchanged. The revision changed precisely one byte at record offset 8, from ASCII `e` to display cell `A6`. The other 480 bytes, including durations, second message, end marker and unused slots, remained identical. Both queued batches contained MT29 only and retained their original identities.

## Visible behavior

The baseline displayed both messages on the second line beneath Please lift receiver, and both rotated again after a normal restart. After the second selected download, the actual display cell stream contained the edited `A6` character at the expected position; Welcome continued to appear unmodified.

The two complete 1,280 by 900 native display screenshots for the first message differed only within the fourth character of the lower line. The replacement rendered the accent above the letter. The edited rotation also persisted through another independent normal warm start with no Manager listener available. All three native runs exited normally. No voice call or payment was attempted.

This establishes the observed acute-accent character, unchanged surrounding content and retained text rotation on the tested earlier two-line profile. It does not qualify every Western character, scroll or flash mode, other display profiles, or physical equipment.

## Repeating the host bench

The opt-in `NativeTextAdvertisingBenchTests` uses the existing selected-record host observer. Provide a fresh isolated PostgreSQL connection, an empty `COINLINE_NATIVE_TEXT_AD_RUN_DIR` and an independent fictional `COINLINE_NATIVE_TEXT_AD_WIRE_ID`. The test prepares the baseline and writes `ready-baseline.json`. Operate the terminal normally and verify both complete advertisements after its receipt. Place `edit.ready` in the evidence directory to queue the single-cell revision; `ready-edited.json` identifies its batch and digest. The observer requires matching stored bytes, application ACK, terminal clear and closed session on each original batch. A separate physical-input display capture is necessary to establish rendering and retained behavior.

The native observer and independent byte-preservation test both passed. The actual visual checks described above were separately inspected; they are not implied by host test success. Normal CI does not launch a terminal.

## Native on-hook display mode comparison

An independent earlier two-line Multi-pay terminal received a 481-byte static reference rotation with eight visible messages and a ninth zero-duration alternate partner. The typed mode edit changed exactly five independent slot attribute bytes, selecting scroll in, scroll out, combined scrolling, flash and alternate. All durations, text, spare bytes and end markers remained identical. The reference, edited record and exact original restoration were each delivered on their own selected MT29-only batch, acknowledged and cleared; the terminal displayed Completed 02 each time.

The acceptance test parsed actual recorded printable 20-cell on-hook display samples, checking raw bytes against displayed text, chronological order and ordered contents rather than accepting an empty completion marker. It validated two complete static rotations from 89 samples, all edited modes from 320 samples, all retained modes after a disconnected restart from 398 samples, and two restored static rotations from 63 samples. Independent analysis of the edited and restarted samples located all 19 distinct intermediate states in order for each of the four scrolling transitions, with the corresponding full endpoints. Flash showed text, blank and text; alternate showed its first text, second text and first text. The zero-duration partner did not appear as a standalone static slot in the reference or restoration.

The browser playback model is covered by a separate matched synthetic sequence regression. Exact phase timing was not measured in emulated-frame terms in this comparison, and retained record bytes were not independently read back. No caller input, payment or outgoing voice call was made. All three native processes exited normally. The selected native and verifier tests passed without skips. This establishes the six on-hook display sequences for the tested earlier profile, not off-hook advertising, other glyphs, physical equipment or exact animation timing.
