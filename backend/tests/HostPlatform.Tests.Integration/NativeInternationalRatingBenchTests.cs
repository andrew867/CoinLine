using System.Buffers.Binary;
using HostPlatform.Infrastructure.Tables;
using HostPlatform.Protocols.Tables;

namespace HostPlatform.Tests.Integration;

internal sealed class NativeInternationalRatingFact : FactAttribute
{
    internal const string DirectoryVariable = "COINLINE_NATIVE_INTERNATIONAL_RUN_DIR";
    internal const string WireIdVariable = "COINLINE_NATIVE_INTERNATIONAL_WIRE_ID";
    internal const string RecordVariable = "COINLINE_NATIVE_INTERNATIONAL_RECORD";
    internal const string DigestVariable = "COINLINE_NATIVE_INTERNATIONAL_SHA256";

    public NativeInternationalRatingFact()
    {
        if (new[] { DirectoryVariable, WireIdVariable, RecordVariable, DigestVariable,
                PostgresIntegrationFact.ConnectionVariable }.Any(variable =>
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable))))
            Skip = "Requires fresh isolated PostgreSQL, the exact retained MT151, and independent native quote controls.";
    }
}

[Collection("PostgreSQL integration")]
public sealed class NativeInternationalRatingBenchTests
{
    [Fact]
    public void Single_country_reference_edit_preserves_fallback_other_destinations_and_reserved_bytes()
    {
        var record = new byte[604];
        record[0] = 151;
        record[1] = 0xA1;
        record[3] = 0x53;
        Set(13, 212, 6);
        Set(52, 33, 4);
        Set(88, 44, 4);
        Edit(record);

        void Set(int index, ushort prefix, byte code)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(4 + 3 * index), prefix);
            record[6 + 3 * index] = code;
        }
    }

    [NativeInternationalRatingFact]
    public async Task Original_and_single_country_reference_edit_receive_independent_native_acknowledgements()
    {
        var source = await File.ReadAllBytesAsync(Environment.GetEnvironmentVariable(NativeInternationalRatingFact.RecordVariable)!);
        Assert.Equal(Environment.GetEnvironmentVariable(NativeInternationalRatingFact.DigestVariable)!.ToLowerInvariant(),
            TablePayloadHasher.Sha256Hex(source).ToLowerInvariant());
        var edited = Edit(source);
        var directory = Environment.GetEnvironmentVariable(NativeInternationalRatingFact.DirectoryVariable)!;
        var wireId = Environment.GetEnvironmentVariable(NativeInternationalRatingFact.WireIdVariable)!;
        await using var bench = await NativeSelectedTableBench.StartAsync(directory, wireId,
            FirmwareTableProfiles.GraphicalMultiPay180, "mtr20-multipay-graphical", 151, "International rating reference");
        await Deliver(source, 1, "baseline");
        // The independent native observer must see both destinations with code 4 and
        // a distinct actual quote for a destination already assigned code 6. Do not
        // infer the alternate price from an unrelated archived rate table.
        await bench.WaitForGateAsync("edit.ready", TimeSpan.FromMinutes(24));
        await Deliver(edited, 2, "edited");

        async Task Deliver(byte[] payload, int revision, string label)
        {
            var batch = await bench.QueueAsync(payload, revision);
            bench.Write($"ready-{label}.json", new { port = bench.Port, batchId = batch.Id,
                sha256 = TablePayloadHasher.Sha256Hex(payload), recordNumber = 151 });
            await bench.ObserveAsync(batch.Id, label, payload, TimeSpan.FromMinutes(24));
        }
    }

    private static byte[] Edit(byte[] source)
    {
        Assert.Equal(604, source.Length);
        Assert.Equal(151, source[0]);
        var layout = Assert.IsType<NativeTableLayout>(NativeTableLayouts.Find(151, source, NativeTableLayouts.Later));
        var fields = layout.Sections.SelectMany(section => section.Fields).ToDictionary(field => field.Key);
        Assert.Equal("212", fields["country-13.country"].Read(source));
        Assert.Equal("6", fields["country-13.rate"].Read(source));
        Assert.Equal("33", fields["country-52.country"].Read(source));
        Assert.Equal("4", fields["country-52.rate"].Read(source));
        Assert.Equal("44", fields["country-88.country"].Read(source));
        Assert.Equal("4", fields["country-88.rate"].Read(source));
        Assert.Equal(source, layout.Apply(source, new Dictionary<string, string>()));
        var edited = layout.Apply(source, new Dictionary<string, string> { ["country-88.rate"] = "6" });
        var expected = source.ToArray();
        expected[6 + 3 * 88] = 6;
        Assert.Equal(expected, edited);
        Assert.Equal("6", fields["country-88.rate"].Read(edited));
        Assert.Equal(edited, layout.Apply(edited, new Dictionary<string, string>()));
        return edited;
    }
}
