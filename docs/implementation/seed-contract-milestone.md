# Versioned backend seed milestone

Status: implementation and verification pending. No alpha release is authorized by this milestone.

| ID | Acceptance | Status |
| --- | --- | --- |
| SEED-01 | Inventory every startup producer and conditional branch; preserve its existing records and behavior | In progress |
| SEED-02 | Versioned apply, export and report commands with stable logical identities and runtime mappings | Pending |
| SEED-03 | Preserve complete owned seed graph and exact table payload bytes, with checked lengths and SHA-256 | Pending |
| SEED-04 | Repeat does not overwrite operator changes, identities, rates, cards, balances, history or assignments; report drift | Pending |
| SEED-05 | Bind the exact ShadyBank v0.1.0-alpha.1 source/merchant contract; report qualification honestly | Pending |
| SEED-06 | Only declared interactive operator login may be reset, explicitly and idempotently; revoke old session, protect receipt | Pending |
| SEED-07 | Public reports omit credentials, full card identifiers, raw records and connection details | Pending |
| SEED-08 | Actual empty-volume detached Compose startup, login, repeat, export/reimport and old/new credential/session controls | Pending |

The implementation preserves `SeedData`, `MaintenanceExampleCatalogue`, `DemoConfigurationSeed` and `OperatorAccountBootstrap`. The ownership boundary is established only on an empty independent database. Runtime data created later is not silently adopted as seed data. Optional native payload bundles remain optional; existing short historical transport fixtures are retained with their qualification limits and do not become complete INSTALL configurations.

CoinLine's supported runtime migration remains A0. Candidate freeze follows A1 after independent contracts stabilize. A2 through A4 and native positive payment settlement remain independently gated; this seed milestone does not close them.
