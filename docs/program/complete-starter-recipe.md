# Complete starter import recipe

The explicit `coinline-complete-starters-v1` recipe supplements the existing startup seed with all expanded demonstration defaults/references, separate card and parameter templates, GPM103 lab drafts, the embedded graphical starter and a separate regional host rating draft. Ordinary installations keep their existing seed behavior unless this recipe is selected.

This is the noninteractive import tranche. The qualified operational configuration, publication/assignment step, native acceptance, fixture-corpus classification and per-producer execution receipts remain separate delivery gates. These drafts do not by themselves make a terminal INSTALL-ready or complete the Demo product.

## Prepare and apply

The source includes the complete digest-pinned demonstration archive, inactive templates, frozen card pack and separate packed-digit extension. For Docker-only preparation and import, configure the independent signing/API/database values from the [seed contract](seed-contract.md), then start a new project with separate storage:

```sh
docker compose -p coinline-complete-lab -f docker/compose.seed-contract.yml -f docker/compose.seed-complete.yml up -d --build
docker compose -p coinline-complete-lab -f docker/compose.seed-contract.yml -f docker/compose.seed-complete.yml run --rm verifier
```

The input service prepares and checks the complete recipe inside a Python container before the product seed command runs. No host Python, SDK, sibling checkout, private archive or GUI step is required. For source-side preflight, prepare a new private input directory:

```sh
python scripts/prepare-complete-seed.py --output /private/complete-seed
```

The preparer reuses the checked demonstration archive extractor, then verifies all 70 declared demonstration records, all five frozen GPM103 files, all six inactive template files and all six separately versioned extension records against their manifests. It preserves every auxiliary file and asset. The output includes the recipe manifest and a file inventory containing relative paths, lengths and SHA-256 values. Repeating with identical inputs verifies the same destination without rewriting it. A different, incomplete or modified destination is refused and retained for inspection. An independently supplied expanded directory can be selected with `--demo-bundle` for operator preflight; the Docker default always uses the pinned complete archive.

The Python preparer uses only the standard library and performs structural/digest preflight. The actual backend importer independently applies its profile, semantic and native-editor checks. The preparer does not start Docker or write a database.

Set `COINLINE_SEED_INPUT` to the prepared directory, retain the independently configured private seed signing/API/database credentials, and start a new project using `docker/compose.seed-contract.yml`. The existing seed command runs before the detached API starts. There is no GUI prerequisite. Repeat apply/export/reimport and login recovery use the [seed contract commands](seed-contract.md). Existing unmarked databases are refused; use separate storage for a clean baseline.

Docker bind sources must be visible to the Docker daemon; an orchestration container's private path is not a host path. Final alpha/tag promotion remains separate from this source-contained delivery mechanism.

## Preserved and added records

| Input or result | Lifecycle |
| --- | --- |
| All 20 expanded starter/reference sets, including three defaults and 17 reference variants | Original draft/default/reference state retained |
| All six inactive templates, split into earlier and later sets | Non-default unpublished references |
| Frozen GPM103 earlier/later v1 references | Every original pack binary retained unchanged as non-default unpublished references |
| Lab starter, GPM103 earlier, packed v2 | Corrected MT22, original MT23 and explicitly earlier-layout MT93, unpublished |
| Lab starter, GPM103 later, packed v2 | Corrected MT134, original MT135 and unchanged later-layout MT93, unpublished |
| Embedded twenty-frame graphical rotation | Separate non-default unpublished three-record starter |
| Regional starter, Newfoundland and North America | Separate unassigned draft host rating plan |
| Original startup fleet, history, catalogues, repairs and short transport fixtures | Preserved through the existing seed machinery |

