using System.Text.Json;
using System.Data.Common;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using HostPlatform.Api.Security;
using HostPlatform.Domain;
using HostPlatform.Infrastructure;
using HostPlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Npgsql;
using HostPlatform.Infrastructure.Tables;
using HostPlatform.Protocols.Tables;

namespace HostPlatform.Tests.Integration;

[Collection("PostgreSQL integration")]
public sealed class SeedContractTests
{
    [Fact]
    public async Task Export_payload_files_are_complete_and_preserve_existing_files_on_failure()
    {
        var root = Path.Combine(Path.GetTempPath(), "coinline-seed-publication", Guid.NewGuid().ToString("N"));
        var bytes = new byte[8 * 1024 * 1024];
        Random.Shared.NextBytes(bytes);
        var hash = SeedContractFiles.Digest(bytes);
        SeedContractManifest Package() => new()
        {
            Records = [new SeedEntityRecord { Entity = nameof(TablePayload), LogicalId = "publication/payload",
                Values = new() { [nameof(TablePayload.RawContent)] = JsonSerializer.SerializeToElement(bytes) } }]
        };
        var payloads = Path.Combine(root, "payloads");
        Directory.CreateDirectory(payloads);
        var path = Path.Combine(payloads, hash + ".bin");
        var exporting = Task.Run(() => SeedContractFiles.Export(root, Package()));
        byte[]? visible = null;
        while (!exporting.IsCompleted && visible == null)
        {
            if (File.Exists(path)) visible = File.ReadAllBytes(path);
            else await Task.Yield();
        }
        await exporting;
        visible ??= File.ReadAllBytes(path);
        Assert.Equal(bytes, visible);
        Assert.Empty(Directory.GetFiles(payloads, "*.pending"));
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
        var reused = Path.Combine(root, "reuse");
        Directory.CreateDirectory(Path.Combine(reused, "payloads"));
        var existing = Path.Combine(reused, "payloads", hash + ".bin");
        File.WriteAllBytes(existing, bytes);
        var written = File.GetLastWriteTimeUtc(existing);
        SeedContractFiles.Export(reused, Package());
        Assert.Equal(written, File.GetLastWriteTimeUtc(existing));
        Assert.Equal(bytes, File.ReadAllBytes(existing));
        var refused = Path.Combine(root, "refused");
        var obstruction = Path.Combine(refused, "payloads", hash + ".bin");
        Directory.CreateDirectory(obstruction);
        Assert.ThrowsAny<IOException>(() => SeedContractFiles.Export(refused, Package()));
        Assert.True(Directory.Exists(obstruction));
        Assert.False(File.Exists(Path.Combine(refused, "manifest.json")));
        Assert.Empty(Directory.GetFiles(Path.Combine(refused, "payloads"), "*.pending"));
    }

