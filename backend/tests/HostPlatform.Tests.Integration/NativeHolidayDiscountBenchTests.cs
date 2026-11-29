using HostPlatform.Infrastructure.Tables;
using HostPlatform.Protocols.Tables;

namespace HostPlatform.Tests.Integration;

internal sealed class NativeHolidayDiscountFact : FactAttribute
{
    internal const string DirectoryVariable = "COINLINE_NATIVE_HOLIDAY_RUN_DIR";
    internal const string WireIdVariable = "COINLINE_NATIVE_HOLIDAY_WIRE_ID";
    internal const string RecordVariable = "COINLINE_NATIVE_HOLIDAY_RECORD";
    internal const string DigestVariable = "COINLINE_NATIVE_HOLIDAY_SHA256";

    public NativeHolidayDiscountFact()
    {
        if (new[] { DirectoryVariable, WireIdVariable, RecordVariable, DigestVariable,
                PostgresIntegrationFact.ConnectionVariable }.Any(variable =>
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable))))
            Skip = "Requires isolated PostgreSQL, the exact previously qualified coin-only schedule and independent holiday observations.";
    }
}

[Collection("PostgreSQL integration")]
public sealed class NativeHolidayDiscountBenchTests
{
    [Fact]
    public void Recurring_holiday_day_edit_preserves_every_schedule_and_other_date()
    {
        var reference = new byte[95];
        reference[0] = 152;
        reference[15] = 11; reference[16] = 11;
        reference[55] = 24; reference[57] = 0x10;
        reference[71] = 24;
        Edit(reference);
    }

    [NativeHolidayDiscountFact]
    public async Task Holiday_selection_and_restoration_receive_independent_native_acknowledgements()
    {
        var reference = await File.ReadAllBytesAsync(Environment.GetEnvironmentVariable(NativeHolidayDiscountFact.RecordVariable)!);
        Assert.Equal(Environment.GetEnvironmentVariable(NativeHolidayDiscountFact.DigestVariable)!.ToLowerInvariant(),
            TablePayloadHasher.Sha256Hex(reference).ToLowerInvariant());
        var holiday = Edit(reference);
        var directory = Environment.GetEnvironmentVariable(NativeHolidayDiscountFact.DirectoryVariable)!;
        var wireId = Environment.GetEnvironmentVariable(NativeHolidayDiscountFact.WireIdVariable)!;
        await using var bench = await NativeSelectedTableBench.StartAsync(directory, wireId,
            FirmwareTableProfiles.GraphicalMultiPay180, "mtr20-multipay-graphical", 152, "Recurring holiday schedule");

        // The reference has already produced the distinct coin discount on the same
        // actual Sunday. Confirm the edited holiday observation before restoration.
        await Deliver(holiday, 1, "holiday");
        await bench.WaitForGateAsync("restore.ready", TimeSpan.FromMinutes(24));
        await Deliver(reference, 2, "restored");
        await bench.WaitForGateAsync("observed.ready", TimeSpan.FromMinutes(24));

        async Task Deliver(byte[] payload, int revision, string label)
        {
            var batch = await bench.QueueAsync(payload, revision);
            bench.Write($"ready-{label}.json", new { port = bench.Port, batchId = batch.Id,
                sha256 = TablePayloadHasher.Sha256Hex(payload), recordNumber = 152 });
            await bench.ObserveAsync(batch.Id, label, payload, TimeSpan.FromMinutes(24));
        }
    }

    private static byte[] Edit(byte[] source)
    {
        Assert.Equal(95, source.Length);
        Assert.Equal(152, source[0]);
        var layout = Assert.IsType<NativeTableLayout>(NativeTableLayouts.Find(152, source, NativeTableLayouts.Later));
        var fields = layout.Sections.SelectMany(section => section.Fields).ToDictionary(field => field.Key);
        Assert.Equal(source, layout.Apply(source, new Dictionary<string, string>()));
        Assert.Equal("11", fields["holiday-7.month"].Read(source));
        Assert.Equal("11", fields["holiday-7.day"].Read(source));
        Assert.DoesNotContain(Enumerable.Range(0, 10), i => fields[$"holiday-{i}.month"].Read(source) == "11"
            && fields[$"holiday-{i}.day"].Read(source) == "29");
        Assert.Equal("0", fields["period-4.startHour"].Read(source));
        Assert.Equal("0", fields["period-4.startMinute"].Read(source));
        Assert.Equal("24", fields["period-4.endHour"].Read(source));
        Assert.Equal("0", fields["period-4.endMinute"].Read(source));
        Assert.Equal("1", fields["period-4.localPayment"].Read(source));
        Assert.Equal("0", fields["period-4.localIndex"].Read(source));
        Assert.Equal("0", fields["period-6.startHour"].Read(source));
        Assert.Equal("0", fields["period-6.startMinute"].Read(source));
        Assert.Equal("24", fields["period-6.endHour"].Read(source));
        Assert.Equal("0", fields["period-6.endMinute"].Read(source));
        Assert.Equal("0", fields["period-6.localPayment"].Read(source));

        var edited = layout.Apply(source, new Dictionary<string, string> { ["holiday-7.day"] = "29" });
        var expected = source.ToArray();
        expected[16] = 29;
        Assert.Equal(expected, edited);
        Assert.Equal("29", fields["holiday-7.day"].Read(edited));
        Assert.Equal(edited, layout.Apply(edited, new Dictionary<string, string>()));
        Assert.Equal(source, layout.Apply(edited, new Dictionary<string, string> { ["holiday-7.day"] = "11" }));
        return edited;
    }
}
