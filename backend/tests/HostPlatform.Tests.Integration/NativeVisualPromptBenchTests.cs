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
    internal const string PhaseVariable = "COINLINE_NATIVE_VISUAL_PROMPT_PHASE";

    public NativeVisualPromptFact()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DirectoryVariable)) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(RecordVariable)) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DigestVariable)) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(PostgresIntegrationFact.ConnectionVariable)))
            Skip = "Requires an isolated PostgreSQL database, verified complete visual prompt record and independently operated terminal.";
    }
}

[Collection("PostgreSQL integration")]
public sealed class NativeVisualPromptBenchTests
{
    [Theory]
    [InlineData(27)]
    [InlineData(28)]
    [InlineData(85)]
    [InlineData(86)]
    public void Off_hook_prompt_edit_retains_every_other_row(int number)
    {
        var synthetic = Enumerable.Repeat((byte)' ', Length(number)).ToArray();
        synthetic[0] = (byte)number;
        var (row, upper, original, _) = Prompt(number);
        var layout = Layout(number, synthetic);
        synthetic = layout.Apply(synthetic, new Dictionary<string, string>
        {
            [$"prompt-{row - 1}.text"] = upper,
            [$"prompt-{row}.text"] = original
        });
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
        var number = baseline[0];
        var phase = Environment.GetEnvironmentVariable(NativeVisualPromptFact.PhaseVariable) ?? "both";
        Assert.Contains(phase, new[] { "both", "baseline", "edited" });
        var directory = Environment.GetEnvironmentVariable(NativeVisualPromptFact.DirectoryVariable)!;
        var wireId = Environment.GetEnvironmentVariable(NativeVisualPromptFact.WireIdVariable)!;
        var earlier = number is 27 or 28;
        await using var bench = await NativeSelectedTableBench.StartAsync(directory, wireId,
            earlier ? FirmwareTableProfiles.MultiPay200 : FirmwareTableProfiles.GraphicalMultiPay180,
            earlier ? "mtr19-multipay" : "mtr20-multipay-graphical", number,
            number is 27 or 85 ? "Primary visual prompts" : "Secondary visual prompts");
        if (phase is "both" or "baseline") await Deliver(baseline, 1, "baseline");
        if (phase == "both") await bench.WaitForGateAsync("edit.ready", TimeSpan.FromMinutes(15));
        if (phase is "both" or "edited") await Deliver(edited, 2, "edited");

        async Task Deliver(byte[] payload, int revision, string label)
        {
            var batch = await bench.QueueAsync(payload, revision);
            bench.Write($"ready-{label}.json", new { port = bench.Port, batchId = batch.Id,
                sha256 = TablePayloadHasher.Sha256Hex(payload), recordNumber = number });
            // Large prompt records include manual panel setup and serial transfer
            // time. Retain the same real receipt assertions with a bounded bench window.
            await bench.ObserveAsync(batch.Id, label, payload, TimeSpan.FromMinutes(24));
        }
    }

    private static byte[] Edit(byte[] baseline)
    {
        Assert.NotEmpty(baseline);
        var number = baseline[0];
        Assert.Equal(Length(number), baseline.Length);
        var (row, upper, original, replacement) = Prompt(number);
        var layout = Layout(number, baseline);
        var fields = layout.Sections.SelectMany(section => section.Fields).ToDictionary(field => field.Key);
        Assert.Equal(upper, fields[$"prompt-{row - 1}.text"].Read(baseline));
        Assert.Equal(original, fields[$"prompt-{row}.text"].Read(baseline));
        Assert.Equal(baseline, layout.Apply(baseline, new Dictionary<string, string>()));
        var edited = layout.Apply(baseline, new Dictionary<string, string> { [$"prompt-{row}.text"] = replacement });
        var expected = baseline.ToArray();
        Encoding.ASCII.GetBytes(replacement.PadRight(20)).CopyTo(expected, 1 + row * 20);
        Assert.Equal(expected, edited);
        Assert.Equal(edited, layout.Apply(edited, new Dictionary<string, string>()));
        return edited;
    }

    private static (int Row, string Upper, string Original, string Replacement) Prompt(int number) => number switch
    {
        27 => (115, " Please insert card", " OR dial the number", " OR dial the digits"),
        28 => (117, "Insérez votre carte", "sous le clavier", "sous le clavier ici"),
        85 => (115, "Deposit coin, insert", "card or dial number", "card or dial digits"),
        86 => (117, "Insérez votre carte", "sous le clavier", "sous le clavier ici"),
        _ => throw new InvalidOperationException("Select a verified MT27, MT28, MT85 or MT86 prompt record.")
    };

    private static int Length(int number) => number switch
    {
        27 or 28 => 2801,
        85 or 86 => 8001,
        _ => throw new InvalidOperationException("Select a verified visual prompt layout.")
    };

    private static NativeTableLayout Layout(int number, byte[] record) =>
        (number is 27 or 28 ? NativeTableLayouts.Find(number, record) :
            NativeTableLayouts.Find(number, record, NativeTableLayouts.Later))!;
}
