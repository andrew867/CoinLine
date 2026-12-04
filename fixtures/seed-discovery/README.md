# Reviewed seed source inputs

`v1.lock.json` is the generated source/input inventory for the [seed discovery check](../../docs/program/seed-source-discovery.md). It contains paths, hashes, method names, branch/mutation counts and call names. It contains no source literals or table payload bodies.

Deliberate source changes require an explicit regeneration and review. CI never updates the lock automatically. This fixture is outside the seed-input directory so it cannot hash itself. A clean lock does not establish branch execution, terminal acceptance or complete configuration delivery.
