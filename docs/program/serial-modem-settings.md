# Serial modem settings

The Settings page configures the serial modem inlet on the backend data-process host. The emulator's separate modem configuration screen configures its own adapter host. Each screen discovers devices on the machine that will open them.

The backend port list comes from `System.IO.Ports.SerialPort.GetPortNames`. It uses the operating system's serial provider, including registered USB serial devices. Windows names use COM ports; Linux and macOS return device paths. Refreshing the list does not open devices. Discovery does not establish that a port is free, accessible to the service account, connected to a modem, or usable for a call. A saved device that is no longer listed remains visible and selected.

The form saves enablement, device, baud rate, flow control, DTR/RTS settings and the NCC destination. The inlet retains its existing 8 data bits, no parity and 1 stop bit. RTS/CTS manages RTS when hardware flow control is selected. Saving writes private settings on the backend host and leaves the active process and any bridge unchanged. The page shows saved and active values separately. Restart the backend process at an appropriate idle boundary to load changed settings.

Settings are stored under the configured payload storage root, in `configuration/serial-modem.json`. A host without a payload root uses its service account's local application data directory. `SerialModem:SettingsPath` can select a separate persistent file. Container installations should retain the configured payload volume. A save error is displayed instead of reporting successful persistence. New settings are flushed to a private temporary file and renamed into place.

Existing environment overrides remain explicit: `COINLINE_SERIAL_MODEM` accepts `0` or `1`, and `COINLINE_NCC_PORT` accepts a valid TCP port. Invalid overrides stop the inlet with a configuration error. The page identifies overrides that must be changed before a restart can apply the requested values. Transport read permission controls status and discovery; transport update permission controls saving.

An enabled inlet opens its selected serial device before answering a call. Missing-device, access-denied or in-use, and serial I/O failures remain visible in status. The service retries the same configured device. After a real modem CONNECT result, the existing NCC TCP bridge carries the native bytes. A serial failure does not select a different device or substitute a TCP-only adapter.

Software configuration and operating-system discovery are qualified separately from modem hardware, a peer line and physical communication. Those physical results require an actual selected setup. The separate SIP path also retains its own media and native-session evidence requirements.
