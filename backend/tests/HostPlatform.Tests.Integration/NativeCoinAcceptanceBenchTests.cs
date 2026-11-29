using System.Buffers.Binary;
using HostPlatform.Infrastructure.Tables;
using HostPlatform.Protocols.Tables;

namespace HostPlatform.Tests.Integration;

internal sealed class NativeCoinAcceptanceFact : FactAttribute
{
    internal const string DirectoryVariable = "COINLINE_NATIVE_COIN_RUN_DIR";
    internal const string WireIdVariable = "COINLINE_NATIVE_COIN_WIRE_ID";
    internal const string RecordVariable = "COINLINE_NATIVE_COIN_RECORD";
    internal const string DigestVariable = "COINLINE_NATIVE_COIN_SHA256";

    public NativeCoinAcceptanceFact()
    {
        if (new[] { DirectoryVariable, WireIdVariable, RecordVariable, DigestVariable,
                PostgresIntegrationFact.ConnectionVariable }.Any(variable =>
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable))))
            Skip = "Requires independent PostgreSQL, an exact retained MT50 and native physical coin controls.";
    }
}

[Collection("PostgreSQL integration")]
public sealed class NativeCoinAcceptanceBenchTests
{
    [Fact]
    public void Disabling_one_dime_slot_retains_values_windows_other_slots_and_reserved_flags()
    {
        var source = new byte[CoinValidationWire.RecordLength];
        source[0] = CoinValidationWire.MessageType;
        BinaryPrimitives.WriteInt16LittleEndian(source.AsSpan(1), 5);
        BinaryPrimitives.WriteInt16LittleEndian(source.AsSpan(5), 10);
        source[65] = 3;
        source[67] = 0x53; // Includes independent reserved bits.
        source[104] = 0x35;
        Edit(source);
    }

    [Fact]
    public void Disabling_both_dime_channels_and_windows_retains_all_other_slots_and_reserved_flags()
    {
        var source = new byte[CoinValidationWire.RecordLength];
        source[0] = CoinValidationWire.MessageType;
        BinaryPrimitives.WriteInt16LittleEndian(source.AsSpan(1), 5);
        BinaryPrimitives.WriteInt16LittleEndian(source.AsSpan(5), 10);
        BinaryPrimitives.WriteInt16LittleEndian(source.AsSpan(13), 10);
        source[65] = 3;
        source[67] = 0x53;
        source[71] = 0xA3;
        source[104] = 0x35;
        DisableDenomination(source);
    }

    [NativeCoinAcceptanceFact]
    public async Task Original_and_single_slot_edited_coin_records_receive_native_acknowledgements()
    {
        var source = await File.ReadAllBytesAsync(Environment.GetEnvironmentVariable(NativeCoinAcceptanceFact.RecordVariable)!);
        Assert.Equal(Environment.GetEnvironmentVariable(NativeCoinAcceptanceFact.DigestVariable)!.ToLowerInvariant(),
            TablePayloadHasher.Sha256Hex(source).ToLowerInvariant());
        var edited = Edit(source);
        var directory = Environment.GetEnvironmentVariable(NativeCoinAcceptanceFact.DirectoryVariable)!;
        var wireId = Environment.GetEnvironmentVariable(NativeCoinAcceptanceFact.WireIdVariable)!;
        await using var bench = await NativeSelectedTableBench.StartAsync(directory, wireId,
            FirmwareTableProfiles.GraphicalMultiPay180, "mtr20-multipay-graphical", 50, "Coin slot acceptance");
        await Deliver(source, 1, "baseline");
        // Independent native panel operator observes the same initial local charge,
        // physical dime and nickel inputs, and hook replacement without any voice call.
        await bench.WaitForGateAsync("edit.ready", TimeSpan.FromMinutes(24));
        await Deliver(edited, 2, "edited");

        async Task Deliver(byte[] payload, int revision, string label)
        {
            var batch = await bench.QueueAsync(payload, revision);
            bench.Write($"ready-{label}.json", new { port = bench.Port, batchId = batch.Id,
                sha256 = TablePayloadHasher.Sha256Hex(payload), recordNumber = 50 });
            await bench.ObserveAsync(batch.Id, label, payload, TimeSpan.FromMinutes(24));
        }
    }

