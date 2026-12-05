# Collection policy references on terminal uploads

## Review the configuration before downloading

The table-set detail and configuration setup wizard include a **Call record and statistics collection** review. It separately identifies MT34 and MT35 as included with a recognized layout, absent, or present with an unrecognized layout. Absence does not mean disabled or a zero threshold. A valid MT34 shows the statistics interval and count threshold, the carrier-statistics setting, the optional CDR mode, the optional threshold and the stored phone-local window. A valid MT35 shows the separate normal call-record threshold used outside that optional window.

The review identifies excluded local coin calls, inconsistent collection controls, unrecognized optional mode combinations and missing or nonpositive thresholds without predicting when a phone will call in. Operators with record access can open an included MT34 or MT35 directly from the saved set; pending editor changes prevent navigation. The setup preview shows the same values without altering the copied records. These are candidate settings only, not confirmation of downloaded, activated or historically effective configuration.

The review is covered by focused protocol and configuration tests, four real PostgreSQL integration tests, and browser component tests for the table-set and setup pages. The production Web build also passes.

## References after receipt

Call and carrier statistics reports (MT56, MT57 and MT71) now include a reference to the most recent retained terminal-acknowledged MT34 before the manager received the report. Call details also include the MT34 optional logging policy and the independently acknowledged MT35 normal record-count threshold.

The reference is selected for the specific phone from a successful application acknowledgement, with a source download link and the recorded acknowledgement time. Queued or unrelated-phone records, current assignments and acknowledgements after receipt are not substituted. A later transfer without a retained acknowledgement is explicitly identified as uncertain. Missing, incompatible, ambiguous and permission-restricted references have separate states.

The MT34 reference shows the stored collection schedule, statistics threshold, carrier enable, raw flags, and the optional CDR mode, window and threshold. The profile-dependent combined-summary bit is identified without inferring its meaning from record length. MT35 shows the normal upload threshold. No raw table bytes are returned by these references, and viewing them requires read access to Downloads and Table records in addition to access to the upload.

These are receipt-time references, not proof of historical collection settings. The phone's own clock, previous configurations or unobserved changes can affect a period. Actual report timestamps, counters, and call charges and collections remain unmodified.

## Independent earlier-profile collection qualification

An isolated earlier Multi-Pay configuration without MT34 or MT35 had no retained uploads after previous locally connected calls. A separate configuration preserved all eleven assigned record digests and added reviewed MT34 and MT35 records. The native editor selected completed-call optional logging, an optional count threshold of one and a normal count threshold of one, preserving the other collection settings. The terminal acknowledged all thirteen records during cold INSTALL and returned to service after restart.

One synthetic quarter paid the exact local call; the local CO remained answered for 20 emulated seconds before normal hook replacement. No CDR reached the Manager during a 180-second on-hook observation, although the terminal made a separate callback dialogue. Normal Craft call-record collection subsequently displayed **Call records present**, started the NCC call and finished with **Completed 00**. The Manager persisted one genuine MT53 with local classification, coins, an exact test destination, terminal-reported duration 21 seconds, 25 cents charged and 25 cents collected. The native diagnostic captured a CRC-matched MT5 receipt body with the same sequence and an EOD marker; its final delimiter was not retained in that diagnostic. Raw stored upload bytes were empty, and the terminal cleared and returned to service. A separate warm run from that saved post-upload state reached the same Craft option, displayed **No call records**, and the retained upload count remained one.

This establishes changed-policy call-record creation and ordinary manual upload on the earlier emulator. It does not establish automatic count-triggered upload, changed carrier-statistics counters, a card CDR or physical-terminal acceptance. No external call was made.

## Independent later-profile full logging qualification

In a draft MT34, choose **Normal calls only** or **All call attempts** under Optional CDR logging. The latter is intended to record even an abandoned off-hook attempt with a keypad input. Configure the phone-local optional logging window and threshold separately from carrier statistics and the MT35 normal threshold.

