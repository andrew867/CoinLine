namespace HostPlatform.Protocols.Tables;

public sealed record NativeLayoutReference(int Number, int Length, string Profile, bool DraftTemplateAvailable,
    bool ExplicitAuthoringAvailable = false, RetainedLayoutCoverage? RetainedLayout = null);
public sealed record FirmwareRecordReference(string ProfileId, string Label, int Length, bool TerminalAcknowledged,
    bool CompleteCatalogue, bool ObservedLengthsOnly, string EditorStatus, string? EditorProfile, string? BehaviorObservation);
public sealed record ReferenceRecord(
    int Number, string Name, string Kind, NativeLayoutReference[] Layouts, FirmwareRecordReference[] Firmware, string? BehaviorObservation);

/// <summary>
/// Reference evidence, not a mandatory INSTALL manifest. Operational message types
/// are listed separately from authored configuration records.
/// </summary>
public static class RecordReferenceCatalogue
{
    private static readonly IReadOnlyDictionary<int, string> Operational = new Dictionary<int, string>
    {
        [1] = "Formatted card authorization request", [2] = "Extended card authorization request",
        [3] = "Formatted card authorization response", [4] = "Card call detail", [5] = "Call record receipt",
        [6] = "Maintenance request", [7] = "Alarm report", [8] = "Routine call-in", [9] = "Callback",
        [10] = "Terminal status", [13] = "End of data", [14] = "Table application result",
        [15] = "Maintenance response", [16] = "Alarm acknowledgement", [17] = "Request call record upload",
        [18] = "Table transfer header", [19] = "Special callback schedule", [20] = "Clock synchronization", [36] = "Attention request",
        [37] = "Communications statistics report", [38] = "Cashbox status", [42] = "Call upload attention",
        [44] = "Table download request", [51] = "Cashbox collection", [53] = "Combined call detail",
        [56] = "Call statistics report", [57] = "Carrier statistics report", [60] = "Terminal software status",
        [61] = "Coin call detail", [63] = "Real-time rate request", [64] = "Real-time rate response",
        [65] = "Extended card authorization response", [69] = "Messaging statistics report",
        [71] = "Extended carrier statistics report", [153] = "Graphical usage statistics report"
    };

    public static IReadOnlyList<ReferenceRecord> Build(IEnumerable<int> registeredNumbers)
    {
        // The dedicated text rotation editor authors complete twenty-slot records
        // through its own typed endpoint, rather than the generic field layout.
        var layouts = NativeTableLayouts.ReferenceLayouts().Append(new NativeLayoutReference(
            AdvertisingTableWire.MessageType, AdvertisingTableWire.RecordLength, "20-slot text advertising", false, true)).ToLookup(row => row.Number);
        var firmware = FirmwareTableProfiles.Catalog.SelectMany(profile => profile.VerifiedLengths
            .Select(pair => (Number: pair.Key, Reference: ProfileReference(profile, pair.Key, pair.Value, layouts[pair.Key]))))
            .ToLookup(row => row.Number, row => row.Reference);
        var documented = LegacyTerminalTableRequirements.ReferencedRecordNumbers();
        var numbers = layouts.Select(row => row.Key).Concat(firmware.Select(row => row.Key))
            .Concat(documented).Concat(Operational.Keys).Concat(registeredNumbers).Distinct().Order();
        return numbers.Select(number =>
        {
            var native = layouts[number].ToArray();
            var observed = firmware[number].ToArray();
            var operation = Operational.GetValueOrDefault(number);
            var kind = operation != null ? "operational" : number == CodeDownloadWire.MessageType ? "scheduler_record" : native.Length > 0 ? "native_editor"
                : observed.Length > 0 ? "observed_only" : documented.Contains(number) ? "documented_only" : "registered_unclassified";
            return new ReferenceRecord(number, operation ?? ConfigurationName(number), kind, native, observed, Behavior(number));
        }).ToArray();
    }

