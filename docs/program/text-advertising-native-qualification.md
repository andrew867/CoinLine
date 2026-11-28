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
