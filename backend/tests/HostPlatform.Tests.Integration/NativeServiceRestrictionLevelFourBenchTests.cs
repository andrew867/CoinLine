using HostPlatform.Infrastructure.Tables;
using HostPlatform.Protocols.Tables;

namespace HostPlatform.Tests.Integration;

internal sealed class NativeServiceRestrictionLevelFourFact : FactAttribute
{
    internal const string DirectoryVariable = "COINLINE_NATIVE_RESTRICT_LEVEL_FOUR_RUN_DIR";
    internal const string WireIdVariable = "COINLINE_NATIVE_RESTRICT_LEVEL_FOUR_WIRE_ID";

    public NativeServiceRestrictionLevelFourFact()
    {
        if (new[] { DirectoryVariable, WireIdVariable, PostgresIntegrationFact.ConnectionVariable }.Any(variable =>
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable))))
            Skip = "Requires a separate native terminal, isolated PostgreSQL and local-only free-key controls.";
    }
}

[Collection("PostgreSQL integration")]
public sealed class NativeServiceRestrictionLevelFourBenchTests
{
    [Fact]
    public void The_permitted_key_edit_changes_only_the_mark_of_the_verified_free_key()
        => Build();

    [NativeServiceRestrictionLevelFourFact]
    public async Task Selected_restriction_and_single_key_mark_receive_independent_native_observations()
    {
        var directory = Environment.GetEnvironmentVariable(NativeServiceRestrictionLevelFourFact.DirectoryVariable)!;
        var wireId = Environment.GetEnvironmentVariable(NativeServiceRestrictionLevelFourFact.WireIdVariable)!;
        var (disabled, restricted, unmarked, marked) = Build();
        await using var bench = await NativeSelectedTableBench.StartAsync(directory, wireId,
            FirmwareTableProfiles.GraphicalMultiPay180, "mtr20-multipay-graphical", 55, "Configurable restricted free key");

        await DeliverSingle("reference", 55, unmarked, 1);
        await bench.WaitForGateAsync("observed-reference.ready", TimeSpan.FromMinutes(24));
        await DeliverSingle("restricted", 58, restricted, 2);
        await bench.WaitForGateAsync("observed-restricted.ready", TimeSpan.FromMinutes(24));
        await DeliverSingle("marked", 55, marked, 3);
        await bench.WaitForGateAsync("observed-marked.ready", TimeSpan.FromMinutes(24));

        var restored = new Dictionary<int, byte[]> { [55] = unmarked, [58] = disabled };
        var restore = await bench.QueueRecordsAsync(restored, 4);
        bench.Write("ready-restored.json", new { port = bench.Port, batchId = restore.Id,
            records = restored.Select(pair => new { number = pair.Key, sha256 = TablePayloadHasher.Sha256Hex(pair.Value) }).ToArray() });
        await bench.ObserveRecordsAsync(restore.Id, "restored", restored, TimeSpan.FromMinutes(20));
        await bench.WaitForGateAsync("observed-restored.ready", TimeSpan.FromMinutes(24));

        async Task DeliverSingle(string name, int number, byte[] payload, int revision)
        {
            var batch = await bench.QueueRecordsAsync(new Dictionary<int, byte[]> { [number] = payload }, revision);
            bench.Write($"ready-{name}.json", new { port = bench.Port, batchId = batch.Id, recordNumber = number,
                sha256 = TablePayloadHasher.Sha256Hex(payload) });
            await bench.ObserveAsync(batch.Id, name, payload, TimeSpan.FromMinutes(20));
        }
    }

    private static (byte[] Disabled, byte[] Restricted, byte[] Unmarked, byte[] Marked) Build()
    {
        var disabled = new byte[ServiceRestrictionWire.RecordLength];
        disabled[0] = ServiceRestrictionWire.MessageType; disabled[4] = 24;
        Assert.Equal("111928d2a0b35b01dac4f193ffd81b9e468d0f8bf0cc7d1590b667fecf403c9a",
            TablePayloadHasher.Sha256Hex(disabled).ToLowerInvariant());
        var restrictionLayout = Assert.IsType<NativeTableLayout>(NativeTableLayouts.Find(58, disabled, NativeTableLayouts.Later));
        var restricted = restrictionLayout.Apply(disabled, new Dictionary<string, string> { ["restriction"] = "4" });
        var expectedRestriction = disabled.ToArray(); expectedRestriction[1] = 4;
        Assert.Equal(expectedRestriction, restricted);
        Assert.Null(ServiceRestrictionWire.ConfigurationIssue(restricted, later: true));
        Assert.Equal(disabled, restrictionLayout.Apply(restricted, new Dictionary<string, string> { ["restriction"] = "0" }));

        var layout = Assert.Single(NativeTableLayouts.DraftTemplates(55), item => item.Profile == NativeTableLayouts.Later);
        var blank = NativeTableLayouts.CreateDraftTemplate(layout);
        var unmarked = layout.Apply(blank, new Dictionary<string, string>
        {
            ["key-9.number"] = "7095550174", ["key-9.free"] = "true", ["key-9.type"] = "9",
            ["key-9.payment"] = "2", ["key-9.rate"] = "255", ["key-9.customerReference"] = "1"
        });
        Assert.Equal("254f9d168d10a954d0dd6252ee3dcbb9b8830ff3a4b76258d76422d49aa68049",
            TablePayloadHasher.Sha256Hex(unmarked).ToLowerInvariant());
        Assert.Equal(unmarked, layout.Apply(unmarked, new Dictionary<string, string>()));
        var marked = layout.Apply(unmarked, new Dictionary<string, string> { ["key-9.restrictedAccess"] = "true" });
        var expectedMark = unmarked.ToArray(); expectedMark[1 + 9 * QuickAccessKeyWire.SlotLength + 55] |= 1;
        Assert.Equal(expectedMark, marked);
        Assert.Equal(unmarked, layout.Apply(marked, new Dictionary<string, string> { ["key-9.restrictedAccess"] = "false" }));
        Assert.Empty(ServiceRestrictionWire.ReadRestrictedRoutes(55, unmarked).Routes);
        var permitted = Assert.Single(ServiceRestrictionWire.ReadRestrictedRoutes(55, marked).Routes);
        Assert.Equal(10, permitted.Slot);
        Assert.Equal("7095550174", permitted.Destination);
        Assert.True(permitted.Dialable);
        Assert.True(permitted.FreeCall);
        return (disabled, restricted, unmarked, marked);
    }
}
