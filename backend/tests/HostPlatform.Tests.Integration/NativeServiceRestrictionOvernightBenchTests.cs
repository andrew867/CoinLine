using System.Globalization;
using System.Text.Json;
using HostPlatform.Infrastructure.Tables;
using HostPlatform.Protocols.Tables;

namespace HostPlatform.Tests.Integration;

internal sealed class NativeServiceRestrictionOvernightFact : FactAttribute
{
    internal const string DirectoryVariable = "COINLINE_NATIVE_RESTRICT_OVERNIGHT_RUN_DIR";
    internal const string WireIdVariable = "COINLINE_NATIVE_RESTRICT_OVERNIGHT_WIRE_ID";

    public NativeServiceRestrictionOvernightFact()
    {
        if (new[] { DirectoryVariable, WireIdVariable, PostgresIntegrationFact.ConnectionVariable }.Any(variable =>
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable))))
            Skip = "Requires an isolated native terminal, dedicated PostgreSQL and explicit overnight expiry selection.";
    }
}

[Collection("PostgreSQL integration")]
public sealed class NativeServiceRestrictionOvernightBenchTests
{
    private const int StartHour = 23;
    private const int StartMinute = 58;

    [Theory]
    [InlineData(0, 4, 0, 6)]
    [InlineData(10, 30, 10, 32)]
    [InlineData(23, 57, 23, 59)]
    public void Overnight_window_edits_preserve_the_exact_duration_and_reserved_bytes(int endHour, int endMinute, int durationHours, int durationMinutes)
    {
        var original = Disabled();
        var edited = Enable(original, endHour, endMinute);
        Assert.Equal(new byte[] { 58, 1, StartHour, StartMinute, (byte)durationHours, (byte)durationMinutes }, edited[..6]);
        Assert.Equal(original[6..], edited[6..]);
    }

    [NativeServiceRestrictionOvernightFact]
    public async Task Selected_overnight_window_receives_ack_and_observed_next_day_expiry_and_restoration()
    {
        var directory = Environment.GetEnvironmentVariable(NativeServiceRestrictionOvernightFact.DirectoryVariable)!;
        var wireId = Environment.GetEnvironmentVariable(NativeServiceRestrictionOvernightFact.WireIdVariable)!;
        var disabled = Disabled();
        await using var bench = await NativeSelectedTableBench.StartAsync(directory, wireId,
            FirmwareTableProfiles.GraphicalMultiPay180, "mtr20-multipay-graphical", 58, "Overnight restriction window");
        bench.Write("ready-listener.json", new { port = bench.Port });
        await bench.WaitForGateAsync("window.ready", TimeSpan.FromMinutes(15));
        using var selection = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(directory, "window.json")));
        var endHour = selection.RootElement.GetProperty("endHour").GetInt32();
        var endMinute = selection.RootElement.GetProperty("endMinute").GetInt32();
        var target = Enable(disabled, endHour, endMinute);
        await Deliver("window", target, 1);
        await bench.WaitForGateAsync("observed-window.ready", TimeSpan.FromMinutes(24));
        await Deliver("restored", disabled, 2);
        await bench.WaitForGateAsync("observed-restored.ready", TimeSpan.FromMinutes(24));

        async Task Deliver(string name, byte[] payload, int revision)
        {
            var batch = await bench.QueueAsync(payload, revision);
            bench.Write($"ready-{name}.json", new { port = bench.Port, batchId = batch.Id, recordNumber = 58,
                sha256 = TablePayloadHasher.Sha256Hex(payload), level = payload[1], hour = payload[2], minute = payload[3],
                durationHours = payload[4], durationMinutes = payload[5] });
            await bench.ObserveAsync(batch.Id, name, payload, TimeSpan.FromMinutes(20));
        }
    }

    private static byte[] Disabled()
    {
        var original = new byte[ServiceRestrictionWire.RecordLength];
        original[0] = ServiceRestrictionWire.MessageType;
        original[4] = 24;
        Assert.Equal("111928d2a0b35b01dac4f193ffd81b9e468d0f8bf0cc7d1590b667fecf403c9a",
            TablePayloadHasher.Sha256Hex(original).ToLowerInvariant());
        return original;
    }

    private static byte[] Enable(byte[] original, int endHour, int endMinute)
    {
        Assert.InRange(endHour, 0, 23); Assert.InRange(endMinute, 0, 59);
        var duration = (endHour * 60 + endMinute) + (1440 - StartHour * 60 - StartMinute);
        Assert.InRange(duration, 4, 1439); // An actual next-day expiry, not the special full-day duration.
        var layout = Assert.IsType<NativeTableLayout>(NativeTableLayouts.Find(58, original, NativeTableLayouts.Later));
        Assert.Equal(original, layout.Apply(original, new Dictionary<string, string>()));
        var edited = layout.Apply(original, new Dictionary<string, string>
        {
            ["restriction"] = "1", ["startHour"] = StartHour.ToString(CultureInfo.InvariantCulture),
            ["startMinute"] = StartMinute.ToString(CultureInfo.InvariantCulture),
            ["durationHours"] = (duration / 60).ToString(CultureInfo.InvariantCulture),
            ["durationMinutes"] = (duration % 60).ToString(CultureInfo.InvariantCulture)
        });
        var expected = original.ToArray();
        expected[1] = 1; expected[2] = StartHour; expected[3] = StartMinute;
        expected[4] = (byte)(duration / 60); expected[5] = (byte)(duration % 60);
        Assert.Equal(expected, edited);
        Assert.Null(ServiceRestrictionWire.ConfigurationIssue(edited, later: true));
        Assert.Equal(edited, layout.Apply(edited, new Dictionary<string, string>()));
        Assert.Equal(original, layout.Apply(edited, new Dictionary<string, string>
        {
            ["restriction"] = "0", ["startHour"] = "0", ["startMinute"] = "0",
            ["durationHours"] = "24", ["durationMinutes"] = "0"
        }));
        return edited;
    }
}
