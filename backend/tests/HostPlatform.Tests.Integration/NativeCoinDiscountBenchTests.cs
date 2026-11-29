using HostPlatform.Infrastructure.Tables;
using HostPlatform.Protocols.Tables;

namespace HostPlatform.Tests.Integration;

internal sealed class NativeCoinDiscountFact : FactAttribute
{
    internal const string DirectoryVariable = "COINLINE_NATIVE_DISCOUNT_RUN_DIR";
    internal const string WireIdVariable = "COINLINE_NATIVE_DISCOUNT_WIRE_ID";
    internal const string RecordVariable = "COINLINE_NATIVE_DISCOUNT_RECORD";
    internal const string DigestVariable = "COINLINE_NATIVE_DISCOUNT_SHA256";

    public NativeCoinDiscountFact()
    {
        if (new[] { DirectoryVariable, WireIdVariable, RecordVariable, DigestVariable,
                PostgresIntegrationFact.ConnectionVariable }.Any(variable =>
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable))))
            Skip = "Requires isolated PostgreSQL, an exact MT152 reference and independent native coin-only observations.";
    }
}

[Collection("PostgreSQL integration")]
public sealed class NativeCoinDiscountBenchTests
{
    [Fact]
    public void Coin_only_discount_uses_the_native_editor_and_changes_only_the_selected_schedule_bit()
    {
        var schedule = new byte[95];
        schedule[0] = 152;
        schedule[55] = 24; // Sunday first period ends at 24:00.
        for (var period = 0; period < 8; period++)
            for (var zone = 0; zone < 4; zone++)
                schedule[25 + period * 8 + zone] = 0xB0;
        BuildSchedules(schedule);
        BuildDiscount();
    }

    [NativeCoinDiscountFact]
    public async Task Disabled_reference_and_coin_only_schedule_receive_independent_native_acknowledgements()
    {
        var reference = await File.ReadAllBytesAsync(Environment.GetEnvironmentVariable(NativeCoinDiscountFact.RecordVariable)!);
        Assert.Equal(Environment.GetEnvironmentVariable(NativeCoinDiscountFact.DigestVariable)!.ToLowerInvariant(),
            TablePayloadHasher.Sha256Hex(reference).ToLowerInvariant());
        var (baseline, edited) = BuildSchedules(reference);
        var discount = BuildDiscount();
        var directory = Environment.GetEnvironmentVariable(NativeCoinDiscountFact.DirectoryVariable)!;
        var wireId = Environment.GetEnvironmentVariable(NativeCoinDiscountFact.WireIdVariable)!;
        await using var bench = await NativeSelectedTableBench.StartAsync(directory, wireId,
            FirmwareTableProfiles.GraphicalMultiPay180, "mtr20-multipay-graphical", 152, "Coin discount schedule");

        await Deliver(new Dictionary<int, byte[]> { [93] = discount, [152] = baseline }, 1, "baseline");
        // Observe the unchanged base price on the terminal's actual Sunday clock
        // and a small refundable coin input before enabling the schedule.
        await bench.WaitForGateAsync("edit.ready", TimeSpan.FromMinutes(24));
        await Deliver(new Dictionary<int, byte[]> { [152] = edited }, 2, "edited");
        // Final gate requires independent price and unchanged-neighbor observations.
        await bench.WaitForGateAsync("observed.ready", TimeSpan.FromMinutes(24));

        async Task Deliver(IReadOnlyDictionary<int, byte[]> records, int revision, string label)
        {
            var batch = await bench.QueueRecordsAsync(records, revision);
            bench.Write($"ready-{label}.json", new { port = bench.Port, batchId = batch.Id,
                records = records.OrderBy(pair => pair.Key).Select(pair => new
                {
                    number = pair.Key, length = pair.Value.Length, sha256 = TablePayloadHasher.Sha256Hex(pair.Value)
                }).ToArray() });
            await bench.ObserveRecordsAsync(batch.Id, label, records, TimeSpan.FromMinutes(24));
        }
    }

    private static byte[] BuildDiscount()
    {
        // No existing card record, issuer material, credentials or card service is used.
        // All changes are ordinary charge-percentage fields on an inactive synthetic template.
        var template = NativeTableLayouts.DraftTemplates(93).Single(item => item.Profile == NativeTableLayouts.Later);
        var inactive = NativeTableLayouts.CreateDraftTemplate(template);
        var layout = Assert.IsType<NativeTableLayout>(NativeTableLayouts.Find(93, inactive, NativeTableLayouts.Later));
        var configured = layout.Apply(inactive, new Dictionary<string, string>
        {
            ["discount-0.localMode"] = "1", ["discount-0.localInitial"] = "80", ["discount-0.localLater"] = "80"
        });
        Assert.Equal(new[] { 65, 81, 82 }, Enumerable.Range(0, inactive.Length).Where(index => inactive[index] != configured[index]));
        var readback = Assert.IsType<NativeTableLayout>(NativeTableLayouts.Find(93, configured, NativeTableLayouts.Later));
        var fields = readback.Sections.SelectMany(section => section.Fields).ToDictionary(field => field.Key);
        Assert.Equal("1", fields["discount-0.localMode"].Read(configured));
        Assert.Equal("80", fields["discount-0.localInitial"].Read(configured));
        Assert.Equal(configured, readback.Apply(configured, new Dictionary<string, string>()));
        return configured;
    }

    private static (byte[] Baseline, byte[] Edited) BuildSchedules(byte[] source)
    {
        Assert.Equal(95, source.Length);
        Assert.Equal(152, source[0]);
        var layout = Assert.IsType<NativeTableLayout>(NativeTableLayouts.Find(152, source, NativeTableLayouts.Later));
        var fields = layout.Sections.SelectMany(section => section.Fields).ToDictionary(field => field.Key);
        Assert.Equal(source, layout.Apply(source, new Dictionary<string, string>()));
        Assert.Equal("0", fields["period-4.startHour"].Read(source));
        Assert.Equal("0", fields["period-4.startMinute"].Read(source));
        Assert.Equal("24", fields["period-4.endHour"].Read(source));
        Assert.Equal("0", fields["period-4.endMinute"].Read(source));
        Assert.Equal("0", fields["period-4.localIndex"].Read(source));
        var paymentFields = fields.Keys.Where(key => key.StartsWith("period-", StringComparison.Ordinal) && key.EndsWith("Payment", StringComparison.Ordinal))
            .ToDictionary(key => key, _ => "0");
        Assert.Equal(32, paymentFields.Count);
        var baseline = layout.Apply(source, paymentFields);
        var expected = source.ToArray();
        for (var period = 0; period < 8; period++)
            for (var zone = 0; zone < 4; zone++)
                expected[25 + period * 8 + zone] &= 0xCF;
        Assert.Equal(expected, baseline);
        var edited = layout.Apply(baseline, new Dictionary<string, string> { ["period-4.localPayment"] = "1" });
        expected[57] |= 0x10;
        Assert.Equal(expected, edited);
        Assert.Equal("1", fields["period-4.localPayment"].Read(edited));
        Assert.Equal("0", fields["period-4.localIndex"].Read(edited));
        Assert.Equal(edited, layout.Apply(edited, new Dictionary<string, string>()));
        return (baseline, edited);
    }
}
