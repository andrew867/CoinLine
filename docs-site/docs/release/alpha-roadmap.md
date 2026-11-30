# Next alpha release roadmap

CoinLine's proposed `v0.2.0-alpha.1` is an emulator-first, self-hosted management release for hobbyists, laboratories and integration developers. Its scope includes supported provisioning, terminal configuration, table downloads, rates, alarm and field operations, and explicitly qualified experimental features. It does not certify every historical terminal, physical installation, payment application or upgrade combination.

## Release tranches

The next engineering priority is to move the project to **.NET 10 LTS and Node.js 24 LTS**. The previous runtime versions are no longer supported. See the [Microsoft support policy](https://dotnet.microsoft.com/en-us/platform/support/policy) and [Node.js release lifecycle](https://nodejs.org/en/about/previous-releases).

| Phase | Outcome | Estimate |
| --- | --- | --- |
| A0 | Supported runtimes and dependencies, complete regression tests | 1 to 2 days |
| A1 | Implementation PR dispositions recorded; freeze review-approved starter sets and release candidate scope | 0.5 to 1 day |
| A2 | Fresh Docker deployment, secured overlay, verified backup, restore and upgrade | 1 to 2 days |
| A3 | Three primary terminal profile acceptance, reliable rates, selected downloads, coin and accounting workflows | 2 to 3 days |
| A4 | Release documentation, API artifacts, compatibility and reproducible package review | 0.5 to 1 day |
| **Total** | **Proposed alpha release** | **5 to 9 engineering days** |

These are estimates, not promised release dates. The project will not publish the new alpha until required tests on the release candidate pass. Earlier native evidence is not a replacement for release acceptance.

The initial implementation PR cleanup is complete; the remaining draft for changed communications performance reporting is a separate post-alpha gate. The supported runtime migration and candidate freeze are still pending.

## Work after alpha

- ShadyBank's independent [v0.1.0-alpha.1](https://github.com/andrew867/shadybank/releases/tag/v0.1.0-alpha.1) source prerelease is complete within its bank-service scope, including actual TOTP portal login and scoped closed-loop account and merchant contracts. Native positive card settlement and additional supported card/application qualification remain separate open gates.
- Additional reviewed remote-update pairs, their recovery behavior and configuration transitions.
- Communications performance, graphical usage and deeper collection reporting.
- Wider editor and rating parity, including additional key layouts, discount periods, carrier settings, and terminal-specific configuration behavior.
- Additional local service integration and physical Multi-pay and Desk qualification.

The current evidence distinguishes exact editor bytes, terminal acknowledgements, actual emulated behavior and physical results. These remain separate qualifications. See [Known limitations](../reference/known-limitations.md) and the [public release checklist](public-release-checklist.md).

## Engineering documents

The version-controlled working programme, requirements and verification cases are maintained in the repository:

- [Alpha development plan](https://github.com/andrew867/CoinLine/blob/main/docs/implementation/alpha-release-plan.md)
- [Alpha release specification](https://github.com/andrew867/CoinLine/blob/main/docs/implementation/alpha-release-spec.md)
- [Alpha release test plan](https://github.com/andrew867/CoinLine/blob/main/docs/implementation/alpha-release-test-plan.md)
- [Post-alpha development and parity plan](https://github.com/andrew867/CoinLine/blob/main/docs/implementation/post-alpha-development-plan.md)
- [Configuration and terminal parity evidence](https://github.com/andrew867/CoinLine/blob/main/docs/program/parity-verification-matrix.md)
