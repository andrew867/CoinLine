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
