using System.Text.Json;
using System.Text.Json.Serialization;
using HostPlatform.Domain;
using HostPlatform.Protocols.Tables;
using HostPlatform.Rating;
using Microsoft.EntityFrameworkCore;

namespace HostPlatform.Infrastructure.Persistence;

public sealed record SeedStarterInput(string Group, int Number, string Profile, int Length, string Sha256, bool InstallEligible);
public sealed record SeedCatalogue(string Id, int Count, string Sha256);
public sealed record SeedStarterProvenance(string RecipeId, string InputSha256, SeedStarterInput[] Inputs,
    SeedCatalogue[] Catalogues);
public sealed record PreparedStarterSeed(DemoConfigurationSeed.Starter[] Starters, SeedStarterProvenance Provenance);

/// <summary>Explicit complete starter import, preserving all references and keeping operational activation separate.</summary>
public static class CompleteStarterSeed
{
    public const string RecipeId = "coinline-complete-starters-v1";
    public const string RegionalName = "Regional starter, Newfoundland and North America";
    public const string EarlierName = "Lab starter, GPM103 earlier, packed v2";
    public const string LaterName = "Lab starter, GPM103 later, packed v2";
    private const string TemplateDirectory = "card-carrier-templates";
    private const string CardDirectory = "gpm103-lab";
    private const string OperationalDirectory = "gpm103-lab-packed-v2";

    private sealed record Pack([property: JsonPropertyName("schema_version")] int Schema,
        [property: JsonPropertyName("entries")] Entry[] Entries);
    private sealed record Entry([property: JsonPropertyName("message_type")] int Number,
        [property: JsonPropertyName("profile")] string Profile,
        [property: JsonPropertyName("record_length")] int Length,
        [property: JsonPropertyName("file")] string File,
        [property: JsonPropertyName("sha256")] string Sha256,
        [property: JsonPropertyName("install_eligible")] bool InstallEligible);

