# Bootstrap failure observations

The bootstrap evidence path records a failed account operation through an independent database context. It does not save the original context after a failed write. The original startup exception remains the result if the sanitized evidence write also fails.

Failure receipts use schema4 and a separate `api-startup-failed` entrypoint. They report a controlled stage, measured persisted account changes and credential/session effects. Exception messages, credential values, credential hashes and configuration strings are excluded. Existing schema2 console receipts and schema3 successful bootstrap receipts retain their serialized representation.

Actual PostgreSQL and API startup checks passed for rejected configured credentials, a constraint-induced account write failure followed by recovery, and controlled generated-credential output failure after the account committed. The latter is explicit fault injection; it demonstrates committed work followed by failed output delivery. Eight existing startup and execution-evidence regressions passed. The first new-case run used an unsupported test configuration value and failed before the intended checkpoints; that run is retained separately from the corrected three-case pass.

This is a local workflow milestone. Source-discovery lock review, detached source-stamped package qualification, failure-receipt export/import, remaining Development and retired-credential cases, explicit reset/replay/private-receipt outcomes and complete producer coverage remain open.
