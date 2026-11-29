using System.Buffers.Binary;
using HostPlatform.Infrastructure.Tables;
using HostPlatform.Protocols.Tables;

namespace HostPlatform.Tests.Integration;

internal sealed class NativeInterfaceTimingFact : FactAttribute
{
    internal const string DirectoryVariable = "COINLINE_NATIVE_INTERFACE_RUN_DIR";
    internal const string WireIdVariable = "COINLINE_NATIVE_INTERFACE_WIRE_ID";
    internal const string RecordVariable = "COINLINE_NATIVE_INTERFACE_RECORD";
    internal const string DigestVariable = "COINLINE_NATIVE_INTERFACE_SHA256";
    internal const string PhaseVariable = "COINLINE_NATIVE_INTERFACE_PHASE";

    public NativeInterfaceTimingFact()
    {
        if (new[] { DirectoryVariable, WireIdVariable, RecordVariable, DigestVariable,
                PostgresIntegrationFact.ConnectionVariable }.Any(variable =>
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable))))
            Skip = "Requires fresh isolated PostgreSQL, a verified MT30 and independent native panel controls.";
    }
}

internal sealed class NativeEarlierInterfaceTimingFact : FactAttribute
{
    internal const string EnableVariable = "COINLINE_NATIVE_EARLIER_INTERFACE";

    public NativeEarlierInterfaceTimingFact()
    {
        if (Environment.GetEnvironmentVariable(EnableVariable) != "1" ||
            new[] { NativeInterfaceTimingFact.DirectoryVariable, NativeInterfaceTimingFact.WireIdVariable,
                NativeInterfaceTimingFact.RecordVariable, NativeInterfaceTimingFact.DigestVariable,
                PostgresIntegrationFact.ConnectionVariable }.Any(variable => string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable))))
            Skip = "Requires independent earlier Multi-pay controls, reviewed MT30 and isolated PostgreSQL.";
    }
}

[Collection("PostgreSQL integration")]
public sealed class NativeInterfaceTimingBenchTests
{
    [Fact]
    public void Inactivity_edit_changes_only_the_exact_timer_word()
    {
        var baseline = new byte[68];
        baseline[0] = 30;
        BinaryPrimitives.WriteInt16LittleEndian(baseline.AsSpan(11), 3000);
        baseline[67] = 0x53;
        Edit(baseline);
    }

    [NativeInterfaceTimingFact]
    public async Task Original_and_edited_interface_records_receive_separate_native_acknowledgements()
    {
        var baseline = await File.ReadAllBytesAsync(Environment.GetEnvironmentVariable(NativeInterfaceTimingFact.RecordVariable)!);
        Assert.Equal(Environment.GetEnvironmentVariable(NativeInterfaceTimingFact.DigestVariable)!.ToLowerInvariant(),
            TablePayloadHasher.Sha256Hex(baseline).ToLowerInvariant());
        var edited = Edit(baseline);
        var directory = Environment.GetEnvironmentVariable(NativeInterfaceTimingFact.DirectoryVariable)!;
        var wireId = Environment.GetEnvironmentVariable(NativeInterfaceTimingFact.WireIdVariable)!;
        var phase = Environment.GetEnvironmentVariable(NativeInterfaceTimingFact.PhaseVariable) ?? "both";
        Assert.Contains(phase, new[] { "both", "baseline", "edited" });
        await using var bench = await NativeSelectedTableBench.StartAsync(directory, wireId,
            FirmwareTableProfiles.GraphicalMultiPay180, "mtr20-multipay-graphical", 30, "Interface timing");
        if (phase is "both" or "baseline") await Deliver(baseline, 1, "baseline");
        if (phase == "both") await bench.WaitForGateAsync("edit.ready", TimeSpan.FromMinutes(20));
        if (phase is "both" or "edited") await Deliver(edited, 2, "edited");

        async Task Deliver(byte[] payload, int revision, string label)
        {
            var batch = await bench.QueueAsync(payload, revision);
            bench.Write($"ready-{label}.json", new { port = bench.Port, batchId = batch.Id,
                sha256 = TablePayloadHasher.Sha256Hex(payload), recordNumber = 30 });
            await bench.ObserveAsync(batch.Id, label, payload, TimeSpan.FromMinutes(24));
        }
    }

    [NativeEarlierInterfaceTimingFact]
    public async Task Earlier_selected_interface_reference_edit_and_restoration_require_native_observations()
    {
        var baseline = await File.ReadAllBytesAsync(Environment.GetEnvironmentVariable(NativeInterfaceTimingFact.RecordVariable)!);
        Assert.Equal("e0b1cff16a09fc20cc24781a5fafa1b1003b7f391ca317ee26eb849f0bd7cf5f",
            TablePayloadHasher.Sha256Hex(baseline).ToLowerInvariant());
        Assert.Equal(Environment.GetEnvironmentVariable(NativeInterfaceTimingFact.DigestVariable)!.ToLowerInvariant(),
            TablePayloadHasher.Sha256Hex(baseline).ToLowerInvariant());
        var edited = Edit(baseline);
        var directory = Environment.GetEnvironmentVariable(NativeInterfaceTimingFact.DirectoryVariable)!;
        var wireId = Environment.GetEnvironmentVariable(NativeInterfaceTimingFact.WireIdVariable)!;
        await using var bench = await NativeSelectedTableBench.StartAsync(directory, wireId,
            FirmwareTableProfiles.MultiPay200, "mtr19-multipay", 30, "Earlier interface timing");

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
                sha256 = TablePayloadHasher.Sha256Hex(payload), recordNumber = 30 });
            await bench.ObserveAsync(batch.Id, label, payload, TimeSpan.FromMinutes(24));
        }
    }

    private static byte[] Edit(byte[] baseline)
    {
        Assert.Equal(68, baseline.Length);
        Assert.Equal(30, baseline[0]);
        var layout = NativeTableLayouts.Find(30, baseline)!;
        var field = layout.Sections.SelectMany(section => section.Fields).Single(field => field.Key == "idleTimeout");
        Assert.Equal("3000", field.Read(baseline));
        Assert.Equal(baseline, layout.Apply(baseline, new Dictionary<string, string>()));
        var edited = layout.Apply(baseline, new Dictionary<string, string> { ["idleTimeout"] = "1000" });
        var expected = baseline.ToArray();
        BinaryPrimitives.WriteInt16LittleEndian(expected.AsSpan(11), 1000);
        Assert.Equal(expected, edited);
        Assert.Equal("1000", field.Read(edited));
        Assert.Equal(edited, layout.Apply(edited, new Dictionary<string, string>()));
        return edited;
    }
}
