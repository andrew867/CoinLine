# Terminal discount reference review

In a later-profile configuration, open MT93 and select one of its ten discount rates. Choose **Review references** before changing a discount. Published and draft configurations can both be reviewed with table-record read permission.

The review distinguishes two configured ways to reference the same discount:

| Record | Selection | Displayed reference |
| --- | --- | --- |
| MT134, later card acceptance | A one-based embedded discount number. Zero disables it. | Recognized magnetic or stored-value card range position and saved number. |
| MT152, discount and holiday schedule | A zero-based discount index and a separate zone payment selection. | Day group, period, zone, saved index and coins/cards selection. |

An MT134 number of 10 and an MT152 index of 9 both refer to discount 10. Disabled or empty scheduled periods retain their stored selections where distinguishable from a cleared byte; out-of-range and reversed time windows are shown as unreviewed. Configured references are not necessarily active for a particular call. Other call rules, conflicting period order, card eligibility and discount settings may affect selection.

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

## Native second-period controls and preview limitation

Four independent MT152-only records retained the same holiday date, local coin discount reference and base tariff. Each received application acknowledgement, terminal clear, a closed session and **Completed 02**. Each exact edited record remained in saved storage after normal exit. The terminal calendar was the same observed Sunday selected as a recurring holiday. The first period was configured with payment disabled and the second with local coins enabled.

| First period | Second period | Actual observed local clock | Remaining after one dime |
| --- | --- | --- | ---: |
| 00:00 to 24:00 | 22:00 to 08:00 | 04:53 | $0.15 |
| 00:00 to 00:00 | 22:00 to 08:00 | 05:00 | $0.15 |
| 00:00 to 00:00 | 00:00 to 08:00 | 05:12 | $0.15 |
| 00:00 to 01:00 | 02:00 to 08:00 | 05:24 | $0.15 |

The normal initial prompt remained 25 cents and the neighboring 50-cent prompt was unchanged in every observation. All dimes were refunded; there was no card, outgoing voice or collection. The predicted 10-cent remainder was not observed. The positive native gates failed and were not released merely because the records had been acknowledged. The last control followed the documented daily ordering constraint, so neither midnight wrapping nor the equal first-period times alone explain the result. The precise reason that the configured second period was not applied remains unqualified.

An additional independent control moved the same 02:00 to 08:00 local coins-only window and discount reference to the first holiday period, with the second period inactive. All holiday dates, other day categories and unrelated bytes were retained. The selected MT152 received application acknowledgement, terminal clear, a closed session and **Completed 02**. At an observed terminal clock of 05:58 to 05:59 on the same date, the actual initial prompt was 25 cents and the remainder after one dime was still 15 cents. The 50-cent neighbor was pixel-identical to the earlier control. The exact edited schedule was retained twice in saved storage after normal exit, and the dime was fully refunded without any outgoing voice call or collection. The exact editor test passed; the actual positive observation gate failed and was not released. The mismatch is therefore not confined to the second period in this tested holiday configuration.

## Native all-day holiday control

An independent selected update started from that exact retained first-period record. Only the first holiday start hour and end hour changed, from 02:00 to 08:00 to 00:00 to 24:00; the date, coins-only selection, discount index, inactive second period and other bytes remained unchanged. The selected record received MT14, terminal clear, a closed session and **Completed 02**. At the actual observed terminal clock on the same holiday, the initial prompt stayed at 25 cents but the remaining amount after the dime was 10 cents. The 50-cent neighbor was unchanged and the dime was completely refunded. There was no voice outpulse or collection. The exact edited record was retained twice after normal exit.

| Observed holiday selection | First period | Second period | Remaining after one dime |
| --- | --- | --- | ---: |
| Partial-day first period | 02:00 to 08:00, coins | Inactive | $0.15 |
| All-day first period | 00:00 to 24:00, coins | Inactive | $0.10 |

An independent disconnected restart from the normally saved state repeated the 25-cent initial prompt, 10-cent remainder and unchanged 50-cent neighbor. The remainder and neighbor matched the preceding observations pixel-for-pixel, the exact schedule was retained twice, and the additional dime was fully refunded. The native terminal exited normally in both runs. The isolated PostgreSQL and exact editor tests passed (two passed, none skipped).

This establishes all-day first holiday selection and retained behavior on the tested graphical profile, not the precise reason that partial-day selections failed. It does not establish selection at boundaries, other ordinary day windows, payment applications, connected-call continuation or physical equipment.

## Native ordinary Sunday partial-day control

An independent comparison began with the exact retained, previously restored ordinary Sunday schedule, with the holiday date reverted and first Sunday period already verified at 00:00 to 24:00. Only the Sunday start and end hours changed to 02:00 and 08:00. The local coins-only selection, discount reference, other day categories and inactive second period remained unchanged. The selected MT152 received its application acknowledgement, terminal clear, a closed session and **Completed 02**. The actual observed terminal clock was 06:30 to 06:31 on the ordinary Sunday. The initial prompt remained 25 cents, but the remainder after one dime was 15 cents instead of the previously observed 10 cents. The 50-cent neighboring quote was pixel-identical, the dime was fully refunded, no outgoing voice or collection occurred and the exact edited schedule was retained twice after normal exit. The exact editor test passed; the positive native observation gate failed and was not released.

The nonselection of the tested bounded-hours window is therefore not isolated to holiday matching or to the second period. The positive all-day Sunday and holiday comparisons are distinct from the negative 02:00 to 08:00 controls. The precise cause, other bounded windows and other day categories remain unverified.

CoinLine therefore distinguishes configured references from terminal selection. The preview does not assume wrapping for reversed intervals or precedence for conflicting daily ordering. Ordered second-period and partial-day first-period candidates remain inspectable with explicit unqualified-selection warnings. No imported record is rewritten by this review. Verify the particular target before using these discounts for charging.
