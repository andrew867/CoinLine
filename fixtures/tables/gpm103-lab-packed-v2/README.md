# GPM103 packed-digit lab extension, version 2

This separately versioned draft pack retains the frozen `gpm103-lab` input unchanged. It corrects only the first card row's six-digit low/high bounds through CoinLine's existing packed-BCD editor fields. MT22 and MT134 differ from their parent at record offsets 1, 2, 4, 5 and 6, with the message-type byte at offset zero. All bytes from offset seven onward remain identical. The first bounds are `91 11 00` and `91 11 99`.

MT23, MT135 and the explicitly later MT93 are byte-identical to their parents. The earlier MT93 is independently overlaid on the earlier inactive template using the existing parameter editor and the frozen editor-field metadata. Equal MT93 lengths do not imply equal semantics. The manifest records every source hash, output hash and changed offset; it introduces no new wire layout or identity scheme.

The complete recipe imports the original pack as non-default frozen references and this extension as separate unpublished lab drafts. No restart overwrites a named draft, publishes it, assigns it or queues a download. The original inactive carrier templates remain inactive references, including in this pack.

This corrects a field-encoding discrepancy established by a scoped consumer audit. Native card recognition, terminal debit and bank reconciliation remain pending. `install_eligible` reflects structural tranche eligibility, not proof of those behaviors. Operators must review the compatible profile, publish the intended working configuration, assign it, complete the normal table acknowledgement path and perform the separately coordinated acceptance test.
