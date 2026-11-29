using HostPlatform.Infrastructure.Tables;
using HostPlatform.Protocols.Tables;

namespace HostPlatform.Tests.Integration;

internal sealed class NativeNumberingCurrencyDisplayFact : FactAttribute
{
    internal const string DirectoryVariable = "COINLINE_NATIVE_NUMBERING_CURRENCY_RUN_DIR";
    internal const string WireIdVariable = "COINLINE_NATIVE_NUMBERING_CURRENCY_WIRE_ID";
    internal const string ReferenceVariable = "COINLINE_NATIVE_NUMBERING_CURRENCY_REFERENCE";

    public NativeNumberingCurrencyDisplayFact()
    {
        if (new[] { DirectoryVariable, WireIdVariable, ReferenceVariable, PostgresIntegrationFact.ConnectionVariable }.Any(variable =>
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable))))
            Skip = "Requires isolated PostgreSQL, an independent earlier terminal and a reviewed synthetic MT62 reference.";
    }
}

[Collection("PostgreSQL integration")]
public sealed class NativeNumberingCurrencyDisplayBenchTests
{
    private const string ReferenceDigest = "afedea9009f3c875e8fa1aa2efdfd6ca5d21f905be868974752d6b6fb21413a2";

    [Fact]
    public void Earlier_currency_fields_and_single_symbol_edit_do_not_change_the_numbering_rules()
    {
        var reference = new byte[353]; reference[0] = 62;
        reference[19] = 0x76; reference[29] = 0x56; // Noncredential sentinel fields outside the display tail.
        Build(reference);
    }

    [NativeNumberingCurrencyDisplayFact]
    public async Task Selected_earlier_currency_reference_symbol_and_restoration_receive_native_observations()
    {
        var directory = Environment.GetEnvironmentVariable(NativeNumberingCurrencyDisplayFact.DirectoryVariable)!;
        var wireId = Environment.GetEnvironmentVariable(NativeNumberingCurrencyDisplayFact.WireIdVariable)!;
        var reference = await File.ReadAllBytesAsync(Environment.GetEnvironmentVariable(NativeNumberingCurrencyDisplayFact.ReferenceVariable)!);
        Assert.Equal(ReferenceDigest, TablePayloadHasher.Sha256Hex(reference).ToLowerInvariant());
        var (custom, marked) = Build(reference);
        await using var bench = await NativeSelectedTableBench.StartAsync(directory, wireId,
            FirmwareTableProfiles.MultiPay200, "mtr19-multipay", 62, "Earlier currency display");

        await Deliver("reference", reference, 1);
        await bench.WaitForGateAsync("observed-reference.ready", TimeSpan.FromMinutes(24));
        await Deliver("custom", custom, 2);
        await bench.WaitForGateAsync("observed-custom.ready", TimeSpan.FromMinutes(24));
        await Deliver("edited", marked, 3);
        await bench.WaitForGateAsync("observed-edited.ready", TimeSpan.FromMinutes(24));
        await Deliver("restored", reference, 4);
        await bench.WaitForGateAsync("observed-restored.ready", TimeSpan.FromMinutes(24));

        async Task Deliver(string name, byte[] payload, int revision)
        {
            var batch = await bench.QueueAsync(payload, revision);
            bench.Write($"ready-{name}.json", new { port = bench.Port, batchId = batch.Id, recordNumber = 62,
                sha256 = TablePayloadHasher.Sha256Hex(payload) });
            await bench.ObserveAsync(batch.Id, name, payload, TimeSpan.FromMinutes(20));
        }
    }

    private static (byte[] Custom, byte[] Edited) Build(byte[] reference)
    {
        Assert.Equal(353, reference.Length); Assert.Equal(62, reference[0]);
        Assert.All(reference[345..], value => Assert.Equal(0, value));
        var layout = Assert.IsType<NativeTableLayout>(NativeTableLayouts.Find(62, reference, NativeTableLayouts.MultiPay));
        Assert.Equal(reference, layout.Apply(reference, new Dictionary<string, string>()));
        var custom = layout.Apply(reference, new Dictionary<string, string>
        {
            ["currencySymbol"] = "$", ["currencyVoice"] = "6", ["currencyWidth"] = "4", ["currencyPrecision"] = "2", ["formatCurrency"] = "true"
        });
        var expected = reference.ToArray(); new byte[] { 0x24, 0, 0, 0, 6, 4, 2, 1 }.CopyTo(expected, 345);
        Assert.Equal(expected, custom);
        var edited = layout.Apply(custom, new Dictionary<string, string> { ["currencySymbol"] = "C$" });
        var expectedEdited = custom.ToArray(); expectedEdited[345] = 0x43; expectedEdited[346] = 0x24;
        Assert.Equal(expectedEdited, edited);
        Assert.Equal(reference[..345], edited[..345]);
        Assert.Equal(custom, layout.Apply(edited, new Dictionary<string, string> { ["currencySymbol"] = "$" }));
        Assert.Equal(reference, layout.Apply(custom, new Dictionary<string, string>
        {
            ["currencySymbol"] = "", ["currencyVoice"] = "0", ["currencyWidth"] = "0", ["currencyPrecision"] = "0", ["formatCurrency"] = "false"
        }));
        return (custom, edited);
    }
}
