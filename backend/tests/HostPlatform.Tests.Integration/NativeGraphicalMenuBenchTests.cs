using System.Buffers.Binary;
using HostPlatform.Infrastructure.Tables;
using HostPlatform.Protocols.Tables;

namespace HostPlatform.Tests.Integration;

internal sealed class NativeGraphicalMenuFact : FactAttribute
{
    internal const string DirectoryVariable = "COINLINE_NATIVE_GRAPHICAL_MENU_RUN_DIR";
    internal const string WireIdVariable = "COINLINE_NATIVE_GRAPHICAL_MENU_WIRE_ID";

    public NativeGraphicalMenuFact()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DirectoryVariable)) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(PostgresIntegrationFact.ConnectionVariable)))
            Skip = "Requires a dedicated PostgreSQL database and independently selected graphical terminal.";
    }
}

[Collection("PostgreSQL integration")]
public sealed class NativeGraphicalMenuBenchTests
{
    [Fact]
    public void Starter_menu_and_reporting_controls_preserve_the_other_bytes()
        => BuildRecords();

    [NativeGraphicalMenuFact]
    public async Task Selected_graphical_menu_records_receive_native_acknowledgements()
    {
        var directory = Environment.GetEnvironmentVariable(NativeGraphicalMenuFact.DirectoryVariable)!;
        var wireId = Environment.GetEnvironmentVariable(NativeGraphicalMenuFact.WireIdVariable)!;
        var records = BuildRecords();
        await using var bench = await NativeSelectedTableBench.StartAsync(directory, wireId,
            FirmwareTableProfiles.GraphicalMultiPay180, "mtr20-multipay-graphical", [131, 132, 133], "Graphical menu");
        var batch = await bench.QueueAsync(records, 1);
        bench.Write("ready-menu.json", new
        {
            port = bench.Port, batchId = batch.Id,
            records = records.OrderBy(pair => pair.Key).Select(pair => new
            { number = pair.Key, sha256 = TablePayloadHasher.Sha256Hex(pair.Value) }).ToArray()
        });
        // Three complete graphical records are considerably longer than a
        // single selected-record editor trial. The device still has to
        // acknowledge each exact record; this only extends the observation
        // window, not the acknowledgement or protocol checks.
        await bench.ObserveBatchAsync(batch.Id, "menu", records, TimeSpan.FromMinutes(24));
        // The operator observes native panel behavior separately. No report is
        // fabricated or required before the configured collection period ends.
        await bench.WaitForGateAsync("finish.ready", TimeSpan.FromMinutes(15));
        await bench.ObserveGraphicalUsageAsync();
    }

    internal static IReadOnlyDictionary<int, byte[]> BuildRecords()
    {
        var records = GraphicalStarterWire.Create(enableSampleMenu: true)
            .ToDictionary(row => row.Key, row => row.Value.ToArray());
        Assert.All(records, row =>
        {
            Assert.Equal(9224, row.Value.Length);
            var layout = NativeTableLayouts.Find(row.Key, row.Value)!;
            Assert.Equal(row.Value, layout.Apply(row.Value, new Dictionary<string, string>()));
        });
        Edit(131, new Dictionary<string, string> { ["statDuration"] = "1", ["offHookDuration"] = "1" },
            ("statDuration", 1, true), ("offHookDuration", 1, false));
        Edit(133, new Dictionary<string, string>
        {
            ["screen-4.owner"] = "410",
            ["button-24.owner"] = "411",
            ["button-25.owner"] = "412"
        }, ("screen-4.owner", 410, true), ("button-24.owner", 411, true), ("button-25.owner", 412, true));
        var review = NativeTableLayouts.ReviewGraphicalLinks(records);
        Assert.Equal((ushort?)1, review.Usage.CollectionDurationDays);
        var screen = Assert.Single(review.Usage.Screens, row => row.ScreenNumber == 21);
        Assert.Equal((ushort)410, screen.ScreenOwnerCode);
        Assert.Equal(new ushort[] { 411, 412, 0, 0, 0, 0 }, screen.KeyOwnerCodes);
        Assert.Contains(review.References, row => row.SourceRecord == 131 && row.FieldKey == "offHookScreen" && row.TargetState == "resolved");
        Assert.Contains(review.References, row => row.SourceRecord == 133 && row.FieldKey == "screen-4.panel-0.button-0.next" && row.TargetState == "resolved");
        Assert.Contains(review.References, row => row.SourceRecord == 133 && row.FieldKey == "screen-4.panel-0.button-1.next" && row.TargetState == "resolved");
        var fields = NativeTableLayouts.Find(133, records[133])!.Sections.SelectMany(section => section.Fields);
        Assert.All(fields.Where(field => field.Key.EndsWith(".digits")), field => Assert.Equal("", field.Read(records[133])));
        return records;

        void Edit(int number, Dictionary<string, string> changes, params (string Key, ushort Value, bool Word)[] expected)
        {
            var original = records[number];
            var layout = NativeTableLayouts.Find(number, original)!;
            var fields = layout.Sections.SelectMany(section => section.Fields).ToDictionary(field => field.Key);
            var bytes = original.ToArray();
            foreach (var (key, value, word) in expected)
            {
                if (word) BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(fields[key].Offset), value);
                else bytes[fields[key].Offset] = checked((byte)value);
            }
            records[number] = layout.Apply(original, changes);
            Assert.Equal(bytes, records[number]);
        }
    }
}
