using System.Text.Json;
using HostPlatform.Domain;
using Microsoft.EntityFrameworkCore;

namespace HostPlatform.Infrastructure.Persistence;

public static class SeedContractService
{
    public const string ContractId = "coinline-backend-v1";
    public static readonly SeedProducer[] Producers =
    [
        new("OperatorAccountBootstrap", "Development with demo; retired credential; explicit bootstrap; existing administrator"),
        new("DlogMessageTypes", "Empty registry only"), new("CraftCommandTypes", "Missing code only"),
        new("CloseDemoSession", "Legacy active seed session only"),
        new("MaintenanceExampleCatalogue", "Demo enabled; missing description only"),
        new("FleetAndHistory", "Demo enabled; customer database empty"),
        new("RatingRepair", "Demo off or existing customer; missing version/rules/destination/classes"),
        new("CardCatalogueAndBalances", "Missing products/types; orphan balance repair; first lab account only"),
        new("LabInstallSetAndAssignment", "Demo enabled; known sample terminal; missing set or assignment"),
        new("DemoConfigurationSeed", "Demo enabled and optional verified bundle; initial/expanded/superseded/editor collision branches"),
        new("CompleteStarterSeed", "Explicit complete recipe only; requires all expanded defaults/references, frozen card pack and separate native templates")
    ];

    public static async Task<(AuditEvent Marker, SeedOwnership State)?> FindAsync(HostPlatformDbContext db, CancellationToken ct)
    {
        var marker = await db.AuditEvents.SingleOrDefaultAsync(row => row.Category == "seed-contract" && row.Resource == ContractId, ct);
        if (marker == null) return null;
        var state = JsonSerializer.Deserialize<SeedOwnership>(marker.DetailJson, SeedContractJson.Options)!;
        if (state.SchemaVersion != 1 || state.ContractId != ContractId || state.Bank != SeedBankContract.Alpha1 || state.GraphIdentityVersion is not (1 or 2))
            throw new InvalidOperationException("Unsupported installed seed ownership.");
        if (state.StarterProvenance != null) CompleteStarterSeed.ValidateProvenance(state.StarterProvenance);
        return (marker, state);
    }

