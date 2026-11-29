using HostPlatform.Infrastructure.Tables;
using HostPlatform.Protocols.Tables;

namespace HostPlatform.Tests.Integration;

internal sealed class NativeServiceRestrictionGraphicalChoiceFact : FactAttribute
{
    internal const string DirectoryVariable = "COINLINE_NATIVE_RESTRICT_GRAPHICAL_RUN_DIR";
    internal const string WireIdVariable = "COINLINE_NATIVE_RESTRICT_GRAPHICAL_WIRE_ID";

    public NativeServiceRestrictionGraphicalChoiceFact()
    {
        if (new[] { DirectoryVariable, WireIdVariable, PostgresIntegrationFact.ConnectionVariable }
            .Any(variable => string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable))))
            Skip = "Requires isolated PostgreSQL and an independently installed native graphical terminal.";
    }
}

[Collection("PostgreSQL integration")]
public sealed class NativeServiceRestrictionGraphicalChoiceBenchTests
{
    private const string Button = "screen-4.panel-0.button-2";
    private const string Route = "7095550174";

    [Fact]
    public void Marking_a_free_mixed_panel_choice_changes_only_its_restriction_bit()
        => Build();

    [NativeServiceRestrictionGraphicalChoiceFact]
    public async Task Selected_graphical_choice_reference_restriction_mark_and_restoration_receive_native_observations()
    {
        var directory = Environment.GetEnvironmentVariable(NativeServiceRestrictionGraphicalChoiceFact.DirectoryVariable)!;
        var wireId = Environment.GetEnvironmentVariable(NativeServiceRestrictionGraphicalChoiceFact.WireIdVariable)!;
        var (reference, marked, disabled, restricted) = Build();
        await using var bench = await NativeSelectedTableBench.StartAsync(directory, wireId,
            FirmwareTableProfiles.GraphicalMultiPay180, "mtr20-multipay-graphical", 133, "Configurable restricted graphical choice");

        await Deliver("reference", reference, 1);
        await bench.WaitForGateAsync("observed-reference.ready", TimeSpan.FromMinutes(24));
        await Deliver("restricted", new Dictionary<int, byte[]> { [58] = restricted }, 2);
        await bench.WaitForGateAsync("observed-restricted.ready", TimeSpan.FromMinutes(24));
        await Deliver("marked", new Dictionary<int, byte[]> { [133] = marked }, 3);
        await bench.WaitForGateAsync("observed-marked.ready", TimeSpan.FromMinutes(24));
        await Deliver("restored", new Dictionary<int, byte[]> { [58] = disabled, [133] = reference[133] }, 4);
        await bench.WaitForGateAsync("observed-restored.ready", TimeSpan.FromMinutes(24));

        async Task Deliver(string name, Dictionary<int, byte[]> records, int revision)
        {
            var batch = await bench.QueueRecordsAsync(records, revision);
            bench.Write($"ready-{name}.json", new { port = bench.Port, batchId = batch.Id,
                records = records.Select(pair => new { number = pair.Key, sha256 = TablePayloadHasher.Sha256Hex(pair.Value) }).ToArray() });
            await bench.ObserveRecordsAsync(batch.Id, name, records, TimeSpan.FromMinutes(24));
        }
    }

    private static (Dictionary<int, byte[]> Reference, byte[] Marked, byte[] Disabled, byte[] Restricted) Build()
    {
        var reference = GraphicalStarterWire.Create(enableSampleMenu: true)
            .ToDictionary(pair => pair.Key, pair => pair.Value.ToArray());
        var layout131 = Assert.IsType<NativeTableLayout>(NativeTableLayouts.Find(131, reference[131]));
        reference[131] = layout131.Apply(reference[131], new Dictionary<string, string> { ["statDuration"] = "1", ["offHookDuration"] = "1" });
        Assert.Equal("5992b9534571aee05ff1332ec6eb08d65b6ebe80ee90d7666b6f5154eee20004", TablePayloadHasher.Sha256Hex(reference[131]).ToLowerInvariant());
        Assert.Equal("4e0570c81fa7d326ebeb5d0e8f71aaffc150e26febeafdb39cbea629ae91071c", TablePayloadHasher.Sha256Hex(reference[132]).ToLowerInvariant());
        var layout = Assert.IsType<NativeTableLayout>(NativeTableLayouts.Find(133, reference[133]));
        var menu = layout.Apply(reference[133], new Dictionary<string, string>
        {
            ["screen-4.owner"] = "410", ["button-24.owner"] = "411", ["button-25.owner"] = "412"
        });
        Assert.Equal("832645eb3195d1c8962fb559764204132671f652f957a2edda4c93d6eb29458b", TablePayloadHasher.Sha256Hex(menu).ToLowerInvariant());
        var unmarked = layout.Apply(menu, new Dictionary<string, string>
        {
            ["screen-4.panel-0.label-2"] = "Lab call", [$"{Button}.digits"] = Route,
            [$"{Button}.type"] = "9", [$"{Button}.payment"] = "2", [$"{Button}.rate"] = "255",
            [$"{Button}.free"] = "true", [$"{Button}.answer"] = "true"
        });
        reference[133] = unmarked;
        Assert.Equal(unmarked, layout.Apply(unmarked, new Dictionary<string, string>()));
        var fields = layout.Sections.SelectMany(section => section.Fields).ToDictionary(field => field.Key);
        Assert.Equal(Route, fields[$"{Button}.digits"].Read(unmarked));
        Assert.Equal("true", fields[$"{Button}.free"].Read(unmarked));
        Assert.Equal("false", fields[$"{Button}.unrestricted"].Read(unmarked));
        var marked = layout.Apply(unmarked, new Dictionary<string, string> { [$"{Button}.unrestricted"] = "true" });
        var expected = unmarked.ToArray(); expected[fields[$"{Button}.unrestricted"].Offset] |= 64;
        Assert.Equal(expected, marked);
        Assert.Equal(unmarked, layout.Apply(marked, new Dictionary<string, string> { [$"{Button}.unrestricted"] = "false" }));
        Assert.DoesNotContain(ServiceRestrictionWire.ReadRestrictedRoutes(133, unmarked).Routes, row => row.Destination == Route);
        var permitted = Assert.Single(ServiceRestrictionWire.ReadRestrictedRoutes(133, marked).Routes, row => row.Destination == Route);
        Assert.Equal(3, permitted.Slot);
        Assert.True(permitted.Dialable);
        Assert.True(permitted.FreeCall);
        Assert.Contains("Panel 1", permitted.PositionLabel);
        Assert.All(reference, pair => Assert.Equal(9224, pair.Value.Length));
        var disabled = new byte[ServiceRestrictionWire.RecordLength]; disabled[0] = 58; disabled[4] = 24;
        var restrictionLayout = Assert.IsType<NativeTableLayout>(NativeTableLayouts.Find(58, disabled, NativeTableLayouts.Later));
        var restricted = restrictionLayout.Apply(disabled, new Dictionary<string, string> { ["restriction"] = "4" });
        var expectedRestriction = disabled.ToArray(); expectedRestriction[1] = 4;
        Assert.Equal(expectedRestriction, restricted);
        Assert.Null(ServiceRestrictionWire.ConfigurationIssue(restricted, later: true));
        reference.Add(58, disabled);
        return (reference, marked, disabled, restricted);
    }
}
