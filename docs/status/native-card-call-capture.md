# Native magnetic call capture and retry

An isolated graphical-profile terminal completed one magnetic call against the real ShadyBank merchant service, followed by a genuinely charged call-record upload and one bank posting. The declared input order is dial, wait for the actual positive quote and payment prompt, then present the card. Card-first use remains an open contract item.

| Boundary | Observed result |
| --- | --- |
| Configuration delivery | Normal selected MT26 and MT92 download; exact persisted records and all 34 other installed records unchanged. |
| Native rating and authorization | Actual MT63/MT64 offered USD 0.03 for sixty seconds; actual MT2 received one bank-backed reservation, with its native sequence retained. |
| Answer and media | Independent SIP/PCMU capture recorded an answered call, caller clear, continuous RTP sequences and native in-band input. No additional call was made for evidence. |
| Charged record | Actual MT53 reported twelve seconds and three minor units. The identical 54-byte record was observed twice; both upload sessions parsed the complete bundle and one durable record remained. |
| Lost upload response | Six response bytes were withheld only after the unique positive record committed. No MT5 reached the first attempt. The ordinary retry received MT5 for sequence 24, acknowledged it and cleared, displaying Completed 00. |
| Lost bank response | The bank posted the first capture and its response was deliberately aborted. The same request and settlement returned the receipt on attempt two. One purchase and capture remained, with no pending hold. |
| Ledger | Posted and available funds changed from USD 20.00 to USD 19.97; the merchant received USD 0.03 once. No local card-ledger debit was added. |
| Saved state | Final native saved, unsent and outstanding-acknowledgement counts were zero; all 36 installed configuration records retained their expected contents and CRCs. |
| Clock and native receipt | Ordinary MT36/MT20 and the native calendar update were observed. Strict decoding verified matching MT5, its terminal link acknowledgement and normal clear on retry. |

The tested Manager source is qualification integration `14a2cef237f3b1bf784aa478ca055348dd9598ee`, inventory `5991a18983918e8f89a2c78d8f11eed9e08026685ece14b8e21a7caac495bc09`. The bank uses released source `4fb8fc3f78c2ae60e5cd8ffec0a097ee1feed910`. The independent authorization-diagnostic change is separately covered by its PostgreSQL/TCP tests.

Bounded evidence receipts retained by the operator:

- Native owner primary qualification, `c2f326f9fb3b9d043253c2faf47ce9c04a7d2fb6b91587b43ad4103d56e84b05`.
- Financial correlation, `57f685c7ee9a00e72668f107bb19d2164d52669ac02f85c4d337824bf37585d9`.
- Both actual response-loss firings, `0982822f82d19eb3d417a9a18b1378d0bd90658bd1ef08f7e9a8aa4a135c1bcb`.
- Final native queue metadata, `a4513f395287510eb4e70a2efd11f92a3e9481d01801e42da36a5b106ee4a1ae`.
- Installed configuration preservation, `3483ad890bcdabd9e0b5632af1b459ffbdd54e8f41862be06970143785dfc2de`.
- Independent media review, `c8baa7a28b7d4f84b4122a55aa58dbc74ae05ac8ce8c3cb856c6b2b5817b2150`.
- Strict retry record, receipt and clock correlation, `dfb6db268f66e5cfe47c3f4bc2b4ea6b21119ac9692a6f898c0c641775d62ebc`.

The strict receive-frame review corrected a one-byte alignment limitation in the retained mirror log. It accepted only the unique reconstruction matching the independently recorded transport byte count and SHA-256, then checked frame CRC and delimiters. It sent no replacement data and changed no native state. The failed first upload and successful retry remain separate observations.

An added application-tap uplink-energy assertion failed and its original result remains preserved. Wire capture contains the native digit tone and the service reported that digit, while the application audio tap contained silence. This evidence does not establish a general bidirectional speech path or handset audibility.

Card-first validation, other magnetic and contact profiles, stored-value applications, charges beyond the authorized first period, abandoned-hold recovery, automatic per-project TLS trust delivery and physical acceptance remain open. This isolated manual qualification does not close the complete operational seed recipe or its repeat-after-activity gate. No account or balance was reset to obtain the result.