    public static async Task<SeedOwnership> ApplyAsync(HostPlatformDbContext db, SeedContractManifest manifest,
        string packageRoot, Func<CancellationToken, Task> provisionLogin, CancellationToken ct = default)
    {
        manifest.Validate();
        var evidence = new SeedExecutionEvidence(manifest.GraphIdentityVersion);
        var starters = manifest.StarterRecipe == null ? null : CompleteStarterSeed.Read(Path.GetFullPath(packageRoot));
        var provenance = starters?.Provenance ?? manifest.StarterProvenance;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(764622613901)", ct);
        var installed = await FindAsync(db, ct);
        if (installed != null)
        {
            var state = installed.Value.State;
            if (manifest.InteractiveUsername != state.InteractiveUsername || manifest.EnableDemoData != state.EnableDemoData ||
                manifest.GraphIdentityVersion != state.GraphIdentityVersion)
                throw new InvalidOperationException("Installed seed options differ; no data was overwritten.");
            if (SeedContractJson.Hash(provenance) != SeedContractJson.Hash(state.StarterProvenance))
                throw new InvalidOperationException("Installed starter recipe or inputs differ; no data was overwritten.");
            if (manifest.Records.Count > 0)
            {
                var expected = manifest.Records.Select(record =>
                {
                    var copy = JsonSerializer.Deserialize<SeedEntityRecord>(SeedContractJson.Serialize(record), SeedContractJson.Options)!;
                    foreach (var (name, binary) in copy.Binaries)
                        copy.Values[name] = JsonSerializer.SerializeToElement(SeedContractFiles.ReadBinary(packageRoot, binary));
                    return (record.LogicalId, Fingerprint: SeedContractGraph.Fingerprint(copy));
                }).ToDictionary(row => row.LogicalId);
                if (expected.Count != state.Rows.Count || state.Rows.Any(row =>
                    !expected.TryGetValue(row.LogicalId, out var source) || source.Fingerprint != row.Fingerprint))
                    throw new InvalidOperationException("Applied package differs from the installed seed graph.");
            }
            // Report any drift before existing repair code could touch it.
            var before = await ReportAsync(db, ct);
            if (before.Drift.Length != 0) throw new InvalidOperationException("Owned seed data has drift; inspect the seed report before applying again.");
            await SeedData.EnsureSeedAsync(db, state.EnableDemoData, ct, evidence);
            SeedExecutionEvidence.Persist(db, evidence.Receipt("console-repeat"));
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return state;
        }
        var current = await SeedContractGraph.ReadAllAsync(db, ct);
        if (current.Count != 0) throw new InvalidOperationException("First seed apply requires an empty independent database.");
        if (manifest.Records.Count == 0)
        {
            evidence.Require("InteractiveProvisioner");
            await evidence.RunAsync(db, "InteractiveProvisioner", () => provisionLogin(ct), ct);
            await SeedData.EnsureSeedAsync(db, manifest.EnableDemoData, ct, evidence);
            if (manifest.EnableDemoData && manifest.DemoBundleDirectory != null)
            {
                evidence.Require("DemoConfigurationSeed");
                await evidence.RunAsync(db, "DemoConfigurationSeed", () => DemoConfigurationSeed.EnsureAsync(db,
                    Path.Combine(packageRoot, manifest.DemoBundleDirectory), ct), ct);
            }
            if (starters != null)
            {
                evidence.Require("CompleteStarterSeed");
                await evidence.RunAsync(db, "CompleteStarterSeed", () => CompleteStarterSeed.ApplyAsync(db, starters, ct), ct);
            }
        }
        else
        {
            evidence.Require("GraphImport", "InteractiveProvisioner");
            await evidence.RunAsync(db, "GraphImport", () => SeedContractGraph.ImportAsync(db, manifest, packageRoot, ct), ct);
            var users = await db.OperatorAccounts.ToArrayAsync(ct);
            if (users.Length != 1 || users[0].Username != manifest.InteractiveUsername)
                throw new InvalidOperationException("Exported seed must contain only its declared interactive operator.");
            await evidence.RunAsync(db, "InteractiveProvisioner", () => provisionLogin(ct), ct);
            foreach (var receipt in manifest.ExecutionReceipts) SeedExecutionEvidence.Persist(db, receipt);
        }
        var capture = SeedContractGraph.Capture(await SeedContractGraph.ReadAllAsync(db, ct), manifest.GraphIdentityVersion);
        if (manifest.Records.Count > 0 && !capture.Select(pair => pair.Record.LogicalId).ToHashSet()
                .SetEquals(manifest.Records.Select(row => row.LogicalId)))
            throw new InvalidOperationException("The imported graph does not match its declared identity version.");
        var ownership = new SeedOwnership
        {
            ContractId = ContractId, EnableDemoData = manifest.EnableDemoData, InteractiveUsername = manifest.InteractiveUsername,
            StarterProvenance = provenance,
            GraphIdentityVersion = manifest.GraphIdentityVersion,
            Rows = capture.Select(pair => new SeedOwnedRow(pair.Row.Name, pair.Record.LogicalId, pair.Row.RuntimeId,
                SeedContractGraph.Fingerprint(pair.Record))).ToList()
        };
        db.AuditEvents.Add(new AuditEvent { Category = "seed-contract", Action = "apply", Resource = ContractId,
            DetailJson = SeedContractJson.Serialize(ownership) });
        SeedExecutionEvidence.Persist(db, evidence.Receipt(manifest.Records.Count == 0 ? "console-apply" : "console-import"));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ownership;
    }

    private static List<SeedContractGraph.Row> Owned(List<SeedContractGraph.Row> rows, SeedOwnership state) =>
        rows.Where(row => state.Rows.Any(owned => owned.Entity == row.Name && owned.RuntimeId == row.RuntimeId)).ToList();

