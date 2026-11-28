# Later compressed local exchange qualification

The 203-byte MT139 record contains a three-digit area code and four two-bit rate indices in each of 200 bytes. The editor opened a known installed record, preserved its complete bytes on an unchanged save, and changed one exchange from index 1 to index 2. An independent byte comparison verified that all other 799 exchange indices remained unchanged.

| Check | Original | Edited |
| --- | --- | --- |
| Record length | 203 bytes | 203 bytes |
| Selected scope | MT139 only | MT139 only |
| Native application result | ACK, terminal clear, Completed 02 | ACK, terminal clear, Completed 02 |
| Retained payload | Exact original | Exact edited record, original absent |
| Edited exchange caller prompt | 25 cents | 25 cents |
| Adjacent exchange caller prompt | 25 cents | 25 cents |

The installed rate rows independently showed index 1 as a 25-cent fixed local charge and index 2 as 5 cents per minute. The two actual caller prompts remained 25 cents immediately after the edit and after an independent disconnected restart. No payment was inserted and no outbound voice call was placed. A matching paid local MT92 screening rule independently referenced index 1. This competing configured reference is consistent with the unchanged charge, but the actual route-selection precedence has not been established.

The native delivery and byte-preservation checks passed, not the exchange-driven pricing check. The saved-number review now warns when ordinary paid local screening and an exchange reference different rate rows. It does not predict which will win. The next native discriminator needs an ordinary local route for which the exchange lookup actually selects the tariff, followed by a one-index edit and an unchanged adjacent control.

The opt-in `NativeLocalExchangeBenchTests` ran against isolated PostgreSQL and the independent native panel, with two passing tests. The focused number review suite also passed 11 tests, the console component suite passed three, and the production web build passed. Physical equipment and other segment boundaries remain unqualified.
