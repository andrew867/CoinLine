using System.Buffers.Binary;
using HostPlatform.Infrastructure.Tables;
using HostPlatform.Protocols.Tables;

namespace HostPlatform.Tests.Integration;

internal sealed class NativeInternationalFallbackFact : FactAttribute
{
    internal const string DirectoryVariable = "COINLINE_NATIVE_INTERNATIONAL_FALLBACK_RUN_DIR";
    internal const string WireIdVariable = "COINLINE_NATIVE_INTERNATIONAL_FALLBACK_WIRE_ID";
    internal const string RecordVariable = "COINLINE_NATIVE_INTERNATIONAL_FALLBACK_RECORD";
    internal const string DigestVariable = "COINLINE_NATIVE_INTERNATIONAL_FALLBACK_SHA256";

    public NativeInternationalFallbackFact()
    {
        if (new[] { DirectoryVariable, WireIdVariable, RecordVariable, DigestVariable,
                PostgresIntegrationFact.ConnectionVariable }.Any(variable =>
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable))))
            Skip = "Requires independent PostgreSQL, verified retained MT151 and actual native fallback controls.";
    }
}

[Collection("PostgreSQL integration")]
public sealed class NativeInternationalFallbackBenchTests
{
    [Fact]
    public void Explicit_fallback_default_and_reject_edit_preserve_destination_and_reserved_bits()
    {
        var source = new byte[604];
        source[0] = 151;
        source[1] = 0xA0;
        source[3] = 0x53;
        BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(4 + 3 * 88), 44);
        source[270] = 6;
        Prepare(source);
    }

    [NativeInternationalFallbackFact]
    public async Task Selected_default_and_reject_fallback_records_receive_independent_native_acknowledgements()
    {
        var source = await File.ReadAllBytesAsync(Environment.GetEnvironmentVariable(NativeInternationalFallbackFact.RecordVariable)!);
        Assert.Equal(Environment.GetEnvironmentVariable(NativeInternationalFallbackFact.DigestVariable)!.ToLowerInvariant(),
            TablePayloadHasher.Sha256Hex(source).ToLowerInvariant());
        var (baseline, edited) = Prepare(source);
        var directory = Environment.GetEnvironmentVariable(NativeInternationalFallbackFact.DirectoryVariable)!;
        var wireId = Environment.GetEnvironmentVariable(NativeInternationalFallbackFact.WireIdVariable)!;
        await using var bench = await NativeSelectedTableBench.StartAsync(directory, wireId,
            FirmwareTableProfiles.GraphicalMultiPay180, "mtr20-multipay-graphical", 151, "International fallback policy");
        await Deliver(baseline, 1, "baseline");
        // The actual quiet native quote and unchanged destination controls must be
        // independently observed before releasing the single fallback-policy edit.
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

    private static (byte[] Baseline, byte[] Edited) Prepare(byte[] source)
    {
        Assert.Equal(604, source.Length);
        Assert.Equal(151, source[0]);
        var layout = Assert.IsType<NativeTableLayout>(NativeTableLayouts.Find(151, source, NativeTableLayouts.Later));
        var fields = layout.Sections.SelectMany(section => section.Fields).ToDictionary(field => field.Key);
        Assert.Equal("44", fields["country-88.country"].Read(source));
        Assert.Equal("6", fields["country-88.rate"].Read(source));
        Assert.Equal("0", fields["noMatch"].Read(source));
        Assert.Equal(source, layout.Apply(source, new Dictionary<string, string>()));
        var baseline = layout.Apply(source, new Dictionary<string, string>
        {
            ["noMatch"] = "1", ["fallback"] = "4", ["country-88.rate"] = "100"
        });
        var expected = source.ToArray();
        expected[1] = (byte)((expected[1] & 0xFC) | 1);
        expected[2] = 4;
        expected[270] = 100;
        Assert.Equal(expected, baseline);
        Assert.Equal(baseline, layout.Apply(baseline, new Dictionary<string, string>()));
        var edited = layout.Apply(baseline, new Dictionary<string, string> { ["noMatch"] = "2" });
        expected[1] = (byte)((expected[1] & 0xFC) | 2);
        Assert.Equal(expected, edited);
        Assert.Equal("100", fields["country-88.rate"].Read(edited));
        Assert.Equal("4", fields["fallback"].Read(edited));
        Assert.Equal("2", fields["noMatch"].Read(edited));
        Assert.Equal(edited, layout.Apply(edited, new Dictionary<string, string>()));
        return (baseline, edited);
    }
}
