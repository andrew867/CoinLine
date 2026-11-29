using HostPlatform.Infrastructure.Tables;
using HostPlatform.Protocols.Tables;

namespace HostPlatform.Tests.Integration;

internal sealed class NativeLocalExchangeFact : FactAttribute
{
    internal const string DirectoryVariable = "COINLINE_NATIVE_EXCHANGE_RUN_DIR";
    internal const string WireIdVariable = "COINLINE_NATIVE_EXCHANGE_WIRE_ID";
    internal const string RecordVariable = "COINLINE_NATIVE_EXCHANGE_RECORD";
    internal const string DigestVariable = "COINLINE_NATIVE_EXCHANGE_SHA256";

    public NativeLocalExchangeFact()
    {
        if (new[] { DirectoryVariable, WireIdVariable, RecordVariable, DigestVariable,
                PostgresIntegrationFact.ConnectionVariable }.Any(variable =>
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable))))
            Skip = "Requires fresh isolated PostgreSQL, a verified MT139 and independent native panel controls.";
    }
}

[Collection("PostgreSQL integration")]
public sealed class NativeLocalExchangeBenchTests
{
    [Fact]
    public void Double_compressed_exchange_edit_preserves_the_other_799_indexes()
    {
        var layout = NativeTableLayouts.DraftTemplates(139).Single();
        var blank = NativeTableLayouts.CreateDraftTemplate(layout);
        var fields = layout.Sections.SelectMany(section => section.Fields).ToArray();
        var values = fields.Where(field => field.Key.StartsWith("exchange-", StringComparison.Ordinal))
            .ToDictionary(field => field.Key, _ => "1");
        Assert.Equal(800, values.Count);
        values.Add("areaCode", "709");
        var baseline = layout.Apply(blank, values);
        var expected = Enumerable.Repeat((byte)0x55, 203).ToArray();
        expected[0] = 139;
        expected[1] = 0x70;
        expected[2] = 0x9e;
        Assert.Equal(expected, baseline);
        Edit(baseline);
    }

    [NativeLocalExchangeFact]
    public async Task Original_and_edited_exchange_records_receive_separate_native_acknowledgements()
    {
        var baseline = await File.ReadAllBytesAsync(Environment.GetEnvironmentVariable(NativeLocalExchangeFact.RecordVariable)!);
        Assert.Equal(Environment.GetEnvironmentVariable(NativeLocalExchangeFact.DigestVariable)!.ToLowerInvariant(),
            TablePayloadHasher.Sha256Hex(baseline).ToLowerInvariant());
        var edited = Edit(baseline);
        var directory = Environment.GetEnvironmentVariable(NativeLocalExchangeFact.DirectoryVariable)!;
        var wireId = Environment.GetEnvironmentVariable(NativeLocalExchangeFact.WireIdVariable)!;
        await using var bench = await NativeSelectedTableBench.StartAsync(directory, wireId,
            FirmwareTableProfiles.GraphicalMultiPay180, "mtr20-multipay-graphical", 139, "Local exchange rates");
        await Deliver(baseline, 1, "baseline");
        await bench.WaitForGateAsync("edit.ready", TimeSpan.FromMinutes(24));
        await Deliver(edited, 2, "edited");

        async Task Deliver(byte[] payload, int revision, string label)
        {
            var batch = await bench.QueueAsync(payload, revision);
            bench.Write($"ready-{label}.json", new { port = bench.Port, batchId = batch.Id,
                sha256 = TablePayloadHasher.Sha256Hex(payload), recordNumber = 139 });
            await bench.ObserveAsync(batch.Id, label, payload, TimeSpan.FromMinutes(24));
        }
    }

    private static byte[] Edit(byte[] baseline)
    {
        Assert.Equal(203, baseline.Length);
        Assert.Equal(139, baseline[0]);
        var layout = NativeTableLayouts.Find(139, baseline, NativeTableLayouts.Later)!;
        var fields = layout.Sections.SelectMany(section => section.Fields).ToArray();
        Assert.Equal("709", fields.Single(field => field.Key == "areaCode").Read(baseline));
        var rates = fields.Where(field => field.Key.StartsWith("exchange-", StringComparison.Ordinal)).ToArray();
        Assert.Equal(800, rates.Length);
        Assert.All(rates, field => Assert.Equal("1", field.Read(baseline)));
        Assert.Equal(baseline, layout.Apply(baseline, new Dictionary<string, string>()));
        var edited = layout.Apply(baseline, new Dictionary<string, string> { ["exchange-88.3"] = "2" });
        var expected = baseline.ToArray();
        expected[91] = 0x56;
        Assert.Equal(expected, edited);
        Assert.All(rates, field => Assert.Equal(field.Key == "exchange-88.3" ? "2" : "1", field.Read(edited)));
        Assert.Equal(edited, layout.Apply(edited, new Dictionary<string, string>()));
        return edited;
    }
}
