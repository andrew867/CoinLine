using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using HostPlatform.Domain;
using HostPlatform.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace HostPlatform.Tests.Integration;

[Collection("PostgreSQL integration")]
public sealed class PostgresStartupObservationTests
{
    [PostgresIntegrationFact]
    public async Task Ordinary_production_bootstrap_and_restart_record_credential_effects_and_preserve_the_prior_session()
    {
        var control = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable(PostgresIntegrationFact.ConnectionVariable));
        var database = "startup_observation_" + Guid.NewGuid().ToString("N");
        await using (var connection = new NpgsqlConnection(control.ConnectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand($"CREATE DATABASE \"{database}\"", connection);
            await command.ExecuteNonQueryAsync();
        }
        // Independent acceptance storage is retained; no running database is reset.
        control.Database = database;
        var username = "startup-admin-" + Guid.NewGuid().ToString("N");
        var password = Guid.NewGuid().ToString("N");
        var key = Guid.NewGuid().ToString("N");
        string token;
        OperatorAccount original;
        SortedDictionary<string, string> graph;
        string firstReceipt;
        await using (var first = Factory())
        {
            using var client = first.CreateClient();
            client.DefaultRequestHeaders.Add("X-API-Key", key);
            using var login = await client.PostAsJsonAsync("/api/auth/login", new { username, password });
            login.EnsureSuccessStatusCode();
            token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
            await using var scope = first.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            Assert.True(db.Database.IsNpgsql());
            original = await db.OperatorAccounts.AsNoTracking().SingleAsync(row => row.Username == username);
            graph = await OperationalGraph(db);
            var receipt = Assert.Single(await StartupReceipts(db));
            firstReceipt = receipt.GetRawText();
            AssertBootstrapEffect(receipt, created: 1, changed: 1, invalidated: 0, noRotation: false);
            Assert.DoesNotContain(password, firstReceipt);
            Assert.DoesNotContain(token, firstReceipt);
            Assert.DoesNotContain(original.PasswordHash, firstReceipt);
        }
        await using (var restarted = Factory())
        {
            using var client = restarted.CreateClient();
            client.DefaultRequestHeaders.Add("X-API-Key", key);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var existingSession = await client.GetAsync("/api/auth/me");
            Assert.Equal(HttpStatusCode.OK, existingSession.StatusCode);
            await using var scope = restarted.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            var current = await db.OperatorAccounts.AsNoTracking().SingleAsync(row => row.Username == username);
            Assert.Equal(original.Id, current.Id);
            Assert.Equal(original.SessionGeneration, current.SessionGeneration);
            Assert.True(original.PasswordHash == current.PasswordHash, "Ordinary restart changed the credential hash.");
            Assert.Equal(graph, await OperationalGraph(db));
            var receipts = await StartupReceipts(db);
            Assert.Equal(2, receipts.Length);
            Assert.Contains(receipts, row => row.GetRawText() == firstReceipt);
            AssertBootstrapEffect(Assert.Single(receipts, row => row.GetRawText() != firstReceipt),
                created: 0, changed: 0, invalidated: 0, noRotation: true);
        }

        WebApplicationFactory<Program> Factory() => new WebApplicationFactory<Program>().WithWebHostBuilder(web => web
            .UseEnvironment("Production").UseSetting("ConnectionStrings:Default", control.ConnectionString)
            .UseSetting("Security:OperatorTokenKey", TestOperatorAuthentication.SigningKey)
            .UseSetting("Security:Mode", "ApiKey").UseSetting("Security:ApiKeys:0", key)
            .UseSetting("COINLINE_BOOTSTRAP_ADMIN_USERNAME", username).UseSetting("COINLINE_BOOTSTRAP_ADMIN_PASSWORD", password)
            .UseSetting("Observability:MetricsEnabled", "false").UseSetting("Platform:Seed:EnableDemoData", "false"));
    }

    private static async Task<JsonElement[]> StartupReceipts(HostPlatformDbContext db)
    {
        var json = await db.AuditEvents.AsNoTracking().Where(row => row.Category == SeedExecutionEvidence.Category)
            .OrderBy(row => row.CreatedAtUtc).Select(row => row.DetailJson).ToArrayAsync();
        return json.Select(row => JsonSerializer.Deserialize<JsonElement>(row))
            .Where(row => row.GetProperty("entryPoint").GetString() == "api-startup").ToArray();
    }

    private static void AssertBootstrapEffect(JsonElement receipt, int created, int changed, int invalidated, bool noRotation)
    {
        Assert.Equal("partial-producer-observations", receipt.GetProperty("coverageStatus").GetString());
        Assert.Matches("^[a-f0-9]{64}$", receipt.GetProperty("sourceInventorySha256").GetString()!);
        var bootstrap = Assert.Single(receipt.GetProperty("observations").EnumerateArray(),
            row => row.GetProperty("id").GetString() == "OperatorAccountBootstrap");
        var predicates = bootstrap.GetProperty("predicates").EnumerateArray().ToDictionary(
            row => row.GetProperty("id").GetString()!, row => row.GetProperty("value").GetBoolean());
        Assert.False(predicates["development-environment"]);
        Assert.False(predicates["retired-credential"]);
        Assert.True(predicates["bootstrap-requested"]);
        Assert.Equal(created == 0, predicates["enabled-admin-exists"]);
        Assert.DoesNotContain("demo-enabled", predicates.Keys);
        var effects = receipt.GetProperty("credentialEffects");
        Assert.Equal(created, effects.GetProperty("createdAccounts").GetInt32());
        Assert.Equal(changed, effects.GetProperty("changedCredentials").GetInt32());
        Assert.Equal(invalidated, effects.GetProperty("invalidatedSessionGenerations").GetInt32());
        Assert.Equal(noRotation, effects.GetProperty("noCredentialRotation").GetBoolean());
    }

    private static async Task<SortedDictionary<string, string>> OperationalGraph(HostPlatformDbContext db) =>
        new(SeedContractGraph.Capture((await SeedContractGraph.ReadAllAsync(db, default))
                .Where(row => row.Entity is not AuditEvent).ToList(), 2)
            .ToDictionary(row => row.Record.LogicalId, row => SeedContractGraph.Fingerprint(row.Record)));
}
