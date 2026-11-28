using System.Text;
using HostPlatform.Infrastructure.Tables;
using HostPlatform.Protocols.Tables;

namespace HostPlatform.Tests.Integration;

internal sealed class NativeVisualPromptFact : FactAttribute
{
    internal const string DirectoryVariable = "COINLINE_NATIVE_VISUAL_PROMPT_RUN_DIR";
    internal const string WireIdVariable = "COINLINE_NATIVE_VISUAL_PROMPT_WIRE_ID";
    internal const string RecordVariable = "COINLINE_NATIVE_VISUAL_PROMPT_RECORD";
    internal const string DigestVariable = "COINLINE_NATIVE_VISUAL_PROMPT_SHA256";

    public NativeVisualPromptFact()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DirectoryVariable)) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(RecordVariable)) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DigestVariable)) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(PostgresIntegrationFact.ConnectionVariable)))
            Skip = "Requires an isolated PostgreSQL database, verified complete MT85 and independently operated graphical terminal.";
    }
}

[Collection("PostgreSQL integration")]
public sealed class NativeVisualPromptBenchTests
{
    [Fact]
    public void Off_hook_prompt_edit_retains_every_other_row()
    {
        var synthetic = Enumerable.Repeat((byte)' ', 8001).ToArray();
        synthetic[0] = 85;
        Encoding.ASCII.GetBytes("Deposit coin, insert").CopyTo(synthetic, 1 + 114 * 20);
        Encoding.ASCII.GetBytes("card or dial number ").CopyTo(synthetic, 1 + 115 * 20);
        synthetic[^1] = 0xD6;
        Edit(synthetic);
    }

    [NativeVisualPromptFact]
    public async Task Original_and_edited_visual_prompt_receive_independent_native_acknowledgements()
    {
        var baseline = await File.ReadAllBytesAsync(Environment.GetEnvironmentVariable(NativeVisualPromptFact.RecordVariable)!);
        Assert.Equal(Environment.GetEnvironmentVariable(NativeVisualPromptFact.DigestVariable)!.ToLowerInvariant(),
            TablePayloadHasher.Sha256Hex(baseline).ToLowerInvariant());
        var edited = Edit(baseline);
        var directory = Environment.GetEnvironmentVariable(NativeVisualPromptFact.DirectoryVariable)!;
        var wireId = Environment.GetEnvironmentVariable(NativeVisualPromptFact.WireIdVariable)!;
        await using var bench = await NativeSelectedTableBench.StartAsync(directory, wireId,
            FirmwareTableProfiles.GraphicalMultiPay180, "mtr20-multipay-graphical", 85, "Primary visual prompts");
        await Deliver(baseline, 1, "baseline");
        await bench.WaitForGateAsync("edit.ready", TimeSpan.FromMinutes(15));
        await Deliver(edited, 2, "edited");

        async Task Deliver(byte[] payload, int revision, string label)
        {
            var batch = await bench.QueueAsync(payload, revision);
            bench.Write($"ready-{label}.json", new { port = bench.Port, batchId = batch.Id,
                sha256 = TablePayloadHasher.Sha256Hex(payload), recordNumber = 85 });
            await bench.ObserveAsync(batch.Id, label, payload);
        }
    }

    private static byte[] Edit(byte[] baseline)
    {
        Assert.Equal(8001, baseline.Length);
        Assert.Equal(85, baseline[0]);
        Assert.Equal("Deposit coin, insert", Encoding.ASCII.GetString(baseline, 1 + 114 * 20, 20));
        Assert.Equal("card or dial number ", Encoding.ASCII.GetString(baseline, 1 + 115 * 20, 20));
        var layout = NativeTableLayouts.Find(85, baseline, NativeTableLayouts.Later)!;
        Assert.Equal(baseline, layout.Apply(baseline, new Dictionary<string, string>()));
        var edited = layout.Apply(baseline, new Dictionary<string, string> { ["prompt-115.text"] = "card or dial digits" });
        var expected = baseline.ToArray();
        Encoding.ASCII.GetBytes("card or dial digits ").CopyTo(expected, 1 + 115 * 20);
        Assert.Equal(expected, edited);
        Assert.Equal(edited, layout.Apply(edited, new Dictionary<string, string>()));
        return edited;
    }
}