    [NativeCoinAcceptanceFact]
    public async Task Coherent_denomination_disable_record_receives_a_separate_native_acknowledgement()
    {
        var source = await File.ReadAllBytesAsync(Environment.GetEnvironmentVariable(NativeCoinAcceptanceFact.RecordVariable)!);
        Assert.Equal(Environment.GetEnvironmentVariable(NativeCoinAcceptanceFact.DigestVariable)!.ToLowerInvariant(),
            TablePayloadHasher.Sha256Hex(source).ToLowerInvariant());
        var edited = DisableDenomination(source);
        var directory = Environment.GetEnvironmentVariable(NativeCoinAcceptanceFact.DirectoryVariable)!;
        var wireId = Environment.GetEnvironmentVariable(NativeCoinAcceptanceFact.WireIdVariable)!;
        await using var bench = await NativeSelectedTableBench.StartAsync(directory, wireId,
            FirmwareTableProfiles.GraphicalMultiPay180, "mtr20-multipay-graphical", 50, "Coin denomination disable");
        // Use the separately retained state from the one-slot control. Its unchanged
        // dime credit was real; do not count that result as denomination rejection.
        var batch = await bench.QueueAsync(edited, 1);
        bench.Write("ready-denomination.json", new { port = bench.Port, batchId = batch.Id,
            sha256 = TablePayloadHasher.Sha256Hex(edited), recordNumber = 50 });
        await bench.ObserveAsync(batch.Id, "denomination", edited, TimeSpan.FromMinutes(24));
    }

    private static byte[] Edit(byte[] source)
    {
        var layout = Assert.IsType<NativeTableLayout>(NativeTableLayouts.Find(50, source));
        var before = CoinValidationWire.ReadSlots(source)!;
        // The independently established regional-nine validator maps the physical dime
        // input to one-based slot 3. Do not disable other dime or nickel channels.
        Assert.Equal(new CoinValidationWire.Slot(3, 10, true, true), before[2]);
        Assert.Equal(new CoinValidationWire.Slot(1, 5, true, true), before[0]);
        Assert.Equal(source, layout.Apply(source, new Dictionary<string, string>()));
        var edited = layout.Apply(source, new Dictionary<string, string> { ["coin-2.accepted"] = "false" });
        var expected = source.ToArray();
        expected[67] &= 0xFD;
        Assert.Equal(expected, edited);
        var after = CoinValidationWire.ReadSlots(edited)!;
        Assert.Equal(new CoinValidationWire.Slot(3, 10, true, false), after[2]);
        Assert.Equal(before.Where(slot => slot.Number != 3), after.Where(slot => slot.Number != 3));
        Assert.Equal(edited, layout.Apply(edited, new Dictionary<string, string>()));
        return edited;
    }

    private static byte[] DisableDenomination(byte[] source)
    {
        var layout = Assert.IsType<NativeTableLayout>(NativeTableLayouts.Find(50, source));
        var before = CoinValidationWire.ReadSlots(source)!;
        Assert.Equal(new[] { 3, 7 }, before.Where(slot => slot.ValueMinorUnits == 10).Select(slot => slot.Number));
        Assert.Equal(new CoinValidationWire.Slot(3, 10, true, true), before[2]);
        Assert.Equal(new CoinValidationWire.Slot(7, 10, true, true), before[6]);
        Assert.Equal(source, layout.Apply(source, new Dictionary<string, string>()));
        var edited = layout.Apply(source, new Dictionary<string, string>
        {
            ["coin-2.accepted"] = "false", ["coin-2.window"] = "false",
            ["coin-6.accepted"] = "false", ["coin-6.window"] = "false"
        });
        var expected = source.ToArray();
        expected[67] &= 0xFC;
        expected[71] &= 0xFC;
        Assert.Equal(expected, edited);
        var after = CoinValidationWire.ReadSlots(edited)!;
        Assert.Equal(new CoinValidationWire.Slot(3, 10, false, false), after[2]);
        Assert.Equal(new CoinValidationWire.Slot(7, 10, false, false), after[6]);
        Assert.Equal(before.Where(slot => slot.Number is not (3 or 7)), after.Where(slot => slot.Number is not (3 or 7)));
        Assert.Equal(edited, layout.Apply(edited, new Dictionary<string, string>()));
        return edited;
    }
}
