using System.Buffers.Binary;
using HostPlatform.Infrastructure.Tables;
using HostPlatform.Protocols.Tables;

namespace HostPlatform.Tests.Integration;

internal sealed class NativeInternationalHostFallbackFact : FactAttribute
{
    internal const string DirectoryVariable = "COINLINE_NATIVE_INTERNATIONAL_HOST_FALLBACK_RUN_DIR";
    internal const string WireIdVariable = "COINLINE_NATIVE_INTERNATIONAL_HOST_FALLBACK_WIRE_ID";
    internal const string RecordVariable = "COINLINE_NATIVE_INTERNATIONAL_HOST_FALLBACK_RECORD";
    internal const string DigestVariable = "COINLINE_NATIVE_INTERNATIONAL_HOST_FALLBACK_SHA256";

    public NativeInternationalHostFallbackFact()
    {
        if (new[] { DirectoryVariable, WireIdVariable, RecordVariable, DigestVariable,
                PostgresIntegrationFact.ConnectionVariable }.Any(variable =>
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable))))
            Skip = "Requires independent PostgreSQL, an exact retained MT151 and actual no-payment native international fallback.";
    }
}

[Collection("PostgreSQL integration")]
public sealed class NativeInternationalHostFallbackBenchTests
{
    private static readonly string[] ExactAlternatives = ["011447700900123", "447700900123"];

    [Fact]
    public void Host_fallback_edit_preserves_explicit_destination_default_and_reserved_bits()
    {
        var source = new byte[604];
        source[0] = 151;
        source[1] = 0xA2;
        source[2] = 4;
        source[3] = 0x53;
        BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(4 + 3 * 88), 44);
        source[270] = 100;
        Edit(source);
    }

    [NativeInternationalHostFallbackFact]
    public async Task Explicit_international_host_fallback_requests_actual_exact_quote_after_selected_edit()
    {
        var source = await File.ReadAllBytesAsync(Environment.GetEnvironmentVariable(NativeInternationalHostFallbackFact.RecordVariable)!);
        Assert.Equal(Environment.GetEnvironmentVariable(NativeInternationalHostFallbackFact.DigestVariable)!.ToLowerInvariant(),
            TablePayloadHasher.Sha256Hex(source).ToLowerInvariant());
        var edited = Edit(source);
        var directory = Environment.GetEnvironmentVariable(NativeInternationalHostFallbackFact.DirectoryVariable)!;
        var wireId = Environment.GetEnvironmentVariable(NativeInternationalHostFallbackFact.WireIdVariable)!;
        await using var bench = await NativeSelectedTableBench.StartAsync(directory, wireId,
            FirmwareTableProfiles.GraphicalMultiPay180, "mtr20-multipay-graphical", 151, "International host fallback");
        var version = await bench.ConfigureInternationalFallbackQuoteAsync(ExactAlternatives);
        var batch = await bench.QueueAsync(edited, 1);
        bench.Write("ready-host-fallback.json", new { port = bench.Port, batchId = batch.Id,
            sha256 = TablePayloadHasher.Sha256Hex(edited), recordNumber = 151 });
        await bench.ObserveAsync(batch.Id, "host-fallback", edited, TimeSpan.FromMinutes(24));
        await bench.WaitForGateAsync("host-fallback-idle.ready", TimeSpan.FromMinutes(24));
        var before = await bench.CaptureRateContactIdsAsync("before");
        Assert.Empty(before);
        // The independent native panel controller enters only the exact local test
        // destination, observes the actual pricing prompt, and hangs up without coins.
        await bench.WaitForGateAsync("host-fallback-quote.ready", TimeSpan.FromMinutes(24));
        await bench.VerifyNewInternationalRateAsync(before, version, ExactAlternatives);
        await bench.WaitForGateAsync("host-fallback-neighbor.ready", TimeSpan.FromMinutes(24));
        var afterNeighbor = await bench.CaptureRateContactIdsAsync("after-neighbor");
        Assert.Single(afterNeighbor);
    }

    private static byte[] Edit(byte[] source)
    {
        Assert.Equal(604, source.Length);
        Assert.Equal(151, source[0]);
        var layout = Assert.IsType<NativeTableLayout>(NativeTableLayouts.Find(151, source, NativeTableLayouts.Later));
        var fields = layout.Sections.SelectMany(section => section.Fields).ToDictionary(field => field.Key);
        Assert.Equal("44", fields["country-88.country"].Read(source));
        Assert.Equal("100", fields["country-88.rate"].Read(source));
        Assert.Equal("4", fields["fallback"].Read(source));
        Assert.Equal("2", fields["noMatch"].Read(source));
        Assert.Equal(source, layout.Apply(source, new Dictionary<string, string>()));
        var edited = layout.Apply(source, new Dictionary<string, string> { ["noMatch"] = "0" });
        var expected = source.ToArray();
        expected[1] &= 0xFC;
        Assert.Equal(expected, edited);
        Assert.Equal("0", fields["noMatch"].Read(edited));
        Assert.Equal(edited, layout.Apply(edited, new Dictionary<string, string>()));
        return edited;
    }
}
