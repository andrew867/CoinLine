# CoinLine post-alpha development and parity plan

This is the remaining programme accompanying the [alpha release plan](alpha-release-plan.md). Independent contract work can happen before the CoinLine release; ShadyBank's alpha and feature freeze are the first B1 deliverable and precede freezing the CoinLine candidate. The [parity verification matrix](../program/parity-verification-matrix.md) remains the live evidence register for supported records. This document orders work by user-visible value and dependencies, rather than maximizing the number of tables marked complete.

Estimates are rough focused engineering effort ranges, not release dates. Device availability, actual behavior discrepancies and approved third-party integration can dominate elapsed time. Several tranches can be progressed independently. The first set of extended qualifications is likely to require weeks, not a single final afternoon.

## Tranche B1: payment completion and supported applications

**Priority:** ShadyBank alpha contract and feature freeze first; CoinLine integration qualification may follow independently. **Dependency:** native rating/accounting acceptance for charged terminal trials and isolated approved bank integration. **Initial effort estimate:** 3 to 7 days for native magnetic settlement alone; supported stored-value and other application compatibility is separately gated by available reference equipment and documented authorized lab fixtures.

| ID | Specification and acceptance |
| --- | --- |
| BANK-01 | ShadyBank maintains its own versioned alpha, feature freeze and public API contract. Verify clean installation, actual portal TOTP login, incorrect-code denial, account/balance/history display, logout, member PIN scoping and merchant authorization/capture/report reconciliation on a real isolated database. Freeze only the verified bank-side contract; CoinLine may change to integrate it without workarounds. |
| BANK-02 | Document ShadyBank as a closed-loop calling-card platform, including its internal account/instrument identifier model, separate magnetic, stored-value and contact-application product types, and supported reader interfaces. Distinguish an internal namespace from a registered issuer identification number. Verify any registered allocation with the authoritative ISO/IEC 7812 registration authority before claiming non-overlap. The current terminal profile's legacy selector width, not a guessed global prefix length, determines how product-specific routing can be represented. |
| BANK-03 | Independently qualify physical reader/encoder and terminal interoperability with authorized closed-loop reference instruments. Verify the actual earlier/later acceptance-table profile, precise supported selector and no unintended matching of unrelated instruments. Keep merchant token mapping, card application compatibility, terminal recognition and posted accounting independently observed. No public credentials, raw tracks or protected card material in test evidence. |
| PAY-01 | A supported native magnetic test call obtains an actual authorization from the configured local/approved ShadyBank integration, reaches a charged local call, and produces a genuine positive CDR. The matched bank capture posts exactly once and returns a durable receipt. A prior zero-charge native CDR, successful API authorization, or a standalone bank purchase is not this gate. |
| PAY-02 | Independent approval, rejection, expired/timeout and provider failure controls produce distinct redacted outcomes. On duplicate terminal records, retry/reconnect, duplicate provider request and uncertain HTTP response, each logical event and capture is recorded once. No capture for unsuccessful, unrelated, zero or unapproved calls; reservation, debit, void and CDR remain separately auditable. |
| PAY-03 | Maintain application-family-scoped compatibility for supported authorized test smart cards and generic synchronous/asynchronous reader transport. Preserve protected configuration, do not expose or synthesize scheme credentials, and require separate legitimate application/issuer fixtures for any claimed native stored-value operation. Without those inputs, record generic transport/fixture results only. |
| PAY-04 | On supported native application and approved lab instruments, verify the observed terminal outcome and required CDR/transaction reporting against isolated posted, available and held balances. Track matching evidence after a normal restart, negative controls, and exact replay without double charging. Keep production default capture off until explicitly authorized and qualified. |

Existing evidence and contracts: [card authorization boundary](../program/card-authorization-boundary.md), [card route readiness](../program/card-route-readiness.md), [MT93/MT134 operator guide](../program/mt93-mt134-operator-guide.md), and the payment area of the parity matrix. ShadyBank and CoinLine-emu have separate maintainers; coordinate contract and fixture identity privately without modifying their shared deployments. No full card data or protected material belongs in CI, reports or public docs.

The selected ShadyBank private product namespaces are `696900` to `696909` (magnetic), `696910` to `696919` (stored value), and `696920` to `696929` (contact application). They fit the six-digit inclusive MT22/MT134 selectors. They are internal product ranges, not verified registered IINs, and do not by themselves establish physical recognition or authorize any terminal configuration change. Preserve existing virtual and independent lab identifiers.

**Exit test:** actual native charged call, durable redacted provider receipt and posted ledger match; independent duplicate and failure trials with correct amounts. Application support is published only for the tested profile and legitimate reference fixture.

## Tranche B2: remote updates and configuration transitions