    private static FirmwareRecordReference ProfileReference(FirmwareTableProfile profile, int number, int length,
        IEnumerable<NativeLayoutReference> layouts)
    {
        // A matching length on an observed-only profile is not a confirmation of
        // the field layout. Keep the available generic editor options separate.
        var matches = profile.ObservedLengthsOnly ? [] : layouts.Where(layout => layout.Length == length &&
            (number == AdvertisingTableWire.MessageType || layout.Profile == profile.LayoutFor(number))).ToArray();
        var match = matches.Length == 1 ? matches[0] : null;
        var status = profile.ObservedLengthsOnly ? "length-only" : match == null ? "unmapped"
            : match.DraftTemplateAvailable ? "template" : match.ExplicitAuthoringAvailable ? "explicit" : "import-only";
        return new(profile.Id, profile.Label, length, profile.TerminalAcknowledgedRecords.Contains(number),
            profile.CompleteCatalogue, profile.ObservedLengthsOnly, status, match?.Profile, ProfileBehavior(profile.Id, number));
    }

    // These observations are associated with the named profile only. An MT14 or
    // a shared record length cannot establish behavior on another profile.
    private static string? ProfileBehavior(string profile, int number) => (profile, number) switch
    {
        (FirmwareTableProfiles.MultiPay200, 22) => "Synthetic magnetic stripe accepted under the installed card policy. Charged-call settlement remains unqualified.",
        (FirmwareTableProfiles.MultiPay200, 27 or 28) => "Independent selected primary and secondary prompt edits changed one off-hook row. Companion language remained unchanged; normal language switching and edited text persisted on disconnected restart.",
        (FirmwareTableProfiles.MultiPay200, 29) => "Two downloaded on-hook text messages rotated. A selected single-cell acute accent edit rendered correctly and persisted after restart. A separate native comparison verified static, scroll-in, scroll-out, combined scrolling, flash and alternating message sequences, including disconnected retention and exact reference restoration. Other glyphs, exact timing, off-hook contexts and physical acceptance remain unqualified.",
        (FirmwareTableProfiles.MultiPay200, 30) => "Selected reference, 10-second inactivity edit and exact 30-second restoration were acknowledged. The hang-up prompt moved from the 25.8 to 32.9-second observation bracket to the 8.6 to 13.7-second bracket, persisted after disconnected restart, and returned to the original bracket on restoration. Other timers remain unqualified.",
        (FirmwareTableProfiles.MultiPay200, 55) => "Configured and cleared selected records were acknowledged. The configured five-key control did not outpulse through the tested panel; direct dialing answered. Key mapping and behavior remain unqualified.",
        (FirmwareTableProfiles.MultiPay200, 62) => "Selected reference, custom dollar and C$ symbol records were acknowledged and cleared. The same local quote stayed $0.25, including after disconnected restart of the edited state. Custom currency display behavior and retained record bytes remain unqualified.",
        (FirmwareTableProfiles.MultiPay200, 34 or 35) => "Both edited collection records were acknowledged; a local quarter call subsequently uploaded one charged MT53 through Craft without duplication. Automatic count-triggered pickup and changed carrier statistics remain unqualified.",
        (FirmwareTableProfiles.MultiPay200, 50) => "One configured quarter was accepted for an answered local call; the terminal returned on-hook normally.",
        (FirmwareTableProfiles.MultiPay200, 73) => "Authored local whole-call and national initial rates were displayed. A local call remained answered for 130 emulated seconds without an additional payment request.",
        (FirmwareTableProfiles.MultiPay200, 92) => "Exact toll-free and other permitted free routes proceeded without collecting payment; blocked and paid controls were tested separately.",
        (FirmwareTableProfiles.MultiPay200, 101) => "An authored local exchange used its matching offline tariff without a runtime host quote.",
        (FirmwareTableProfiles.LaterMultiPay180, 134) => "An installed synthetic magnetic range accepted the stripe and reached local-only authorization. Generic contact transport was tested separately; application-specific smart-card use and settlement remain unqualified.",
        (FirmwareTableProfiles.GraphicalMultiPay180, 26) => "A selected feature record update disabled the text idle preference; the operator confirmed graphical rotation after normal restart.",
        (FirmwareTableProfiles.GraphicalMultiPay180, 29) => "The installed populated text rotation took priority before the graphical idle preference was changed. Both advertising records were retained.",
        (FirmwareTableProfiles.GraphicalMultiPay180, 30) => "An isolated selected inactivity change from 30 to 10 seconds moved the actual hang-up prompt to the earlier observation bracket and persisted on disconnected restart.",
        (FirmwareTableProfiles.GraphicalMultiPay180, 33) => "A selected line-seizure delay changed from 0.10 to 2.00 seconds. Actual relay-to-dial-tone observation changed from 0.125 to 2.062 seconds; the edit and changed behavior persisted on disconnected restart.",
        (FirmwareTableProfiles.GraphicalMultiPay180, 34) => "A selected full-logging control changed the identical abandoned one-digit attempt from zero new MT53 records to one genuine uploaded record. Ordinary upload completed and the queue was empty afterwards. Other collection filters and thresholds remain unqualified.",
        (FirmwareTableProfiles.GraphicalMultiPay180, 35) => "The reference idle window had zero routine contacts; an edited selected time produced one actual matched MT8 in an input-free window. Exact record and clock persisted after restart; daily recurrence remains unqualified.",
        (FirmwareTableProfiles.GraphicalMultiPay180, 50) => "A configured quarter was accepted during an answered local call; collection was observed separately from the quoted charge. A selected two-row dime denial immediately suppressed dime credit while preserving nickel credit, but dime credit returned after restart despite the edited record being retained.",
        (FirmwareTableProfiles.GraphicalMultiPay180, 55) => "A selected configured position-10 free key outpulsed its local destination; the cleared key did not. Under level-four service restriction the same unmarked free key was denied and the marked key permitted before and after restart, followed by exact original restoration.",
        (FirmwareTableProfiles.GraphicalMultiPay180, 58) => "All-day level one changed the paid local control to access denied while retaining free access; the disabled record restored the paid prompt. A separate same-day timed window restored paid access at expiry without a transfer or restart. Level two suppressed coin credit, including after restart. Level four denied unmarked and permitted marked free QAK, ordinary screening and mixed-panel side-key routes before and after restart, followed by exact restoration. An overnight window also denied paid access after midnight and restored it at next-day expiry without another transfer or restart; the expired state persisted on disconnected restart. Level three, uninterrupted midnight traversal, cover override, marked paid routes and physical acceptance remain unqualified.",
        (FirmwareTableProfiles.GraphicalMultiPay180, 73) => "Selected regional records produced the intended local and national initial prices and permitted exact free controls. Service codes 711 and 811, the seven-digit pre-payment prompt and paid continuation remain unqualified.",
        (FirmwareTableProfiles.GraphicalMultiPay180, 85 or 86) => "Separate selected primary and secondary visual-prompt edits changed one off-hook row. The companion language remained unchanged; normal language switching and the edited text persisted after disconnected restart.",
        (FirmwareTableProfiles.GraphicalMultiPay180, 92) => "Selected regional records gave the intended initial prices and exact free controls. A separate level-four comparison denied an unmarked manually dialed free screening route, permitted the one-bit marked route before and after restart, and restored the original record. Other route and service-code cases remain open.",
        (FirmwareTableProfiles.GraphicalMultiPay180, 94) => "Enabled and disabled schedules were acknowledged. A separate approved graphical upgrade completed with bounded remaining-block recovery, matched target controller reporting, 21 target record acknowledgements, retained program and independent restarted service. This qualifies one reviewed graphical pair only; other pairs, a separate application response and physical equipment remain unqualified.",
        (FirmwareTableProfiles.GraphicalMultiPay180, 131 or 132) => "Sixteen downloaded bitmap frames matched exactly on the graphical emulated display. An independent selected graphical menu set also rendered the authored mixed panel and permitted a local choice. Actual MT153 reporting remains unqualified.",
        (FirmwareTableProfiles.GraphicalMultiPay180, 133) => "A native mixed menu rendered after restart; physical Info, Help and Back navigation was observed. A selected mixed-panel free side key produced its complete local outpulse. Under level-four restriction the same unmarked choice was denied and the one-bit marked choice permitted before and after restart, followed by exact restoration. Matched first-hook timing was needed for menu entry; other panels and MT153 reporting remain open.",
        (FirmwareTableProfiles.GraphicalMultiPay180, 139) => "A selected two-bit exchange edit was acknowledged and retained after restart, but both quotes stayed 25 cents. A competing paid MT92 screening rule referenced the original rate; exchange-driven price selection remains unqualified.",
        (FirmwareTableProfiles.GraphicalMultiPay180, 150) => "The selected reference was acknowledged and retained, but the test destination still requested a host rate. The distinct direct-price baseline was not established and an edited record was withheld.",
        (FirmwareTableProfiles.GraphicalMultiPay180, 151) => "Selected country-rate edits changed the initial quote from $0.75 to $0.45. Default, reject and explicit host fallback were separately observed; an actual host quote displayed $0.90 while the companion local quote remained unchanged. Paid continuation remains unqualified.",
        (FirmwareTableProfiles.GraphicalMultiPay180, 152) => "An all-day ordinary coins-only schedule and an all-day recurring holiday changed the remainder after a dime from 15 to 10 cents and persisted after restart. Partial-day and second-period controls did not select the configured discount; those behaviors remain unqualified.",
        _ => null
    };

