# Complete bundled demonstration input

CoinLine supplies `coinline-demo-tables-v2-public.1.zip` with its source distribution. The descriptor under `fixtures/seeds/bundles/expanded-demo-v2.json` pins 175,051 bytes and SHA-256 `1068b438108b00e565f4093477bd9d9b597199725474739c60e75b8101eb9af7`. Use the exact descriptor and archive from the selected CoinLine release or reviewed commit. The input contains all 70 declared records, both numbering overlays, complete graphical assets and all default/reference variants.

## Docker-contained import

Configure the existing independent seed signing key, API key and database password as described in the [seed contract](seed-contract.md). Then use a new project with separate storage:

```sh
docker compose -p coinline-bundle-lab -f docker/compose.seed-contract.yml -f docker/compose.seed-bundle.yml up -d --build
docker compose -p coinline-bundle-lab -f docker/compose.seed-contract.yml -f docker/compose.seed-bundle.yml run --rm verifier
```

The input service uses standard-library Python inside Docker. It checks the archive, every file in the internal delivery inventory, safe paths and repeated extraction, then creates the normal product seed manifest. Input files receive the API user's ownership within a dedicated input volume. The seed service runs before the detached API starts. No host Python, SDK, manually expanded bundle or GUI operation is needed for this import.

The ordinary backend seed remains available without this overlay. This explicit input path requires the whole checked archive and refuses a missing, changed or partial bundle. It does not fall back to the eight short historical host payloads as a native configuration.

For source-side inspection, `python scripts/seed_bundle.py --output <new-private-input-directory>` performs the same extraction and manifest preparation without a database. Identical repeated input verifies existing files; drift or unrelated destination data is refused without replacement. Interrupted preparation resumes only when completed files match the immutable archive, then fills missing files without rewriting them. Atomic staging remains outside the accepted input in the sibling `<input>.pending-files` directory for diagnosis. The existing graph contract handles transactional apply/repeat, protected login recovery, export and reimport.

## Data and lifecycle

The native importer validates every source record and both numbering overlays, then retains three default starter drafts and 17 non-default reference drafts. Original blank and populated text variants, compact and sequential rating comparisons, additional prompts, ordinary screening variants, all MT131/132/133 data, twenty bitmap assets, PNG previews, GIF and mixed-menu metadata remain available. A reference remains a reference even when its shape is valid.

All table and raster bytes are preserved. Only five descriptive/distribution metadata files differ in the public copy. The internal delivery inventory accounts for all 166 original files with their baseline/delivered lengths, hashes, disposition and change reason. Its newly generated audit file is listed separately; the external archive digest covers that file as well. No site access credentials or protected card records are added to this demonstration bundle.

The asset manifest's operator-approval wording records the project owner's explicit instruction to include the supplied default advertisements in the public repository. It replaces the earlier generated private-use package instruction. It does not assert a separate third-party license grant or grant rights beyond the owner's authorization.

No source starter is published, assigned or queued for download. The existing sample fleet/history and its short transport fixtures remain preserved. The separate qualified operational configuration and native download evidence, GPM103 tranche, producer execution/skip linkage, fixture classifications, supported-runtime migration and full product release remain independently tracked in the [delivery ledger](../implementation/seed-delivery-milestones.md).

## Acceptance

The [complete-bundle workflow](https://github.com/andrew867/CoinLine/actions/runs/46434026532) passed at source commit `6ba77a3b`. Its PostgreSQL job passed both the native importer and complete-source acceptance cases, checking every imported default/reference record, all 70 input digests, preserved draft states, unchanged assignment, no queued downloads, stable repeat and exact export/reimport. The detached Docker job prepared this exact archive inside the container, applied it to an empty database, signed in over HTTP, repeated apply, exported twice, restored into an independent database and verified credential recovery. Initial, restored and recovered service reports each contained 477 owned rows, 111 payloads and zero drift. No host SDK, sibling checkout or private original archive was used by that workflow.

The six delivery failure/preservation cases passed on hosted Linux and locally on Windows. Local CLI preparation followed by identical repeat also passed. The before/after audit is `delivery-manifest.json` inside the pinned archive, SHA-256 `8730e73d913c4766ca39d450ab2e3b4dddda6f9840b8f5a7b84f3cf0a9b626b6`. These results qualify backend data delivery and service behavior; terminal, payment and the remaining complete-recipe gates stay separate.
