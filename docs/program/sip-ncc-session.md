# SIP and NCC session closure

The SIP audio gateway terminates G.711 media and bridges decoded Bell 202 bytes to the existing NCC listener. A completed NCC TCP stream must close the SIP dialog. The audio pump keeps an asynchronous NCC read outstanding while it renders media, so a zero-length read is observed even when the socket has no available data. Queued transmit bits drain before the call is removed and the gateway sends BYE.

Successful INVITE responses identify the local service as `ncc` in their Contact URI. The SIP transport still selects the actual sending address and UDP port. This supplies the explicit service user required by the direct-peer adapter without redirecting calls or relaxing its endpoint checks. The previous host-only Contact URI was valid SIP but outside that adapter's supported direct-peer profile.

The focused regression uses an acknowledged SIP dialog and an actual TCP peer. The original gateway failed to send BYE after that peer closed. The corrected gateway passes both empty-close and final-payload cases, including byte equality after decoding the actual G.711 RTP received before BYE.

The matched-session workflow uses the actual external modem adapter from the pinned emulator source commit `5edbfa5f58695a11634a43ac945ad513cc60dbf7`, a real minimodem process, this gateway and a PostgreSQL-backed NCC listener. Its caller uses the adapter's framed local control boundary to send NCC packets. This exercises the adapter process rather than replacing it with a simulated SIP peer. It requires a matched terminal, strict native frame decoding, the complete version payload, a live version observation, durable NCC session closure and adapter EOF after SIP teardown. Original source, tool, frame hashes, session and shutdown evidence are retained by that workflow.

The framed caller is a test driver. This workflow does not launch the native emulator application or qualify a physical modem, serial device or line. Bell 202 FSK over G.711 is also separate from Bell 212A DPSK. Those evidence roles remain distinct from native application and hardware acceptance.
