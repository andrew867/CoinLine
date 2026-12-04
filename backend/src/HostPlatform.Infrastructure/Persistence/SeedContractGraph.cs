using System.Reflection;
using System.Text.Json;
using HostPlatform.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace HostPlatform.Infrastructure.Persistence;

/// <summary>Explicit startup graph coverage. An unlisted nonempty entity refuses adoption.</summary>
public static class SeedContractGraph
{
    public static readonly IReadOnlyDictionary<string, string[]> IdentityFields = new Dictionary<string, string[]>
    {
        [nameof(DlogMessageType)] = ["MtCode"], [nameof(CraftCommandType)] = ["Code"],
        [nameof(FieldEventCodeSetting)] = ["Kind", "Code"], [nameof(Customer)] = ["Code"],
        [nameof(Site)] = ["CustomerId", "Code"], [nameof(TerminalGroup)] = ["CustomerId", "Name"],
        [nameof(FirmwareVersion)] = ["Label", "BuildId"], [nameof(TransportEndpoint)] = ["DisplayName", "Kind"],
        [nameof(Terminal)] = ["SiteId", "DisplayName"], [nameof(TerminalEvent)] = ["TerminalId", "EventType"],
        [nameof(TableDefinition)] = ["TableNumber", "Name"], [nameof(TableSet)] = ["Name"],
        [nameof(TableVersion)] = ["TableSetId", "TableDefinitionId", "TableRevision"],
        [nameof(TablePayload)] = [], // The owning record distinguishes identical payloads in different sets.
        [nameof(TerminalTableAssignment)] = ["TerminalId"],
        [nameof(NccSession)] = ["TerminalId", "CorrelationId"],
        [nameof(DlogTransaction)] = ["TerminalId", "SessionCorrelationId", "MessageType"],
        [nameof(RatePlan)] = ["Name", "CustomerId"], [nameof(RatePlanVersion)] = ["RatePlanId", "VersionNumber"],
        [nameof(RateRule)] = ["RatePlanVersionId", "Priority"], [nameof(Tariff)] = ["RatePlanVersionId", "Name"],
        [nameof(DestinationPrefix)] = ["RatePlanVersionId", "PrefixDigits"],
        [nameof(TimeBand)] = ["RatePlanVersionId", "DayOfWeekMask", "StartMinuteOfDay", "EndMinuteOfDay"],
        [nameof(DialedNumberClass)] = ["CustomerId", "ClassName"],
        [nameof(AuditEvent)] = ["Category", "Action", "Resource", "CorrelationId"],
        [nameof(FirmwarePackage)] = ["Name", "VersionLabel"], [nameof(FirmwareUpdateJob)] = ["TerminalId", "FirmwarePackageId"],
        [nameof(CardProduct)] = ["Code"], [nameof(SmartcardType)] = ["Code"],
        [nameof(CardAccount)] = ["TerminalId", "CardProductId"], [nameof(CardBalance)] = ["CardAccountId", "Currency"],
        [nameof(OperatorAccount)] = ["Username"]
    };

    private static readonly HashSet<string> MutableLogin = ["PasswordHash", "SessionGeneration"];
    private static readonly HashSet<string> HiddenFingerprint =
        ["PasswordHash", "SessionGeneration", "CreatedAtUtc", "UpdatedAtUtc", "CreatedBy", "UpdatedBy"];

    public sealed record Row(IEntityType Type, object Entity)
    {
        public string Name => Type.ClrType.Name;
        public object? Read(string property) => Type.FindProperty(property)!.PropertyInfo!.GetValue(Entity);
        public string RuntimeId => JsonSerializer.Serialize(Type.FindPrimaryKey()!.Properties.Select(p => Read(p.Name)).ToArray());
    }