**Priority:** high. **Dependency:** release-candidate stability, compatible approved source/target and dedicated emulator or physical bench. **Initial effort estimate:** 3 to 7 days for one additional compatible pair, subject to availability and observed transfer/recovery behavior.

The current pair-specific qualification for graphical NLA1X08 to NLA1X09 remains established in the [native upgrade report](../program/native-upgrade-qualification.md). The next requested milestone is a standard universal MTR 2.0 to MTR 2.11-class compatible pair, not an inference from version labels. Do not advertise the pair before its own actual test.

| ID | Specification and acceptance |
| --- | --- |
| UPD-01 | Version-pair compatibility review identifies target requirements and any source/target table differences. Publish and stage a complete compatible draft while retaining the source assignment and protected per-phone values. The normal approved scheduling workflow remains explicit. |
| UPD-02 | Actual opt-in native update, not simulation: original schedule receipt, authorized transfer on isolated bench, target version report, automatic reviewed configuration activation, exact required target receipts, independent persistent restart and normal service. Verify earlier assigned configuration stays active before a matched target report. |
| UPD-03 | Controlled interrupted transfer, retry within approved bounds, cancellation and unexpected-version negative controls must not perform an unrelated update or activate an incompatible target. Establish independently supported recovery or rollback procedure and verify it on the target bench before making a rollback claim. |
| UPD-04 | Maintain compatibility catalogue per source/target, terminal family, direction, target data requirements, observed results and explicit limits. Add more pairs incrementally and keep physical qualification separate. Default ordinary deployments must not enable unqualified remote programming. |

**Exit test:** actual native pair-specific change from source to target with matched observed controller reports and complete target service. Record proof of recoverability and scope of remaining failure modes. Existing transition and bench references: [configuration transition](../program/firmware-configuration-transition.md), [configuration activation](../program/firmware-configuration-activation.md), [incoming code server](../program/incoming-code-server.md).

## Tranche B3: reporting and accounting depth

**Priority:** high for fleet operators. **Initial effort estimate:** 3 to 6 days for the main collection controls, depending on naturally observed reporting periods and actual terminal behavior.

| ID | Specification and acceptance |
| --- | --- |
| REP-01 | MT32 edited communications performance reporting and MT37 counters. Continue draft #196 from the current baseline, preserving the existing positive assertion and evidence of missing reports. Observe genuine reports after legitimate configured interval/rollover and controlled line activity. Prove counters/histogram and retained behavior separately, without fabricating reports. |
| REP-02 | MT131/132/133 graphical configuration and MT153 usage collection. Keep verified artwork/menu evidence distinct. Configure an ordinary usage period, perform defined visible/interactive actions, observe matching terminal upload and decoded report; verify restart and duplicate handling. No report means unqualified, not zero use. |
| REP-03 | MT34 carrier statistics and collection thresholds plus MT35 routine schedules: verify actual changed counter/filter/threshold behavior, ordinary upload, periodic recurrence and native restart. Preserve known full-logging and routine-contact tests. Verify changed carrier settings against a real local call, not only the operator report. |
| REP-04 | Cashbox and CDR coverage across additional families: initial/known/unknown status, collection and replacement, count/value units, independent deposits, charges and receipts, restart and retransmission. UI summaries must agree with source reports without estimating missing data or double-counting. |
| REP-05 | Technician and field activity: new operator-defined reported code, association with the right phone and configured technician, unknown code handling, query filters and report/export. A matching reported identifier is attribution, not authentication or proof the nearby alarm was resolved. |

**Exit test:** one actual native changed-policy measurement for each feature claimed, with expected decoded report and independent ordinary recontact. Existing references: [collection policy](../program/collection-report-reference.md), [routine call-in review](../program/routine-call-in-review.md), [graphical usage](../program/graphical-usage-configuration.md), [cashbox status](../program/cashbox-status-query.md), [technician activity](../program/technician-activity.md).

## Tranche B4: deeper editor, pricing and configuration parity

**Priority:** medium to high. **Dependency:** core alpha correctness. **Initial effort estimate:** 5 to 10 days for the selected first set of field behaviors; scope the rest profile-by-profile rather than assuming all layouts are equivalent.

