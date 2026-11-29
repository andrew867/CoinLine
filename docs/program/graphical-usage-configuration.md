# Graphical usage collection review

Open MT131, MT132 or MT133 in the native graphical editor and expand **Review graphical statistics configuration**. The review shows the saved MT131 collection duration and the 24 possible screen positions, including each screen's main owner code and the six main key owner codes. It incorporates staged edits to the open record before saving.

MT131's duration applies to all three records. Header values stored in MT132 or MT133 are not used as substitutes. Zero days disables collection; a missing, incompatible or ambiguous MT131 means the period cannot be established from the current set. A partial set may leave other installed records unchanged.

A defined screen with a nonzero main owner and a nonzero collection duration is shown as configured for collection. In mixed screens, actual key presses are reported under the main screen and key positions; the panel's stored owner codes do not replace them. The review distinguishes undefined and unknown screen types, invalid staged values and ownerless screens. Owner codes are not counts. The operator can filter to configured screens and open the corresponding settings for the current record.

This is a configuration review, not a terminal-generated MT153 report or proof that a screen is reachable. The actual MT153 upload detail remains independent from these configured values. Native collection following real graphical key presses remains an acceptance check on a compatible terminal.

## Native graphical menu acceptance

An independent graphical Multi-pay terminal received the three complete 9,224-byte records on one selected batch. All stored payload hashes matched, all three application MT14 acknowledgements were received, and the terminal cleared the link normally. Each record also round-tripped unchanged through the native codec; isolated edits changed only the documented duration and owner fields.

After a normal restart, the terminal displayed the authored graphical artwork and the off-hook sample menu. With a one-second off-hook display duration, the terminal first retained the on-hook artwork and then opened the menu. Physical softkeys followed both paths:

- **Info**, displayed the Information panel and its Back key, which returned to the root.
- **Help**, displayed the Help panel and its Back key, which returned to the root.
- Replacing the receiver returned the terminal to idle artwork. No voice destination was dialed by the sample menu.

An earlier rapid repeated pickup did not enter the menu; that attempt was retained rather than counted as successful navigation. The observed first-pickup sequence above passed on an independent warm run using the actual saved records. The opt-in `NativeGraphicalMenuBenchTests` ran two cases successfully, including exact selected delivery and the separate retained usage observation.

The configured MT131 collection period was one day. The menu exercised the configured screen and both key positions; a subsequent normal maintenance call uploaded no MT153 records during the short bench window. The period had not elapsed. Actual MT153 counter values, completed-period upload, repeated-pickup behavior across additional timing conditions, and physical equipment remain separate acceptance gates. The configured owner codes must not be presented as observed usage counts.

## Native collection-period rollover observation

A separate retained-terminal trial exercised both menu paths, then delivered an ordinary selected MT131 revision changing only the collection period from one day to two. The terminal acknowledged it, cleared the link, and displayed Completed 02. Without restarting the terminal, both menu paths were exercised again and the original one-day record was restored by another selected download. This also received an application acknowledgement and normal clear; its payload matched the original byte for byte.

The terminal subsequently made normal maintenance contacts, but no MT153 was recorded in either trial. Passive inspection of the complete CRC-valid terminal frames found no MT153 on the link. This does not demonstrate that the terminal closed the collection interval or accumulated the expected counters. An earlier separate trial delivered two ordinary forward clock offers, both link-acknowledged, but did not establish the retained terminal calendar or produce an MT153 report either.

`NativeGraphicalUsagePeriodBenchTests` is an opt-in acceptance observer, not a passing native collection test. It requires an isolated PostgreSQL database retaining the original three acknowledged graphical records and the independently operated terminal. Set `COINLINE_NATIVE_GRAPHICAL_USAGE_PERIOD_RUN_DIR` to an empty evidence directory and `COINLINE_NATIVE_GRAPHICAL_USAGE_PERIOD_BATCH_ID` to the original completed batch. After the physical menu sequence, create `refresh.ready` in the evidence directory; `ready-refresh.json` identifies the single selected MT131 batch for an ordinary terminal download. For the restoration run, use a fresh evidence directory and set `COINLINE_NATIVE_GRAPHICAL_USAGE_PERIOD_PREVIOUS_REFRESH_ID` to the completed first refresh. The optional `COINLINE_NATIVE_GRAPHICAL_USAGE_PERIOD_PORT` selects the isolated listener port.

The observer requires a completed selected refresh, normal terminal clear, a closed matched session containing a real MT153 with a valid interval and both positive key counters under their configured owner codes, and the same counters in the authenticated upload detail. The two native refresh trials failed that final reporting requirement. No native collection qualification is claimed, and physical equipment remains untested.
