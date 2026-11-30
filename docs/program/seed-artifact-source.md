# Seed artifact source identity

Seed execution records the source revision embedded in the Infrastructure assembly and the SHA-256 of its embedded reviewed source inventory. An artifact built without source metadata retains `sourceCommit: null`. A runtime setting cannot fill that missing value, and older receipts are preserved unchanged.

For a release build, verify the source-discovery inventory against the selected clean checkout, then supply its actual revision as Docker build argument `COINLINE_SOURCE_COMMIT`. The API Dockerfile rejects a nonempty argument unless it contains exactly 40 hexadecimal characters and passes it to the SDK as `SourceRevisionId`. A source label by itself does not prove the checkout passed discovery; retain the source-fence result and resulting image digest in the release handoff.

The read-only command below compares the assembled artifact against the independently selected release tuple. Supply the ordinary startup security configuration through private environment or secret inputs. It does not need a seed directory or a database connection and returns before listeners start.

```sh
docker run --network none \
  --env COINLINE_OPERATOR_TOKEN_KEY --env COINLINE_API_KEYS \
  <checked-image> \
  --seed-command verify-source \
  --seed-expected-source-commit <release-commit> \
  --seed-expected-inventory-sha256 <release-inventory-sha256>
```

The command refuses a missing packaged source, a missing expected input, an invalid identifier or either mismatch. Its output contains only the matched source revision, inventory digest and the read-only result. Changing the expected runtime value never changes the assembly or a stored receipt.

Add `--seed-require-verified-source true` with both expected inputs to require the same check for ordinary API startup or an apply, report, export or reset-login command. The check occurs before database operations and hosted listeners. Ordinary development usage remains possible without that requirement; an unidentified artifact remains unverified and cannot qualify a Demo release.

This validates the current artifact. It does not relabel historical receipts, establish complete producer coverage or qualify terminal behavior. Restored historical evidence retains its original source and qualification state. The current startup/reset observation and source-inventory coverage gates remain independent.

The artifact-source acceptance workflow first checks the assembled identity and its refusal controls, then runs the identified image against a fresh PostgreSQL database and complete prepared input. `scripts/verify-seed-artifact-execution.py` checks persisted apply and repeat receipts against the exact checkout revision and inventory, preserves the original receipt and logical mappings, refuses a conflicting apply without changing the retained report, and verifies detached API login using the private credential receipt. The qualification uses independent named storage and retains it; it does not reset a running instance or turn partial producer observations into complete coverage.

The workflow also requires an actual rejected Development bootstrap against the seeded database. It checks the schema4 failure receipt against the packaged source, the controlled validation stage and zero persisted account changes. Export and fresh-database import must retain that receipt and every earlier receipt unchanged, preserve logical identities and payload digests, remap runtime identities and permit detached login through the new private receipt. The failure is expected; its sanitized observation is the result under test.

On a host whose automatic Docker address pools are exhausted, pass `--subnet <unused-private-IPv4-/28>` to the execution verifier after checking the host's existing allocations. Docker must accept the new independent network. The verifier never removes or changes another network to obtain an address range. Omit the option for ordinary automatic allocation.
