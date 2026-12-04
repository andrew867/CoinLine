using System.Text.Json;
using HostPlatform.Domain;
using HostPlatform.Infrastructure.Persistence;
using HostPlatform.Infrastructure.Tables;
using Microsoft.EntityFrameworkCore;

namespace HostPlatform.Tests.Integration;

[Collection("PostgreSQL integration")]
public sealed class CompleteDemoBundleTests
{
    [SuppliedBundlePostgresFact]
    public async Task Complete_delivered_bundle_preserves_all_inputs_lifecycles_and_repeat_export_reimport()
    {
        var input = Environment.GetEnvironmentVariable("COINLINE_TEST_BUNDLE_SEED_INPUT")!;
        var bundle = Path.Combine(input,"demo-bundle");
        var expected = DemoConfigurationSeed.ReadBundle(bundle);
        Assert.Equal(20, expected.Length);
        Assert.Equal(3, expected.Count(row => row.IsDefault));
        await using var first = await SeedContractTests.Harness.CreateAsync();
        await using var second = await SeedContractTests.Harness.CreateAsync();
        var manifest = SeedContractFiles.ReadManifest(input);
        await first.Apply(manifest,input);
        var report = await SeedContractService.ReportAsync(first.Db);
        Assert.Empty(report.Drift); Assert.Empty(report.UnownedRows);
        var sets = await first.Db.TableSets.Include(row=>row.Versions).ThenInclude(row=>row.TableDefinition)
            .Include(row=>row.Versions).ThenInclude(row=>row.TablePayload).ToArrayAsync();
        foreach(var starter in expected)
        {
            var actual = Assert.Single(sets,row=>row.Name==starter.Name);
            Assert.Equal(TableSetStatus.Draft,actual.Status);
            Assert.Equal(starter.IsDefault,actual.IsDefault);
            Assert.Equal(starter.Records.Count,actual.Versions.Count);
            foreach(var (number,bytes) in starter.Records)
                Assert.Equal(bytes,TableDistributionService.GetEffectivePayload(Assert.Single(actual.Versions,row=>row.TableDefinition!.TableNumber==number)));
        }
        using var source = JsonDocument.Parse(File.ReadAllText(Path.Combine(bundle,"manifest.json")));
        var entries = source.RootElement.GetProperty("entries").EnumerateArray().ToArray();
        Assert.Equal(70,entries.Length);
        var stored = report.Payloads.Select(row=>row.Sha256).ToHashSet();
        Assert.All(entries,entry=>Assert.Contains(entry.GetProperty("sha256").GetString()!,stored));
        Assert.Empty(await first.Db.ScheduledTableDownloads.ToArrayAsync());
        Assert.Empty(await first.Db.DownloadBatches.ToArrayAsync());
        var assignment = await first.Db.TerminalTableAssignments.Select(row=>row.TableSetId).SingleAsync();
        Assert.DoesNotContain(sets.Where(row=>expected.Any(starter=>starter.Name==row.Name)),row=>row.Id==assignment);
        await first.Apply(manifest,input);
        Assert.Equal(report.Mappings,(await SeedContractService.ReportAsync(first.Db)).Mappings);
        var export = Path.Combine(first.Directory,"delivered-export");
        await SeedContractService.ExportAsync(first.Db,export);
        await SeedContractService.ExportAsync(first.Db,export);
        var package = SeedContractFiles.ReadManifest(export);
        await second.Apply(package,export);
        var restored = await SeedContractService.ReportAsync(second.Db);
        Assert.Empty(restored.Drift);
        Assert.Equal(report.Payloads,restored.Payloads);
        Assert.Equal(report.Mappings.Select(row=>row.LogicalId),restored.Mappings.Select(row=>row.LogicalId));
        await second.Apply(package,export);
    }
}

internal sealed class SuppliedBundlePostgresFact : FactAttribute
{
    public SuppliedBundlePostgresFact()
    {
        if(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(PostgresIntegrationFact.ConnectionVariable)) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("COINLINE_TEST_BUNDLE_SEED_INPUT")))
            Skip = "Supply an isolated PostgreSQL database and the complete bundled seed input.";
    }
}
