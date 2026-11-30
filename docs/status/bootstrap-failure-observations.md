# Bootstrap failure observations

The bootstrap evidence path records a failed account operation through an independent database context. It does not save the original context after a failed write. The original startup exception remains the result if the sanitized evidence write also fails.

Failure receipts use schema4 and a separate `api-startup-failed` entrypoint. They report a controlled stage, measured persisted account changes and credential/session effects. Exception messages, credential values, credential hashes and configuration strings are excluded. Existing schema2 console receipts and schema3 successful bootstrap receipts retain their serialized representation.

The focused PostgreSQL and API run passed all twelve selected cases with zero skips. These include rejected configured credentials, a constraint-induced account write failure followed by recovery, controlled generated-credential output failure after the account committed, and actual failed Development bootstrap against an already-owned graph followed by export and fresh import. The committed account in the output-failure case remains explicit; failed delivery does not imply a rollback. Export/import preserves the actual failure receipt, logical identities and payload digests without business drift. Earlier failed test setup and the corrected local runs remain retained separately.

The hosted Docker workflow also passed against an assembled source-stamped image: complete fresh apply and repeat, ordinary startup without credential rotation, actual rejected Development bootstrap, export and fresh import with runtime-ID remapping, and detached login from the imported private receipt. It retained 553 owned rows and 131 payloads with zero drift. Missing or conflicting source inputs were refused separately. The tested merge revision, inventory digest and image identity are retained in qualification evidence; this does not publish a release image.

Remaining Development and retired-credential cases, explicit reset/replay/private-receipt outcomes and complete producer coverage remain open. The separate source fence inventories shipped inputs; it does not establish runtime branch coverage.