| ID | Remaining requirement and independent test |
| --- | --- |
| PARITY-01 | Quick Access Keys: earlier five-key hardware/panel mapping and the later additional key positions; number, customer reference, rate/carrier selection and clear. One known key edits only its packed fields, selected record ACK, correct native local outpulse or deliberate denial, and clear/restore behavior. |
| PARITY-02 | MT92 screening and MT62 numbering: differing supported slot counts and active-entry bounds, blank versus delete, speed dial and ordinary numbering responses. Verify each target profile using unchanged-save, isolated edit, actual route classification and retained behavior. Do not infer active slots from packed capacity. |
| PARITY-03 | MT139/MT150 and related local/national rate tables: isolate competing screening rate references, area/exchange selection and cross-segment searches; verify direct lookup, selected price change, unchanged neighboring control and fallback. Keep the existing advisory review until actual precedence is established. |
| PARITY-04 | Discount MT93/MT152: partial-day and ordered second-period behavior, overnight/holiday transitions, payment masks and subsequent metering. Preserve adverse native evidence; compare all-day positive controls, measured actual time, expected payment-stage remainder and refund. Qualify only the observed combinations, not a guessed precedence rule. |
| PARITY-05 | Additional carrier configuration, service-level restrictions and optional display/timer fields: actual ordinary call/feature response, restrictions across relevant time boundaries, level three, marked paid routes and retained controls. Verify earlier currency display, extra languages/glyphs, more prompt contexts, and as applicable answer supervision/modem settings. |
| PARITY-06 | Long-tail layouts and profile catalogue: determine whether each family is authored in the console or merely assigned/downloaded from an independently authored record. Preserve unknown bytes and explicit import-only scope. Document necessary/optional records by firmware and terminal type, isolated edits and evidence; avoid claiming equal-length profiles are compatible. |
| PARITY-07 | Fleet configuration and rollout: exercise multi-group membership, selected families, preview affected count, leave unchanged vs clear optional assignment, scope by group/region/time area/phone/configuration ID, and explicit prepared-versus-picked-up states, recovery/resume or skip. Verify actual selected and full receipts against original queued work, not only the form. Portable packages and local dialing generators must import/export exact reviewed configuration with US and Canadian fixture examples and appropriate native checks. |

The standard acceptance rule for every typed configuration family is: exact known-good import, unchanged-save digest, one field edit preserving all unrelated bytes, selected receipt on matching target, meaningful actual changed device behavior and independent restart/restore where applicable. If the original workflow only assigned a table authored elsewhere, do not misrepresent assignment-only tooling as complete native authoring parity.

**Exit test:** the [table catalogue audit](../program/table-catalog-and-parity-audit.md) and [parity matrix](../program/parity-verification-matrix.md) have individually traceable editor, encoding, receipt and behavior columns. Unknown or failed items remain explicitly open. Advisory and import-only workflows retain their boundaries.

## Tranche B5: auxiliary services and physical compatibility

**Priority:** ongoing and equipment-dependent. **Initial effort estimate:** 2 to 4 days for a first available bench series and independent service integration trials; physical procurement, repeat testing and additional firmware combinations are not included.

| ID | Specification and acceptance |
| --- | --- |
| FIELD-01 | Bench stock MTR 2.x Multi-pay first, then Desk. Record exact firmware and terminal type, actual transport and profile-specific delivered, acknowledged and observed behavior, including cold/warm service, ordinary calls and maintenance contact. Do not infer physical certification from emulator or TCP fixtures. |
| FIELD-02 | ADSI service: coordinate with separate InfoLine/CoinLine-ADSI maintainers. Use a configured local service route, verify actual call setup, screen/menu response, native interaction and normal release on each applicable device. Separate gateway/frame success from terminal navigation or handset evidence. |
| FIELD-03 | Audio-Gram terminal workflow: the local Asterisk recording and delivery service is already component-tested; verify terminal initiation, recipient playback, actual reporting and separately approved payment behavior if applicable. Provide a documented local reference configuration and operations guide. |
| FIELD-04 | Bench reliability and support: redacted Wireshark-ready export, time and direction preservation, synthetic-safe shared stream evidence where available, actual physical modem/C.O. timing and reproducible diagnostic workflow. Log privacy boundaries and exact remaining gaps. |
| FIELD-05 | Inmate, electronic purse, additional module and rare terminal variants: keep visible in the profile matrix and handle independently only when supported fixtures and evidence exist. A generic transport pass or registered table length is not qualification of a payment application or module association. |

**Exit test:** published compatibility rows for the actual equipment and tested behaviors, with additional equipment and optional features labeled unqualified where necessary. Be explicit if hardware absence blocks a claim. Do not hold a scoped emulator-first alpha for unavailable physical equipment.

## Beta entry criteria

Move to beta after the supported deployment is repeatable and stable, ordinary operator/rating/accounting workflows have wider native and physical evidence, high-priority post-alpha payment and firmware combinations meet their stated scope, and no critical unresolved security, configuration or accounting regression remains. Keep optional legacy families on the roadmap if their hardware or verified reference material is unavailable. The list of supported capabilities is determined by demonstrated behavior, not by the number of screens or tables implemented.