    [LinuxFileLimitFact]
    public async Task Export_file_size_failure_cannot_leave_a_partial_digest_named_payload()
    {
        const string childVariable = "COINLINE_SEED_FILE_LIMIT_CHILD";
        var childRoot = Environment.GetEnvironmentVariable(childVariable);
        if (childRoot != null)
        {
            var package = new SeedContractManifest
            {
                Records = [new SeedEntityRecord { Entity = nameof(TablePayload), LogicalId = "file-limit/payload",
                    Values = new() { [nameof(TablePayload.RawContent)] = JsonSerializer.SerializeToElement(new byte[8 * 1024 * 1024]) } }]
            };
            File.WriteAllText(Path.Combine(childRoot, "export-entered"), "entered");
            var noCore = new FileLimit { Current = 0, Maximum = 0 };
            var limit = new FileLimit { Current = 65536, Maximum = 65536 };
            Assert.Equal(0, SetResourceLimit(4, in noCore)); // Linux RLIMIT_CORE
            Assert.Equal(0, SetResourceLimit(1, in limit)); // Linux RLIMIT_FSIZE, bytes
            try { SeedContractFiles.Export(childRoot, package); }
            catch (IOException error)
            {
                File.WriteAllText(Path.Combine(childRoot, "write-error.json"), JsonSerializer.Serialize(new { error.Message, error.HResult }));
                throw;
            }
            return;
        }
        var root = Path.Combine(Path.GetTempPath(), "coinline-seed-file-limit", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add("vstest");
        start.ArgumentList.Add(typeof(SeedContractTests).Assembly.Location);
        start.ArgumentList.Add("--TestCaseFilter:FullyQualifiedName=HostPlatform.Tests.Integration.SeedContractTests.Export_file_size_failure_cannot_leave_a_partial_digest_named_payload");
        start.Environment[childVariable] = root;
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch { process.Kill(entireProcessTree: true); throw; }
        var childOutput = await output + await errors;
        File.WriteAllText(Path.Combine(root, "child-output.log"), childOutput);
        Assert.True(File.Exists(Path.Combine(root, "export-entered")), "The child must enter the actual export before the fault. " + childOutput);
        Assert.NotEqual(0, process.ExitCode);
        var payloadDirectory = Path.Combine(root, "payloads");
        var incomplete = Directory.Exists(payloadDirectory) ? Directory.GetFiles(payloadDirectory, "*.pending") : [];
        var extent = incomplete.Select(path => new FileInfo(path).Length).ToArray();
        var errorPath = Path.Combine(root, "write-error.json");
        var errorText = File.Exists(errorPath) ? File.ReadAllText(errorPath) : "";
        Assert.True(extent.Contains(65536L) || errorText.Contains("File too large", StringComparison.OrdinalIgnoreCase),
            "Require an actual payload write at the OS limit or an explicit file-too-large error. " + childOutput + errorText);
        var finalName = SeedContractFiles.Digest(new byte[8 * 1024 * 1024]) + ".bin";
        Assert.False(File.Exists(Path.Combine(root, "payloads", finalName)));
        Assert.False(File.Exists(Path.Combine(root, "manifest.json")));
        Console.WriteLine($"Actual export file-size failure: child exit {process.ExitCode}, pending lengths [{string.Join(',', extent)}], error {errorText}; no final payload or manifest published.");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileLimit { public ulong Current; public ulong Maximum; }
    [DllImport("libc", EntryPoint = "setrlimit", SetLastError = true)]
    private static extern int SetResourceLimit(int resource, in FileLimit limit);

    [PostgresIntegrationFact]
    public async Task Export_refuses_existing_truncated_or_corrupt_digest_named_payloads_without_overwriting_them()
    {
        await using var source = await Harness.CreateAsync();
        await source.Apply(new());
        var first = Path.Combine(source.Directory, "complete-export");
        await SeedContractService.ExportAsync(source.Db, first);
        var manifest = SeedContractFiles.ReadManifest(first);
        var binary = manifest.Records.SelectMany(row => row.Binaries.Values).First(row => row.Length > 1);
        var original = File.ReadAllBytes(Path.Combine(first, binary.File));
        foreach (var truncate in new[] { true, false })
        {
            var destination = Path.Combine(source.Directory, truncate ? "truncated-export" : "corrupt-export");
            Directory.CreateDirectory(Path.Combine(destination, "payloads"));
            var path = Path.Combine(destination, binary.File);
            var broken = truncate ? original[..(original.Length / 2)] : original.ToArray();
            if (!truncate) broken[0] ^= 1;
            File.WriteAllBytes(path, broken);
            var error = await Record.ExceptionAsync(() => SeedContractService.ExportAsync(source.Db, destination));
            Assert.True(error is InvalidOperationException,
                "Export must refuse an existing invalid digest-named payload. Actual: " + error);
            Assert.Contains(truncate ? "length mismatch" : "digest mismatch", error.Message);
            Assert.False(File.Exists(Path.Combine(destination, "manifest.json")));
            Assert.Equal(broken, File.ReadAllBytes(path));
        }
    }

    [PostgresIntegrationFact]
    public async Task Apply_command_refuses_foreign_migration_history_before_creating_or_changing_tables()
    {
        foreach (var conflictingTable in new[] { false, true })
        {
            await using var target = await Harness.CreateAsync(initializeModel: false);
            await target.Db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE "__EFMigrationsHistory" ("MigrationId" varchar(150) PRIMARY KEY, "ProductVersion" varchar(32) NOT NULL);
                INSERT INTO "__EFMigrationsHistory" VALUES ('20000101000000_ForeignHistory', '9.0.1');
                """);
            if (conflictingTable)
                await target.Db.Database.ExecuteSqlRawAsync("CREATE TABLE \"TableDefinitions\" (\"LegacyMarker\" integer NOT NULL); INSERT INTO \"TableDefinitions\" VALUES (73);");
            var tablesBefore = await Tables(target);
            var input = Path.Combine(target.Directory, "input");
            Directory.CreateDirectory(input);
            File.WriteAllText(Path.Combine(input, "manifest.json"), SeedContractJson.Serialize(new SeedContractManifest()));
            await using var app = CommandApp(target, input, Path.Combine(target.Directory, "receipts"));
            var error = await Record.ExceptionAsync(() => SeedContractCommand.RunAsync(app));
            Assert.True(error is InvalidOperationException,
                "Apply must use the baseline history refusal before migrating. Actual: " + error);
            var validation = Assert.IsType<InvalidOperationException>(error);
            Assert.Contains("legacy database migration history", validation.Message);
            Assert.Equal(tablesBefore, await Tables(target));
            var history = await target.Db.Database.GetAppliedMigrationsAsync();
            Assert.Equal(["20000101000000_ForeignHistory"], history);
            if (conflictingTable)
            {
                await using var command = target.Db.Database.GetDbConnection().CreateCommand();
                await target.Db.Database.OpenConnectionAsync();
                command.CommandText = "SELECT \"LegacyMarker\" FROM \"TableDefinitions\"";
                Assert.Equal(73, await command.ExecuteScalarAsync());
                await target.Db.Database.CloseConnectionAsync();
            }
        }
    }

    [PostgresIntegrationFact]
    public async Task Imported_noncanonical_utc_is_rejected_before_database_changes()
    {
        await using var source = await Harness.CreateAsync();
        await source.Apply(new());
        var export = Path.Combine(source.Directory, "utc-export");
        await SeedContractService.ExportAsync(source.Db, export);
        var manifest = SeedContractFiles.ReadManifest(export);
        var customer = manifest.Records.Single(row => row.Entity == nameof(Customer));
        var utc = customer.Values[nameof(Customer.CreatedAtUtc)].GetString()!;
        Assert.EndsWith("Z", utc);
        foreach (var invalid in new[] { utc[..^1] + "+00:00", utc[..^1], "not-a-timestamp", "2026-99-01T00:00:00Z" })
        {
        customer.Values[nameof(Customer.CreatedAtUtc)] = JsonSerializer.SerializeToElement(invalid);
        manifest.RecordsSha256 = SeedContractJson.Hash(manifest.Records);
        var path = Path.Combine(export, "manifest.json");
        var originalJson = SeedContractJson.Serialize(manifest);
        File.WriteAllText(path, originalJson);
        var reloaded = SeedContractFiles.ReadManifest(export);
        var originalDigest = reloaded.RecordsSha256;

        var commands = new ImportCommands();
        await using var target = await Harness.CreateAsync(commands: commands);
        commands.Clear();
        var error = await Record.ExceptionAsync(() => target.Apply(reloaded, export));
        Assert.True(error is InvalidOperationException,
            "Expected a clear canonical UTC input refusal before database writes. Actual: " + error);
        var validation = Assert.IsType<InvalidOperationException>(error);
        Assert.Contains("Customer.CreatedAtUtc", validation.Message);
        Assert.Contains("canonical UTC", validation.Message);
        Assert.Empty(commands.Mutations);
        Assert.Empty(await SeedContractGraph.ReadAllAsync(target.Db, CancellationToken.None));
        Assert.Null(await SeedContractService.FindAsync(target.Db, CancellationToken.None));
        Assert.Equal(originalDigest, reloaded.RecordsSha256);
        Assert.Equal(invalid, reloaded.Records.Single(row => row.Entity == nameof(Customer))
            .Values[nameof(Customer.CreatedAtUtc)].GetString());
        Assert.Equal(originalJson, File.ReadAllText(path));
        }

        // Audit timestamps do not participate in the logical fingerprint. Repeat still validates their input.
        customer.Values[nameof(Customer.CreatedAtUtc)] = JsonSerializer.SerializeToElement(utc);
        manifest.RecordsSha256 = SeedContractJson.Hash(manifest.Records);
        var repeatedCommands = new ImportCommands();
        await using var installed = await Harness.CreateAsync(commands: repeatedCommands);
        await installed.Apply(manifest, export);
        customer.Values[nameof(Customer.CreatedAtUtc)] = JsonSerializer.SerializeToElement(utc[..^1] + "+00:00");
        manifest.RecordsSha256 = SeedContractJson.Hash(manifest.Records);
        repeatedCommands.Clear();
        var repeatedError = await Assert.ThrowsAsync<InvalidOperationException>(() => installed.Apply(manifest, export));
        Assert.Contains("Customer.CreatedAtUtc", repeatedError.Message);
        Assert.Empty(repeatedCommands.Mutations);
        Assert.Empty((await SeedContractService.ReportAsync(installed.Db)).Drift);
    }

    [PostgresIntegrationFact]
    public async Task Seed_command_batches_are_bounded_in_one_transaction_and_a_late_failure_rolls_back_every_row()
    {
        await using var source = await Harness.CreateAsync();
        await source.Apply(new());
        var export = Path.Combine(source.Directory, "batch-export");
        await SeedContractService.ExportAsync(source.Db, export);
        var manifest = SeedContractFiles.ReadManifest(export);
        var template = await source.Db.Customers.SingleAsync();
        var customerType = source.Db.Model.FindEntityType(typeof(Customer))!;
        for (var index = 0; index < 205; index++)
        {
            var customer = new Customer { Code = "BATCH" + index, Name = "Synthetic batch row",
                CreatedAtUtc = template.CreatedAtUtc, UpdatedAtUtc = template.UpdatedAtUtc };
            // Use the exporter's real identity derivation so repeat checks the same valid large graph.
            manifest.Records.Add(SeedContractGraph.Capture([new(customerType, customer)]).Single().Record);
        }
        manifest.RecordsSha256 = SeedContractJson.Hash(manifest.Records);
        var commands = new ImportCommands();
        await using var target = await Harness.CreateAsync(commands: commands, seedCommand: "apply");
        Assert.Equal(100, target.Db.GetService<IDbContextOptions>().Extensions.OfType<RelationalOptionsExtension>().Single().MaxBatchSize);
        Assert.Null(source.Db.GetService<IDbContextOptions>().Extensions.OfType<RelationalOptionsExtension>().Single().MaxBatchSize);
        commands.Clear();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => SeedContractService.ApplyAsync(target.Db, manifest, export,
            _ => throw new InvalidOperationException("synthetic failure after imported rows were saved")));
        Assert.Contains("after imported rows were saved", error.Message);
        var inserts = commands.Mutations.Where(row => row.Inserts > 0).ToArray();
        Assert.NotEmpty(inserts);
        Assert.All(inserts, row => Assert.InRange(row.Inserts, 1, 100));
        Assert.Contains(inserts, row => row.Inserts == 100);
        Assert.Single(inserts.Select(row => row.Transaction).Distinct());
        Assert.All(inserts, row => Assert.NotNull(row.Transaction));
        Assert.True(inserts.Sum(row => row.Inserts) > 205);
        target.Db.ChangeTracker.Clear();
        Assert.Empty(await SeedContractGraph.ReadAllAsync(target.Db, CancellationToken.None));
        Assert.Null(await SeedContractService.FindAsync(target.Db, CancellationToken.None));
        commands.Clear();
        await target.Apply(manifest, export);
        Assert.Equal(206, await target.Db.Customers.CountAsync());
        Assert.Empty((await SeedContractService.ReportAsync(target.Db)).Drift);
        target.Db.ChangeTracker.Clear();
        await target.Apply(manifest, export);
        Assert.Empty((await SeedContractService.ReportAsync(target.Db)).Drift);
        Console.WriteLine($"Seed import: {inserts.Length} INSERT commands, largest {inserts.Max(row => row.Inserts)}, one transaction, late rollback empty, subsequent apply and repeat passed.");
    }

    [PostgresIntegrationFact]
    public async Task Competing_apply_commands_wait_for_the_import_lock_before_migrations_and_then_repeat_safely()
    {
        await using var target = await Harness.CreateAsync(initializeModel: false);
        var input = Path.Combine(target.Directory, "input");
        Directory.CreateDirectory(input);
        File.WriteAllText(Path.Combine(input, "manifest.json"), SeedContractJson.Serialize(new SeedContractManifest()));
        var applicationName = "seed-lock-" + Guid.NewGuid().ToString("N");
        await using var first = CommandApp(target, input, Path.Combine(target.Directory, "receipts"), applicationName);
        await using var second = CommandApp(target, input, Path.Combine(target.Directory, "receipts"), applicationName);
        await using var blocker = await target.Control.BeginTransactionAsync();
        await using (var command = new NpgsqlCommand("SELECT pg_advisory_xact_lock(764622613901)", target.Control, blocker))
            await command.ExecuteNonQueryAsync();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var firstApply = SeedContractCommand.RunAsync(first, cancellation.Token);
        var secondApply = SeedContractCommand.RunAsync(second, cancellation.Token);
        var waited = false;
        string[] tablesWhileBlocked = [];
        var completedWhileBlocked = false;
        try
        {
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed < TimeSpan.FromSeconds(10))
            {
                await using (var refresh = new NpgsqlCommand("SELECT pg_stat_clear_snapshot()", target.Control, blocker))
                    await refresh.ExecuteNonQueryAsync();
                await using var command = new NpgsqlCommand("""
                    SELECT count(*) FROM pg_locks l JOIN pg_stat_activity a ON a.pid=l.pid
                    WHERE a.application_name=@application AND l.locktype='advisory' AND NOT l.granted
                    """, target.Control, blocker);
                command.Parameters.AddWithValue("application", applicationName);
                if (Convert.ToInt64(await command.ExecuteScalarAsync()) == 2) { waited = true; break; }
                await Task.Delay(25);
            }
            tablesWhileBlocked = await Tables(target, blocker);
            completedWhileBlocked = firstApply.IsCompleted || secondApply.IsCompleted;
        }
        finally { await blocker.CommitAsync(); }
        Assert.All(await Task.WhenAll(firstApply, secondApply), value => Assert.True(value));
        Assert.True(waited, "Both actual command sessions must be observed waiting on the import advisory lock.");
        Assert.Empty(tablesWhileBlocked);
        Assert.False(completedWhileBlocked);
        Assert.Contains(DatabaseBaseline.MigrationId, await target.Db.Database.GetAppliedMigrationsAsync());
        var report = await SeedContractService.ReportAsync(target.Db);
        Assert.Empty(report.Drift);
        Assert.Empty(report.UnownedRows);
        Assert.NotNull(await SeedContractService.FindAsync(target.Db, CancellationToken.None));
        await using var check = new NpgsqlCommand("""
            SELECT count(*) FROM pg_locks l JOIN pg_stat_activity a ON a.pid=l.pid
            WHERE a.application_name=@application AND l.locktype='advisory'
            """, target.Control);
        check.Parameters.AddWithValue("application", applicationName);
        Assert.Equal(0L, Convert.ToInt64(await check.ExecuteScalarAsync()));
    }

    [PostgresIntegrationFact]
    public async Task Complete_starter_recipe_preserves_every_source_and_reference_without_activation()
    {
        await using var harness = await Harness.CreateAsync();
        var root = CompleteRecipeFixture(harness.Directory);
        var manifest = SeedContractFiles.ReadManifest(root);
        var expected = DemoConfigurationSeed.ReadBundle(Path.Combine(root, "demo-bundle"));
        var prepared = CompleteStarterSeed.Read(root);
        await harness.Apply(manifest, root);
        var all = await harness.Db.TableSets.Include(row => row.Versions).ThenInclude(row => row.TableDefinition)
            .Include(row => row.Versions).ThenInclude(row => row.TablePayload).ToArrayAsync();
        foreach (var starter in expected.Concat(prepared.Starters))
        {
            var set = Assert.Single(all, row => row.Name == starter.Name);
            Assert.Equal(TableSetStatus.Draft, set.Status);
            Assert.Equal(starter.IsDefault, set.IsDefault);
            Assert.Equal(starter.Records.Count, set.Versions.Count);
            foreach (var (number, raw) in starter.Records)
                Assert.Equal(raw, TableDistributionService.GetEffectivePayload(Assert.Single(set.Versions, row => row.TableDefinition!.TableNumber == number)));
        }
        var frozen = prepared.Starters.Single(row => row.Name == CompleteStarterSeed.LaterName);
        var earlier = prepared.Starters.Single(row => row.Name == CompleteStarterSeed.EarlierName);
        Assert.False(frozen.Records[93].AsSpan().SequenceEqual(earlier.Records[93]));
        Assert.Equal(new[] { 22, 23, 93 }, earlier.Records.Keys.Order());
        Assert.Equal(new[] { 93, 134, 135 }, frozen.Records.Keys.Order());
        Assert.Empty(await harness.Db.ScheduledTableDownloads.ToArrayAsync());
        Assert.Empty(await harness.Db.DownloadBatches.ToArrayAsync());
        var assignedSet = await harness.Db.TerminalTableAssignments.Select(row => row.TableSetId).SingleAsync();
        Assert.DoesNotContain(all.Where(row => expected.Any(source => source.Name == row.Name) ||
            prepared.Starters.Any(source => source.Name == row.Name)), row => row.Id == assignedSet);
        var regional = await harness.Db.RatePlans.Include(row => row.Versions)
            .SingleAsync(row => row.Name == CompleteStarterSeed.RegionalName);
        Assert.Null(regional.PublishedVersionId);
        var rules = await harness.Db.RateRules.Where(row => regional.Versions.Select(version => version.Id).Contains(row.RatePlanVersionId)).ToArrayAsync();
        Assert.Contains(rules.GroupBy(row => row.Priority), group => group.Count() > 1);
        Assert.Equal(rules.Length, rules.Select(row => (row.Priority,row.MatchKind,row.Pattern)).Distinct().Count());
        var report = await SeedContractService.ReportAsync(harness.Db);
        Assert.Empty(report.Drift); Assert.Empty(report.UnownedRows);
        Assert.Equal(2, report.GraphIdentityVersion);
        var execution = Assert.Single(report.ExecutionReceipts);
        Assert.Equal(2, execution.GraphIdentityVersion);
        var observedStarter = Assert.Single(execution.Observations, row => row.Id == "CompleteStarterSeed");
        Assert.Contains(observedStarter.Changes, row => row.Entity == nameof(TableSet) && row.Kind == "added");
        Assert.All(observedStarter.Changes, row => Assert.NotNull(row.LogicalId));
        Assert.Equal(17, report.StarterProvenance!.Inputs.Length);
        Assert.Equal(9, report.StarterProvenance.Catalogues.Single(row => row.Id == "smartcard-application-reference-v1").Count);
        Assert.All(report.StarterProvenance.Inputs.Where(row => row.Group == "card-carrier-templates"), row => Assert.False(row.InstallEligible));
        using var sourceManifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(root,"gpm103-lab/manifest.json")));
        var storedHashes = report.Payloads.Select(row => row.Sha256).ToHashSet();
        foreach (var entry in sourceManifest.RootElement.GetProperty("entries").EnumerateArray())
            Assert.Contains(entry.GetProperty("sha256").GetString()!, storedHashes);
        var text = SeedContractJson.Serialize(report);
        using var cardManifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(root,"gpm103-lab/manifest.json")));
        Assert.DoesNotContain(cardManifest.RootElement.GetProperty("identity").GetProperty("lab_key_hex").GetString()!, text);
        var mappings = report.Mappings;
        await harness.Apply(manifest, root);
        Assert.Equal(mappings, (await SeedContractService.ReportAsync(harness.Db)).Mappings);
        Assert.Equal(assignedSet, await harness.Db.TerminalTableAssignments.Select(row => row.TableSetId).SingleAsync());
        var original = all.Single(row => row.Name == CompleteStarterSeed.LaterName).Versions.First();
        var editedBytes = original.TablePayload!.RawContent.ToArray(); editedBytes[1] ^= 1;
        original.TablePayload.RawContent = editedBytes;
        await harness.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => harness.Apply(manifest, root));
        Assert.Contains((await SeedContractService.ReportAsync(harness.Db)).Drift, row => row.Status == "changed");
    }

    [PostgresIntegrationFact]
    public async Task Complete_recipe_export_reimport_retains_evidence_and_all_payloads()
    {
        await using var first = await Harness.CreateAsync();
        await using var second = await Harness.CreateAsync();
        var root = CompleteRecipeFixture(first.Directory);
        await first.Apply(SeedContractFiles.ReadManifest(root), root);
        var before = await SeedContractService.ReportAsync(first.Db);
        var exported = Path.Combine(first.Directory,"complete-export");
        await SeedContractService.ExportAsync(first.Db, exported);
        await SeedContractService.ExportAsync(first.Db, exported);
        var package = SeedContractFiles.ReadManifest(exported);
        Assert.Null(package.StarterRecipe);
        Assert.NotNull(package.StarterProvenance);
        Assert.Equal(2,package.GraphIdentityVersion);
        await second.Apply(package, exported);
        var after = await SeedContractService.ReportAsync(second.Db);
        Assert.Empty(after.Drift);
        Assert.Equal(before.Payloads, after.Payloads);
        Assert.Equal(SeedContractJson.Hash(before.StarterProvenance), SeedContractJson.Hash(after.StarterProvenance));
        Assert.Equal(before.Mappings.Select(row => row.LogicalId), after.Mappings.Select(row => row.LogicalId));
        await second.Apply(package, exported);
    }

    [Fact]
    public void Complete_recipe_refuses_wrong_profile_corrupt_bytes_and_missing_tranches()
    {
        var root = CompleteRecipeFixture(Path.Combine(Path.GetTempPath(),"coinline-complete-negative",Guid.NewGuid().ToString("N")));
        var prepared = CompleteStarterSeed.Read(root);
        CompleteStarterSeed.ValidateProvenance(prepared.Provenance);
        foreach (var starter in prepared.Starters.Where(row => row.Name is CompleteStarterSeed.EarlierName or CompleteStarterSeed.LaterName))
        {
            var number = starter.Name == CompleteStarterSeed.EarlierName ? 22 : 134;
            var profile = number == 22 ? NativeTableLayouts.MultiPay : NativeTableLayouts.Later;
            var frozen = starter.Records[number];
            var layout = NativeTableLayouts.Find(number, frozen, profile)!;
            Assert.Equal(new byte[] { 0x91,0x11,0x00,0x91,0x11,0x99 }, frozen[1..7]);
            Assert.Equal("911100", layout.Sections.SelectMany(row => row.Fields).Single(row => row.Key == "card-0.start").Read(frozen));
            Assert.Equal("911199", layout.Sections.SelectMany(row => row.Fields).Single(row => row.Key == "card-0.end").Read(frozen));
            var original = File.ReadAllBytes(Path.Combine(root,"gpm103-lab",$"mt{number:D3}.bin"));
            Assert.Equal(original[7..], frozen[7..]);
            Assert.Equal(new[] {1,2,4,5,6}, Enumerable.Range(0,original.Length).Where(index => original[index] != frozen[index]));
            Assert.Equal(frozen, layout.Apply(frozen, new Dictionary<string,string>()));
            var edited = layout.Apply(frozen, new Dictionary<string,string> { ["card-0.reference"] = "2" });
            var expected = frozen.ToArray(); expected[32] = 2;
            Assert.Equal(expected, edited);
            Assert.Equal(frozen, NativeTableLayouts.Find(number,edited,profile)!.Apply(edited,
                new Dictionary<string,string> { ["card-0.reference"] = "1" }));
        }
        var invalid = prepared.Provenance with { Inputs = prepared.Provenance.Inputs.Select((row,index) => index == 0 ? row with { Group = "unreviewed-value" } : row).ToArray() };
        Assert.Throws<InvalidOperationException>(() => CompleteStarterSeed.ValidateProvenance(invalid));
        var fieldsPath = Path.Combine(root,"gpm103-lab/maximizer-mt93-mt134-gpm103-seed.json");
        var fieldsText = File.ReadAllText(fieldsPath);
        var fieldDocument = System.Text.Json.Nodes.JsonNode.Parse(fieldsText)!;
        fieldDocument["records"]!["22"]!["editor_fields"]!["card-0.discount"] = "1";
        File.WriteAllText(fieldsPath, fieldDocument.ToJsonString());
        Assert.Throws<InvalidOperationException>(() => CompleteStarterSeed.Read(root));
        File.WriteAllText(fieldsPath, fieldsText);
        var manifestPath = Path.Combine(root,"gpm103-lab/manifest.json");
        var originalManifest = File.ReadAllText(manifestPath);
        var wrongProfile = originalManifest.Replace("\"earlier\"", "\"later\"", StringComparison.Ordinal);
        Assert.NotEqual(originalManifest, wrongProfile);
        File.WriteAllText(manifestPath, wrongProfile);
        Assert.Throws<InvalidOperationException>(() => CompleteStarterSeed.Read(root));
        File.WriteAllText(manifestPath, originalManifest);
        var binaryPath = Path.Combine(root,"gpm103-lab/mt134.bin");
        var bytes = File.ReadAllBytes(binaryPath); var corrupt = bytes.ToArray(); corrupt[0] = 22;
        File.WriteAllBytes(binaryPath, corrupt);
        Assert.Throws<InvalidOperationException>(() => CompleteStarterSeed.Read(root));
        File.WriteAllBytes(binaryPath, bytes);
        var earlierTemplate = Path.Combine(root,"card-carrier-templates/mt093-earlier.bin");
        File.Move(earlierTemplate, earlierTemplate + ".held");
        Assert.Throws<InvalidOperationException>(() => CompleteStarterSeed.Read(root));
    }

    private static string CompleteRecipeFixture(string directory)
    {
        var root = Path.Combine(directory,"complete-input");
        var supplied = Environment.GetEnvironmentVariable("COINLINE_TEST_COMPLETE_SEED_INPUT");
        if (!string.IsNullOrWhiteSpace(supplied))
        {
            Copy(supplied, root);
            return root;
        }
        var fixture = DemoConfigurationSeedTests.ExpandedFixture();
        Copy(fixture.Directory, Path.Combine(root,"demo-bundle"));
        var repository = new DirectoryInfo(AppContext.BaseDirectory);
        while (repository != null && !File.Exists(Path.Combine(repository.FullName,"fixtures/tables/gpm103-lab/manifest.json")))
            repository = repository.Parent;
        if (repository == null) throw new InvalidOperationException("The checked-in frozen card fixtures are required.");
        Copy(Path.Combine(repository.FullName,"fixtures/tables/gpm103-lab"),Path.Combine(root,"gpm103-lab"));
        Copy(Path.Combine(repository.FullName,"fixtures/tables/card-carrier-inactive"),Path.Combine(root,"card-carrier-templates"));
        Copy(Path.Combine(repository.FullName,"fixtures/tables/gpm103-lab-packed-v2"),Path.Combine(root,"gpm103-lab-packed-v2"));
        File.WriteAllText(Path.Combine(root,"manifest.json"),SeedContractJson.Serialize(new SeedContractManifest
        { DemoBundleDirectory = "demo-bundle", StarterRecipe = CompleteStarterSeed.RecipeId, GraphIdentityVersion = 2 }));
        return root;
    }

    [PostgresIntegrationFact]
    public async Task Complete_startup_graph_exports_reimports_and_repeats_with_stable_logical_ids()
    {
        await using var first = await Harness.CreateAsync();
        await using var second = await Harness.CreateAsync();
        var manifest = new SeedContractManifest();
        await first.Apply(manifest);
        var before = await SeedContractService.ReportAsync(first.Db);
        Assert.Empty(before.Drift);
        Assert.Empty(before.UnownedRows);
        Assert.Equal(SeedBankContract.Alpha1, before.Bank);
        Assert.All(SeedContractGraph.IdentityFields.Keys, name => Assert.Contains(before.Mappings, row => row.Entity == name));
        var baselineIds = before.Mappings.OrderBy(row => row.LogicalId).ToArray();
        await first.Apply(manifest);
        var repeated = await SeedContractService.ReportAsync(first.Db);
        Assert.Empty(repeated.Drift);
        Assert.Equal(baselineIds, repeated.Mappings.OrderBy(row => row.LogicalId));
        var export = Path.Combine(first.Directory, "export");
        await SeedContractService.ExportAsync(first.Db, export);
        var exportText = File.ReadAllText(Path.Combine(export,"manifest.json"));
        var exportWriteTime = File.GetLastWriteTimeUtc(Path.Combine(export,"manifest.json"));
        await SeedContractService.ExportAsync(first.Db, export);
        Assert.Equal(exportText,File.ReadAllText(Path.Combine(export,"manifest.json")));
        Assert.Equal(exportWriteTime,File.GetLastWriteTimeUtc(Path.Combine(export,"manifest.json")));
        var imported = SeedContractFiles.ReadManifest(export);
        Assert.Equal(1, imported.GraphIdentityVersion);
        Assert.DoesNotContain("PasswordHash", File.ReadAllText(Path.Combine(export,"manifest.json")));
        Assert.NotEmpty(imported.Records.SelectMany(row => row.Binaries.Values));
        await second.Apply(imported, export);
        var after = await SeedContractService.ReportAsync(second.Db);
        Assert.Empty(after.Drift);
        Assert.Equal(before.Mappings.Select(row => row.LogicalId), after.Mappings.Select(row => row.LogicalId));
        Assert.Equal(before.Payloads, after.Payloads);
        Assert.NotEqual(before.Mappings.First(row => row.Entity == nameof(Customer)).RuntimeId,
            after.Mappings.First(row => row.Entity == nameof(Customer)).RuntimeId);
        var firstRaw = await first.Db.TablePayloads.OrderBy(row => row.Sha256Hex).Select(row => row.RawContent).ToArrayAsync();
        var secondRaw = await second.Db.TablePayloads.OrderBy(row => row.Sha256Hex).Select(row => row.RawContent).ToArrayAsync();
        Assert.Equal(firstRaw.Select(Convert.ToHexString), secondRaw.Select(Convert.ToHexString));
        Assert.Equal(await first.Db.CardAccounts.Select(row => row.Balance).ToArrayAsync(),
            await second.Db.CardAccounts.Select(row => row.Balance).ToArrayAsync());
        Assert.Equal(await first.Db.Customers.Select(row => new { row.CreatedAtUtc, row.UpdatedAtUtc, row.CreatedBy, row.UpdatedBy }).ToArrayAsync(),
            await second.Db.Customers.Select(row => new { row.CreatedAtUtc, row.UpdatedAtUtc, row.CreatedBy, row.UpdatedBy }).ToArrayAsync());
        await second.Apply(imported, export);
        var changed = imported.Records.Single(row => row.Entity == nameof(Customer));
        changed.Values["Name"] = JsonSerializer.SerializeToElement("Different input");
        imported.RecordsSha256 = SeedContractJson.Hash(imported.Records);
        await Assert.ThrowsAsync<InvalidOperationException>(() => second.Apply(imported, export));
        var descriptor = imported.Records.SelectMany(row => row.Binaries.Values).First(row => row.Length > 0);
        var binaryPath = Path.Combine(export, descriptor.File);
        var bytes = File.ReadAllBytes(binaryPath); bytes[0] ^= 1; File.WriteAllBytes(binaryPath, bytes);
        Assert.Throws<InvalidOperationException>(() => SeedContractFiles.ReadManifest(export));
    }

    [Fact]
    public async Task Complete_recipe_identity_version_distinguishes_shared_priorities_and_keeps_legacy_defaults()
    {
        var options = new DbContextOptionsBuilder<HostPlatformDbContext>().UseInMemoryDatabase("identity-" + Guid.NewGuid()).Options;
        await using var db = new HostPlatformDbContext(options);
        await SeedData.EnsureSeedAsync(db);
        var legacyRows = await SeedContractGraph.ReadAllAsync(db, default);
        var legacy = SeedContractGraph.Capture(legacyRows, 1);
        Assert.Equal(legacy.Select(row => row.Record.LogicalId), SeedContractGraph.Capture(legacyRows).Select(row => row.Record.LogicalId));
        var region = HostPlatform.Rating.RegionalRatingStarter.Create().CreateDraft("Regional identity control");
        db.RatePlans.Add(region); await db.SaveChangesAsync();
        var all = await SeedContractGraph.ReadAllAsync(db,default);
        Assert.Throws<InvalidOperationException>(() => SeedContractGraph.Capture(all, 1));
        var current = SeedContractGraph.Capture(all, 2);
        Assert.Equal(current.Count,current.Select(row => row.Record.LogicalId).Distinct().Count());
        var ruleIds = region.Versions.SelectMany(row => row.Rules).Select(row => row.Id).ToHashSet();
        Assert.Equal(ruleIds.Count,current.Count(row => row.Row.Entity is RateRule rule && ruleIds.Contains(rule.Id)));
        Assert.Equal(1,new SeedContractManifest().GraphIdentityVersion);
        Assert.Throws<InvalidOperationException>(() => new SeedContractManifest { StarterRecipe = CompleteStarterSeed.RecipeId,
            DemoBundleDirectory = "demo-bundle", GraphIdentityVersion = 1 }.Validate());
    }

    [PostgresIntegrationFact]
    public async Task Demo_off_and_expanded_bundle_paths_are_exhaustively_owned_and_preserved()
    {
        await using var noDemo = await Harness.CreateAsync();
        await noDemo.Apply(new() { EnableDemoData = false });
        Assert.False(await noDemo.Db.Customers.AnyAsync());
        Assert.Equal(6, await noDemo.Db.CardProducts.CountAsync());
        Assert.Equal(3, await noDemo.Db.SmartcardTypes.CountAsync());
        Assert.Empty((await SeedContractService.ReportAsync(noDemo.Db)).Payloads);
        await noDemo.Apply(new() { EnableDemoData = false });
        Assert.Empty((await SeedContractService.ReportAsync(noDemo.Db)).Drift);

        await using var expanded = await Harness.CreateAsync();
        var fixture = DemoConfigurationSeedTests.ExpandedFixture();
        var root = Path.Combine(expanded.Directory, "input");
        Directory.CreateDirectory(root);
        // Reuse the same validated native importer fixture, with no private device material.
        Copy(fixture.Directory, Path.Combine(root, "demo-bundle"));
        var manifest = new SeedContractManifest { DemoBundleDirectory = "demo-bundle" };
        await expanded.Apply(manifest, root);
        var before = await SeedContractService.ReportAsync(expanded.Db);
        Assert.Empty(before.UnownedRows);
        Assert.True(before.Payloads.Length > 70);
        await expanded.Apply(manifest, root);
        Assert.Empty((await SeedContractService.ReportAsync(expanded.Db)).Drift);
        await SeedContractService.ExportAsync(expanded.Db, Path.Combine(expanded.Directory,"export"));
        var package = SeedContractFiles.ReadManifest(Path.Combine(expanded.Directory,"export"));
        var hashes = package.Records.SelectMany(row => row.Binaries.Values).Select(row => row.Sha256).ToHashSet();
        Assert.All(fixture.Expected.Values, raw => Assert.Contains(SeedContractFiles.Digest(raw), hashes));
    }

    [PostgresIntegrationFact]
    public async Task Drift_is_reported_without_values_and_reapply_never_clobbers_business_or_unowned_rows()
    {
        await using var test = await Harness.CreateAsync();
        await test.Apply(new());
        var account = await test.Db.CardAccounts.SingleAsync();
        account.CredentialTokenRef = "private-provider-reference";
        await test.Db.SaveChangesAsync();
        var privateChange = await SeedContractService.ReportAsync(test.Db);
        Assert.Contains(privateChange.Drift, row => row.Status == "changed");
        Assert.DoesNotContain("private-provider-reference",SeedContractJson.Serialize(privateChange));
        account.Balance = 12.34m;
        test.Db.TerminalEvents.Add(new() { TerminalId = account.TerminalId!.Value, EventType = "private-runtime-event",
            PayloadJson = "{\"credential\":\"private-runtime-value\"}" });
        await test.Db.SaveChangesAsync();
        var report = await SeedContractService.ReportAsync(test.Db);
        Assert.Contains(report.Drift, row => row.Status == "changed");
        Assert.Equal(1, report.UnownedRows[nameof(TerminalEvent)]);
        var text = SeedContractJson.Serialize(report);
        foreach (var value in new[] { "private-provider-reference", "private-runtime-value", "private-runtime-event", "TEST-FIXTURE-TOKEN", "PasswordHash" })
            Assert.DoesNotContain(value, text);
        await Assert.ThrowsAsync<InvalidOperationException>(() => test.Apply(new()));
        await Assert.ThrowsAsync<InvalidOperationException>(() => SeedContractService.ExportAsync(test.Db,Path.Combine(test.Directory,"bad")));
        Assert.Equal(12.34m, (await test.Db.CardAccounts.SingleAsync()).Balance);
    }

    [PostgresIntegrationFact]
    public async Task Existing_startup_repairs_and_skip_branches_preserve_operator_values()
    {
        await using var test = await Harness.CreateAsync();
        await SeedData.EnsureSeedAsync(test.Db, true);
        var customer = await test.Db.Customers.SingleAsync();
        customer.Name = "Operator edited sample";
        var description = await test.Db.FieldEventCodeSettings.FirstAsync();
        description.Description = null;
        var type = await test.Db.SmartcardTypes.SingleAsync(row => row.Code == "SC_GPM416");
        type.Notes = "Operator supplied note";
        var session = await test.Db.NccSessions.SingleAsync();
        session.Status = NccSessionStatus.Active;
        var plan = await test.Db.RatePlans.SingleAsync();
        plan.PublishedVersionId = null;
        await test.Db.SaveChangesAsync();
        test.Db.RateRules.RemoveRange(test.Db.RateRules);
        test.Db.DestinationPrefixes.RemoveRange(test.Db.DestinationPrefixes);
        test.Db.TimeBands.RemoveRange(test.Db.TimeBands);
        test.Db.Tariffs.RemoveRange(test.Db.Tariffs);
        test.Db.DialedNumberClasses.RemoveRange(test.Db.DialedNumberClasses);
        test.Db.CardBalances.RemoveRange(test.Db.CardBalances);
        await test.Db.SaveChangesAsync();
        test.Db.RatePlanVersions.RemoveRange(test.Db.RatePlanVersions);
        test.Db.CardProducts.Remove(await test.Db.CardProducts.SingleAsync(row => row.Code == "PTN"));
        test.Db.SmartcardTypes.Remove(await test.Db.SmartcardTypes.SingleAsync(row => row.Code == "PTN_SAMPLE"));
        await test.Db.SaveChangesAsync();
        var assignmentId = (await test.Db.TerminalTableAssignments.SingleAsync()).Id;
        await SeedData.EnsureSeedAsync(test.Db, true);
        Assert.Equal("Operator edited sample",customer.Name);
        Assert.Null(description.Description);
        Assert.Equal("Operator supplied note",type.Notes);
        Assert.Equal(NccSessionStatus.Closed,session.Status);
        Assert.Equal(4,await test.Db.RateRules.CountAsync());
        Assert.Equal(5,await test.Db.DialedNumberClasses.CountAsync());
        Assert.NotNull(plan.PublishedVersionId);
        Assert.Equal(2,await test.Db.Tariffs.CountAsync());
        Assert.Single(await test.Db.TimeBands.ToArrayAsync());
        Assert.Equal(6,await test.Db.CardProducts.CountAsync());
        Assert.Equal(3,await test.Db.SmartcardTypes.CountAsync());
        Assert.Equal((await test.Db.CardAccounts.SingleAsync()).Balance,(await test.Db.CardBalances.SingleAsync()).Amount);
        Assert.Equal(assignmentId,(await test.Db.TerminalTableAssignments.SingleAsync()).Id);
        test.Db.TerminalTableAssignments.Remove(await test.Db.TerminalTableAssignments.SingleAsync());
        await test.Db.SaveChangesAsync();
        await SeedData.EnsureSeedAsync(test.Db, true);
        Assert.Equal(2,await test.Db.TableSets.CountAsync());
        Assert.Single(await test.Db.TerminalTableAssignments.ToArrayAsync());

        await using var populated = await Harness.CreateAsync();
        populated.Db.Customers.Add(new() { Code = "OWN", Name = "Existing customer" });
        await populated.Db.SaveChangesAsync();
        await SeedData.EnsureSeedAsync(populated.Db,true);
        Assert.Single(await populated.Db.Customers.ToArrayAsync());
        Assert.False(await populated.Db.Terminals.AnyAsync());
        Assert.False(await populated.Db.RatePlans.AnyAsync());
        Assert.False(await populated.Db.CardAccounts.AnyAsync());
        Assert.False(await populated.Db.TerminalTableAssignments.AnyAsync());
    }

    [PostgresIntegrationFact]
    public async Task First_apply_refuses_an_existing_unmarked_database_without_adding_seed_data()
    {
        await using var test = await Harness.CreateAsync();
        var existing = new Customer { Code = "EXISTING", Name = "Existing operator data" };
        test.Db.Add(existing);
        await test.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => test.Apply(new()));
        Assert.Equal(existing.Id, (await test.Db.Customers.SingleAsync()).Id);
        Assert.False(await test.Db.OperatorAccounts.AnyAsync());
        Assert.False(await test.Db.DlogMessageTypes.AnyAsync());
        Assert.Null(await SeedContractService.FindAsync(test.Db, default));
    }

    [PostgresIntegrationFact]
    public async Task Login_reset_changes_only_declared_credentials_and_session_generation_and_replays_once()
    {
        await using var test = await Harness.CreateAsync();
        await test.Apply(new());
        var before = await SeedContractService.ReportAsync(test.Db);
        var original = JsonSerializer.Deserialize<SeedContractCommand.LoginReceipt>(
            File.ReadAllText(Path.Combine(test.Directory,"login.json")), SeedContractJson.Options)!;
        var user = await test.Db.OperatorAccounts.SingleAsync();
        var userId = user.Id;
        var originalHash = user.PasswordHash;
        var originalGeneration = user.SessionGeneration;
        var reset = Guid.NewGuid();
        await SeedContractCommand.ResetAsync(test.Db, reset, test.Directory);
        var replacement = JsonSerializer.Deserialize<SeedContractCommand.LoginReceipt>(
            File.ReadAllText(Path.Combine(test.Directory,"login.json")), SeedContractJson.Options)!;
        Assert.NotEqual(original.Password, replacement.Password);
        Assert.False(OperatorPassword.Verify(original.Password,user.PasswordHash));
        Assert.True(OperatorPassword.Verify(replacement.Password,user.PasswordHash));
        Assert.Equal(userId,user.Id);
        Assert.Equal(originalGeneration+1,user.SessionGeneration);
        Assert.Empty((await SeedContractService.ReportAsync(test.Db)).Drift);
        await SeedContractCommand.ResetAsync(test.Db, reset, test.Directory);
        Assert.Equal(originalGeneration+1,user.SessionGeneration);
        Assert.Equal(before.Payloads, (await SeedContractService.ReportAsync(test.Db)).Payloads);
        await SeedContractCommand.ResetAsync(test.Db,Guid.NewGuid(),test.Directory);
        await Assert.ThrowsAsync<InvalidOperationException>(() => SeedContractCommand.ResetAsync(test.Db,reset,test.Directory));
    }

    [Fact]
    public void Package_digest_survives_json_dictionary_reconstruction_and_culture()
    {
        var record = new SeedEntityRecord { Entity = "Fixture", LogicalId = "fixture" };
        record.Values["EPurseProfileId"] = JsonSerializer.SerializeToElement("synthetic-value");
        record.Values["Enabled"] = JsonSerializer.SerializeToElement(true);
        record.Values["Amount"] = JsonSerializer.SerializeToElement(0.03000m);
        var manifest = new SeedContractManifest { Records = [record] };
        manifest.RecordsSha256 = SeedContractJson.Hash(manifest.Records);
        var json = SeedContractJson.Serialize(manifest);
        var reconstructed = JsonSerializer.Deserialize<SeedContractManifest>(json,SeedContractJson.Options)!;
        reconstructed.Validate();
        Assert.Equal(manifest.RecordsSha256,SeedContractJson.Hash(reconstructed.Records));
    }

    [Fact]
    public void Manifest_refuses_unknown_bank_contract_and_binary_mutation_before_apply()
    {
        var manifest = new SeedContractManifest { Bank = SeedBankContract.Alpha1 with { Commit = "different" } };
        Assert.Throws<InvalidOperationException>(manifest.Validate);
        Assert.Throws<InvalidOperationException>(() => SeedContractFiles.ReadBinary(Path.GetTempPath(), new("../outside",1,new string('a',64))));
    }

    private static WebApplication CommandApp(Harness target, string input, string receipts, string? applicationName = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["seed-command"] = "apply", ["seed-directory"] = input, ["seed-receipts"] = receipts
        });
        builder.Logging.ClearProviders();
        var connection = new NpgsqlConnectionStringBuilder(target.Db.Database.GetConnectionString());
        if (applicationName != null) connection.ApplicationName = applicationName;
        builder.Services.AddDbContext<HostPlatformDbContext>(options => options.UseNpgsql(connection.ConnectionString,
            postgres => SeedContractCommand.ConfigurePostgres(postgres, builder.Configuration["seed-command"])));
        return builder.Build();
    }

    private static async Task<string[]> Tables(Harness target, NpgsqlTransaction? transaction = null)
    {
        await using var command = new NpgsqlCommand("SELECT table_name FROM information_schema.tables WHERE table_schema=@schema ORDER BY table_name", target.Control, transaction);
        command.Parameters.AddWithValue("schema", target.Schema);
        await using var reader = await command.ExecuteReaderAsync();
        var names = new List<string>();
        while (await reader.ReadAsync()) names.Add(reader.GetString(0));
        return names.ToArray();
    }

    private static void Copy(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in System.IO.Directory.GetFiles(source)) File.Copy(file,Path.Combine(target,Path.GetFileName(file)));
        foreach (var directory in System.IO.Directory.GetDirectories(source)) Copy(directory,Path.Combine(target,Path.GetFileName(directory)));
    }

    internal sealed class ImportCommands : DbCommandInterceptor
    {
        public sealed record Mutation(int Inserts, Guid? Transaction);
        public List<Mutation> Mutations { get; } = [];
        public void Clear() => Mutations.Clear();
        private void Observe(DbCommand command, CommandEventData data)
        {
            var inserts = Regex.Matches(command.CommandText, @"\bINSERT\s+INTO\b", RegexOptions.IgnoreCase).Count;
            if (inserts > 0 || Regex.IsMatch(command.CommandText, @"\b(UPDATE|DELETE)\s+", RegexOptions.IgnoreCase))
                Mutations.Add(new(inserts, data.Context?.Database.CurrentTransaction?.TransactionId));
        }
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        { Observe(command, eventData); return ValueTask.FromResult(result); }
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        { Observe(command, eventData); return ValueTask.FromResult(result); }
        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
        { Observe(command, eventData); return ValueTask.FromResult(result); }
    }

    internal sealed class Harness : IAsyncDisposable
    {
        public required HostPlatformDbContext Db { get; init; }
        public required NpgsqlConnection Control { get; init; }
        public required string Schema { get; init; }
        public required string Directory { get; init; }
        public static async Task<Harness> CreateAsync(bool initializeModel = true, ImportCommands? commands = null, string? seedCommand = null)
        {
            var cs = Environment.GetEnvironmentVariable(PostgresIntegrationFact.ConnectionVariable)!;
            var control = new NpgsqlConnection(cs);
            await control.OpenAsync();
            var schema = "seed_contract_" + Guid.NewGuid().ToString("N");
            await using (var command = new NpgsqlCommand($"CREATE SCHEMA {schema}",control)) await command.ExecuteNonQueryAsync();
            var connection = new NpgsqlConnectionStringBuilder(cs) { SearchPath = schema };
            var options = new DbContextOptionsBuilder<HostPlatformDbContext>().UseNpgsql(connection.ConnectionString,
                postgres => SeedContractCommand.ConfigurePostgres(postgres, seedCommand));
            if (commands != null) options.AddInterceptors(commands);
            var db = new HostPlatformDbContext(options.Options);
            if (initializeModel)
            {
                await db.Database.OpenConnectionAsync();
                await using var initialize = db.Database.GetDbConnection().CreateCommand();
                initialize.CommandText = db.Database.GenerateCreateScript();
                await initialize.ExecuteNonQueryAsync();
                await db.Database.CloseConnectionAsync();
            }
            var directory = Path.Combine(Path.GetTempPath(),"coinline-seed-contract",Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(directory);
            return new() { Db=db, Control=control, Schema=schema, Directory=directory };
        }
        public Task Apply(SeedContractManifest manifest, string? root = null) =>
            SeedContractService.ApplyAsync(Db,manifest,root??Directory,
                ct => SeedContractCommand.ProvisionAsync(Db,manifest.InteractiveUsername,Path.Combine(Directory,"login.json"),false,ct));
        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            await using var command = new NpgsqlCommand($"DROP SCHEMA {Schema} CASCADE",Control);
            await command.ExecuteNonQueryAsync();
            await Control.DisposeAsync();
        }
    }
}

public sealed class LinuxFileLimitFactAttribute : FactAttribute
{
    public LinuxFileLimitFactAttribute()
    {
        if (!OperatingSystem.IsLinux()) Skip = "Requires the Linux file-size limit used by the hosted publication fault control.";
    }
}