    public static PreparedStarterSeed Read(string root)
    {
        // The complete expanded bundle remains mandatory for this explicit recipe.
        var defaults = DemoConfigurationSeed.ReadBundle(Path.Combine(root, "demo-bundle"));
        if (defaults.Length != 20 || defaults.Count(row => row.IsDefault) != 3)
            throw new InvalidOperationException("The complete starter recipe requires all expanded defaults and references.");
        var inputs = new List<SeedStarterInput>();
        var templates = ReadPack(root, TemplateDirectory, 2, new Dictionary<string, (int, string)>
        {
            ["mt022.bin"] = (22, NativeTableLayouts.MultiPay), ["mt023.bin"] = (23, NativeTableLayouts.MultiPay),
            ["mt093-earlier.bin"] = (93, NativeTableLayouts.MultiPay), ["mt093-later.bin"] = (93, NativeTableLayouts.Later),
            ["mt134.bin"] = (134, NativeTableLayouts.Later), ["mt135.bin"] = (135, NativeTableLayouts.Later)
        }, inputs);
        var cards = ReadPack(root, CardDirectory, 1, new Dictionary<string, (int, string)>
        {
            ["mt022.bin"] = (22, "earlier"), ["mt023.bin"] = (23, "earlier"),
            ["mt093.bin"] = (93, "later-layout-default"),
            ["mt134.bin"] = (134, "later"), ["mt135.bin"] = (135, "later")
        }, inputs);
        var operational = ReadPack(root, OperationalDirectory, 2, new Dictionary<string, (int, string)>
        {
            ["mt022.bin"] = (22, NativeTableLayouts.MultiPay), ["mt023.bin"] = (23, NativeTableLayouts.MultiPay),
            ["mt093-earlier.bin"] = (93, NativeTableLayouts.MultiPay), ["mt093-later.bin"] = (93, NativeTableLayouts.Later),
            ["mt134.bin"] = (134, NativeTableLayouts.Later), ["mt135.bin"] = (135, NativeTableLayouts.Later)
        }, inputs);
        var jsonFile = DemoConfigurationSeed.CheckedFile(root, CardDirectory + "/maximizer-mt93-mt134-gpm103-seed.json");
        if (jsonFile.Length > 1_000_000) throw new InvalidOperationException("The card editor-field input is oversized.");
        using var fields = JsonDocument.Parse(File.ReadAllText(jsonFile.FullName));
        var records = fields.RootElement.GetProperty("records");
        // Preserve the original pack as a reference. The versioned extension
        // corrects only the first range bounds through the existing digit codec.
        foreach (var number in new[] { 22, 134 })
        {
            var key = $"mt{number:D3}.bin";
            var profile = number == 22 ? NativeTableLayouts.MultiPay : NativeTableLayouts.Later;
            var layout = NativeTableLayouts.Find(number, templates[key], profile)!;
            var changes = EditorFields(records.GetProperty(number.ToString()).GetProperty("editor_fields"), layout);
            // The metadata describes edited fields, not every populated value
            // check in the frozen row. Decode the remaining ordinary fields
            // through the native editor, retaining reserved bytes in the base.
            var frozenLayout = NativeTableLayouts.Find(number, cards[key], profile)!;
            foreach (var field in frozenLayout.Sections.SelectMany(section => section.Fields).Where(field =>
                field.Key.StartsWith("card-0.", StringComparison.Ordinal) &&
                (!field.IsSpare || field.Key.StartsWith("card-0.spare.manufacturer-", StringComparison.Ordinal)) && !field.IsCredential))
                if (!changes.ContainsKey(field.Key) && field.Read(cards[key]) is { } value)
                    changes.Add(field.Key, value);
            var encoded = layout.Apply(templates[key], changes);
            var corrected = frozenLayout.Apply(cards[key], new Dictionary<string, string>
                { ["card-0.start"] = changes["card-0.start"], ["card-0.end"] = changes["card-0.end"] });
            if (!corrected.AsSpan().SequenceEqual(operational[key]) || !encoded.AsSpan().SequenceEqual(operational[key]) ||
                !cards[key].AsSpan(7).SequenceEqual(corrected.AsSpan(7)) ||
                !corrected.AsSpan(1, 6).SequenceEqual(new byte[] { 0x91, 0x11, 0x00, 0x91, 0x11, 0x99 }))
                throw new InvalidOperationException($"The native MT{number} editor output differs from the versioned lab extension.");
        }
        var parameterChanges = EditorFields(records.GetProperty("93").GetProperty("editor_fields"));
        var later = NativeTableLayouts.Find(93, templates["mt093-later.bin"], NativeTableLayouts.Later)!
            .Apply(templates["mt093-later.bin"], parameterChanges);
        if (!later.AsSpan().SequenceEqual(cards["mt093.bin"]))
            throw new InvalidOperationException("The later MT93 editor output differs from the frozen lab record.");
        var earlier = NativeTableLayouts.Find(93, templates["mt093-earlier.bin"], NativeTableLayouts.MultiPay)!
            .Apply(templates["mt093-earlier.bin"], parameterChanges);
        if (!earlier.AsSpan().SequenceEqual(operational["mt093-earlier.bin"]) ||
            !later.AsSpan().SequenceEqual(operational["mt093-later.bin"]) ||
            !cards["mt023.bin"].AsSpan().SequenceEqual(operational["mt023.bin"]) ||
            !cards["mt135.bin"].AsSpan().SequenceEqual(operational["mt135.bin"]))
            throw new InvalidOperationException("The parameter or carrier extension differs from its profile-specific source.");
        var starters = new[]
        {
            new DemoConfigurationSeed.Starter("Reference templates, card and carrier earlier", FirmwareTableProfiles.MultiPay200,
                new Dictionary<int, byte[]> { [22] = templates["mt022.bin"], [23] = templates["mt023.bin"], [93] = templates["mt093-earlier.bin"] }, false),
            new DemoConfigurationSeed.Starter("Reference templates, card and carrier later", FirmwareTableProfiles.LaterMultiPay180,
                new Dictionary<int, byte[]> { [134] = templates["mt134.bin"], [135] = templates["mt135.bin"], [93] = templates["mt093-later.bin"] }, false),
            new DemoConfigurationSeed.Starter(EarlierName, FirmwareTableProfiles.MultiPay200,
                new Dictionary<int, byte[]> { [22] = operational["mt022.bin"], [23] = operational["mt023.bin"], [93] = earlier }, false),
            new DemoConfigurationSeed.Starter(LaterName, FirmwareTableProfiles.LaterMultiPay180,
                new Dictionary<int, byte[]> { [134] = operational["mt134.bin"], [135] = operational["mt135.bin"], [93] = later }, false),
            new DemoConfigurationSeed.Starter("Reference frozen lab cards, earlier v1", FirmwareTableProfiles.MultiPay200,
                new Dictionary<int, byte[]> { [22] = cards["mt022.bin"], [23] = cards["mt023.bin"] }, false),
            new DemoConfigurationSeed.Starter("Reference frozen lab cards, later v1", FirmwareTableProfiles.LaterMultiPay180,
                new Dictionary<int, byte[]> { [134] = cards["mt134.bin"], [135] = cards["mt135.bin"], [93] = cards["mt093.bin"] }, false),
            new DemoConfigurationSeed.Starter("Reference starter, embedded graphical rotation", FirmwareTableProfiles.GraphicalMultiPay180,
                GraphicalStarterWire.Create(), false)
        };
        foreach (var starter in starters)
        {
            var profile = FirmwareTableProfiles.Find(starter.ProfileId)!;
            foreach (var (number, bytes) in starter.Records)
                if (bytes[0] != number || profile.VerifiedLengths.GetValueOrDefault(number) != bytes.Length ||
                    NativeTableLayouts.Find(number, bytes, profile.LayoutFor(number)) is not { } layout ||
                    !layout.Apply(bytes, new Dictionary<string, string>()).AsSpan().SequenceEqual(bytes))
                    throw new InvalidOperationException("A starter does not round-trip through its registered native profile.");
        }
        var inputHash = SeedContractJson.Hash(new
        {
            expandedManifest = FileDigest(root, "demo-bundle/manifest.json"),
            earlierOverlay = FileDigest(root, "demo-bundle/ordinary-routing/mtr19/mt062-overlay.json"),
            laterOverlay = FileDigest(root, "demo-bundle/ordinary-routing/mtr212/mt062-overlay.json"),
            records = inputs, editorFields = SeedContractFiles.Digest(File.ReadAllBytes(jsonFile.FullName)),
            expanded = defaults.Select(row => new { row.Name, row.ProfileId, row.IsDefault,
                records = row.Records.OrderBy(pair => pair.Key).Select(pair => new { number = pair.Key, sha256 = SeedContractFiles.Digest(pair.Value) }) }),
            derived = starters.Select(row => new { row.Name, row.ProfileId, row.IsDefault,
                records = row.Records.OrderBy(pair => pair.Key).Select(pair => new { number = pair.Key, sha256 = SeedContractFiles.Digest(pair.Value) }) })
        });
        return new(starters, new(RecipeId, inputHash, inputs.ToArray(), Catalogues()));
    }

