using System.Text.Json;
using HostPlatform.Domain;
using HostPlatform.Infrastructure.Persistence;
using HostPlatform.Infrastructure.Tables;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

if (args.Length != 3)
{
    Console.Error.WriteLine("Usage: seed-recipe <complete-export> <recipe.json> <new-output-directory>");
    return 2;
}
try
{
    var source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(args[0]));
    var recipeFile = Path.GetFullPath(args[1]);
    var output = Path.TrimEndingDirectorySeparator(Path.GetFullPath(args[2]));
    if (output.StartsWith(source + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
        output.StartsWith(Path.GetDirectoryName(recipeFile)! + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException("Recipe output must be outside the source package.");
    if (Directory.Exists(output) || File.Exists(output))
        throw new InvalidOperationException("Use a new output directory; existing packages are preserved.");
    var manifest = SeedContractFiles.ReadManifest(source);
    if (manifest.Records.Count == 0 || manifest.GraphIdentityVersion != 2 || manifest.StarterProvenance == null)
        throw new InvalidOperationException("The recipe requires the exported complete version-two graph and its provenance.");
    var info = new FileInfo(recipeFile);
    if (info.Length > 4 * 1024 * 1024 || (info.Attributes & FileAttributes.ReparsePoint) != 0)
        throw new InvalidOperationException("Recipe must be a bounded regular file.");
    var recipe = JsonSerializer.Deserialize<Recipe>(File.ReadAllBytes(recipeFile), SeedContractJson.Options)
        ?? throw new InvalidOperationException("Missing operational recipe.");
    if (recipe.SchemaVersion != 1 || recipe.RecipeId != "coinline-operational-graph-v1" ||
        recipe.BaseManifestSha256 != SeedContractFiles.Digest(File.ReadAllBytes(Path.Combine(source, "manifest.json"))) ||
        recipe.Records.Count is < 1 or > 256)
        throw new InvalidOperationException("Operational recipe identity or base digest differs.");
    if (recipe.Records.Any(row => !row.LogicalId.StartsWith("recipe.v1/", StringComparison.Ordinal)))
        throw new InvalidOperationException("Added rows must use explicit recipe aliases.");

    // EF metadata supplies property and reference types; this tool never opens a database.
    using var db = new HostPlatformDbContext(new DbContextOptionsBuilder<HostPlatformDbContext>()
        .UseNpgsql("Host=127.0.0.1;Database=metadata_only;Username=metadata_only").Options);
    var entries = new Dictionary<string, SeedContractGraph.Row>(StringComparer.Ordinal);
    var originals = new Dictionary<string, string>(StringComparer.Ordinal);
    var recipeRoot = Path.GetDirectoryName(recipeFile)!;
    var declaredReferences = recipe.Records.SelectMany(record => record.References.Values).ToArray();
    if (declaredReferences.Any(reference => !reference.StartsWith("recipe.v1/", StringComparison.Ordinal) &&
        !manifest.Records.Any(row => row.LogicalId == reference)))
        throw new InvalidOperationException("A recipe reference is outside its declared base or additions.");
    long binaryBytes = 0;
    void Materialize(SeedEntityRecord record, string root, bool original)
    {
        if (!SeedContractGraph.IdentityFields.ContainsKey(record.Entity))
            throw new InvalidOperationException("Recipe entity is outside the reviewed seed graph.");
        var type = db.Model.GetEntityTypes().Single(t => t.ClrType.Name == record.Entity && !t.IsOwned());
        var entity = Activator.CreateInstance(type.ClrType)!;
        foreach (var (name, value) in record.Values)
        {
            var property = type.FindProperty(name) ?? throw new InvalidOperationException("Unknown recipe property.");
            var foreignKey = type.GetForeignKeys().Any(f => f.Properties.Contains(property));
            if (property.PropertyInfo == null || (property.IsPrimaryKey() && type.ClrType != typeof(DlogMessageType)) ||
                (type.ClrType == typeof(OperatorAccount) && name is "PasswordHash" or "SessionGeneration") ||
                (foreignKey && (value.ValueKind != JsonValueKind.Null || !property.IsNullable)))
                throw new InvalidOperationException("Recipe keys and references must use the seed contract.");
            property.PropertyInfo.SetValue(entity, value.Deserialize(property.ClrType));
        }
        foreach (var (name, binary) in record.Binaries)
        {
            var property = type.FindProperty(name);
            if (property?.ClrType != typeof(byte[]) || record.Values.ContainsKey(name))
                throw new InvalidOperationException("Invalid recipe binary property.");
            binaryBytes += binary.Length;
            if (binaryBytes > 32 * 1024 * 1024) throw new InvalidOperationException("Recipe binary total exceeds its bound.");
            var bytes = SeedContractFiles.ReadBinary(root, binary);
            property.PropertyInfo!.SetValue(entity, bytes);
            // Restore binary values for the same fingerprint used by the ownership contract.
            record.Values[name] = JsonSerializer.SerializeToElement(bytes);
        }
        var primary = type.FindPrimaryKey()!.Properties;
        if (primary.Count != 1 || primary[0].PropertyInfo == null)
            throw new InvalidOperationException("Composite or shadow recipe keys require explicit coverage.");
        if (entity is not DlogMessageType)
        {
            if (primary[0].ClrType != typeof(Guid)) throw new InvalidOperationException("Unreviewed recipe key type.");
            primary[0].PropertyInfo!.SetValue(entity, Guid.NewGuid());
        }
        entries.Add(record.LogicalId, new(type, entity));
        if (original) originals.Add(record.LogicalId, SeedContractGraph.Fingerprint(record));
    }
    foreach (var record in manifest.Records) Materialize(record, source, true);
    foreach (var record in recipe.Records) Materialize(record, recipeRoot, false);
    foreach (var record in manifest.Records.Concat(recipe.Records))
    {
        var row = entries[record.LogicalId];
        foreach (var (name, alias) in record.References)
        {
            var fk = row.Type.GetForeignKeys().SingleOrDefault(f => f.Properties.Count == 1 && f.Properties[0].Name == name)
                ?? throw new InvalidOperationException("Unknown recipe reference.");
            if (!entries.TryGetValue(alias, out var target) || target.Type != fk.PrincipalEntityType ||
                fk.PrincipalKey.Properties.Count != 1)
                throw new InvalidOperationException("Recipe reference target differs.");
            var key = fk.PrincipalKey.Properties[0].PropertyInfo!.GetValue(target.Entity);
            fk.Properties[0].PropertyInfo!.SetValue(row.Entity, key);
        }
    }
    foreach (var payload in entries.Values.Select(row => row.Entity).OfType<TablePayload>())
        if (payload.RawContent.Length != payload.LengthBytes || SeedContractFiles.Digest(payload.RawContent) != payload.Sha256Hex)
            throw new InvalidOperationException("Recipe payload bytes disagree with their declared identity.");
    var all = entries.Values.Select(row => row.Entity).ToArray();
    var additions = recipe.Records.Select(record => entries[record.LogicalId].Entity).ToArray();
    foreach (var set in additions.OfType<TableSet>())
    {
        set.TargetFirmwareVersion = all.OfType<FirmwareVersion>().SingleOrDefault(row => row.Id == set.TargetFirmwareVersionId);
        if (set.TargetFirmwareVersion?.TableProfileId == null)
            throw new InvalidOperationException("Operational configurations need a declared firmware profile.");
        set.Versions = all.OfType<TableVersion>().Where(row => row.TableSetId == set.Id).ToList();
        foreach (var version in set.Versions)
        {
            version.TableDefinition = all.OfType<TableDefinition>().Single(row => row.Id == version.TableDefinitionId);
            version.TablePayload = all.OfType<TablePayload>().SingleOrDefault(row => row.Id == version.TablePayloadId);
            var data = TableDistributionService.GetEffectivePayload(version);
            var validation = TableDistributionService.ValidatePayload(version.TableDefinition, data);
            if (!validation.ok || !version.ValidationPassed || version.PayloadSha256Hex != SeedContractFiles.Digest(data))
                throw new InvalidOperationException("Operational record validation or digest differs.");
        }
        if (TableSetFirmwareCompatibility.Review(set).Any(row => row.Blocking))
            throw new InvalidOperationException("Operational configuration is incompatible with its declared firmware.");
    }
    foreach (var assignment in additions.OfType<TerminalTableAssignment>())
    {
        var terminal = all.OfType<Terminal>().Single(row => row.Id == assignment.TerminalId);
        var set = all.OfType<TableSet>().Single(row => row.Id == assignment.TableSetId);
        if (set.Status != TableSetStatus.Published || TableSetFirmwareCompatibility.Mismatch(set, terminal.FirmwareVersionId) != null)
            throw new InvalidOperationException("Operational assignment requires its matching published configuration.");
    }
    foreach (var rule in additions.OfType<RateRule>())
        if (CallPricing.ValidationIssue(rule.PricingMode, rule.InitialChargeUsd, rule.RatePerMinuteUsd) != null)
            throw new InvalidOperationException("Operational pricing is invalid.");
    var captured = SeedContractGraph.Capture(entries.Values.ToList(), 2);
    var byId = captured.ToDictionary(pair => pair.Record.LogicalId, pair => pair.Record, StringComparer.Ordinal);
    foreach (var (logical, fingerprint) in originals)
        if (!byId.TryGetValue(logical, out var record) || SeedContractGraph.Fingerprint(record) != fingerprint)
            throw new InvalidOperationException("Operational additions changed an original identity or value.");
    if (captured.Count != entries.Count) throw new InvalidOperationException("Recipe graph membership differs.");
    var aliases = recipe.Records.ToDictionary(record => record.LogicalId,
        record => captured.Single(pair => ReferenceEquals(pair.Row.Entity, entries[record.LogicalId].Entity)).Record.LogicalId,
        StringComparer.Ordinal);
    manifest.Records = captured.Select(pair => pair.Record).ToList();
    manifest.RecordsSha256 = SeedContractJson.Hash(manifest.Records);
    manifest.Validate();
    SeedContractFiles.Export(output, manifest);
    // Preserve complete-export reference material without copying links or overwriting generated payloads.
    var references = new List<object>();
    long referenceBytes = 0;
    void CopyReferences(string from, string relative = "")
    {
        foreach (var path in Directory.EnumerateFileSystemEntries(from).Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(path);
            if (relative == "" && (name == "manifest.json" || name == "payloads")) continue;
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("Reference material cannot contain links.");
            var item = Path.Combine(relative, name);
            if (Directory.Exists(path)) { CopyReferences(path, item); continue; }
            var file = new FileInfo(path);
            referenceBytes += file.Length;
            if (referenceBytes > 32 * 1024 * 1024 || references.Count >= 1024)
                throw new InvalidOperationException("Reference material exceeds its bound.");
            var destination = Path.Combine(output, item);
            SeedContractFiles.EnsurePrivateDirectory(Path.GetDirectoryName(destination)!);
            var bytes = File.ReadAllBytes(path);
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var stream = new FileStream(destination, options)) stream.Write(bytes);
            references.Add(new { file = item.Replace('\\', '/'), length = bytes.Length, sha256 = SeedContractFiles.Digest(bytes) });
        }
    }
    CopyReferences(source);
    CopyReferences(Path.Combine(source, "payloads"), "original-payloads");
    CopyReferences(recipeRoot, "operational-input");
    SeedContractFiles.WritePrivate(Path.Combine(output, "operational-recipe-receipt.json"),
        SeedContractJson.Serialize(new { schemaVersion = 1, recipe.RecipeId, recipe.BaseManifestSha256,
            recipeSha256 = SeedContractFiles.Digest(File.ReadAllBytes(recipeFile)), originalRows = originals.Count,
            addedRows = aliases.Count, totalRows = captured.Count, originalGraphUnchanged = true,
            aliases, references, runtimeQualification = "pending actual import, owned activity and repeat" }));
    SeedContractFiles.ReadManifest(output);
    Console.WriteLine(JsonSerializer.Serialize(new { recipe.RecipeId, originalRows = originals.Count,
        addedRows = aliases.Count, totalRows = captured.Count, runtimeQualification = false }));
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error.GetType().Name + ": " + error.Message);
    return 1;
}

sealed class Recipe
{
    public int SchemaVersion { get; set; }
    public string RecipeId { get; set; } = "";
    public string BaseManifestSha256 { get; set; } = "";
    public List<SeedEntityRecord> Records { get; set; } = [];
}
