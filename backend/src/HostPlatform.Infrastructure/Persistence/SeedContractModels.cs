using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HostPlatform.Infrastructure.Persistence;

public sealed record SeedBankContract(string Release, string Commit, string NamespaceSha256)
{
    public static SeedBankContract Alpha1 { get; } = new("v0.1.0-alpha.1",
        "4fb8fc3f78c2ae60e5cd8ffec0a097ee1feed910",
        "c0ffa5777929f4d716219a6040bbe4e2035f05f11b92d66c291c53be8893858a");
}

public sealed class SeedContractManifest
{
    public int SchemaVersion { get; set; } = 1;
    public string ContractId { get; set; } = "coinline-backend-v1";
    public bool EnableDemoData { get; set; } = true;
    public int GraphIdentityVersion { get; set; } = 1;
    public string InteractiveUsername { get; set; } = "demo-admin";
    public SeedBankContract Bank { get; set; } = SeedBankContract.Alpha1;
    public List<SeedEntityRecord> Records { get; set; } = [];
    public string? RecordsSha256 { get; set; }
    public string? DemoBundleDirectory { get; set; }
    public List<SeedExecutionReceipt> ExecutionReceipts { get; set; } = [];
    public string? ExecutionReceiptsSha256 { get; set; }
    public string? StarterRecipe { get; set; }
    public SeedStarterProvenance? StarterProvenance { get; set; }

    public void Validate()
    {
        if (SchemaVersion != 1 || ContractId != "coinline-backend-v1" || Bank != SeedBankContract.Alpha1 || GraphIdentityVersion is not (1 or 2))
            throw new InvalidOperationException("Unsupported seed or bank contract version.");
        if (InteractiveUsername.Length is < 2 or > 64 || InteractiveUsername != InteractiveUsername.Trim() ||
            InteractiveUsername.Any(ch => !char.IsAsciiLetterOrDigit(ch) && ch is not '-' and not '_') ||
            InteractiveUsername == "operator")
            throw new InvalidOperationException("Choose a declared interactive seed username.");
        if (Records.Count > 0 && RecordsSha256 != SeedContractJson.Hash(Records))
            throw new InvalidOperationException("Seed record manifest digest mismatch.");
        if (Records.Select(r => r.LogicalId).Distinct().Count() != Records.Count)
            throw new InvalidOperationException("Duplicate seed logical identity.");
        if (ExecutionReceipts.Count != 0 && (Records.Count == 0 || ExecutionReceiptsSha256 != SeedContractJson.Hash(ExecutionReceipts)))
            throw new InvalidOperationException("Seed execution receipt digest mismatch.");
        if (ExecutionReceipts.Select(row => row.RunId).Distinct().Count() != ExecutionReceipts.Count)
            throw new InvalidOperationException("Duplicate seed execution receipt identity.");
        ExecutionReceipts.ForEach(SeedExecutionEvidence.Validate);
        if (StarterRecipe != null && (StarterRecipe != CompleteStarterSeed.RecipeId || !EnableDemoData ||
            DemoBundleDirectory != "demo-bundle" || Records.Count != 0 || StarterProvenance != null || GraphIdentityVersion != 2))
            throw new InvalidOperationException("The complete starter recipe requires a new demo graph and its complete native bundle.");
        if (StarterProvenance != null && (Records.Count == 0 || StarterProvenance.RecipeId != CompleteStarterSeed.RecipeId))
            throw new InvalidOperationException("Starter provenance is only valid with its exported owned graph.");
        if (StarterProvenance != null) CompleteStarterSeed.ValidateProvenance(StarterProvenance);
    }
}

public sealed class SeedEntityRecord
{
    public string Entity { get; set; } = "";
    public string LogicalId { get; set; } = "";
    public SortedDictionary<string, JsonElement> Values { get; set; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, string> References { get; set; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, SeedBinary> Binaries { get; set; } = new(StringComparer.Ordinal);
}

public sealed record SeedBinary(string File, int Length, string Sha256);
public sealed record SeedOwnedRow(string Entity, string LogicalId, string RuntimeId, string Fingerprint);
public sealed class SeedOwnership
{
    public int SchemaVersion { get; set; } = 1;
    public string ContractId { get; set; } = "";
    public bool EnableDemoData { get; set; }
    public int GraphIdentityVersion { get; set; } = 1;
    public string InteractiveUsername { get; set; } = "";
    public SeedBankContract Bank { get; set; } = SeedBankContract.Alpha1;
    public Guid? LastCredentialResetId { get; set; }
    public List<Guid> CredentialResetIds { get; set; } = [];
    public List<SeedOwnedRow> Rows { get; set; } = [];
    public SeedStarterProvenance? StarterProvenance { get; set; }
}

public sealed record SeedProducer(string Id, string Condition);
public sealed record SeedDrift(string LogicalId, string Status);
public sealed record SeedMapping(string LogicalId, string Entity, string RuntimeId);
public sealed record SeedPayloadReport(string LogicalId, int Length, string Sha256);
public sealed record SeedContractReport(int SchemaVersion, string ContractId, SeedBankContract Bank,
    string PaymentQualification, SeedProducer[] Producers, SeedMapping[] Mappings,
    SeedPayloadReport[] Payloads, SeedDrift[] Drift, SortedDictionary<string, int> UnownedRows,
    SeedStarterProvenance? StarterProvenance = null)
{
    public int GraphIdentityVersion { get; init; } = 1;
    public SeedExecutionReceipt[] ExecutionReceipts { get; init; } = [];
}

public static class SeedContractJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);
    public static string Hash<T>(T value)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
            WriteCanonical(writer, JsonSerializer.SerializeToElement(value, Options));
        return Convert.ToHexString(SHA256.HashData(stream.ToArray())).ToLowerInvariant();
    }

    private static void WriteCanonical(Utf8JsonWriter writer, JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            writer.WriteStartObject();
            foreach (var property in value.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                writer.WritePropertyName(property.Name);
                WriteCanonical(writer, property.Value);
            }
            writer.WriteEndObject();
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            writer.WriteStartArray();
            foreach (var item in value.EnumerateArray()) WriteCanonical(writer, item);
            writer.WriteEndArray();
        }
        else value.WriteTo(writer);
    }
}
