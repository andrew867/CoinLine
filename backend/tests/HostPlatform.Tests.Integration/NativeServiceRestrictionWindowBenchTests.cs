using System.Text.Json;
using HostPlatform.Infrastructure.Tables;
using HostPlatform.Protocols.Tables;

namespace HostPlatform.Tests.Integration;

internal sealed class NativeServiceRestrictionWindowFact : FactAttribute
{
    internal const string DirectoryVariable = "COINLINE_NATIVE_RESTRICT_WINDOW_RUN_DIR";
    internal const string WireIdVariable = "COINLINE_NATIVE_RESTRICT_WINDOW_WIRE_ID";

    public NativeServiceRestrictionWindowFact()
    {
        if (new[] { DirectoryVariable, WireIdVariable, PostgresIntegrationFact.ConnectionVariable }.Any(variable =>
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable))))
            Skip = "Requires an isolated native terminal, dedicated PostgreSQL and explicit time-window selection.";
    }
}

[Collection("PostgreSQL integration")]
public sealed class NativeServiceRestrictionWindowBenchTests
{
    [Fact]
    public void Daily_level_one_window_changes_only_named_fields()
    {
        var original = Disabled();
        var edited = Enable(original, 6, 43, 6);
        Assert.Equal(new byte[] { 58, 1, 6, 43, 0, 6 }, edited[..6]);
        Assert.Equal(original[6..], edited[6..]);
    }

    [NativeServiceRestrictionWindowFact]
    public async Task Selected_bounded_window_receives_ack_and_independently_observed_expiry()
    {
        var directory = Environment.GetEnvironmentVariable(NativeServiceRestrictionWindowFact.DirectoryVariable)!;
        var wireId = Environment.GetEnvironmentVariable(NativeServiceRestrictionWindowFact.WireIdVariable)!;
        await using var bench = await NativeSelectedTableBench.StartAsync(directory, wireId,
            FirmwareTableProfiles.GraphicalMultiPay180, "mtr20-multipay-graphical", 58, "Daily restriction window");
        bench.Write("ready-listener.json", new { port = bench.Port });
        await bench.WaitForGateAsync("window.ready", TimeSpan.FromMinutes(15));
        using var selection = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(directory, "window.json")));
        var hour = selection.RootElement.GetProperty("hour").GetInt32();
        var minute = selection.RootElement.GetProperty("minute").GetInt32();
        var duration = selection.RootElement.GetProperty("durationMinutes").GetInt32();
        var target = Enable(Disabled(), hour, minute, duration);
        var batch = await bench.QueueAsync(target, 1);
        bench.Write("ready-window.json", new { port = bench.Port, batchId = batch.Id, recordNumber = 58,
            sha256 = TablePayloadHasher.Sha256Hex(target), hour, minute, duration });
        await bench.ObserveAsync(batch.Id, "window", target, TimeSpan.FromMinutes(20));
        await bench.WaitForGateAsync("observed.ready", TimeSpan.FromMinutes(24));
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

    private static byte[] Enable(byte[] original, int hour, int minute, int duration)
    {
        Assert.InRange(hour, 0, 23); Assert.InRange(minute, 0, 59);
        Assert.InRange(duration, 4, 10);
        Assert.True(hour * 60 + minute + duration < 1440, "This comparison does not cross midnight.");
        var layout = Assert.IsType<NativeTableLayout>(NativeTableLayouts.Find(58, original, NativeTableLayouts.Later));
        Assert.Equal(original, layout.Apply(original, new Dictionary<string, string>()));
        var edited = layout.Apply(original, new Dictionary<string, string>
        {
            ["restriction"] = "1", ["startHour"] = hour.ToString(), ["startMinute"] = minute.ToString(),
            ["durationHours"] = "0", ["durationMinutes"] = duration.ToString()
        });
        var expected = original.ToArray();
        expected[1] = 1; expected[2] = (byte)hour; expected[3] = (byte)minute; expected[4] = 0; expected[5] = (byte)duration;
        Assert.Equal(expected, edited);
        Assert.Null(ServiceRestrictionWire.ConfigurationIssue(edited, later: true));
        Assert.Equal(edited, layout.Apply(edited, new Dictionary<string, string>()));
        return edited;
    }
}
