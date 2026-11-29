# Coin validation and duplicate denomination qualification

The MT50 editor separately exposes a coin slot's value, volume, validator window and acceptance setting. More than one slot may represent the same denomination on a particular calibrated validator. Turning off one row is not equivalent to turning off that whole denomination. The configuration-set review now identifies partly disabled denominations and the remaining enabled acceptance slots. It does not change those settings automatically.

An independent graphical Multi-pay terminal used an exact retained 105-byte MT50 with two calibrated ten-cent channels, one-based slots 3 and 7. The original record round-tripped without any change. A first test disabled only the acceptance bit of slot 3, leaving its window and the alternate row intact. A second test disabled both acceptance settings and both windows for the two dime rows. The latter changed only bytes 67 and 71; coin values, volumes, other channels, thresholds and reserved bits were preserved.

All three original selected MT50-only batches received the application acknowledgement, terminal clear, closed session and **Completed 02**.

| Actual panel observation | Original | One acceptance bit off | Both dime channels and windows off |
| --- | ---: | ---: | ---: |
| Local initial rate | $0.25 | $0.25 | $0.25 |
| After one physical dime input | $0.15 remaining | $0.15 remaining | $0.25 remaining |
| After a subsequent physical nickel input | $0.10 remaining | $0.10 remaining | $0.20 remaining |
| Escrow refunded on handset replacement | 15 cents | 15 cents | 5 cents |
| Cashbox collection | 0 | 0 | 0 |

The one-slot change did not disable dime acceptance either immediately or after an independent disconnected restart. This does not prove which of the two calibrated channels was selected, nor does it prove that the individual acceptance flag is ignored. The complete same-value window and acceptance edit did deny dime credit while leaving the nickel control and original initial charge unchanged. The retained physical counters show only five additional refunded escrow cents for the latter test. No external voice call, connected call or payment collection occurred, and the terminal returned to service.

The selected-host tests and native panel observations are distinct. The byte-preservation and selected-host assertions passed for the reference, the one-slot edit and the coherent both-channel edit. The review regression verifies the partly disabled finding and its absence when both same-value channels are coherently enabled or disabled.

The independent disconnected restart of the both-channel edit retained the exact edited 105 bytes, but unexpectedly credited the dime again: the same 25-cent call showed 15 cents after the dime and 10 cents after the nickel, with 15 cents refunded and zero collection. Thus immediate denomination control is verified, while retained activation is not. The validator's active window configuration and restart lifecycle need separate review; the result is not evidence of a failed table transfer or corrupt stored payload. Per-channel acceptance in a duplicate calibration, other coin values, other configurations and physical equipment remain unqualified.
