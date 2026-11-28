# Routine call-in configuration and evidence

Open a phone in the console and review its Routine call-in details panel. The panel distinguishes three independent observations:

- **Manager assignment:** the MT35 record in the currently assigned table set.
- **Last acknowledged record:** the latest retained successful MT14 for an MT35 version on that phone. A later failed or incomplete attempt is separately flagged.
- **Routine contact:** the latest retained, integrity-checked, non-retransmitted MT8 on the phone's current registered ID. A callback or an INSTALL request is not a routine-contact observation.

The panel shows the programmed call-in date and time, repeat interval, retry delay, call-record threshold and optional clock adjustment. The two-digit start year and phone-local clock are displayed as stored. The host does not infer a next UTC contact time or guarantee that the terminal used the schedule.

Open the assigned MT35 editor to review the native fields. For an active phone, an operator with table-set Add and table-record Update permissions can create a separate draft of the assigned set. The draft opens at MT35 and preserves existing record bytes until a field is edited. It does not modify the phone or prepare a transfer. Publish the reviewed copy. The selected-record delivery view preselects that phone and MT35 when it is valid, and requires explicit preview and confirmation; if MT35 is missing or invalid, it does not default to all records. A selected-record schedule is not a reassignment. To make the edit the desired configuration for future full downloads, review and apply the new assignment or use the selected-record assignment workflow.

Assigned settings require both table-assignment and table-record Read permission. The acknowledged record, batch links and pending counts additionally require Downloads Read; the routine contact requires Phone sessions Read. Restricted evidence is not returned.

## Acceptance record

| Workflow | Editor | Encoding | Terminal application ACK | Observed behavior |
| --- | --- | --- | --- | --- |
| Routine call-in details, MT35 | Phone-specific comparison, source links and separate draft creation in the native console | Existing 21-byte MT35 editor; clone preserves exact bytes | Read-only evidence distinguishes retained per-record ACK from a queued or uncertain transfer | Retained MT8 is distinguished from callbacks and retransmits. Independent graphical timing qualification below establishes one edited routine time, not every schedule or physical terminal. |

## Independent later-profile routine time qualification

A known retained 21-byte MT35 was opened and saved unchanged. The reference recorded a daily call-in time of 02:00:00. Its selected MT35-only delivery received the application ACK, terminal clear and **Completed 02**. A closed-cabinet, on-hook idle window covered 90.1 emulated seconds while the independently observed terminal clock was outside that scheduled time. No routine MT8 was received.

The editor then changed only the three start-time bytes to 23:12:00, leaving the date fields, repeat interval, retries, record threshold and adjustment unchanged. The second selected batch again received an application ACK, terminal clear and **Completed 02**. The terminal returned to normal service before the selected time. Its observed binary and calendar representations agreed, and the retained ordinary time-sync values matched the Manager's separate redacted clock-offer audit records.

During a 130.1-emulated-second input-free idle window, the terminal autonomously seized the management line as its observed calendar crossed 23:12:00. The native relay-start measurement was bracketed by calendar samples at 23:11:59 and 23:12:00. The Manager received exactly one distinct CRC-valid, matched, non-retransmitted MT8 session, which closed normally. No operator instruction, queued callback or voice call initiated the routine contact. Normal service was visible at the end of the observation.

The edited record was retained exactly after normal shutdown and an independent disconnected restart, which also resumed the terminal clock and returned to service. This establishes one actual routine-time edit and retained configuration on the tested graphical profile. Daily recurrence after restart, other repeat and retry intervals, per-phone randomized schedules, one-time clock adjustments, count-triggered uploads and physical devices remain independent qualifications.

The focused native and encoder tests passed against isolated PostgreSQL. A separate read-only replay of the actual retained database verified the routine contact and both redacted clock-offer records without needing outbound raw data. An offered clock value remains an offer, not alone proof of acceptance; the native calendar observations provided that independent evidence here.
