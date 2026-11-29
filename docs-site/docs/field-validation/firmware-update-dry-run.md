# Firmware update qualification

Use the [scheduled live update workflow](../operator-guide/firmware-jobs.md) on an isolated, compatible terminal. Record each observation independently:

- Source controller part and version reported on a matched NCC session, plus the installed source configuration.
- Exact published and acknowledged MT94 schedule and approved registered target artifact digest.
- Actual incoming code-server call, durable job claim, complete transfer and any application response.
- Persistent delivered target image, independent restart, and a new matched NCC report of the expected controller identity or version.
- Exact target configuration acknowledgements and normal terminal service.

A missing or failed observation remains unqualified. Legacy dry-run jobs and fixture regressions can verify host checks but do not meet these acceptance gates.
