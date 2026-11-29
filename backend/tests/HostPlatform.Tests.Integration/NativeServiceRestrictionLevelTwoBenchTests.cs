using HostPlatform.Infrastructure.Tables;
using HostPlatform.Protocols.Tables;

namespace HostPlatform.Tests.Integration;

internal sealed class NativeServiceRestrictionLevelTwoFact : FactAttribute
{
    internal const string DirectoryVariable = "COINLINE_NATIVE_RESTRICT_LEVEL_TWO_RUN_DIR";
    internal const string WireIdVariable = "COINLINE_NATIVE_RESTRICT_LEVEL_TWO_WIRE_ID";

    public NativeServiceRestrictionLevelTwoFact()
    {
        if (new[] { DirectoryVariable, WireIdVariable, PostgresIntegrationFact.ConnectionVariable }.Any(variable =>
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable))))
            Skip = "Requires an isolated native terminal, dedicated PostgreSQL and independent coin-only observation.";
    }
}

[Collection("PostgreSQL integration")]
public sealed class NativeServiceRestrictionLevelTwoBenchTests
{
    [Fact]
    public void Level_two_changes_only_the_level_of_the_exact_disabled_record()
        => Build();

    [NativeServiceRestrictionLevelTwoFact]
    public async Task Selected_level_two_receives_ack_and_independently_observed_coin_access()
    {
        var directory = Environment.GetEnvironmentVariable(NativeServiceRestrictionLevelTwoFact.DirectoryVariable)!;
        var wireId = Environment.GetEnvironmentVariable(NativeServiceRestrictionLevelTwoFact.WireIdVariable)!;
        var (disabled, levelTwo) = Build();
        await using var bench = await NativeSelectedTableBench.StartAsync(directory, wireId,
            FirmwareTableProfiles.GraphicalMultiPay180, "mtr20-multipay-graphical", 58, "Level two service restriction");
        var first = await bench.QueueAsync(levelTwo, 1);
        bench.Write("ready-level-two.json", new { port = bench.Port, batchId = first.Id, recordNumber = 58,
            sha256 = TablePayloadHasher.Sha256Hex(levelTwo) });
        await bench.ObserveAsync(first.Id, "level-two", levelTwo, TimeSpan.FromMinutes(20));
        await bench.WaitForGateAsync("observed-level-two.ready", TimeSpan.FromMinutes(24));
        var restore = await bench.QueueAsync(disabled, 2);
        bench.Write("ready-restored.json", new { port = bench.Port, batchId = restore.Id, recordNumber = 58,
            sha256 = TablePayloadHasher.Sha256Hex(disabled) });
        await bench.ObserveAsync(restore.Id, "restored", disabled, TimeSpan.FromMinutes(20));
        await bench.WaitForGateAsync("observed-restored.ready", TimeSpan.FromMinutes(24));
    }

    private static (byte[] Disabled, byte[] LevelTwo) Build()
    {
        var disabled = new byte[ServiceRestrictionWire.RecordLength];
        disabled[0] = ServiceRestrictionWire.MessageType; disabled[4] = 24;
        Assert.Equal("111928d2a0b35b01dac4f193ffd81b9e468d0f8bf0cc7d1590b667fecf403c9a",
            TablePayloadHasher.Sha256Hex(disabled).ToLowerInvariant());
        var layout = Assert.IsType<NativeTableLayout>(NativeTableLayouts.Find(58, disabled, NativeTableLayouts.Later));
        Assert.Equal(disabled, layout.Apply(disabled, new Dictionary<string, string>()));
        var levelTwo = layout.Apply(disabled, new Dictionary<string, string> { ["restriction"] = "2" });
        var expected = disabled.ToArray(); expected[1] = 2;
        Assert.Equal(expected, levelTwo);
        Assert.Equal("e99890dba892bdcdaa2116adab792c3dda88a1ca6379df83c7110daa854971aa",
            TablePayloadHasher.Sha256Hex(levelTwo).ToLowerInvariant());
        Assert.Null(ServiceRestrictionWire.ConfigurationIssue(levelTwo, later: true));
        Assert.Equal(levelTwo, layout.Apply(levelTwo, new Dictionary<string, string>()));
        Assert.Equal(disabled, layout.Apply(levelTwo, new Dictionary<string, string> { ["restriction"] = "0" }));
        return (disabled, levelTwo);
    }
}
