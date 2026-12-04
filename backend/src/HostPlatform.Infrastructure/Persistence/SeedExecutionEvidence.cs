using System.Text.RegularExpressions;
using System.Text.Json.Serialization;
using HostPlatform.Domain;
using Microsoft.EntityFrameworkCore;

namespace HostPlatform.Infrastructure.Persistence;

public sealed record SeedPredicateObservation(string Id, bool Value);
public sealed record SeedObservedChange(string? LogicalId, string RowIdSha256, string Entity, string Kind, string? Before, string? After);
public sealed record SeedObservedMembership(string Entity, int Before, int After);
public sealed record SeedCredentialEffects(int CreatedAccounts, int ChangedCredentials,
    int InvalidatedSessionGenerations, int DisabledAccounts, bool NoCredentialRotation);
public sealed record SeedBootstrapFailure(string Stage, bool PersistedAccountChanges);
public sealed record SeedProducerObservation(string Id, string Outcome, SeedPredicateObservation[] Predicates,
    SeedObservedChange[] Changes)
{
    public SeedObservedMembership[] Membership { get; init; } = [];
}
public sealed record SeedExecutionReceipt(int SchemaVersion, Guid RunId, string EntryPoint, string? SourceCommit,
    string SourceInventorySha256, string CoverageStatus, string[] UnobservedProducers,
    SeedProducerObservation[] Observations)
{
    public int GraphIdentityVersion { get; init; } = 1;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SeedCredentialEffects? CredentialEffects { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SeedBootstrapFailure? BootstrapFailure { get; init; }
}

/// <summary>Observed control flow and normalized row changes, without row values or credentials.</summary>
public sealed class SeedExecutionEvidence
{
    public const string Category = "seed-execution";
    private static readonly HashSet<string> PredicateIds = ["demo-enabled", "missing-descriptions", "terminal-absent",
        "set-absent", "definition-absent", "assignment-exists", "product-exists", "smartcard-type-exists",
        "orphan-balances", "account-exists", "issuance-prerequisite-absent", "plan-absent", "version-absent",
        "rules-absent", "publication-required", "destination-absent", "classes-absent", "code-exists",
        "active-seed-session-absent", "registry-nonempty", "development-environment", "development-user-absent",
        "retired-credential", "configured-development-credential", "enabled-admin-exists", "bootstrap-requested", "retired-enabled"];
    private readonly List<SeedProducerObservation> observations = [];
    private readonly HashSet<string> requiredProducers = new(StringComparer.Ordinal);
    private readonly Stack<List<SeedPredicateObservation>> predicates = [];
    private readonly int graphIdentityVersion;
    private SeedCredentialEffects? credentialEffects;
    private Dictionary<Guid, OperatorAccount>? bootstrapBefore;
    private List<SeedPredicateObservation>? bootstrapDecisions;
    private bool bootstrapFailed;
    private string bootstrapStage = "account-read";
    private SeedBootstrapFailure? bootstrapFailure;
    public Guid RunId { get; } = Guid.NewGuid();

    public SeedExecutionEvidence(int graphIdentityVersion = 1)
    {
        if (graphIdentityVersion is not (1 or 2)) throw new InvalidOperationException("Unsupported seed graph identity version.");
        this.graphIdentityVersion = graphIdentityVersion;
    }

    public bool Decision(string id, bool value)
    {
        if (predicates.Count == 0) throw new InvalidOperationException("A seed predicate needs an observed producer scope.");
        if (!PredicateIds.Contains(id))
            throw new InvalidOperationException("Use a controlled seed predicate identity.");
        predicates.Peek().Add(new(id, value));
        return value;
    }

    public static bool Decide(SeedExecutionEvidence? evidence, string id, bool value) => evidence?.Decision(id, value) ?? value;

    /// <summary>Declare selected producer calls independently of their observation emitter.</summary>
    public void Require(params string[] producers)
    {
        var declared = SeedContractService.Producers.Select(row => row.Id)
            .Append("InteractiveProvisioner").Append("GraphImport").ToHashSet(StringComparer.Ordinal);
        if (producers.Any(id => !declared.Contains(id)))
            throw new InvalidOperationException("Use a declared seed producer identity.");
        requiredProducers.UnionWith(producers);
    }

    public void BootstrapStage(string stage)
    {
        if (stage is not ("account-read" or "credential-validation" or "account-write" or "credential-delivery"))
            throw new InvalidOperationException("Use a controlled bootstrap stage.");
        bootstrapStage = stage;
    }

    public async Task RunBootstrapAsync(HostPlatformDbContext db, Func<Task> action, CancellationToken ct)
    {
        Require("OperatorAccountBootstrap");
        // Credential values remain in memory only. The normalized graph omits
        // these fields, so a stable graph fingerprint cannot prove preservation.
        // Bootstrap reads account rows only, independent of operational history size.
        var before = await db.OperatorAccounts.AsNoTracking().ToDictionaryAsync(row => row.Id, ct);
        bootstrapBefore = before;
        var original = SnapshotAccounts(db, before.Values);
        var decisions = new List<SeedPredicateObservation>();
        bootstrapDecisions = decisions;
        predicates.Push(decisions);
        try
        {
            await action();
            var after = await db.OperatorAccounts.AsNoTracking().ToDictionaryAsync(row => row.Id, ct);
            var created = after.Keys.Except(before.Keys).Count();
            var changed = after.Values.Count(row => !before.TryGetValue(row.Id, out var previous) || row.PasswordHash != previous.PasswordHash);
            var invalidated = after.Values.Count(row => before.TryGetValue(row.Id, out var previous) && row.SessionGeneration != previous.SessionGeneration);
            var disabled = after.Values.Count(row => before.TryGetValue(row.Id, out var previous) && previous.Enabled && !row.Enabled);
            credentialEffects = new(created, changed, invalidated, disabled, changed == 0);
            var changes = Changes(original, SnapshotAccounts(db, after.Values));
            observations.Add(new("OperatorAccountBootstrap",
                changes.Length != 0 || changed != 0 || invalidated != 0 || disabled != 0 ? "executed-changed" : "executed-unchanged",
                decisions.ToArray(), changes)
            {
                Membership = [new(nameof(OperatorAccount), before.Count, after.Count)]
            });
        }
        catch { bootstrapFailed = true; throw; }
        finally { predicates.Pop(); }
    }

    public async Task ObserveBootstrapFailureAsync(HostPlatformDbContext clean, Exception error, CancellationToken ct)
    {
        if (!bootstrapFailed || bootstrapBefore == null || bootstrapDecisions == null || clean.ChangeTracker.HasChanges())
            throw new InvalidOperationException("Bootstrap failure evidence needs a clean persisted-state context.");
        var after = await clean.OperatorAccounts.AsNoTracking().ToDictionaryAsync(row => row.Id, ct);
        var before = bootstrapBefore;
        var created = after.Keys.Except(before.Keys).Count();
        var changed = after.Values.Count(row => !before.TryGetValue(row.Id, out var previous) || row.PasswordHash != previous.PasswordHash);
        var invalidated = after.Values.Count(row => before.TryGetValue(row.Id, out var previous) && row.SessionGeneration != previous.SessionGeneration);
        var disabled = after.Values.Count(row => before.TryGetValue(row.Id, out var previous) && previous.Enabled && !row.Enabled);
        credentialEffects = new(created, changed, invalidated, disabled, changed == 0);
        var changes = Changes(SnapshotAccounts(clean, before.Values), SnapshotAccounts(clean, after.Values));
        var stage = error is OperationCanceledException ? "cancelled" : error is DbUpdateException ? "account-write" : bootstrapStage;
        bootstrapFailure = new(stage, changes.Length != 0 || changed != 0 || invalidated != 0 || disabled != 0);
        observations.Add(new("OperatorAccountBootstrap", "failed", bootstrapDecisions.ToArray(), changes)
        { Membership = [new(nameof(OperatorAccount), before.Count, after.Count)] });
    }

    private Dictionary<string, SnapshotRow> SnapshotAccounts(HostPlatformDbContext db, IEnumerable<OperatorAccount> accounts)
    {
        var entityType = db.Model.FindEntityType(typeof(OperatorAccount))!;
        return SeedContractGraph.Capture(accounts.Select(row => new SeedContractGraph.Row(entityType, row)).ToList(), graphIdentityVersion)
            .ToDictionary(row => RowKey(row.Row), row => new SnapshotRow(nameof(OperatorAccount), row.Record.LogicalId,
                SeedContractGraph.Fingerprint(row.Record)));
    }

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
                decisions.ToArray(), changes)
            {
                Membership = before.Values.Select(row => row.Entity).Union(after.Values.Select(row => row.Entity)).Order(StringComparer.Ordinal)
                    .Select(entity => new SeedObservedMembership(entity, before.Values.Count(row => row.Entity == entity),
                        after.Values.Count(row => row.Entity == entity))).ToArray()
            });
        }
        finally { predicates.Pop(); }
    }

    private sealed record SnapshotRow(string Entity, string? LogicalId, string Hash);
    private static string RowKey(SeedContractGraph.Row row) => SeedContractJson.Hash(new { Entity = row.Name, row.RuntimeId });

    private async Task<Dictionary<string, SnapshotRow>> SnapshotAsync(HostPlatformDbContext db, CancellationToken ct)
    {
        var rows = (await SeedContractGraph.ReadAllAsync(db, ct)).Where(row => !SeedContractGraph.IsOwnership(row)).ToList();
        var installed = await SeedContractService.FindAsync(db, ct);
        var selected = installed == null ? rows.Where(row => SeedContractGraph.IdentityFields.ContainsKey(row.Name)).ToList()
            : rows.Where(row => installed.Value.State.Rows.Any(owned => owned.Entity == row.Name && owned.RuntimeId == row.RuntimeId)).ToList();
        var logical = new Dictionary<string, (string Id, string Hash)>();
        try
        {
            foreach (var (row, record) in SeedContractGraph.Capture(selected, installed?.State.GraphIdentityVersion ?? graphIdentityVersion))
                logical.Add(RowKey(row), (record.LogicalId, SeedContractGraph.Fingerprint(record)));
        }
        catch (InvalidOperationException)
        {
            // An unowned runtime graph need not have unique seed identities.
            // Measure every row by its run-local identity instead of adopting it.
            logical.Clear();
        }
        return rows.ToDictionary(RowKey, row => logical.TryGetValue(RowKey(row), out var mapped)
            ? new SnapshotRow(row.Name, mapped.Id, mapped.Hash)
            : new SnapshotRow(row.Name, null, SeedContractGraph.RuntimeFingerprint(row)));
    }

    private static SeedObservedChange[] Changes(Dictionary<string, SnapshotRow> before,
        Dictionary<string, SnapshotRow> after) => before.Keys.Union(after.Keys).Order(StringComparer.Ordinal)
        .Where(id => !before.TryGetValue(id, out var left) || !after.TryGetValue(id, out var right) || left != right)
        .Select(id => new SeedObservedChange(after.TryGetValue(id, out var current) ? current.LogicalId : before[id].LogicalId,
            id, after.TryGetValue(id, out current) ? current.Entity : before[id].Entity,
            !before.ContainsKey(id) ? "added" : !after.ContainsKey(id) ? "removed" : "changed",
            before.TryGetValue(id, out var previous) ? previous.Hash : null, after.TryGetValue(id, out current) ? current.Hash : null)).ToArray();

    public SeedExecutionReceipt Receipt(string entryPoint)
    {
        // Enforce this run's selected calls before committing its receipt. Old
        // imported partial receipts retain their original validation and shape.
        foreach (var producer in requiredProducers.Order(StringComparer.Ordinal))
        {
            var count = observations.Count(row => row.Id == producer);
            if (count == 0) throw new InvalidOperationException($"Missing required seed producer observation: {producer}.");
            if (count != 1) throw new InvalidOperationException($"Duplicate required seed producer observation: {producer}.");
        }
        var identity = SeedArtifactIdentity.Read();
        var startup = entryPoint == "api-startup";
        var failed = entryPoint == "api-startup-failed";
        // Producer scopes are implemented before the full branch/entrypoint coverage gate.
        // Never convert an aggregate observation into a claim of complete branch coverage.
        return new(failed ? 4 : startup ? 3 : 2, RunId, entryPoint, identity.SourceCommit, identity.SourceInventorySha256,
            "partial-producer-observations", SeedContractService.Producers.Select(row => row.Id)
                .Except(observations.Select(row => row.Id)).Order(StringComparer.Ordinal).ToArray(), observations.ToArray())
            { GraphIdentityVersion = graphIdentityVersion, CredentialEffects = startup || failed ? credentialEffects : null,
                BootstrapFailure = failed ? bootstrapFailure : null };
    }

    public static void Validate(SeedExecutionReceipt receipt)
    {
        static bool Hash(string? value, int length = 64) => value?.Length == length && value.All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f');
        var producers = SeedContractService.Producers.Select(row => row.Id).Append("InteractiveProvisioner").Append("GraphImport").ToHashSet();
        var entities = typeof(Customer).Assembly.GetTypes().Where(type => type.IsClass && type.Namespace == "HostPlatform.Domain")
            .Select(type => type.Name).ToHashSet();
        var console = receipt?.SchemaVersion == 2 && receipt.EntryPoint is "console-apply" or "console-repeat" or "console-import";
        var startup = receipt?.SchemaVersion == 3 && receipt.EntryPoint == "api-startup";
        var failed = receipt?.SchemaVersion == 4 && receipt.EntryPoint == "api-startup-failed";
        var effects = receipt?.CredentialEffects;
        if (receipt == null || (!console && !startup && !failed) || receipt.RunId == Guid.Empty || receipt.GraphIdentityVersion is not (1 or 2) ||
            (!failed && receipt.BootstrapFailure != null || failed && !ValidBootstrapFailure(receipt)) ||
            console && effects != null || (startup || failed) && (effects == null || effects.CreatedAccounts < 0 || effects.ChangedCredentials < effects.CreatedAccounts ||
                effects.InvalidatedSessionGenerations < 0 || effects.DisabledAccounts < 0 || effects.NoCredentialRotation != (effects.ChangedCredentials == 0) ||
                receipt.Observations?.Any(row => row != null && row.Id == "OperatorAccountBootstrap") != true ||
                receipt.UnobservedProducers?.Contains("OperatorAccountBootstrap") != false) ||
            receipt.CoverageStatus != "partial-producer-observations" ||
            !Hash(receipt.SourceInventorySha256) || receipt.UnobservedProducers == null || receipt.Observations == null ||
            receipt.SourceCommit != null && !Hash(receipt.SourceCommit, 40) ||
            receipt.UnobservedProducers.Any(id => !producers.Contains(id)) ||
            receipt.Observations.Any(row => row == null || !producers.Contains(row.Id) || row.Predicates == null || row.Changes == null || row.Membership == null ||
                (row.Outcome is not ("executed-unchanged" or "executed-changed") && !(failed && row.Id == "OperatorAccountBootstrap" && row.Outcome == "failed")) ||
                row.Predicates.Any(predicate => predicate == null || !PredicateIds.Contains(predicate.Id)) ||
                row.Membership.Any(member => member == null || !entities.Contains(member.Entity) || member.Before < 0 || member.After < 0) ||
                row.Changes.Any(change => change == null || !entities.Contains(change.Entity) || !Hash(change.RowIdSha256) ||
                    change.LogicalId != null && (!SeedContractGraph.IdentityFields.ContainsKey(change.Entity) ||
                        !Regex.IsMatch(change.LogicalId, "^coinline\\.v1/" + change.Entity + "/[a-f0-9]{24}$")) ||
                    change.Kind is not ("added" or "removed" or "changed") ||
                    change.Before != null && !Hash(change.Before) || change.After != null && !Hash(change.After))))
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

    private static bool ValidBootstrapFailure(SeedExecutionReceipt receipt)
    {
        var failure = receipt.BootstrapFailure;
        var effects = receipt.CredentialEffects;
        if (failure == null || effects == null ||
            failure.Stage is not ("account-read" or "credential-validation" or "account-write" or "credential-delivery" or "cancelled") ||
            receipt.Observations == null || receipt.Observations.Length != 1 || receipt.Observations[0] == null)
            return false;
        var observation = receipt.Observations[0];
        return observation.Id == "OperatorAccountBootstrap" && observation.Outcome == "failed" && observation.Changes != null &&
            failure.PersistedAccountChanges == (observation.Changes.Length != 0 || effects.ChangedCredentials != 0 ||
                effects.InvalidatedSessionGenerations != 0 || effects.DisabledAccounts != 0);
    }
}
