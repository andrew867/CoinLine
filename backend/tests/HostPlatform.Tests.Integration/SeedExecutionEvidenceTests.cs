using System.Text.Json;
using HostPlatform.Domain;
using HostPlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HostPlatform.Tests.Integration;

[Collection("PostgreSQL integration")]
public sealed class SeedExecutionEvidenceTests
{
    [Fact]
    public void Version_two_receipts_keep_their_shape_and_startup_effects_require_version_three()
    {
        var console = new SeedExecutionReceipt(2, Guid.NewGuid(), "console-apply", null, new string('a', 64),
            "partial-producer-observations", [], []);
        SeedExecutionEvidence.Validate(console);
        var original = SeedContractJson.Serialize(console);
        Assert.DoesNotContain("credentialEffects", original);
        Assert.DoesNotContain("bootstrapFailure", original);
        Assert.Equal(original, SeedContractJson.Serialize(JsonSerializer.Deserialize<SeedExecutionReceipt>(original, SeedContractJson.Options)!));
        var startup = console with
        {
            SchemaVersion = 3, EntryPoint = "api-startup",
            Observations = [new("OperatorAccountBootstrap", "executed-unchanged", [], [])],
            CredentialEffects = new(0, 0, 0, 0, true)
        };
        SeedExecutionEvidence.Validate(startup);
        Assert.Throws<InvalidOperationException>(() => SeedExecutionEvidence.Validate(console with { CredentialEffects = startup.CredentialEffects }));
        Assert.Throws<InvalidOperationException>(() => SeedExecutionEvidence.Validate(startup with { CredentialEffects = null }));
        Assert.Throws<InvalidOperationException>(() => SeedExecutionEvidence.Validate(startup with { CredentialEffects = new(1, 0, 0, 0, true) }));
        Assert.Throws<InvalidOperationException>(() => SeedExecutionEvidence.Validate(startup with { CredentialEffects = new(0, 0, 0, 0, false) }));
        Assert.Throws<InvalidOperationException>(() => SeedExecutionEvidence.Validate(startup with { Observations = [] }));
        Assert.Throws<InvalidOperationException>(() => SeedExecutionEvidence.Validate(startup with { UnobservedProducers = ["OperatorAccountBootstrap"] }));
    }

    [PostgresIntegrationFact]
    public async Task Fresh_and_repeat_observe_real_predicates_and_keep_business_graph_unchanged()
    {
        await using var test = await SeedContractTests.Harness.CreateAsync();
        await test.Apply(new());
        var first = await SeedContractService.ReportAsync(test.Db);
        var initial = Assert.Single(first.ExecutionReceipts);
        Assert.Equal("console-apply", initial.EntryPoint);
        Assert.Equal("partial-producer-observations", initial.CoverageStatus);
        Assert.Matches("^[a-f0-9]{64}$", initial.SourceInventorySha256);
        Assert.Contains("OperatorAccountBootstrap", initial.UnobservedProducers);
        var catalogue = Assert.Single(initial.Observations, row => row.Id == "DlogMessageTypes");
        Assert.False(Assert.Single(catalogue.Predicates).Value);
        Assert.NotEmpty(catalogue.Changes);
        Assert.All(catalogue.Changes, row => Assert.Equal(nameof(DlogMessageType), row.Entity));
        Assert.Contains(initial.Observations, row => row.Id == "FleetAndHistory" &&
            row.Changes.Any(change => change.Entity == nameof(Customer) && change.Kind == "added"));
        Assert.Empty(first.Drift); Assert.Empty(first.UnownedRows);
        await test.Apply(new());
        var repeated = await SeedContractService.ReportAsync(test.Db);
        Assert.Equal(first.Mappings, repeated.Mappings);
        Assert.Equal(first.Payloads, repeated.Payloads);
        Assert.Equal(2, repeated.ExecutionReceipts.Length);
        Assert.Contains(repeated.ExecutionReceipts, row => SeedContractJson.Serialize(row) == SeedContractJson.Serialize(initial));
        var second = Assert.Single(repeated.ExecutionReceipts, row => row.EntryPoint == "console-repeat");
        Assert.NotEqual(initial.RunId, second.RunId);
        Assert.True(Assert.Single(Assert.Single(second.Observations, row => row.Id == "DlogMessageTypes").Predicates).Value);
        Assert.All(second.Observations, row => Assert.Empty(row.Changes));
        Assert.Empty(repeated.Drift); Assert.Empty(repeated.UnownedRows);
    }