    public static async Task ApplyAsync(HostPlatformDbContext db, PreparedStarterSeed prepared, CancellationToken ct)
    {
        await DemoConfigurationSeed.EnsureStartersAsync(db, prepared.Starters, ct);
        if (!await db.RatePlans.AnyAsync(row => row.Name == RegionalName, ct))
            db.RatePlans.Add(RegionalRatingStarter.Create().CreateDraft(RegionalName));
        await db.SaveChangesAsync(ct);
    }

    public static SeedCatalogue[] Catalogues()
    {
        var records = RecordReferenceCatalogue.Build([]);
        var applications = SmartcardApplicationCatalogue.Applications;
        return [new("record-reference-v1", records.Count, SeedContractJson.Hash(records)),
            new("smartcard-application-reference-v1", applications.Count, SeedContractJson.Hash(applications))];
    }

    public static void ValidateProvenance(SeedStarterProvenance value)
    {
        static bool Hash(string text) => text is { Length: 64 } && text.All(char.IsAsciiHexDigit);
        if (value.RecipeId != RecipeId || !Hash(value.InputSha256) || value.Inputs == null || value.Inputs.Length != 17 ||
            value.Catalogues == null || value.Catalogues.Length != 2 ||
            !value.Catalogues.Select(row => row.Id).ToHashSet().SetEquals(["record-reference-v1", "smartcard-application-reference-v1"]) ||
            value.Catalogues.Any(row => row.Count is < 1 or > 10000 || !Hash(row.Sha256)))
            throw new InvalidOperationException("Unsupported starter recipe evidence.");
        var expected = new (string Group, int Number, string Profile, int Length)[]
        {
            (TemplateDirectory, 22, NativeTableLayouts.MultiPay, 661), (TemplateDirectory, 23, NativeTableLayouts.MultiPay, 678),
            (TemplateDirectory, 93, NativeTableLayouts.MultiPay, 225), (TemplateDirectory, 93, NativeTableLayouts.Later, 225),
            (TemplateDirectory, 134, NativeTableLayouts.Later, 1153), (TemplateDirectory, 135, NativeTableLayouts.Later, 1109),
            (CardDirectory, 22, "earlier", 661), (CardDirectory, 23, "earlier", 678),
            (CardDirectory, 93, "later-layout-default", 225), (CardDirectory, 134, "later", 1153), (CardDirectory, 135, "later", 1109),
            (OperationalDirectory, 22, NativeTableLayouts.MultiPay, 661), (OperationalDirectory, 23, NativeTableLayouts.MultiPay, 678),
            (OperationalDirectory, 93, NativeTableLayouts.MultiPay, 225), (OperationalDirectory, 93, NativeTableLayouts.Later, 225),
            (OperationalDirectory, 134, NativeTableLayouts.Later, 1153), (OperationalDirectory, 135, NativeTableLayouts.Later, 1109)
        };
        if (value.Inputs.Any(row => !Hash(row.Sha256)) ||
            !value.Inputs.Select(row => (row.Group, row.Number, row.Profile, row.Length)).ToHashSet().SetEquals(expected))
            throw new InvalidOperationException("Starter evidence contains an unknown input identity.");
    }