    // Specific historical emulator observations, never an assertion that every
    // field, firmware profile or physical terminal implements this behavior.
    private static string? Behavior(int number) => number switch
    {
        22 => "Older emulator accepted the synthetic stripe under the installed card policy; this did not qualify payment settlement.",
        29 => "Older emulator displayed two downloaded rotating on-hook messages, including a selected single-cell acute accent edit. Other glyphs and timing remain unqualified.",
        50 => "Emulated Multi-pay unit accepted configured coin denominations during installation and service.",
        73 or 101 => "Older emulator used an authored offline tariff and local dialing exchange edit without a runtime host quote.",
        92 => "The older emulator used an exact free screening rule without a runtime rating request.",
        131 or 132 => "Graphical emulator displayed sixteen downloaded bitmap frames with exact pixel matches. Additional static screens and new edits require separate tests.",
        133 => "An emulated graphical mixed-panel free choice was denied when unmarked and permitted when marked under level-four service restriction. The observation applies only to the tested profile.",
        _ => null
    };

    private static string ConfigurationName(int number) => number switch
    {
        21 => "NCC access and terminal parameters",
        22 or 134 => "Card acceptance", 23 or 135 => "Carrier screens",
        24 or 59 or 92 => "Call screening", 26 => "Terminal features",
        27 or 28 or 85 or 86 or 98 or 99 => "Visual prompts",
        29 => "Text advertising", 30 => "User interface parameters", 31 => "Installation and service parameters",
        32 => "Communications statistics settings", 33 => "Modem parameters", 34 => "Call and carrier statistics settings",
        35 => "Time and call-in settings", 49 => "Answer supervision", 50 => "Coin validation",
        55 => "Quick access keys", 58 => "Service-level restrictions", 62 => "Numbering plan",
        68 => "Optional messaging and Audio-Gram service", 72 => "Spare, e-purse and IOPR parameters",
        73 => "Terminal rate table", 93 => "Stored-value parameters", 94 => "Code download schedule", 95 => "Instant Win",
        >= 131 and <= 133 => $"Graphical screens {number - 130}", 150 => "NPA set-based rating",
        151 => "International set-based rating", 152 => "Holiday and time-of-day discounts",
        _ when NativeTableLayouts.IsLocalDialingRecord(number) => $"Local dialing segment MT{number}",
        _ => $"MT{number}"
    };
}