    [PostgresIntegrationFact]
    public async Task Status_only_repair_and_missing_balance_are_observed_without_clobbering_cleared_descriptions()
    {
        await using var test = await SeedContractTests.Harness.CreateAsync();
        await SeedData.EnsureSeedAsync(test.Db);
        var session = await test.Db.NccSessions.SingleAsync();
        session.Status = NccSessionStatus.Active; session.EndedAtUtc = null;
        var cleared = await test.Db.FieldEventCodeSettings.FirstAsync();
        cleared.Description = "";
        var account = await test.Db.CardAccounts.SingleAsync();
        account.CredentialTokenRef = "private-provider-reference-for-sanitization-check";
        var balance = await test.Db.CardBalances.SingleAsync();
        test.Db.CardBalances.Remove(balance);
        await test.Db.SaveChangesAsync();
        var originalSessions = await test.Db.NccSessions.CountAsync();
        var evidence = new SeedExecutionEvidence();
        await SeedData.EnsureSeedAsync(test.Db, true, default, evidence);
        var receipt = evidence.Receipt("console-apply");
        var repair = Assert.Single(receipt.Observations, row => row.Id == "CloseDemoSession");
        Assert.False(Assert.Single(repair.Predicates).Value);
        var statusChange = Assert.Single(repair.Changes);
        Assert.Equal("changed", statusChange.Kind); Assert.Equal(nameof(NccSession), statusChange.Entity);
        Assert.NotEqual(statusChange.Before, statusChange.After);
        Assert.Equal(originalSessions, await test.Db.NccSessions.CountAsync());
        Assert.Equal(NccSessionStatus.Closed, (await test.Db.NccSessions.SingleAsync()).Status);
        var cards = Assert.Single(receipt.Observations, row => row.Id == "CardCatalogueAndBalances");
        Assert.Contains(cards.Predicates, row => row.Id == "orphan-balances" && row.Value);
        Assert.Contains(cards.Changes, row => row.Entity == nameof(CardBalance) && row.Kind == "added");
        Assert.Equal(account.Balance, (await test.Db.CardBalances.SingleAsync()).Amount);
        Assert.Equal("", (await test.Db.FieldEventCodeSettings.SingleAsync(row => row.Id == cleared.Id)).Description);
        Assert.DoesNotContain("private-provider-reference-for-sanitization-check", SeedContractJson.Serialize(receipt));
        Assert.DoesNotContain("PasswordHash", SeedContractJson.Serialize(receipt));
    }

    [PostgresIntegrationFact]
    public async Task Demo_disabled_records_actual_false_predicate_and_absent_prerequisite()
    {
        await using var test = await SeedContractTests.Harness.CreateAsync();
        await test.Apply(new() { EnableDemoData = false });
        var receipt = Assert.Single((await SeedContractService.ReportAsync(test.Db)).ExecutionReceipts);
        Assert.False(Assert.Single(Assert.Single(receipt.Observations, row => row.Id == "MaintenanceExampleCatalogue").Predicates).Value);
        Assert.True(Assert.Single(Assert.Single(receipt.Observations, row => row.Id == "RatingRepair").Predicates).Value);
        Assert.Contains(Assert.Single(receipt.Observations, row => row.Id == "CardCatalogueAndBalances").Predicates,
            row => row.Id == "issuance-prerequisite-absent" && row.Value);
        Assert.DoesNotContain(receipt.Observations, row => row.Id == "FleetAndHistory");
        Assert.Contains("FleetAndHistory", receipt.UnobservedProducers);
        Assert.False(await test.Db.Customers.AnyAsync());
    }

