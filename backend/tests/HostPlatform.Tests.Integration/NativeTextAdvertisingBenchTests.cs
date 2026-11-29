using System.Text;
using System.Text.Json;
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

    [Fact]
    public void Display_observation_verifier_rejects_missing_or_inconsistent_evidence()
    {
        var messages = ModeMessages.Select(CellLine).ToArray();
        var blank = new string(' ', 20);
        string[] reference = [..messages[..8], ..messages[..8]];
        ValidateStaticReference(reference);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => ValidateStaticReference(messages[..8]));
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => ValidateStaticReference([..reference, messages[8]]));
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => ReadNativeDisplaySamples([]));
        var full = "Please lift receiver\n" + messages[0] + "\n";
        var raw = Convert.ToHexString(Encoding.ASCII.GetBytes(full));
        string Row(double seconds, string display) => JsonSerializer.Serialize(new { elapsedSeconds = seconds, display, displayBytesHex = raw });
        Assert.Equal([messages[0]], ReadNativeDisplaySamples([Row(1, full)]));
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => ReadNativeDisplaySamples([Row(1, full), Row(1, full)]));
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => ReadNativeDisplaySamples([Row(1, "different text")]));

        // Generated checker fixture only; not a native observation.
        string[] Steps(string before, string after) => Enumerable.Range(1, 20).Select(step => before[step..] + after[..step]).ToArray();
        string[] complete = [messages[0], ..Steps(messages[0], messages[1]), messages[2], messages[3],
            ..Steps(messages[3], blank), messages[4], ..Steps(messages[4], messages[5]), ..Steps(messages[5], blank),
            messages[6], blank, messages[6], messages[7], messages[8], messages[7]];
        ValidateEditedModes(complete);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => ValidateEditedModes([..messages, messages[7]]));
    }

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
        await Observe("baseline", false);
        await Deliver(edited, 2, "edited");
        await Observe("edited", true);
        await Observe("restart", true);
        await Deliver(baseline, 3, "restored");
        await Observe("restored", false);

        async Task Deliver(byte[] payload, int revision, string label)
        {
            var batch = await bench.QueueAsync(payload, revision);
            bench.Write($"ready-{label}.json", new { port = bench.Port, batchId = batch.Id,
                sha256 = TablePayloadHasher.Sha256Hex(payload), recordNumber = 29 });
            await bench.ObserveAsync(batch.Id, label, payload, TimeSpan.FromMinutes(24));
        }

        async Task Observe(string label, bool modes)
        {
            // A filename alone cannot establish the native observation. Require
            // actual sampled display bytes and validate their ordered content.
            var file = $"{label}-observations.jsonl";
            await bench.WaitForGateAsync(file, TimeSpan.FromMinutes(24));
            var lines = ReadNativeDisplaySamples(await File.ReadAllLinesAsync(Path.Combine(directory, file)));
            if (modes) ValidateEditedModes(lines); else ValidateStaticReference(lines);
            bench.Write($"{label}-display-verified.json", new { samples = lines.Length, modes, verified = true });
        }
    }

    private static readonly string[] ModeMessages = ["BEFORE SCROLL IN", "ABCDEFGHIJKLMNOPQRST", "BEFORE SCROLL OUT", "QRSTUVWXYZ0123456789",
        "BEFORE BOTH", "1234567890ABCDEFGHIJ", "FLASH EXAMPLE", "ALTERNATING FIRST", "ALTERNATING SECOND"];

    private static string[] ReadNativeDisplaySamples(IEnumerable<string> samples)
    {
        var lines = new List<string>();
        var lastTime = -1d;
        foreach (var sample in samples)
        {
            using var json = JsonDocument.Parse(sample);
            var elapsed = json.RootElement.GetProperty("elapsedSeconds").GetDouble();
            Assert.True(double.IsFinite(elapsed) && elapsed > lastTime, "Native display samples must be time ordered.");
            lastTime = elapsed;
            var bytes = Convert.FromHexString(json.RootElement.GetProperty("displayBytesHex").GetString()!);
            Assert.Equal(42, bytes.Length);
            Assert.Equal((byte)'\n', bytes[20]); Assert.Equal((byte)'\n', bytes[41]);
            Assert.True(bytes.AsSpan(0, 20).SequenceEqual("Please lift receiver"u8), "Expected only the on-hook display.");
            Assert.All(bytes[21..41], cell => Assert.InRange(cell, (byte)32, (byte)126));
            Assert.Equal(Encoding.ASCII.GetString(bytes), json.RootElement.GetProperty("display").GetString());
            lines.Add(Encoding.ASCII.GetString(bytes.AsSpan(21, 20)));
        }
        Assert.NotEmpty(lines);
        return lines.ToArray();
    }

    private static string CellLine(string text) => text.PadRight(20);

    private static void ValidateStaticReference(string[] lines)
    {
        var cycle = ModeMessages[..8].Select(CellLine).ToArray();
        Assert.True(Ordered(lines, [..cycle, ..cycle]), "Two complete static rotations were not observed in order.");
        Assert.DoesNotContain(CellLine(ModeMessages[8]), lines);
    }

    private static void ValidateEditedModes(string[] lines)
    {
        var messages = ModeMessages.Select(CellLine).ToArray();
        Assert.True(Ordered(lines, [messages[0], messages[1], messages[2], messages[3], messages[4], messages[5], messages[6], messages[7], messages[8]]),
            "The full edited rotation, including the alternating partner, was not observed.");
        CheckScroll(messages[0], messages[1], "Scroll in");
        CheckScroll(messages[3], new string(' ', 20), "Scroll out");
        CheckScroll(messages[4], messages[5], "Combined scroll in");
        CheckScroll(messages[5], new string(' ', 20), "Combined scroll out");
        Assert.True(Ordered(lines, [messages[6], new string(' ', 20), messages[6]]), "Flash did not show text, blank, then text.");
        Assert.True(Ordered(lines, [messages[7], messages[8], messages[7]]), "Alternate mode did not show first, second, then first.");

        void CheckScroll(string before, string after, string name)
        {
            var expected = Enumerable.Range(1, 19).Select(step => before[step..] + after[..step]).ToArray();
            var best = 0;
            for (var start = Array.IndexOf(lines, before); start >= 0 && start < lines.Length;
                start = start + 1 < lines.Length ? Array.IndexOf(lines, before, start + 1) : -1)
            {
                var end = Array.IndexOf(lines, after, start + 1);
                if (end < 0) continue;
                var next = start + 1;
                var matches = 0;
                foreach (var line in expected)
                {
                    if (next >= end) break;
                    var found = Array.IndexOf(lines, line, next, end - next);
                    if (found < 0) continue;
                    matches++; next = found + 1;
                }
                best = Math.Max(best, matches);
            }
            // Independent sampling can miss individual 100 ms display steps.
            // Require a substantial ordered progression, not merely endpoints.
            Assert.True(best >= 8, $"{name}: only {best} ordered intermediate display states were observed.");
        }
    }

    private static bool Ordered(string[] actual, IEnumerable<string> expected)
    {
        var next = 0;
        foreach (var line in expected)
        {
            if (next >= actual.Length) return false;
            var index = Array.IndexOf(actual, line, next);
            if (index < 0) return false;
            next = index + 1;
        }
        return true;
    }

    private static (byte[] Baseline, byte[] Edited) BuildModeRecords()
    {
        var slots = Enumerable.Repeat(new AdvertisingSlot("", 0, 0, false, true), AdvertisingTableWire.SlotCount).ToArray();
        var messages = ModeMessages;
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
