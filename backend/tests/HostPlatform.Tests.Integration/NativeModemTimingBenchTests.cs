using System.Buffers.Binary;
using System.Globalization;
using HostPlatform.Infrastructure.Tables;
using HostPlatform.Protocols.Tables;

namespace HostPlatform.Tests.Integration;

internal sealed class NativeModemTimingFact : FactAttribute
{
    internal const string DirectoryVariable = "COINLINE_NATIVE_MODEM_RUN_DIR";
    internal const string WireIdVariable = "COINLINE_NATIVE_MODEM_WIRE_ID";
    internal const string RecordVariable = "COINLINE_NATIVE_MODEM_RECORD";
    internal const string DigestVariable = "COINLINE_NATIVE_MODEM_SHA256";

    public NativeModemTimingFact()
    {
        if (new[] { DirectoryVariable, WireIdVariable, RecordVariable, DigestVariable,
                PostgresIntegrationFact.ConnectionVariable }.Any(variable =>
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable))))
            Skip = "Requires independent PostgreSQL, an exact known MT33, and native management contact timing evidence.";
    }
}

[Collection("PostgreSQL integration")]
public sealed class NativeModemTimingBenchTests
{
    [Fact]
    public void Line_seizure_delay_edit_changes_only_its_two_byte_word()
    {
        var source = new byte[36];
        source[0] = 33;
        BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(2), 10);
        source[35] = 0x53;
        Edit(source);
    }

    [Fact]
    public void Timing_observer_requires_ordered_physical_events_with_a_connected_session()
    {
        Assert.Equal(0.13, ReadTiming(["1.000000\trelay_seize", "1.130000\tdial_tone_read", "4.520000\ttcp_connected"]), 6);
        Assert.ThrowsAny<Exception>(() => ReadTiming(["1\trelay_seize", "2\tdial_tone_read"]));
        Assert.ThrowsAny<Exception>(() => ReadTiming(["1\trelay_seize", "0.9\tdial_tone_read", "3\ttcp_connected"]));
        Assert.ThrowsAny<Exception>(() => ReadTiming(["1\trelay_seize", "2\tdial_tone_read", "3\trelay_release"]));
    }

    [NativeModemTimingFact]
    public async Task Selected_modem_delay_edit_changes_the_next_native_management_connection()
    {
        var source = await File.ReadAllBytesAsync(Environment.GetEnvironmentVariable(NativeModemTimingFact.RecordVariable)!);
        Assert.Equal(Environment.GetEnvironmentVariable(NativeModemTimingFact.DigestVariable)!.ToLowerInvariant(),
            TablePayloadHasher.Sha256Hex(source).ToLowerInvariant());
        var edited = Edit(source);
        var directory = Environment.GetEnvironmentVariable(NativeModemTimingFact.DirectoryVariable)!;
        var wireId = Environment.GetEnvironmentVariable(NativeModemTimingFact.WireIdVariable)!;
        await using var bench = await NativeSelectedTableBench.StartAsync(directory, wireId,
            FirmwareTableProfiles.GraphicalMultiPay180, "mtr20-multipay-graphical", 33, "Modem line seizure timing");

        // The call that transfers an edit still starts with the already active delay.
        // Measure a subsequent normal selected transfer with the edited bytes unchanged.
        // All three require application ACK and terminal clear on their own batch.
        await Deliver(source, 1, "reference");
        await bench.WaitForGateAsync("edit.ready", TimeSpan.FromMinutes(24));
        await Deliver(edited, 2, "transition");
        await bench.WaitForGateAsync("repeat.ready", TimeSpan.FromMinutes(24));
        await Deliver(edited, 3, "edited");
        await bench.WaitForGateAsync("observations.ready", TimeSpan.FromMinutes(24));
        var referenceDelay = ReadTiming(await File.ReadAllLinesAsync(Path.Combine(directory, "transition-timing.tsv")));
        var editedDelay = ReadTiming(await File.ReadAllLinesAsync(Path.Combine(directory, "edited-timing.tsv")));
        bench.Write("observed-timing.json", new { referenceDelay, editedDelay, delta = editedDelay - referenceDelay });
        Assert.InRange(referenceDelay, 0.10, 0.25);
        Assert.InRange(editedDelay, 2.00, 2.15);
        Assert.InRange(editedDelay - referenceDelay, 1.75, 2.05);

        async Task Deliver(byte[] payload, int revision, string label)
        {
            var batch = await bench.QueueAsync(payload, revision);
            bench.Write($"ready-{label}.json", new { port = bench.Port, batchId = batch.Id,
                sha256 = TablePayloadHasher.Sha256Hex(payload), recordNumber = 33 });
            await bench.ObserveAsync(batch.Id, label, payload, TimeSpan.FromMinutes(24));
        }
    }

    private static double ReadTiming(string[] lines)
    {
        Assert.Equal(3, lines.Length);
        var expected = new[] { "relay_seize", "dial_tone_read", "tcp_connected" };
        var values = new double[3];
        for (var i = 0; i < expected.Length; i++)
        {
            var fields = lines[i].Split('\t');
            Assert.Equal(2, fields.Length);
            Assert.Equal(expected[i], fields[1]);
            Assert.True(double.TryParse(fields[0], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out values[i]));
            Assert.True(double.IsFinite(values[i]) && values[i] >= 0);
        }
        Assert.True(values[0] < values[1] && values[1] < values[2]);
        return values[1] - values[0];
    }

    private static byte[] Edit(byte[] source)
    {
        Assert.Equal(36, source.Length);
        Assert.Equal(33, source[0]);
        var layout = Assert.IsType<NativeTableLayout>(NativeTableLayouts.Find(33, source, NativeTableLayouts.Later));
        var field = layout.Sections.SelectMany(section => section.Fields).Single(field => field.Key == "seizeDelay");
        Assert.Equal("10", field.Read(source));
        Assert.Equal(source, layout.Apply(source, new Dictionary<string, string>()));
        var edited = layout.Apply(source, new Dictionary<string, string> { ["seizeDelay"] = "200" });
        var expected = source.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(expected.AsSpan(2), 200);
        Assert.Equal(expected, edited);
        Assert.Equal("200", field.Read(edited));
        Assert.Equal(edited, layout.Apply(edited, new Dictionary<string, string>()));
        return edited;
    }
}
