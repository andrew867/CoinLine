# Reviewing seed source changes

Seed ownership reports detect changed stored data and unreviewed entity types. They cannot by themselves detect a new startup producer that writes a second row of an already reviewed entity type. The seed source discovery check adds a conservative review boundary for that case.

The versioned lock inventories the shipped backend C# source, project/build files, startup configuration, Docker definitions, scripts, seed input manifests and GitHub workflows. It includes new backend directories, inactive preprocessor text, registration changes, method calls, conditional branches and mutation counts. Normal backend test sources, compiler output and package caches are excluded. C# comments and formatting are ignored; other input files are hashed after line-ending normalization. Reports contain paths, method names, counts and hashes, without source literals or payload bytes.

This is a source-change check. It does not determine semantic startup reachability or prove a branch executed. It intentionally requires review for changes outside known seed methods as well, so a new helper cannot hide behind an existing entity catalogue. The PostgreSQL graph and detached login tests remain separate requirements. External binary bundles are checked by their importer manifests and payload digests, not by this source lock.

Run from the repository root:

```sh
dotnet test backend/tools/HostPlatform.Tools.SeedDiscovery.Tests -c Release
dotnet run --project backend/tools/HostPlatform.Tools.SeedDiscovery -c Release -- verify . fixtures/seed-discovery/v1.lock.json
python scripts/verify-seed-discovery.py
```

The last command temporarily adds a conditional customer write to the real seed source, verifies the CLI identifies the added producer, restores the exact original bytes, then verifies the clean tree. It never starts the application or writes to a database.

When a deliberate source change fails the check:

1. Inspect the reported files and methods. Identify any new startup producers, branches, configuration switches or input sources.
2. Update the [startup producer inventory](../implementation/seed-contract-milestone.md) and relevant runtime acceptance tests. Preserve all existing records, relationships, lifecycle states and payload bytes.
3. Explicitly regenerate the lock, review its diff, then rerun the check and negative control:

```sh
dotnet run --project backend/tools/HostPlatform.Tools.SeedDiscovery -c Release -- write . fixtures/seed-discovery/v1.lock.json
```

CI only verifies the committed lock; it never rewrites or accepts a changed baseline. A lock update documents a reviewed source change and does not replace a runtime test or authorize publication, assignment or download.

The lock does not yet attach per-producer execution receipts, inferred entity read/write sets or runtime skip predicates. Those remain part of the complete delivery ledger. Source drift detection alone does not close exhaustive runtime coverage.
