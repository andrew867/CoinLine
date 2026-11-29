# Terminal discount reference review

In a later-profile configuration, open MT93 and select one of its ten discount rates. Choose **Review references** before changing a discount. Published and draft configurations can both be reviewed with table-record read permission.

The review distinguishes two ways the terminal selects the same discount:

| Record | Selection | Displayed reference |
| --- | --- | --- |
| MT134, later card acceptance | A one-based embedded discount number. Zero disables it. | Recognized magnetic or stored-value card range position and saved number. |
| MT152, discount and holiday schedule | A zero-based discount index and a separate zone payment selection. | Day group, period, zone, saved index and coins/cards selection. |

An MT134 number of 10 and an MT152 index of 9 both refer to discount 10. Disabled or empty scheduled periods retain their stored selections where distinguishable from a cleared byte; invalid time windows are shown separately from configured periods. Configured references are not necessarily active for a particular call. Other call rules, overlapping periods, card eligibility and discount settings may affect selection.

Only saved records in the selected configuration revision are reviewed. Incompatible or duplicate records are reported separately from missing records. The earlier MT93 layout does not expose the later discount worksheet and does not use this review. The response does not expose card prefixes, validation keys, raw records or other configurations.

The configuration review also identifies out-of-range embedded card discount numbers, missing MT93 for recognized card discount references, and unrecognized indices in enabled, valid scheduled periods. These advisories do not change records or schedule deliveries.

The encoding and reference behavior are covered by unit cases, with configuration scope and permissions checked against PostgreSQL and selected-row behavior checked in the WebUI. This does not establish terminal use of an edited discount. Qualify actual card and scheduled discount application separately on each applicable terminal family.

## Native coin-only schedule qualification

An independently retained 95-byte MT152 record matched the reviewed reference exactly. The all-day Sunday interval was left intact. For the isolated comparison, an inactive synthetic discount template was configured with an ordinary local charge of 80 percent of the normal rate. All payment selections in the baseline schedule were disabled. A selected MT93 and MT152 batch received both application acknowledgements, terminal clear, a closed session and **Completed 02**. The only subsequent change was the Sunday local payment selector from disabled to coins, which changed one bit in MT152. The edited MT152-only batch also received application acknowledgement, terminal clear, closed session and **Completed 02**. The actual native calendar showed Sunday at both price observations.

| Observed terminal behavior | Disabled schedule | Coins-only schedule |
| --- | ---: | ---: |
| Initial local payment prompt | $0.25 | $0.25 |
| Amount requested after one dime | $0.15 | $0.10 |
| Independent home-national payment prompt | $0.50 | $0.50 |
| Actual dime refund on hangup | $0.10 | $0.10 |

The changed remaining amount is consistent with the configured 20-cent local charge after coin payment selection. The initial payment prompt did not change. The unchanged neighbor screenshots were pixel-identical. No card was inserted, no outgoing voice call occurred, and neither comparison collected a coin. The exact edited schedule and synthetic discount reference remained in saved storage after normal exit. An independent disconnected restart on the same observed Sunday repeated the initial 25-cent prompt, 10-cent remaining amount after a dime, unchanged 50-cent neighbor and full refund. Both the remaining-amount and neighbor screenshots exactly matched the prior edited observations, and the edited schedule was retained. The isolated PostgreSQL integration and exact editor test passed (two passed, none skipped).

These results establish the observed coins-only Sunday schedule selection and the initial-period payment adjustment on the tested graphical profile. They do not establish actual connected-call collection, additional-period discounts, card application behavior, other days, holiday or overnight transitions, or physical equipment acceptance.

## Native recurring holiday selection and restoration

A separate selected update began from the exact retained Sunday schedule above. The actual terminal calendar was November 29, a Sunday. One existing November holiday changed from day 11 to day 29. Only that one date byte changed; the ordinary Sunday all-day coin discount, the all-day holiday period with payment disabled, the linked charge percentage and all other settings stayed intact. The selected holiday record and subsequent exact restoration each received application acknowledgement, terminal clear, closed session and **Completed 02**.

| Actual observation on the same calendar date | Ordinary Sunday reference | Date selected as holiday | Original record restored |
| --- | ---: | ---: | ---: |
| Initial local prompt | $0.25 | $0.25 | $0.25 |
| Remaining after the same dime | $0.10 | $0.15 | $0.10 |
| Unchanged home-national quote | $0.50 | $0.50 | $0.50 |

The holiday period overrides the ordinary Sunday discount on the tested profile. The restored remaining-amount screenshot exactly matched the original discounted observation. The neighbor was unchanged, and the test coins were refunded rather than collected. The exact holiday record and restored reference were each retained after normal exit. An independent disconnected restart from the holiday state repeated the 15-cent remaining amount and 50-cent neighbor pixel-for-pixel on the observed date, with another full dime refund. The actual isolated PostgreSQL and exact editor tests passed (two passed, none skipped). No card or outgoing voice call was involved. This establishes recurring holiday matching for an actual observed date and restoration; it does not establish behavior at the calendar rollover, overlapping or overnight interval transitions, additional-period billing or physical equipment.
