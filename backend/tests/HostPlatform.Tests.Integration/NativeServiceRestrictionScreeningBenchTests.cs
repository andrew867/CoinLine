using HostPlatform.Infrastructure.Tables;
using HostPlatform.Protocols.Tables;

namespace HostPlatform.Tests.Integration;

internal sealed class NativeServiceRestrictionScreeningFact : FactAttribute
{
    internal const string DirectoryVariable = "COINLINE_NATIVE_RESTRICT_SCREENING_RUN_DIR";
    internal const string WireIdVariable = "COINLINE_NATIVE_RESTRICT_SCREENING_WIRE_ID";
    internal const string ReferenceVariable = "COINLINE_NATIVE_RESTRICT_SCREENING_REFERENCE";

    public NativeServiceRestrictionScreeningFact()
    {
        if (new[] { DirectoryVariable, WireIdVariable, ReferenceVariable, PostgresIntegrationFact.ConnectionVariable }
            .Any(variable => string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable))))
            Skip = "Requires a separate native terminal, isolated PostgreSQL and a reviewed synthetic screening reference.";
    }
}

[Collection("PostgreSQL integration")]
public sealed class NativeServiceRestrictionScreeningBenchTests
{
    private const int RuleIndex = 73;
    private const string Route = "7095550174";
    private const string ReferenceDigest = "e32a68b888a8833ce5b2f5e0ab8f485ebadcafd5f29b04ab214acb2fda651dec";
    private const string MarkedDigest = "09b1eebc4cf57454439382b07c119ed7278f0b328fbf0c5f10e92c41e7427922";

    [Fact]
    public void The_screening_permission_edit_changes_only_the_selected_bit()
    {
        var layout = Assert.Single(NativeTableLayouts.DraftTemplates(92), item => item.Length == 3061);
        var blank = NativeTableLayouts.CreateDraftTemplate(layout);
        var record = layout.Apply(blank, new Dictionary<string, string>
        {
            [$"rule-{RuleIndex}.pattern"] = Route, [$"rule-{RuleIndex}.classification"] = "9",
            [$"rule-{RuleIndex}.payment"] = "2", [$"rule-{RuleIndex}.free"] = "true",
            [$"rule-{RuleIndex}.answer"] = "true", [$"rule-{RuleIndex}.rate"] = "255"
        });
        // Unrelated reserved data must round trip through the selected field edit.
        record[1 + RuleIndex * 17 + 13] |= 0xA0;
        record[1 + RuleIndex * 17 + 15] = 0x6A;
        var marked = Mark(record);
        Assert.Equal(record, layout.Apply(marked, new Dictionary<string, string> { [$"rule-{RuleIndex}.restrictedAccess"] = "false" }));
    }

    [NativeServiceRestrictionScreeningFact]
    public async Task Independent_selected_screening_permission_and_restoration_receive_native_observations()
    {
        var directory = Environment.GetEnvironmentVariable(NativeServiceRestrictionScreeningFact.DirectoryVariable)!;
        var wireId = Environment.GetEnvironmentVariable(NativeServiceRestrictionScreeningFact.WireIdVariable)!;
        var reference = await File.ReadAllBytesAsync(Environment.GetEnvironmentVariable(NativeServiceRestrictionScreeningFact.ReferenceVariable)!);
        Assert.Equal(ReferenceDigest, TablePayloadHasher.Sha256Hex(reference).ToLowerInvariant());
        var marked = Mark(reference);
        Assert.Equal(MarkedDigest, TablePayloadHasher.Sha256Hex(marked).ToLowerInvariant());
        var disabled = new byte[ServiceRestrictionWire.RecordLength];
        disabled[0] = ServiceRestrictionWire.MessageType; disabled[4] = 24;
        var restrictionLayout = Assert.IsType<NativeTableLayout>(NativeTableLayouts.Find(58, disabled, NativeTableLayouts.Later));
        var restricted = restrictionLayout.Apply(disabled, new Dictionary<string, string> { ["restriction"] = "4" });
        var expected = disabled.ToArray(); expected[1] = 4;
        Assert.Equal(expected, restricted);
        Assert.Null(ServiceRestrictionWire.ConfigurationIssue(restricted, later: true));
        await using var bench = await NativeSelectedTableBench.StartAsync(directory, wireId,
            FirmwareTableProfiles.GraphicalMultiPay180, "mtr20-multipay-graphical", 92, "Configurable restricted screening route");

        await Deliver("reference", 92, reference, 1);
        await bench.WaitForGateAsync("observed-reference.ready", TimeSpan.FromMinutes(24));
        await Deliver("restricted", 58, restricted, 2);
        await bench.WaitForGateAsync("observed-restricted.ready", TimeSpan.FromMinutes(24));
        await Deliver("marked", 92, marked, 3);
        await bench.WaitForGateAsync("observed-marked.ready", TimeSpan.FromMinutes(24));
        var restored = new Dictionary<int, byte[]> { [92] = reference, [58] = disabled };
        var restore = await bench.QueueRecordsAsync(restored, 4);
        bench.Write("ready-restored.json", new { port = bench.Port, batchId = restore.Id,
            records = restored.Select(pair => new { number = pair.Key, sha256 = TablePayloadHasher.Sha256Hex(pair.Value) }).ToArray() });
        await bench.ObserveRecordsAsync(restore.Id, "restored", restored, TimeSpan.FromMinutes(20));
        await bench.WaitForGateAsync("observed-restored.ready", TimeSpan.FromMinutes(24));

        async Task Deliver(string name, int number, byte[] payload, int revision)
        {
            var batch = await bench.QueueRecordsAsync(new Dictionary<int, byte[]> { [number] = payload }, revision);
            bench.Write($"ready-{name}.json", new { port = bench.Port, batchId = batch.Id, recordNumber = number,
                sha256 = TablePayloadHasher.Sha256Hex(payload) });
            await bench.ObserveAsync(batch.Id, name, payload, TimeSpan.FromMinutes(20));
        }
    }

    private static byte[] Mark(byte[] reference)
    {
        var layout = Assert.IsType<NativeTableLayout>(NativeTableLayouts.Find(92, reference, NativeTableLayouts.Later));
        Assert.Equal(3061, reference.Length);
        var section = layout.Sections[RuleIndex];
        Assert.Equal(Route, section.Fields.Single(field => field.Key.EndsWith(".pattern")).Read(reference));
        Assert.Equal("true", section.Fields.Single(field => field.Key.EndsWith(".free")).Read(reference));
        Assert.Equal("false", section.Fields.Single(field => field.Key.EndsWith(".restrictedAccess")).Read(reference));
        Assert.Equal(reference, layout.Apply(reference, new Dictionary<string, string>()));
        var mark = layout.Apply(reference, new Dictionary<string, string> { [$"rule-{RuleIndex}.restrictedAccess"] = "true" });
        var expected = reference.ToArray(); expected[1 + RuleIndex * 17 + 13] |= 4;
        Assert.Equal(expected, mark);
        Assert.Equal(reference, layout.Apply(mark, new Dictionary<string, string> { [$"rule-{RuleIndex}.restrictedAccess"] = "false" }));
        Assert.DoesNotContain(ServiceRestrictionWire.ReadRestrictedRoutes(92, reference).Routes, row => row.Slot == RuleIndex + 1);
        var route = Assert.Single(ServiceRestrictionWire.ReadRestrictedRoutes(92, mark).Routes, row => row.Slot == RuleIndex + 1);
        Assert.Equal(Route, route.Destination);
        Assert.True(route.FreeCall);
        Assert.True(route.Dialable);
        return mark;
    }
}
