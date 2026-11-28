using HostPlatform.Infrastructure.Tables;
using HostPlatform.Protocols.Tables;

namespace HostPlatform.Tests.Integration;

internal sealed class NativeCollectionPolicyFact : FactAttribute
{
    internal const string DirectoryVariable = "COINLINE_NATIVE_COLLECTION_RUN_DIR";
    internal const string WireIdVariable = "COINLINE_NATIVE_COLLECTION_WIRE_ID";
    internal const string RecordVariable = "COINLINE_NATIVE_COLLECTION_RECORD";
    internal const string DigestVariable = "COINLINE_NATIVE_COLLECTION_SHA256";

    public NativeCollectionPolicyFact()
    {
        if (new[] { DirectoryVariable, WireIdVariable, RecordVariable, DigestVariable,
                PostgresIntegrationFact.ConnectionVariable }.Any(variable =>
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable))))
            Skip = "Requires fresh isolated PostgreSQL, verified MT34 and independent native call-attempt and upload controls.";
    }
}

[Collection("PostgreSQL integration")]
public sealed class NativeCollectionPolicyBenchTests
{
    [Fact]
    public void All_attempts_changes_only_the_optional_logging_bit_after_window_preparation()
    {
        var source = new byte[19];
        source[0] = 34; source[3] = 3; source[13] = 3; source[14] = 40;
        source[15] = 17; source[16] = 30; source[18] = 4;
        Prepare(source);
    }

    [NativeCollectionPolicyFact]
    public async Task Selected_full_logging_edit_records_previously_unlogged_attempt_on_native_terminal()
    {
        var source = await File.ReadAllBytesAsync(Environment.GetEnvironmentVariable(NativeCollectionPolicyFact.RecordVariable)!);
        Assert.Equal(Environment.GetEnvironmentVariable(NativeCollectionPolicyFact.DigestVariable)!.ToLowerInvariant(),
            TablePayloadHasher.Sha256Hex(source).ToLowerInvariant());
        var (baseline, edited) = Prepare(source);
        var directory = Environment.GetEnvironmentVariable(NativeCollectionPolicyFact.DirectoryVariable)!;
        var wireId = Environment.GetEnvironmentVariable(NativeCollectionPolicyFact.WireIdVariable)!;
        await using var bench = await NativeSelectedTableBench.StartAsync(directory, wireId,
            FirmwareTableProfiles.GraphicalMultiPay180, "mtr20-multipay-graphical", 34, "Call collection policy");

        // The independent panel driver must drain any prior ordinary call records first,
        // then perform exactly one off-hook digit and hang-up, followed by normal Craft upload.
        var normal = await DeliverAndObserve(baseline, 1, "baseline");
        var full = await DeliverAndObserve(edited, 2, "edited");
        Assert.Empty(normal);
        Assert.Single(full);

        async Task<Guid[]> DeliverAndObserve(byte[] payload, int revision, string label)
        {
            var batch = await bench.QueueAsync(payload, revision);
            bench.Write("ready-" + label + ".json", new { port = bench.Port, batchId = batch.Id,
                sha256 = TablePayloadHasher.Sha256Hex(payload), recordNumber = 34 });
            await bench.ObserveAsync(batch.Id, label, payload, TimeSpan.FromMinutes(24));
            await bench.WaitForGateAsync(label + "-drained.ready", TimeSpan.FromMinutes(24));
            var before = await bench.CaptureCallDetailIdsAsync(label + "-before");
            await bench.WaitForGateAsync(label + "-attempt.ready", TimeSpan.FromMinutes(24));
            var after = await bench.CaptureCallDetailIdsAsync(label + "-after");
            Assert.All(before, id => Assert.Contains(id, after));
            return after.Except(before).ToArray();
        }
    }

    private static (byte[] Baseline, byte[] Edited) Prepare(byte[] source)
    {
        Assert.Equal(19, source.Length);
        Assert.Equal(34, source[0]);
        var layout = NativeTableLayouts.Find(34, source, NativeTableLayouts.Later)!;
        Assert.Equal(source, layout.Apply(source, new Dictionary<string, string>()));
        var baseline = layout.Apply(source, new Dictionary<string, string> { ["enabled"] = "0", ["detailHour"] = "0",
            ["detailMinute"] = "0", ["detailDays"] = "1", ["detailHours"] = "0" });
        var expected = source.ToArray();
        expected[13] &= unchecked((byte)~CollectionPolicyWire.OptionalCdrMask);
        expected[15] = 0; expected[16] = 0; expected[17] = 1; expected[18] = 0;
        Assert.Equal(expected, baseline);
        Assert.Equal(baseline, layout.Apply(baseline, new Dictionary<string, string>()));
        var edited = layout.Apply(baseline, new Dictionary<string, string> { ["enabled"] = "1" });
        expected[13] |= 1;
        Assert.Equal(expected, edited);
        Assert.Equal(edited, layout.Apply(edited, new Dictionary<string, string>()));
        return (baseline, edited);
    }
}
