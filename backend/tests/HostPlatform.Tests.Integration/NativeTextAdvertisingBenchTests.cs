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

[Collection("PostgreSQL integration")]
public sealed class NativeTextAdvertisingBenchTests
{
    [Fact]
    public void Accent_edit_changes_only_one_display_cell_in_the_complete_record() => BuildRecords();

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