    public static async Task<SeedContractReport> ReportAsync(HostPlatformDbContext db, CancellationToken ct = default)
    {
        var installation = await FindAsync(db, ct) ?? throw new InvalidOperationException("No seed ownership is installed.");
        var state = installation.State;
        var all = await SeedContractGraph.ReadAllAsync(db, ct);
        var ownedRows = Owned(all, state);
        var drift = new List<SeedDrift>();
        if (state.StarterProvenance != null && SeedContractJson.Hash(state.StarterProvenance.Catalogues) != SeedContractJson.Hash(CompleteStarterSeed.Catalogues()))
            drift.Add(new("coinline.v1/catalogues", "runtime-catalogue-drift"));
        List<(SeedContractGraph.Row Row, SeedEntityRecord Record)> captured;
        try { captured = SeedContractGraph.Capture(ownedRows, state.GraphIdentityVersion); }
        catch (InvalidOperationException)
        {
            captured = [];
            drift.Add(new("coinline.v1/graph", "reference-or-identity-drift"));
        }
        foreach (var expected in state.Rows)
        {
            var row = ownedRows.SingleOrDefault(row => row.Name == expected.Entity && row.RuntimeId == expected.RuntimeId);
            if (row == null) { drift.Add(new(expected.LogicalId, "missing")); continue; }
            var record = captured.FirstOrDefault(pair => pair.Row.RuntimeId == row.RuntimeId && pair.Row.Name == row.Name).Record;
            if (record != null && (record.LogicalId != expected.LogicalId || SeedContractGraph.Fingerprint(record) != expected.Fingerprint))
                drift.Add(new(expected.LogicalId, "changed"));
        }
        var payloads = ownedRows.Where(row => row.Entity is TablePayload).Select(row =>
        {
            var bytes = ((TablePayload)row.Entity).RawContent;
            var expected = state.Rows.Single(owned => owned.Entity == row.Name && owned.RuntimeId == row.RuntimeId);
            return new SeedPayloadReport(expected.LogicalId, bytes.Length, SeedContractFiles.Digest(bytes));
        }).OrderBy(row => row.LogicalId).ToArray();
        var unowned = new SortedDictionary<string, int>(all.Where(row => !SeedContractGraph.IsOwnership(row) &&
            !state.Rows.Any(owned => owned.Entity == row.Name && owned.RuntimeId == row.RuntimeId))
            .GroupBy(row => row.Name).ToDictionary(group => group.Key, group => group.Count()), StringComparer.Ordinal);
        var receipts = all.Where(row => row.Entity is AuditEvent { Category: SeedExecutionEvidence.Category, Resource: ContractId })
            .Select(row => JsonSerializer.Deserialize<SeedExecutionReceipt>(((AuditEvent)row.Entity).DetailJson, SeedContractJson.Options)!)
            .OrderBy(row => row.RunId).ToArray();
        foreach (var receipt in receipts) SeedExecutionEvidence.Validate(receipt);
        return new(1, ContractId, state.Bank, "Declared bank contract preserved; qualification is bound to the selected release profile",
            Producers, state.Rows.Select(row => new SeedMapping(row.LogicalId, row.Entity, row.RuntimeId)).ToArray(),
            payloads, drift.ToArray(), unowned, state.StarterProvenance)
            { GraphIdentityVersion = state.GraphIdentityVersion, ExecutionReceipts = receipts };
    }

    public static async Task ExportAsync(HostPlatformDbContext db, string directory, CancellationToken ct = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        var installed = await FindAsync(db, ct) ?? throw new InvalidOperationException("No seed ownership is installed.");
        var report = await ReportAsync(db, ct);
        if (report.Drift.Length != 0) throw new InvalidOperationException("Seed export has drift; no package was produced.");
        var records = SeedContractGraph.Capture(Owned(await SeedContractGraph.ReadAllAsync(db, ct), installed.State), installed.State.GraphIdentityVersion)
            .Select(pair => pair.Record).ToList();
        var manifest = new SeedContractManifest { EnableDemoData = installed.State.EnableDemoData,
            InteractiveUsername = installed.State.InteractiveUsername, Records = records,
            ExecutionReceipts = report.ExecutionReceipts.ToList(), ExecutionReceiptsSha256 = SeedContractJson.Hash(report.ExecutionReceipts),
            StarterProvenance = installed.State.StarterProvenance, GraphIdentityVersion = installed.State.GraphIdentityVersion };
        if (File.Exists(Path.Combine(directory, "manifest.json")))
        {
            var existing = SeedContractFiles.ReadManifest(directory);
            foreach (var record in existing.Records)
            {
                foreach (var (name, binary) in record.Binaries)
                    record.Values[name] = JsonSerializer.SerializeToElement(SeedContractFiles.ReadBinary(directory, binary));
                record.Binaries.Clear();
            }
            if (existing.Bank != manifest.Bank || existing.InteractiveUsername != manifest.InteractiveUsername ||
                existing.EnableDemoData != manifest.EnableDemoData ||
                existing.GraphIdentityVersion != manifest.GraphIdentityVersion ||
                SeedContractJson.Hash(existing.StarterProvenance) != SeedContractJson.Hash(manifest.StarterProvenance) ||
                SeedContractJson.Hash(existing.Records) != SeedContractJson.Hash(manifest.Records))
                throw new InvalidOperationException("Export destination contains a different package; existing files were preserved.");
            await transaction.CommitAsync(ct);
            return;
        }
        SeedContractFiles.Export(directory, manifest);
        await transaction.CommitAsync(ct);
    }
}