The recipe imports every frozen pack binary, including inactive carriers. The lab card row uses its existing carrier selection; the importer does not invent a route. The original range fields have an encoding discrepancy. The separately versioned `gpm103-lab-packed-v2` extension changes only the first card range bounds through the existing packed-BCD editor, retaining all other card bytes. Native editor output must match the checked-in extension bytes exactly. Original MT23, MT135 and later MT93 bytes remain unchanged. Earlier MT93 is overlaid on the explicitly earlier template and checked against its distinct extension digest. All originals remain separate references; no frozen input is replaced or omitted. Account and balance creation continues through the existing startup seed. The added tranche authors table drafts; card personalization and payment processing remain independent.

The shared field metadata uses numeric Boolean values, which the adapter translates to the editor's Boolean input. Its zero-valued later discount choice has no separate MT22 field and is omitted only for that earlier layout; a nonzero request is refused. The checked versioned extension comparison still has to pass for both card layouts.

The field JSON supplies an edited subset. Remaining ordinary fields in the populated card row are decoded from the frozen record through the native editor before re-encoding against the inactive template. Explicit metadata retains priority, and reserved bytes remain in the base template. This preserves the full value-code mapping rather than replacing unspecified mappings with empty-template defaults.

Manufacturer bytes expose the low five-bit code and retain the upper three bits as advanced spare flags. The lab row's full stored byte is preserved when its visible low code is edited. The recipe copies those retained manufacturer flags through the codec rather than discarding them or assigning them an unverified meaning.

The recipe's supplied lab constants are replaceable first-party demonstration material. Keep input packages and graph exports private because they may include access and payment configuration. Public reports contain only approved input metadata, hashes, counts and logical/runtime mappings. They do not copy parameter keys, full card identifiers, raw records or login credentials.

The record-reference and application-reference catalogues are fingerprinted in recipe evidence. Catalogue drift is reported independently of persisted entity drift. Export/reimport preserves that evidence without requiring the source directories again. Changing the selected recipe or its input digest on an existing owned graph is refused rather than overwriting it.

The recipe explicitly uses graph identity version 2. A rate rule is identified by its plan version, priority, match kind and pattern, so distinct regional rules may share their intended priority without colliding. The original graph identity version 1 remains the default for existing manifests and installed ownership; exports preserve their declared version. Reusing an installed graph with a different identity version is refused. The importer does not renumber priorities, discard rules or silently relabel an existing graph.

| Tranche | Browser editor | Wire encoding | Terminal acknowledgement | Observed card behavior |
| --- | --- | --- | --- | --- |
| Earlier packed-v2 lab draft | Not tested in this tranche | Local native-codec round-trip and edit/refusal control passed | Pending | Pending |
| Later packed-v2 lab draft | Not tested in this tranche | Local native-codec round-trip and edit/refusal control passed | Pending | Pending |
| Frozen original references | Retained for inspection | Exact source digests retained, original prefix discrepancy documented | Not claimed | Not claimed |

## Acceptance status

Candidate `14c1d053` passed the [complete-recipe workflow](https://github.com/andrew867/CoinLine/actions/runs/46443599546). Six import/identity cases ran with real PostgreSQL available, and all eight stored-value codec cases passed. The isolated Linux container ran all four preparation cases, including actual cross-device `EXDEV` reproduction followed by same-volume recovery from retained input. The detached product imported the actual packaged recipe, signed in over HTTP, restarted the API while preserving its prior session and graph, repeated apply, exported twice, restored into an independent database and completed credential-only recovery with old-session rejection. Initial, restored and recovered reports each contained 553 owned rows, 131 payloads and zero drift.

Local native round-trip/refusal, three portable input preservation cases, unchanged CLI prepare/repeat and eight codec cases also passed. The Linux filesystem control is explicitly skipped on Windows and is required in its separate container workflow. Source-discovery lock review remains independently required for every changed candidate. These results qualify the noninteractive import tranche, not browser-editor, terminal or payment behavior. The [delivery ledger](../implementation/seed-delivery-milestones.md) retains the remaining source/runtime coverage, fixture classification, qualified operational configuration and native payment gates.