An independent graphical terminal test opened a known retained 19-byte MT34, confirmed an unchanged save, and prepared a common full-day optional window. The two tested records differed only in the optional mode bit. Each was delivered as a separate selected MT34-only batch, with the application ACK, terminal clear and **Completed 02** observed.

| Observed control | Normal calls only | All call attempts |
| --- | --- | --- |
| Queue before the attempt | No call records | No call records |
| Physical input | Pickup, one digit, hang up | Same input |
| Ordinary call-record check | No call records | Terminal prompted to upload CDRs |
| Persisted new records | 0 | 1 genuine MT53 |

The initial existing queue was drained using the ordinary Craft upload; the Manager retained 22 records before the reference attempt. The reference count remained 22, including after the explicit call-record check. With full logging enabled, the terminal's own upload prompt led to **Completed 00** and the count became 23. The new combined CDR was decoded as Abandoned, Coins, one second of terminal-reported duration, with zero charge and zero collection. No dialed digits were reported in the decoded CDR; the panel had shown the single entered digit. The stored raw payloads were empty. A subsequent call-record check reported **No call records**. No caller voice outpulse, external call or payment occurred.

Both records were retained byte-for-byte after normal exit. An independent disconnected restart of the edited state reproduced the same single-digit screen and the terminal's CDR upload prompt. The upload was declined on that disconnected copy, so no additional host receipt is claimed. Two focused tests ran against real isolated PostgreSQL and the native terminal, including the no-op and single-bit checks. This establishes the effect and retained activation of the full logging setting on the tested graphical profile. Changed carrier statistics, the other optional filters, window boundaries, autonomous thresholds and physical terminals remain separate qualifications.

## Native MT32 collection window observation

The graphical editor opened an exact 33-byte retained MT32 and preserved all timing pairs and reserved words. A common collection start, an upload threshold of one and two configured timestamp entries were used in two selected MT32 transfers. The records differed only in the collection-days byte, zero for the reference and one for the edited record. Both transfers received the native application acknowledgement, terminal clear and **Completed 02**. After normal exit, the retained edited record matched exactly and the disabled record was absent.

Both phases accepted ordinary clock offers from an isolated test Manager. Independent read-only terminal calendar and epoch observations established the controlled collection windows; these are test calendar values, not inferred wall-clock times. One reserved rate request in each phase reached the Manager, yielding two actual persisted requests and two response audit events. The handset was replaced without a payment or outgoing voice call. No MT37 was received during the disabled reference window or after both enabled checkpoints at 12:02 and 12:04. The last native calendar observation was 12:06:17.

The positive report assertion failed. A separate earlier genuine MT37 receipt establishes decoding, but this test does not establish autonomous collection or reporting with the edited configuration. The timestamp entries are not established as upload triggers; the enabled trial did not span the entire configured one-day collection interval.

An independent warm run retained the edited MT32 unchanged, downloaded only an MT35 routine-time change, and returned to normal closed service. During a 120.1-second input-free idle window the device made one distinct, CRC-valid routine MT8 at its programmed 12:11 time. The connection closed normally. There were no MT37 records before refresh, before routine contact or after routine contact. The selected routine record and unchanged MT32 were both retained after normal exit. This excludes a pending report delivered by that same-day routine contact; it does not exclude a report that becomes eligible after the collection period ends.

A further independent warm run used the same retained MT32 and an ordinary forward clock offer just before the next day's 12:00 collection start. A selected MT35 update programmed 12:02. Actual calendar and epoch observations showed normal closed service before 12:00 and one distinct, CRC-valid scheduled MT8 within a 165.1-second input-free window. No MT37 was received before or after the contact; the positive assertion again failed. Both records persisted after normal shutdown. This was a forward clock correction, not a continuous 24-hour observation. It does not prove that the collection interval elapsed under uninterrupted operation. Collection activation, full-day rollover, histogram boundary behavior, counters under controlled timing and physical equipment remain unqualified.
