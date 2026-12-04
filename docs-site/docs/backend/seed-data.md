# Seed data

`SeedData.EnsureSeedAsync` — DLOG message types, craft opcodes, demo customer/terminal when **`Platform:Seed:EnableDemoData`** is true.

Disable demo seed in production overlays (`docker-compose.prod` examples).

The [versioned backend seed contract](https://github.com/andrew867/CoinLine/blob/main/docs/program/seed-contract.md) adds explicit apply, export and sanitized report commands for an independent empty database. It preserves the complete existing startup graph, maps stable logical IDs to runtime IDs, checks every exported payload, and provides a protected named-operator login receipt. Repeat seed and intentional credential recovery never reset business records. The standalone acceptance Compose project verifies a detached HTTP login before the contract is considered qualified.
