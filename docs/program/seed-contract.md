# Backend seed apply, export and report

The version 1 seed contract reproduces CoinLine's existing backend startup data in an independent lab. It covers protocol and craft catalogues, maintenance examples, sample fleet, sample history, rating rules and repairs, card products and balance repair, the historical lab table assignment and an optional validated native table bundle. It preserves the existing producers; it does not replace their contents with a smaller demonstration.

The contract's ShadyBank binding is `v0.1.0-alpha.1`, source commit `4fb8fc3f78c2ae60e5cd8ffec0a097ee1feed910`, namespace manifest SHA-256 `c0ffa5777929f4d716219a6040bbe4e2035f05f11b92d66c291c53be8893858a`. This identifies the bank API contract. Configure provider credentials through the existing private configuration when independently qualifying payment. The seed does not turn on settlement or establish the native positive payment gate PAY-01.

## Independent acceptance project

Set `COINLINE_SEED_DB_PASSWORD`, `COINLINE_OPERATOR_TOKEN_KEY` (at least 32 characters) and `COINLINE_SEED_API_KEY` independently in the private environment. The production API-key requirement remains enabled. Start a new Compose project using `docker/compose.seed-contract.yml`:

```sh
docker compose -p coinline-seed-lab -f docker/compose.seed-contract.yml up -d --build
docker compose -p coinline-seed-lab -f docker/compose.seed-contract.yml run --rm verifier
```

This project uses its own named database and state volumes. The seed process exits before the detached API starts. The API's default host port is loopback 15006; change `COINLINE_SEED_API_PORT` if needed. The verifier performs an actual HTTP login and reads the seeded phone inventory using the protected receipt. It prints aggregate verification only.

The versioned recipe is `fixtures/seeds/coinline-v1/manifest.json`. Its `interactiveUsername` declares the sole seeded console user. The generated password is stored in `/var/coinline/payloads/seed/receipts/login.json`, mode 0600 within a 0700 directory on Linux. Read that file only from a trusted local console to sign in yourself. It is not printed in seed reports. Windows operators must protect the receipt directory with an equivalent private filesystem ACL.

## Commands and ownership

The API executable supports explicit console commands. They finish before listeners or background services start:

| Command | Behavior |
| --- | --- |
| `--seed-command apply` | First use requires an empty independent database. Runs the recipe or imports its complete exported graph, then records logical ownership. Repeat preserves identities and existing data; drift refuses application. |
| `--seed-command report` | Reads ownership, payload lengths/hashes, changed or missing rows and counts of unrelated rows. Does not change configuration. |
| `--seed-command export` | Writes a private package containing every owned row, relationship and exact binary, with message payload and package digests. Repeating the same export verifies and reuses identical files. Refuses drift or a different package at the destination. Runtime rows are excluded. |
| `--seed-command reset-login` | Changes only the declared user's password and session generation using a stable explicit request UUID. Old sessions are revoked. A repeated current request keeps the same replacement; a superseded request fails. |

Every command takes `--seed-directory` and `--seed-receipts`. For apply, the directory contains an input manifest. For export it must be new or contain the identical verified package. Reports and protected interactive receipts are written to the receipt directory.

For example, repeat the same seed and export its complete graph:

```sh
docker compose -p coinline-seed-lab -f docker/compose.seed-contract.yml run --rm seed
docker compose -p coinline-seed-lab -f docker/compose.seed-contract.yml run --rm seed --seed-command export --seed-directory /var/coinline/payloads/seed/export --seed-receipts /var/coinline/payloads/seed/receipts
```

Supply that exported directory to `apply` in another empty independent database. Logical IDs remain the same and references resolve to the destination runtime IDs. The operator receives a fresh login receipt. Business values and every binary are preserved; existing operator passwords and session tokens are excluded from exports. The optional acceptance restore services require their own `COINLINE_SEED_RESTORE_SIGNING_KEY`, preventing the original API's tokens from authenticating to the restored instance.

The package record checksum uses compact UTF-8 JSON with object properties sorted by ordinal name at every level. Array ordering and numeric values are preserved. This makes verification independent of dictionary reconstruction and host culture.

For intentional login recovery, choose a stable nonzero UUID and run `reset-login` with `--seed-reset-id <request-uuid>`. The new password is written privately to `login.json`; no card data, rates, balances, assignments or historical events are reset.

## Optional native bundle and qualification

Place the complete existing demo bundle under `demo-bundle/` in an independent input directory and set `demoBundleDirectory` to `demo-bundle` in its manifest. The native importer validates types, profile lengths, paths and digests before importing every default and reference. Export retains all resulting payload bytes. The ordinary seed recipe also retains its existing short historical transport fixtures. Those short fixtures do not become a complete native INSTALL set. Completing and publishing a compatible terminal configuration remains the normal guided setup operation.

Seed packages may contain terminal access records and private fixture references, so treat the entire export as private. Only `seed-report.json` is designed as a sanitized report: it contains logical and runtime IDs, payload lengths and SHA-256, producer conditions, drift status and unrelated-row counts. It never copies payload bodies, connection strings, credential references, passwords, PINs, tokens or full card identifiers.

An installation's ownership record is stored transactionally in the existing audit store. Unrelated runtime rows stay outside that ownership. The tool does not adopt an already populated unmarked database. A new clean baseline uses a new project; there is no volume deletion or ledger reset command.
