using HostPlatform.Infrastructure.Tables;
using HostPlatform.Protocols.Tables;

namespace HostPlatform.Tests.Integration;

internal sealed class NativeTextAdvertisingFact : FactAttribute
{
    internal const string DirectoryVariable = "COINLINE_NATIVE_TEXT_AD_RUN_DIR";
    internal const string WireIdVariable = "COINLINE_NATIVE_TEXT_AD_WIRE_ID";

    public NativeTextAdvertisingFact()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DirectoryVariable)) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(PostgresIntegrationFact.ConnectionVariable)))
            Skip = "Requires an isolated PostgreSQL database and independently operated two-line terminal.";
    }
}

internal sealed class NativeAdvertisingDisplayModesFact : FactAttribute
{
    internal const string EnableVariable = "COINLINE_NATIVE_TEXT_AD_MODES";

    public NativeAdvertisingDisplayModesFact()
    {
        if (Environment.GetEnvironmentVariable(EnableVariable) != "1" ||
            new[] { NativeTextAdvertisingFact.DirectoryVariable, NativeTextAdvertisingFact.WireIdVariable,
                PostgresIntegrationFact.ConnectionVariable }.Any(variable => string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable))))
            Skip = "Requires independently operated earlier text display and isolated PostgreSQL.";
    }
}

[Collection("PostgreSQL integration")]
public sealed class NativeTextAdvertisingBenchTests
{
    [Fact]
    public void Accent_edit_changes_only_one_display_cell_in_the_complete_record() => BuildRecords();

    [Fact]
    public void Display_mode_comparison_changes_only_five_slot_attribute_bytes() => BuildModeRecords();

    [NativeTextAdvertisingFact]
    public async Task Baseline_and_edited_text_advertising_receive_independent_native_acknowledgements()
    {
        var directory = Environment.GetEnvironmentVariable(NativeTextAdvertisingFact.DirectoryVariable)!;
        var wireId = Environment.GetEnvironmentVariable(NativeTextAdvertisingFact.WireIdVariable)!;
        var (baseline, edited) = BuildRecords();
        await using var bench = await NativeSelectedTableBench.StartAsync(directory, wireId,
            FirmwareTableProfiles.MultiPay200, "mtr19-multipay", 29, "Text advertising");
        await Deliver(baseline, 1, "baseline");
        await bench.WaitForGateAsync("edit.ready", TimeSpan.FromMinutes(15));
        await Deliver(edited, 2, "edited");

        async Task Deliver(byte[] payload, int revision, string label)
        {
            var batch = await bench.QueueAsync(payload, revision);
            bench.Write($"ready-{label}.json", new { port = bench.Port, batchId = batch.Id,
                sha256 = TablePayloadHasher.Sha256Hex(payload), recordNumber = 29 });
            await bench.ObserveAsync(batch.Id, label, payload);
        }
    }

    [NativeAdvertisingDisplayModesFact]
    public async Task Earlier_display_mode_comparison_requires_native_observations_and_restoration()
    {
        var directory = Environment.GetEnvironmentVariable(NativeTextAdvertisingFact.DirectoryVariable)!;
        var wireId = Environment.GetEnvironmentVariable(NativeTextAdvertisingFact.WireIdVariable)!;
        var (baseline, edited) = BuildModeRecords();
        await using var bench = await NativeSelectedTableBench.StartAsync(directory, wireId,
            FirmwareTableProfiles.MultiPay200, "mtr19-multipay", 29, "Earlier text display modes");
        await Deliver(baseline, 1, "baseline");
        await bench.WaitForGateAsync("observed-baseline.ready", TimeSpan.FromMinutes(24));
        await Deliver(edited, 2, "edited");
        await bench.WaitForGateAsync("observed-edited-and-restart.ready", TimeSpan.FromMinutes(24));
        await Deliver(baseline, 3, "restored");
        await bench.WaitForGateAsync("observed-restored.ready", TimeSpan.FromMinutes(24));

        async Task Deliver(byte[] payload, int revision, string label)
        {
            var batch = await bench.QueueAsync(payload, revision);
            bench.Write($"ready-{label}.json", new { port = bench.Port, batchId = batch.Id,
                sha256 = TablePayloadHasher.Sha256Hex(payload), recordNumber = 29 });
            await bench.ObserveAsync(batch.Id, label, payload, TimeSpan.FromMinutes(24));
        }
    }

    private static (byte[] Baseline, byte[] Edited) BuildModeRecords()
    {
        var slots = Enumerable.Repeat(new AdvertisingSlot("", 0, 0, false, true), AdvertisingTableWire.SlotCount).ToArray();
        var messages = new[] { "BEFORE SCROLL IN", "ABCDEFGHIJKLMNOPQRST", "BEFORE SCROLL OUT", "QRSTUVWXYZ0123456789",
            "BEFORE BOTH", "1234567890ABCDEFGHIJ", "FLASH EXAMPLE", "ALTERNATING FIRST", "ALTERNATING SECOND" };
        for (var i = 0; i < messages.Length; i++)
            slots[i] = new AdvertisingSlot(messages[i], i == 8 ? 0 : i is 6 or 7 ? 400 : 200, 0, false, false);
        var baseline = AdvertisingTableWire.Encode(slots);
        var decoded = AdvertisingTableWire.Read(baseline);
        Assert.Equal(baseline, AdvertisingTableWire.Encode(decoded, baseline));
        var modes = new Dictionary<int, int> { [1] = 3, [3] = 4, [5] = 5, [6] = 1, [7] = 2 };
        var expected = baseline.ToArray();
        foreach (var (index, mode) in modes)
        {
            decoded[index] = decoded[index] with { Mode = mode };
            expected[1 + index * 24 + 2] = (byte)mode;
        }
        var edited = AdvertisingTableWire.Encode(decoded, baseline);
        Assert.Equal(expected, edited);
        Assert.Equal(5, baseline.Zip(edited).Count(pair => pair.First != pair.Second));
        Assert.Equal(edited, AdvertisingTableWire.Encode(AdvertisingTableWire.Read(edited), edited));
        return (baseline, edited);
    }

    private static (byte[] Baseline, byte[] Edited) BuildRecords()
    {
        var slots = Enumerable.Repeat(new AdvertisingSlot("", 0, 0, false, true),
            AdvertisingTableWire.SlotCount).ToArray();
        slots[0] = new AdvertisingSlot("Cafe CoinLine", 500, 0, false, false);
        slots[1] = new AdvertisingSlot("Welcome", 500, 0, false, false);
        var baseline = AdvertisingTableWire.Encode(slots);
        var decoded = AdvertisingTableWire.Read(baseline);
        Assert.Equal(baseline, AdvertisingTableWire.Encode(decoded, baseline));
        Assert.Equal(2, AdvertisingTableWire.ReviewOnHook(baseline, false).VisibleMessages);
        decoded[0] = decoded[0] with { Text = "Café CoinLine" };
        var edited = AdvertisingTableWire.Encode(decoded, baseline);
        Assert.Equal(AdvertisingTableWire.RecordLength, edited.Length);
        var expected = baseline.ToArray();
        Assert.Equal((byte)'e', expected[8]);
        expected[8] = 0xA6;
        Assert.Equal(expected, edited);
        Assert.Equal("Café CoinLine", AdvertisingTableWire.Read(edited)[0].Text);
        Assert.Equal(edited, AdvertisingTableWire.Encode(AdvertisingTableWire.Read(edited), edited));
        return (baseline, edited);
    }
}