    public static async Task<List<Row>> ReadAllAsync(HostPlatformDbContext db, CancellationToken ct)
    {
        var rows = new List<Row>();
        foreach (var type in db.Model.GetEntityTypes().Where(t => !t.IsOwned()).OrderBy(t => t.Name))
        {
            var method = typeof(SeedContractGraph).GetMethod(nameof(ReadSet), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(type.ClrType);
            var values = await (Task<object[]>)method.Invoke(null, [db, ct])!;
            rows.AddRange(values.Select(value => new Row(type, value)));
        }
        return rows;
    }

    private static async Task<object[]> ReadSet<T>(HostPlatformDbContext db, CancellationToken ct) where T : class =>
        (await db.Set<T>().AsNoTracking().ToArrayAsync(ct)).Cast<object>().ToArray();

    public static bool IsOwnership(Row row) => row.Entity is AuditEvent { Resource: "coinline-backend-v1" } audit &&
        audit.Category is "seed-contract" or SeedExecutionEvidence.Category;

    public static List<(Row Row, SeedEntityRecord Record)> Capture(List<Row> source, int identityVersion = 1)
    {
        if (identityVersion is not (1 or 2)) throw new InvalidOperationException("Unsupported seed graph identity version.");
        var rows = source.Where(row => !IsOwnership(row)).ToArray();
        if (rows.Any(row => !IdentityFields.ContainsKey(row.Name)))
            throw new InvalidOperationException("A nonempty entity is outside the reviewed startup seed graph.");
        var ids = new Dictionary<object, string>(ReferenceEqualityComparer.Instance);
        var resolving = new HashSet<object>(ReferenceEqualityComparer.Instance);
        Row? Principal(Row row, IForeignKey fk)
        {
            var keys = fk.Properties.Select(p => row.Read(p.Name)).ToArray();
            if (keys.Any(key => key == null)) return null;
            return rows.SingleOrDefault(candidate => candidate.Type == fk.PrincipalEntityType &&
                fk.PrincipalKey.Properties.Select((p, i) => Equals(candidate.Read(p.Name), keys[i])).All(value => value));
        }
        string Logical(Row row)
        {
            if (ids.TryGetValue(row.Entity, out var known)) return known;
            if (!resolving.Add(row.Entity)) throw new InvalidOperationException("A seed identity has a dependency cycle.");
            var parts = new List<string>();
            if (row.Entity is TablePayload payload)
            {
                var owners = rows.Where(candidate => candidate.Entity is TableVersion v && v.TablePayloadId == payload.Id).ToArray();
                if (owners.Length == 0) parts.Add(payload.Sha256Hex);
                else parts.AddRange(owners.Select(Logical).Order(StringComparer.Ordinal));
            }
            else foreach (var name in identityVersion == 2 && row.Entity is RateRule
                ? new[] { "RatePlanVersionId", "Priority", "MatchKind", "Pattern" } : IdentityFields[row.Name])
            {
                var fk = row.Type.GetForeignKeys().SingleOrDefault(key => key.Properties.Any(p => p.Name == name));
                var principal = fk == null ? null : Principal(row, fk);
                parts.Add(name + "=" + (principal == null ? JsonSerializer.Serialize(row.Read(name)) : Logical(principal)));
            }
            resolving.Remove(row.Entity);
            return ids[row.Entity] = "coinline.v1/" + row.Name + "/" + SeedContractJson.Hash(parts)[..24];
        }
        var result = new List<(Row, SeedEntityRecord)>();
        foreach (var row in rows)
        {
            var record = new SeedEntityRecord { Entity = row.Name, LogicalId = Logical(row) };
            foreach (var property in row.Type.GetProperties().Where(p => !p.IsPrimaryKey()))
            {
                if (row.Entity is OperatorAccount && MutableLogin.Contains(property.Name)) continue;
                if (property.PropertyInfo == null) throw new InvalidOperationException("Seed shadow properties require explicit coverage.");
                record.Values[property.Name] = JsonSerializer.SerializeToElement(row.Read(property.Name), property.ClrType);
            }
            foreach (var fk in row.Type.GetForeignKeys())
            {
                var principal = Principal(row, fk);
                if (principal == null)
                {
                    if (fk.Properties.Any(p => row.Read(p.Name) != null))
                        throw new InvalidOperationException("A seed reference is outside the owned graph.");
                    continue;
                }
                if (fk.Properties.Count != 1) throw new InvalidOperationException("Composite seed references require explicit coverage.");
                var name = fk.Properties.Single().Name;
                record.References[name] = Logical(principal);
                record.Values.Remove(name);
            }
            if (row.Entity is DlogMessageType) record.Values["MtCode"] = JsonSerializer.SerializeToElement(((DlogMessageType)row.Entity).MtCode);
            result.Add((row, record));
        }
        if (result.Select(pair => pair.Item2.LogicalId).Distinct().Count() != result.Count)
            throw new InvalidOperationException("Seed identities are ambiguous; no graph was exported.");
        return result.OrderBy(pair => pair.Item2.LogicalId, StringComparer.Ordinal).ToList();
    }

    public static string Fingerprint(SeedEntityRecord record)
    {
        var values = record.Values.Where(pair => !HiddenFingerprint.Contains(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value);
        return SeedContractJson.Hash(new { record.Entity, values, record.References });
    }

    internal static string RuntimeFingerprint(Row row)
    {
        var values = row.Type.GetProperties().Where(property => !property.IsPrimaryKey() && !HiddenFingerprint.Contains(property.Name))
            .ToDictionary(property => property.Name, property => JsonSerializer.SerializeToElement(row.Read(property.Name), property.ClrType));
        return SeedContractJson.Hash(new { Entity = row.Name, values });
    }

    public static void ValidateUtcValues(HostPlatformDbContext db, SeedContractManifest manifest)
    {
        foreach (var record in manifest.Records)
        {
            var type = db.Model.GetEntityTypes().SingleOrDefault(t => t.ClrType.Name == record.Entity && !t.IsOwned());
            if (type == null) throw new InvalidOperationException("Unreviewed seed entity type.");
            foreach (var (name, value) in record.Values)
            {
                var property = type.FindProperty(name);
                if (property != null && (Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType) == typeof(DateTime))
                    DeserializeValue(record.Entity, property, value);
            }
        }
    }

    private static object? DeserializeValue(string entity, IProperty property, JsonElement value)
    {
        if ((Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType) != typeof(DateTime))
            return value.Deserialize(property.ClrType);
        const string requirement = "must be canonical UTC with a Z suffix; offsets and local or unspecified times are not accepted.";
        try
        {
            var parsed = value.Deserialize(property.ClrType);
            if (parsed == null && property.IsNullable) return null;
            if (parsed is DateTime { Kind: DateTimeKind.Utc } && value.GetString()!.EndsWith("Z", StringComparison.Ordinal))
                return parsed;
        }
        catch (JsonException error)
        {
            throw new InvalidOperationException($"Seed field {entity}.{property.Name} {requirement}", error);
        }
        throw new InvalidOperationException($"Seed field {entity}.{property.Name} {requirement}");
    }

    public static async Task ImportAsync(HostPlatformDbContext db, SeedContractManifest manifest, string root, CancellationToken ct)
    {
        var entries = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var record in manifest.Records)
        {
            if (!IdentityFields.ContainsKey(record.Entity)) throw new InvalidOperationException("Unreviewed seed entity type.");
            var type = db.Model.GetEntityTypes().Single(t => t.ClrType.Name == record.Entity && !t.IsOwned());
            var entity = Activator.CreateInstance(type.ClrType)!;
            foreach (var (name, value) in record.Values)
            {
                var property = type.FindProperty(name) ?? throw new InvalidOperationException("Unknown seed property.");
                var foreignKey = type.GetForeignKeys().Any(f => f.Properties.Contains(property));
                if (property.PropertyInfo == null || (property.IsPrimaryKey() && type.ClrType != typeof(DlogMessageType)) ||
                    (type.ClrType == typeof(OperatorAccount) && MutableLogin.Contains(name)) ||
                    (foreignKey && (value.ValueKind != JsonValueKind.Null || !property.IsNullable)))
                    throw new InvalidOperationException($"Seed field {record.Entity}.{name} must use its declared identity or reference.");
                property.PropertyInfo.SetValue(entity, DeserializeValue(record.Entity, property, value));
            }
            foreach (var (name, binary) in record.Binaries)
            {
                var property = type.FindProperty(name);
                if (property?.ClrType != typeof(byte[]) || record.Values.ContainsKey(name))
                    throw new InvalidOperationException("Invalid binary seed field.");
                property.PropertyInfo!.SetValue(entity, SeedContractFiles.ReadBinary(root, binary));
            }
            entries.Add(record.LogicalId, entity);
        }
        foreach (var payload in entries.Values.OfType<TablePayload>())
            if (payload.RawContent.Length != payload.LengthBytes || SeedContractFiles.Digest(payload.RawContent) != payload.Sha256Hex)
                throw new InvalidOperationException("Stored payload length or digest disagrees with its binary.");
        var deferred = new List<(object Entity, IProperty Property, object Value)>();
        foreach (var record in manifest.Records)
        {
            var entity = entries[record.LogicalId];
            var type = db.Model.FindEntityType(entity.GetType())!;
            foreach (var (name, logical) in record.References)
            {
                var fk = type.GetForeignKeys().SingleOrDefault(f => f.Properties.Count == 1 && f.Properties[0].Name == name)
                    ?? throw new InvalidOperationException("Unknown seed reference.");
                if (!entries.TryGetValue(logical, out var target) || target.GetType() != fk.PrincipalEntityType.ClrType)
                    throw new InvalidOperationException("Invalid seed reference target.");
                var value = fk.PrincipalKey.Properties.Single().PropertyInfo!.GetValue(target)!;
                // The published rate pointer forms a cycle; insert its owned version before restoring the pointer.
                if (entity is RatePlan && name == nameof(RatePlan.PublishedVersionId)) deferred.Add((entity, fk.Properties[0], value));
                else fk.Properties[0].PropertyInfo!.SetValue(entity, value);
            }
            db.Add(entity);
        }
        await db.SaveSeedImportAsync(ct);
        foreach (var (entity, property, value) in deferred) property.PropertyInfo!.SetValue(entity, value);
        await db.SaveSeedImportAsync(ct);
    }
}
