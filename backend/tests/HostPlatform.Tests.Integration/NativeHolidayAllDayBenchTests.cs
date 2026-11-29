using HostPlatform.Infrastructure.Tables;
using HostPlatform.Protocols.Tables;

namespace HostPlatform.Tests.Integration;

internal sealed class NativeHolidayAllDayFact : FactAttribute
{
    internal const string DirectoryVariable = "COINLINE_NATIVE_HOLIDAY_ALL_DAY_RUN_DIR";
    internal const string WireIdVariable = "COINLINE_NATIVE_HOLIDAY_ALL_DAY_WIRE_ID";
    internal const string RecordVariable = "COINLINE_NATIVE_HOLIDAY_ALL_DAY_RECORD";
    internal const string DigestVariable = "COINLINE_NATIVE_HOLIDAY_ALL_DAY_SHA256";

    public NativeHolidayAllDayFact()
    {
        if (new[] { DirectoryVariable, WireIdVariable, RecordVariable, DigestVariable,
                PostgresIntegrationFact.ConnectionVariable }.Any(variable =>
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable))))
            Skip = "Requires isolated PostgreSQL, the exact retained partial holiday schedule and independent native observation.";
    }
}

[Collection("PostgreSQL integration")]
public sealed class NativeHolidayAllDayBenchTests
{
    [Fact]
    public void Changing_only_first_holiday_window_to_all_day_preserves_date_and_discount_reference()
    {
        var source = new byte[95];
        source[0] = 152;
        source[15] = 11; source[16] = 29;
        source[55] = 24; source[57] = 0x10;
        source[69] = 2; source[71] = 8; source[73] = 0x90;
        source[81] = 0xC0; source[94] = 0x57;
        Edit(source);
    }

    [NativeHolidayAllDayFact]
    public async Task All_day_holiday_control_receives_native_ack_and_independent_observation()
    {
        var source = await File.ReadAllBytesAsync(Environment.GetEnvironmentVariable(NativeHolidayAllDayFact.RecordVariable)!);
        Assert.Equal(Environment.GetEnvironmentVariable(NativeHolidayAllDayFact.DigestVariable)!.ToLowerInvariant(),
            TablePayloadHasher.Sha256Hex(source).ToLowerInvariant());
        var allDay = Edit(source);
        var directory = Environment.GetEnvironmentVariable(NativeHolidayAllDayFact.DirectoryVariable)!;
        var wireId = Environment.GetEnvironmentVariable(NativeHolidayAllDayFact.WireIdVariable)!;
        await using var bench = await NativeSelectedTableBench.StartAsync(directory, wireId,
            FirmwareTableProfiles.GraphicalMultiPay180, "mtr20-multipay-graphical", 152, "Holiday all-day control");
        var batch = await bench.QueueAsync(allDay, 1);
        bench.Write("ready-all-day.json", new { port = bench.Port, batchId = batch.Id,
            sha256 = TablePayloadHasher.Sha256Hex(allDay), recordNumber = 152 });
        await bench.ObserveAsync(batch.Id, "all-day", allDay, TimeSpan.FromMinutes(24));
        await bench.WaitForGateAsync("observed.ready", TimeSpan.FromMinutes(24));
    }

    private static byte[] Edit(byte[] source)
    {
        Assert.Equal(95, source.Length);
        Assert.Equal(152, source[0]);
        var layout = Assert.IsType<NativeTableLayout>(NativeTableLayouts.Find(152, source, NativeTableLayouts.Later));
        var fields = layout.Sections.SelectMany(section => section.Fields).ToDictionary(field => field.Key);
        Assert.Equal(source, layout.Apply(source, new Dictionary<string, string>()));
        Assert.Equal("11", fields["holiday-7.month"].Read(source));
        Assert.Equal("29", fields["holiday-7.day"].Read(source));
        Assert.Equal("2", fields["period-6.startHour"].Read(source));
        Assert.Equal("0", fields["period-6.startMinute"].Read(source));
        Assert.Equal("8", fields["period-6.endHour"].Read(source));
        Assert.Equal("0", fields["period-6.endMinute"].Read(source));
        Assert.Equal("0", fields["period-6.localIndex"].Read(source));
        Assert.Equal("1", fields["period-6.localPayment"].Read(source));
        Assert.Equal("0", fields["period-7.startHour"].Read(source));
        Assert.Equal("0", fields["period-7.endHour"].Read(source));
        Assert.Equal("0", fields["period-7.localPayment"].Read(source));
        var target = layout.Apply(source, new Dictionary<string, string>
        {
            ["period-6.startHour"] = "0", ["period-6.endHour"] = "24"
        });
        var expected = source.ToArray();
        expected[69] = 0; expected[71] = 24;
        Assert.Equal(expected, target);
        Assert.Equal(target, layout.Apply(target, new Dictionary<string, string>()));
        return target;
    }
}
