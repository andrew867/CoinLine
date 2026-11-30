using System.Net.Http.Json;
using System.Text.Json;
using System.Text;
using HostPlatform.Api.Security;
using HostPlatform.Infrastructure;
using HostPlatform.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace HostPlatform.Tests.Integration;

[Collection("IntegrationApi")]
public sealed class PostgresBootstrapFailureTests
{
    [PostgresIntegrationFact]
    public async Task Invalid_requested_credential_refuses_startup_and_records_only_persisted_effects()
    {
        var connection = await CreateDatabase();
        await using var db = Context(connection);
        await using var factory = Factory(connection, "failure-admin", "short");
        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.True(error.ToString().Contains("at least 12 characters", StringComparison.Ordinal),
            "The requested-credential validation failure was not reached.");
        var receipt = await Failure(db);
        Assert.Equal("credential-validation", receipt.BootstrapFailure!.Stage);
        Assert.False(receipt.BootstrapFailure.PersistedAccountChanges);
        Assert.Equal(new SeedCredentialEffects(0, 0, 0, 0, true), receipt.CredentialEffects);
        Assert.Empty(await db.OperatorAccounts.AsNoTracking().ToArrayAsync());
        Assert.DoesNotContain("short", SeedContractJson.Serialize(receipt));
        Assert.DoesNotContain(connection, SeedContractJson.Serialize(receipt));
    }

