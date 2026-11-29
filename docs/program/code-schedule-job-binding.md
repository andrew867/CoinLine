# Link a code job to a staged transition

An incoming code-server approval is distinct from a manual or outbound transfer approval. A scheduled approval identifies one terminal, one published code-only MT94 schedule, one reviewed configuration transition, and one registered primary artifact.

1. Register the package with its exact target firmware registry version. Add an explicit compatibility rule for the installed source version; a name or a hardware routing hint alone does not establish compatibility.
2. Upload the matching primary artifact. Register the expected size and SHA-256 before uploading.
3. Prepare the published MT94 schedule and stage the target configuration using the existing transition review. The source assignment remains active until the separately observed target-version activation.
4. Create a live job for that terminal and package, selecting its primary artifact. Preparation does not contact the terminal or transmit code; no simulation is required before approval.
5. Open the job and choose the matching staged transition under **Delivery configuration**. Review the source and target labels, choose the maximum incoming attempts (including the first, default one), and enter rollback notes, then approve. The MT94 must contain an operator-configured nonblank code-server authentication value; it is compared privately and is not displayed in job evidence.

The approval checks the retained configuration and exact code record, the latest matched source version, and the registered primary artifact bytes and selected blocks. If MT94 has already been delivered, the exact completed batch and application acknowledgement are also verified. The recorded artifact digest and length, transition and schedule are immutable for this approval; a second job cannot claim that schedule. An approval linked to a scheduled transition cannot be executed through the outbound transport.

The job may be cancelled before an execution attempt or while awaiting an eligible repeat. This cancels Manager authorization, not a scheduling record already stored at the terminal; use the separate MT94 cancellation workflow for that. A new delivery approval requires a newly reviewed schedule. An eligible retry is limited to the original approved blocks, either a full repeat or the exact witnessed remaining suffix described in the incoming code-server documentation. It consumes one of the original approved attempts, not a new approval.

If a delivered schedule is abandoned before transfer or after a confirmed incomplete transfer with no remaining approval, cancel the outstanding job approval when necessary, request the exact disabled MT94, and wait for its actual application acknowledgement and a fresh matched report of the retained source controller. The unactivated configuration transition can then be cancelled without changing the source assignment or deleting the failed attempt. A completed or uncertain delivery cannot use this path.

The linked approval alone does not initiate a connection. With the [incoming code server](incoming-code-server.md) listening, the terminal must pick up the exact MT94 and call the independent endpoint at the scheduled time. Transport completion, application response, target-version activation and service are distinct observations.
