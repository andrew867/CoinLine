# International destination rate reference qualification

An independent graphical Multi-pay terminal retained a known 604-byte MT151. The native editor round-tripped the complete record unchanged. Destination prefixes 44 and 33 originally referred to encoded rate code 4 (MT73 index 32); prefix 212 independently referred to code 6 (MT73 index 34). The three actual disconnected and selected-baseline quote observations established distinct prices before the edit. An unrelated archived rate table was not used as proof of the current prices.

The selected edit changed one byte, offset 270, for destination row 89 from code 4 to code 6. The other 603 bytes, including country prefixes, fallback, reserved fields and other destination references, were unchanged. Both separately queued MT151-only batches received application acknowledgement, terminal clear, closed session and **Completed 02**.

| Observed initial charge | Selected reference | Selected edited record |
| --- | ---: | ---: |
| Destination prefix 44, edited row | $0.75 | $0.45 |
| Destination prefix 33, unchanged original-rate control | $0.75 | $0.75 |
| Destination prefix 212, unchanged alternate-rate control | $0.45 | $0.45 |

The first post-reference target attempt displayed no access. That call began while a separate terminal management relay was still engaged. The exact record remained in saved storage, and an independent quiet disconnected restart returned to service and displayed the original 75-cent target quote. The edited comparison was started only after the observed management relay had released and the terminal was in normal closed service. Both unchanged controls produced pixel-identical quote screenshots to their prior successful observations; the edited target matched the alternate 45-cent control pixel for pixel.

No coins or cards were inserted, the handset was replaced after every quote, and no outgoing voice call occurred. The two focused real selected-host and exact editor tests passed. The edited digest `98441dd835ddd92d9c46769dbed0b7b07c0f16e8c745eb3a0c0d2ce47eafd24d` was retained exactly after normal exit and an independent disconnected warm start. After restart, the target 45-cent quote and unchanged 75-cent neighbor were both pixel-identical to the immediate edited observations. This establishes the selected country-rate reference, independent initial quote behavior and persistence on the tested profile. Additional prefixes, metered continuation, other profiles and physical equipment remain separate acceptance requirements.

## Explicit destination fallback qualification

The exact retained edited record from the country-reference trial was opened unchanged. The native editor prepared a reference with destination prefix 44 set to explicit fallback code 100, the fallback action set to **Use default rate**, and default code 4, whose 75-cent initial quote had already been observed independently. A second revision changed only the two fallback-action bits from the default mode to **Reject the call**, leaving the same destination entry, default code, other destinations and reserved bits intact.

Both selected MT151-only records received application acknowledgement, terminal clear, closed session and **Completed 02**. Each native quote test began after a separately observed management relay release and normal closed service.

| Actual initial outcome | Use default rate | Reject the call |
| --- | --- | --- |
| Explicit fallback target, prefix 44 | $0.75 | No access to that number |
| Neighbor with a specific code, prefix 33 | $0.75 | $0.75 |

The target's default-rate quote and both neighbor screenshots exactly matched the previous 75-cent reference. The denial was unchanged in two successive native observations. The handset was replaced after each control, with no payment, outgoing voice or external call. The focused real selected-host and exact editor tests passed (two passed, none skipped). The edited 604-byte record `f250c78218a9ab8d7a5029e26040b79c50633fd3507c6246caadf645bbce3e78` remained in saved storage after normal exit and an independent disconnected restart. The restarted target denial and unchanged 75-cent neighbor were both pixel-identical to the edited observations. This establishes explicit code 100 fallback selection of the default and reject modes and their retained behavior, not implicit unmatched destinations, host-rated fallback or physical equipment.

## Explicit destination fallback to host rating

Two independent isolated graphical terminal runs began from the known reject-mode record above. The editor changed only the fallback-action bits to **Ask CoinLine**. Both selected MT151-only transfers received an application acknowledgement, terminal clear, a closed session and **Completed 02**. The explicit fallback destination, default rate and all unrelated bytes were retained.

The first run sent a genuine international MT63 but the host plan contained only exact rules for the complete dialed number forms. This profile reported a six-digit international rate key rather than the complete destination. The host correctly returned an unknown-prefix denial and the terminal displayed its unavailable-rate prompt. The positive integration assertion failed, and that result was retained. The subsequent independent run used a paid rate for the exact observed key instead of either full-number form.

| Verified result | Exact observed rate key |
| --- | --- |
| International MT63 | One actual request, six-digit key, international indicator set |
| Host decision | Allowed, $0.90 initial charge |
| Actual MT64 | Rate information 1; 90 cents for 60 seconds, then 30 cents for 60 seconds |
| Terminal display | Wait for rating, followed by $0.90 |
| Unchanged specific-rate neighbor | $0.75, pixel-identical to prior controls |
| Additional host requests from the neighbor | None |

The isolated PostgreSQL-backed selected-host and exact editor tests passed (two passed, none skipped). There was exactly one new rate-response audit in the corrected run. The terminal was placed on hook after each observation and exited normally without payment or an outgoing voice call. Saved storage contained exactly one copy of the edited 604-byte record with SHA-256 `fdb5eedbcb742b7525233443cee161201beb5208750e6f98f5573848d6fbe5d2` and no copies of the previous reject-mode record. This establishes explicit host fallback, the initial quote, the transmitted subsequent-minute terms and retention. It does not establish a host quote after a further restart, subsequent-minute charging during a connected call, implicit no-match behavior or physical equipment compatibility.