    [PostgresIntegrationFact]
    public async Task Failed_write_uses_clean_context_and_recovery_creates_the_account_once()
    {
        var connection = await CreateDatabase();
        var password = Guid.NewGuid().ToString("N");
        const string username = "blocked-admin";
        await using var db = Context(connection);
        await DatabaseBaseline.MigrateAsync(db);
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE \"OperatorAccounts\" ADD CONSTRAINT bootstrap_test_refusal CHECK (\"Username\" <> 'blocked-admin')");
        await using (var factory = Factory(connection, username, password))
            Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.Empty(await db.OperatorAccounts.AsNoTracking().ToArrayAsync());
        var receipt = await Failure(db);
        Assert.Equal("account-write", receipt.BootstrapFailure!.Stage);
        Assert.False(receipt.BootstrapFailure.PersistedAccountChanges);
        Assert.Equal(new SeedCredentialEffects(0, 0, 0, 0, true), receipt.CredentialEffects);
        var encoded = SeedContractJson.Serialize(receipt);
        Assert.DoesNotContain(password, encoded);
        Assert.DoesNotContain("bootstrap_test_refusal", encoded);
        Assert.DoesNotContain("Npgsql", encoded);
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE \"OperatorAccounts\" DROP CONSTRAINT bootstrap_test_refusal");
        await using (var recovered = Factory(connection, username, password))
        {
            using var client = recovered.CreateClient();
            using var login = await client.PostAsJsonAsync("/api/auth/login", new { username, password });
            login.EnsureSuccessStatusCode();
        }
        Assert.Single(await db.OperatorAccounts.AsNoTracking().ToArrayAsync());
        Assert.Equal(encoded, SeedContractJson.Serialize(await Failure(db)));
    }

    [PostgresIntegrationFact]
    public async Task Controlled_generated_credential_delivery_failure_records_the_committed_account()
    {
        var connection = await CreateDatabase();
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(web => web
            .UseEnvironment("Development").UseSetting("ConnectionStrings:Default", connection)
            .UseSetting("Security:OperatorTokenKey", TestOperatorAuthentication.SigningKey)
            .UseSetting("Security:Mode", "Token").UseSetting("Platform:Seed:EnableDemoData", "true")
            .UseSetting("COINLINE_DEV_OPERATOR_PASSWORD", "").UseSetting("Security:DevelopmentOperatorPassword", "")
            .UseSetting("Observability:MetricsEnabled", "false"));
        var original = Console.Out;
        var output = new RefuseGeneratedCredentialOutput(original);
        try
        {
            Console.SetOut(output);
            Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        }
        finally { Console.SetOut(original); }
        Assert.True(output.Fired, "The controlled output failure was not reached.");
        await using var clean = Context(connection);
        var account = await clean.OperatorAccounts.AsNoTracking().SingleAsync();
        Assert.True(account.Enabled);
        var receipt = await Failure(clean);
        Assert.Equal("credential-delivery", receipt.BootstrapFailure!.Stage);
        Assert.True(receipt.BootstrapFailure.PersistedAccountChanges);
        Assert.Equal(new SeedCredentialEffects(1, 1, 0, 0, false), receipt.CredentialEffects);
        Assert.DoesNotContain(account.PasswordHash, SeedContractJson.Serialize(receipt));
        Assert.Equal(0, await clean.Customers.CountAsync());
    }

    [PostgresIntegrationFact]
    public async Task Actual_failed_startup_receipt_survives_export_and_import_without_business_drift()
    {
        var connection = await CreateDatabase();
        await using var source = Context(connection);
        await DatabaseBaseline.MigrateAsync(source);
        var directory = Path.Combine(Path.GetTempPath(), "coinline-bootstrap-export", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var recipe = new SeedContractManifest { GraphIdentityVersion = 2 };
        await SeedContractService.ApplyAsync(source, recipe, directory,
            ct => SeedContractCommand.ProvisionAsync(source, recipe.InteractiveUsername, Path.Combine(directory, "login.json"), false, ct));
        var baseline = await SeedContractService.ReportAsync(source);

        // Development validates its absent account independently of the declared
        // seed administrator. The failure must preserve the existing owned graph.
        await using (var factory = Factory(connection, "unused-bootstrap-admin", "short", development: true))
        {
            var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
            Assert.Contains("at least 12 characters", error.ToString(), StringComparison.Ordinal);
        }
        var failed = await Failure(source);
        var encoded = SeedContractJson.Serialize(failed);
        var afterFailure = await SeedContractService.ReportAsync(source);
        Assert.Equal(baseline.Mappings, afterFailure.Mappings);
        Assert.Equal(baseline.Payloads, afterFailure.Payloads);
        Assert.Empty(afterFailure.Drift);
        Assert.Equal(new SeedCredentialEffects(0, 0, 0, 0, true), failed.CredentialEffects);
        var export = Path.Combine(directory, "failed-startup-export");
        await SeedContractService.ExportAsync(source, export);
        var manifest = SeedContractFiles.ReadManifest(export);
        Assert.Equal(encoded, SeedContractJson.Serialize(Assert.Single(manifest.ExecutionReceipts,
            row => row.RunId == failed.RunId)));
        Assert.DoesNotContain("short", File.ReadAllText(Path.Combine(export, "manifest.json")));

        await using var destination = await SeedContractTests.Harness.CreateAsync();
        await destination.Apply(manifest, export);
        var imported = await SeedContractService.ReportAsync(destination.Db);
        Assert.Equal(encoded, SeedContractJson.Serialize(Assert.Single(imported.ExecutionReceipts,
            row => row.RunId == failed.RunId)));
        Assert.Empty(imported.Drift);
        Assert.Empty(imported.UnownedRows);
        Assert.Equal(baseline.Mappings.Select(row => row.LogicalId), imported.Mappings.Select(row => row.LogicalId));
        Assert.Equal(baseline.Payloads, imported.Payloads);
        Assert.Contains(imported.ExecutionReceipts, row => row.EntryPoint == "console-import");
    }

    private sealed class RefuseGeneratedCredentialOutput(TextWriter original) : TextWriter
    {
        public bool Fired { get; private set; }
        public override Encoding Encoding => original.Encoding;
        public override void Write(char value) => original.Write(value);
        public override void WriteLine(string? value)
        {
            if (value?.StartsWith("Development operator password (shown only when created or rotated): ", StringComparison.Ordinal) == true)
            {
                Fired = true;
                throw new IOException("Controlled credential output failure");
            }
            original.WriteLine(value);
        }
    }

    private static HostPlatformDbContext Context(string connection) =>
        new(new DbContextOptionsBuilder<HostPlatformDbContext>().UseNpgsql(connection).Options);

    private static WebApplicationFactory<Program> Factory(string connection, string username, string password, bool development = false) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(web => web.UseEnvironment(development ? "Development" : "Production")
            .UseSetting("ConnectionStrings:Default", connection)
            .UseSetting("Security:OperatorTokenKey", TestOperatorAuthentication.SigningKey)
            .UseSetting("Security:Mode", "Token")
            .UseSetting("COINLINE_BOOTSTRAP_ADMIN_USERNAME", username)
            .UseSetting("COINLINE_BOOTSTRAP_ADMIN_PASSWORD", password)
            .UseSetting("COINLINE_DEV_OPERATOR_PASSWORD", development ? password : "")
            .UseSetting("Observability:MetricsEnabled", "false")
            .UseSetting("Platform:Seed:EnableDemoData", development ? "true" : "false"));

    private static async Task<SeedExecutionReceipt> Failure(HostPlatformDbContext db)
    {
        var rows = await db.AuditEvents.AsNoTracking().Where(row => row.Category == SeedExecutionEvidence.Category)
            .Select(row => row.DetailJson).ToArrayAsync();
        var receipt = Assert.Single(rows.Select(row => JsonSerializer.Deserialize<SeedExecutionReceipt>(row, SeedContractJson.Options)!),
            row => row.EntryPoint == "api-startup-failed");
        Assert.Equal(4, receipt.SchemaVersion);
        SeedExecutionEvidence.Validate(receipt);
        Assert.Equal("failed", Assert.Single(receipt.Observations).Outcome);
        return receipt;
    }

    private static async Task<string> CreateDatabase()
    {
        var builder = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable(PostgresIntegrationFact.ConnectionVariable));
        var name = "bootstrap_failure_" + Guid.NewGuid().ToString("N");
        await using var connection = new NpgsqlConnection(builder.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", connection);
        await command.ExecuteNonQueryAsync();
        builder.Database = name;
        return builder.ConnectionString;
    }
}