    private static Dictionary<string, string> EditorFields(JsonElement fields, NativeTableLayout? layout = null)
    {
        var changes = fields.EnumerateObject().ToDictionary(row => row.Name,
            row => row.Value.GetString() ?? throw new InvalidOperationException("A card editor field is empty."));
        if (layout != null)
        {
            foreach (var field in layout.Sections.SelectMany(section => section.Fields).Where(field => field.Encoding == TableFieldEncoding.Flag))
                if (changes.TryGetValue(field.Key, out var value) && value is "0" or "1")
                    changes[field.Key] = value == "1" ? "true" : "false";
            // Shared lab metadata includes a later-only choice. The earlier
            // native row has no separate discount field; never invent one.
            if (layout.Number == 22)
                foreach (var key in changes.Keys.Where(key => key.EndsWith(".discount", StringComparison.Ordinal)).ToArray())
                {
                    if (changes[key] != "0") throw new InvalidOperationException("MT22 has no separate embedded discount choice.");
                    changes.Remove(key);
                }
        }
        return changes;
    }

    private static string FileDigest(string root, string path) =>
        SeedContractFiles.Digest(File.ReadAllBytes(DemoConfigurationSeed.CheckedFile(root, path).FullName));

    private static Dictionary<string, byte[]> ReadPack(string root, string directory, int schema,
        Dictionary<string, (int Number, string Profile)> expected, List<SeedStarterInput> inputs)
    {
        var manifest = DemoConfigurationSeed.CheckedFile(root, directory + "/manifest.json");
        if (manifest.Length > 1_000_000) throw new InvalidOperationException("A starter manifest is oversized.");
        var pack = JsonSerializer.Deserialize<Pack>(File.ReadAllText(manifest.FullName));
        if (pack?.Schema != schema || pack.Entries == null || pack.Entries.Length != expected.Count ||
            !pack.Entries.Select(row => row.File).ToHashSet().SetEquals(expected.Keys))
            throw new InvalidOperationException("The starter tranche manifest is incomplete or unsupported.");
        var output = new Dictionary<string, byte[]>();
        foreach (var entry in pack.Entries.OrderBy(row => row.File, StringComparer.Ordinal))
        {
            var (number, profileName) = expected[entry.File];
            var layoutName = number is 22 or 23 || entry.File == "mt093-earlier.bin" ? NativeTableLayouts.MultiPay : NativeTableLayouts.Later;
            var profile = FirmwareTableProfiles.Find(layoutName == NativeTableLayouts.MultiPay ? FirmwareTableProfiles.MultiPay200 : FirmwareTableProfiles.LaterMultiPay180)!;
            if (entry.Number != number || entry.Profile != profileName || entry.Length != profile.VerifiedLengths.GetValueOrDefault(number))
                throw new InvalidOperationException("A starter tranche uses the wrong record or native profile.");
            var file = DemoConfigurationSeed.CheckedFile(root, directory + "/" + entry.File);
            if (file.Length != entry.Length) throw new InvalidOperationException("A starter record length is incorrect.");
            var bytes = File.ReadAllBytes(file.FullName);
            if (bytes[0] != number || SeedContractFiles.Digest(bytes) != entry.Sha256)
                throw new InvalidOperationException("A starter record type or digest is incorrect.");
            output.Add(entry.File, bytes);
            inputs.Add(new(directory, number, entry.Profile, entry.Length, entry.Sha256, entry.InstallEligible));
        }
        return output;
    }
}
