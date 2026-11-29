# International destination rate reference qualification

An independent graphical Multi-pay terminal retained a known 604-byte MT151. The native editor round-tripped the complete record unchanged. Destination prefixes 44 and 33 originally referred to encoded rate code 4 (MT73 index 32); prefix 212 independently referred to code 6 (MT73 index 34). The three actual disconnected and selected-baseline quote observations established distinct prices before the edit. An unrelated archived rate table was not used as proof of the current prices.

The selected edit changed one byte, offset 270, for destination row 89 from code 4 to code 6. The other 603 bytes, including country prefixes, fallback, reserved fields and other destination references, were unchanged. Both separately queued MT151-only batches received application acknowledgement, terminal clear, closed session and **Completed 02**.

| Observed initial charge | Selected reference | Selected edited record |
| --- | ---: | ---: |
| Destination prefix 44, edited row | $0.75 | $0.45 |
| Destination prefix 33, unchanged original-rate control | $0.75 | $0.75 |
| Destination prefix 212, unchanged alternate-rate control | $0.45 | $0.45 |

The first post-reference target attempt displayed no access. That call began while a separate terminal management relay was still engaged. The exact record remained in saved storage, and an independent quiet disconnected restart returned to service and displayed the original 75-cent target quote. The edited comparison was started only after the observed management relay had released and the terminal was in normal closed service. Both unchanged controls produced pixel-identical quote screenshots to their prior successful observations; the edited target matched the alternate 45-cent control pixel for pixel.

No coins or cards were inserted, the handset was replaced after every quote, and no outgoing voice call occurred. The two focused real selected-host and exact editor tests passed. The edited digest `98441dd835ddd92d9c46769dbed0b7b07c0f16e8c745eb3a0c0d2ce47eafd24d` was retained exactly after normal exit and an independent disconnected warm start. After restart, the target 45-cent quote and unchanged 75-cent neighbor were both pixel-identical to the immediate edited observations. This establishes the selected country-rate reference, independent initial quote behavior and persistence on the tested profile. Fallback behavior, additional prefixes, metered continuation, other profiles and physical equipment remain separate acceptance requirements.
