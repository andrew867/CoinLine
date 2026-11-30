using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using HostPlatform.Domain;

namespace HostPlatform.Infrastructure.Persistence;

public sealed record SeedPredicateObservation(string Id, bool Value);
public sealed record SeedObservedChange(string LogicalId, string Entity, string Kind, string? Before, string? After);
public sealed record SeedProducerObservation(string Id, string Outcome, SeedPredicateObservation[] Predicates,
    SeedObservedChange[] Changes);
public sealed record SeedExecutionReceipt(int SchemaVersion, Guid RunId, string EntryPoint, string? SourceCommit,
    string SourceInventorySha256, string CoverageStatus, string[] UnobservedProducers,
    SeedProducerObservation[] Observations);

/// <summary>Observed control flow and normalized row changes, without row values or credentials.</summary>
public sealed class SeedExecutionEvidence
{
    public const string Category = "seed-execution";
    private static readonly HashSet<string> PredicateIds = ["demo-enabled", "missing-descriptions", "terminal-absent",
        "set-absent", "definition-absent", "assignment-exists", "product-exists", "smartcard-type-exists",
        "orphan-balances", "account-exists", "issuance-prerequisite-absent", "plan-absent", "version-absent",
        "rules-absent", "publication-required", "destination-absent", "classes-absent", "code-exists",
        "active-seed-session-absent", "registry-nonempty"];
    private readonly List<SeedProducerObservation> observations = [];
    private readonly Stack<List<SeedPredicateObservation>> predicates = [];
    public Guid RunId { get; } = Guid.NewGuid();

    public bool Decision(string id, bool value)
    {
        if (predicates.Count == 0) throw new InvalidOperationException("A seed predicate needs an observed producer scope.");
        if (!PredicateIds.Contains(id))
            throw new InvalidOperationException("Use a controlled seed predicate identity.");
        predicates.Peek().Add(new(id, value));
        return value;
    }

    public static bool Decide(SeedExecutionEvidence? evidence, string id, bool value) => evidence?.Decision(id, value) ?? value;

    public async Task RunAsync(HostPlatformDbContext db, string producer, Func<Task> action, CancellationToken ct)
    {
        var before = await SnapshotAsync(db, ct);
        var decisions = new List<SeedPredicateObservation>();
        predicates.Push(decisions);
        try
        {
            await action();
            var after = await SnapshotAsync(db, ct);
            var changes = Changes(before, after);
            observations.Add(new(producer, changes.Length == 0 ? "executed-unchanged" : "executed-changed",
                decisions.ToArray(), changes));
        }
        finally { predicates.Pop(); }
    }

    private static async Task<Dictionary<string, (string Entity, string Hash)>> SnapshotAsync(HostPlatformDbContext db, CancellationToken ct) =>
        SeedContractGraph.Capture(await SeedContractGraph.ReadAllAsync(db, ct))
            .ToDictionary(pair => pair.Record.LogicalId, pair => (pair.Record.Entity, SeedContractGraph.Fingerprint(pair.Record)));

    private static SeedObservedChange[] Changes(Dictionary<string, (string Entity, string Hash)> before,
        Dictionary<string, (string Entity, string Hash)> after) => before.Keys.Union(after.Keys).Order(StringComparer.Ordinal)
        .Where(id => !before.TryGetValue(id, out var left) || !after.TryGetValue(id, out var right) || left != right)
        .Select(id => new SeedObservedChange(id, after.TryGetValue(id, out var current) ? current.Entity : before[id].Entity,
            !before.ContainsKey(id) ? "added" : !after.ContainsKey(id) ? "removed" : "changed",
            before.TryGetValue(id, out var previous) ? previous.Hash : null, after.TryGetValue(id, out current) ? current.Hash : null)).ToArray();

    public SeedExecutionReceipt Receipt(string entryPoint)
    {
        var assembly = typeof(SeedExecutionEvidence).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        var commit = Regex.Match(version, @"\+([a-fA-F0-9]{40})(?:\.|$)");
        using var stream = assembly.GetManifestResourceStream("SeedSourceInventory")
            ?? throw new InvalidOperationException("The reviewed seed source inventory is missing from this artifact.");
        var digest = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        // Producer scopes are implemented before the full branch/entrypoint coverage gate.
        // Never convert an aggregate observation into a claim of complete branch coverage.
        return new(1, RunId, entryPoint, commit.Success ? commit.Groups[1].Value.ToLowerInvariant() : null, digest,
            "partial-producer-observations", SeedContractService.Producers.Select(row => row.Id)
                .Except(observations.Select(row => row.Id)).Order(StringComparer.Ordinal).ToArray(), observations.ToArray());
    }

    public static void Validate(SeedExecutionReceipt receipt)
    {
        var producers = SeedContractService.Producers.Select(row => row.Id).Append("InteractiveProvisioner").Append("GraphImport").ToHashSet();
        if (receipt.SchemaVersion != 1 || receipt.RunId == Guid.Empty ||
            receipt.EntryPoint is not ("console-apply" or "console-repeat" or "console-import") ||
            receipt.CoverageStatus != "partial-producer-observations" ||
            !Regex.IsMatch(receipt.SourceInventorySha256, "^[a-f0-9]{64}$") ||
            receipt.SourceCommit != null && !Regex.IsMatch(receipt.SourceCommit, "^[a-f0-9]{40}$") ||
            receipt.UnobservedProducers.Any(id => !producers.Contains(id)) ||
            receipt.Observations.Any(row => !producers.Contains(row.Id) ||
                row.Outcome is not ("executed-unchanged" or "executed-changed") ||
                row.Predicates.Any(predicate => !PredicateIds.Contains(predicate.Id)) ||
                row.Changes.Any(change => !SeedContractGraph.IdentityFields.ContainsKey(change.Entity) ||
                    !Regex.IsMatch(change.LogicalId, "^coinline\\.v1/" + change.Entity + "/[a-f0-9]{24}$") ||
                    change.Kind is not ("added" or "removed" or "changed") ||
                    change.Before != null && !Regex.IsMatch(change.Before, "^[a-f0-9]{64}$") ||
                    change.After != null && !Regex.IsMatch(change.After, "^[a-f0-9]{64}$"))))
            throw new InvalidOperationException("Invalid sanitized seed execution receipt.");
    }

    public static void Persist(HostPlatformDbContext db, SeedExecutionReceipt receipt)
    {
        Validate(receipt);
        db.AuditEvents.Add(new AuditEvent
        {
            Category = Category, Action = "observed", Resource = SeedContractService.ContractId,
            CorrelationId = receipt.RunId.ToString("D"), DetailJson = SeedContractJson.Serialize(receipt)
        });
    }
}