    [PostgresIntegrationFact]
    public async Task Export_preserves_prior_receipts_and_import_adds_its_own_observation_without_business_drift()
    {
        await using var first = await SeedContractTests.Harness.CreateAsync();
        await using var second = await SeedContractTests.Harness.CreateAsync();
        await first.Apply(new());
        await first.Apply(new());
        var original = await SeedContractService.ReportAsync(first.Db);
        var export = Path.Combine(first.Directory, "execution-export");
        await SeedContractService.ExportAsync(first.Db, export);
        var manifest = SeedContractFiles.ReadManifest(export);
        Assert.Equal(2, manifest.ExecutionReceipts.Count);
        await second.Apply(manifest, export);
        var imported = await SeedContractService.ReportAsync(second.Db);
        Assert.Equal(original.Mappings.Select(row => row.LogicalId), imported.Mappings.Select(row => row.LogicalId));
        Assert.Equal(original.Payloads, imported.Payloads);
        Assert.Empty(imported.Drift); Assert.Empty(imported.UnownedRows);
        Assert.Equal(3, imported.ExecutionReceipts.Length);
        foreach (var receipt in original.ExecutionReceipts)
            Assert.Contains(imported.ExecutionReceipts, row => SeedContractJson.Serialize(row) == SeedContractJson.Serialize(receipt));
        Assert.Contains(imported.ExecutionReceipts, row => row.EntryPoint == "console-import" &&
            row.Observations.Any(producer => producer.Id == "GraphImport"));
        var altered = manifest.ExecutionReceipts[0] with { EntryPoint = "private-unreviewed-value" };
        manifest.ExecutionReceipts[0] = altered;
        Assert.Throws<InvalidOperationException>(manifest.Validate);
        manifest.ExecutionReceiptsSha256 = SeedContractJson.Hash(manifest.ExecutionReceipts);
        Assert.Throws<InvalidOperationException>(manifest.Validate);
    }

    [Fact]
    public void Predicate_observation_without_a_producer_scope_is_refused()
    {
        var evidence = new SeedExecutionEvidence();
        Assert.Throws<InvalidOperationException>(() => evidence.Decision("demo-enabled", true));
    }

    [PostgresIntegrationFact]
    public async Task Repeat_preserves_unowned_runtime_rows_and_ambiguous_unowned_seed_identities()
    {
        await using var test = await SeedContractTests.Harness.CreateAsync();
        await test.Apply(new());
        var baseline = await SeedContractService.ReportAsync(test.Db);
        var call = new CallRecord { TerminalId = await test.Db.Terminals.Select(row => row.Id).SingleAsync(),
            DialedDigits = "private-runtime-digits", StartedAtUtc = DateTime.UtcNow };
        test.Db.CallRecords.Add(call);
        foreach (var value in new[] { "private-runtime-detail-one", "private-runtime-detail-two" })
            test.Db.AuditEvents.Add(new() { Category = "runtime-proof", Action = "same-identity", Resource = "runtime",
                CorrelationId = "runtime", DetailJson = value });
        await test.Db.SaveChangesAsync();
        var auditIds = await test.Db.AuditEvents.Where(row => row.Category == "runtime-proof").OrderBy(row => row.Id)
            .Select(row => new { row.Id, row.DetailJson }).ToArrayAsync();
        await test.Apply(new());
        var report = await SeedContractService.ReportAsync(test.Db);
        Assert.Empty(report.Drift);
        Assert.Equal(baseline.Mappings, report.Mappings); Assert.Equal(baseline.Payloads, report.Payloads);
        Assert.Equal(1, report.UnownedRows[nameof(CallRecord)]); Assert.Equal(2, report.UnownedRows[nameof(AuditEvent)]);
        Assert.Equal(call.Id, (await test.Db.CallRecords.SingleAsync()).Id);
        Assert.Equal("private-runtime-digits", (await test.Db.CallRecords.SingleAsync()).DialedDigits);
        Assert.Equal(auditIds, await test.Db.AuditEvents.Where(row => row.Category == "runtime-proof").OrderBy(row => row.Id)
            .Select(row => new { row.Id, row.DetailJson }).ToArrayAsync());
        Assert.All(Assert.Single(report.ExecutionReceipts, row => row.EntryPoint == "console-repeat").Observations,
            row =>
            {
                Assert.Empty(row.Changes);
                Assert.Contains(row.Membership, member => member.Entity == nameof(CallRecord) && member.Before == 1 && member.After == 1);
            });
        foreach (var value in new[] { "private-runtime-digits", "private-runtime-detail-one", "private-runtime-detail-two" })
            Assert.DoesNotContain(value, SeedContractJson.Serialize(report));
    }
}
