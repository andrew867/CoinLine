using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using HostPlatform.Api.Security;
using HostPlatform.Domain;
using HostPlatform.Infrastructure;
using HostPlatform.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace HostPlatform.Tests.Integration;

[Collection("IntegrationApi")]
public sealed class PostgresCredentialLifecycleTests
{
    [PostgresIntegrationFact]
    public async Task Configured_development_startup_and_restart_preserve_credentials_sessions_and_operational_rows()
    {
        var connection = await CreateDatabase();
        var password = Guid.NewGuid().ToString("N");
        await using var db = Context(connection);
        OperatorAccount original;
        string token;
        string[] business;
        SeedExecutionReceipt firstReceipt;
        await using (var first = Factory(connection, development: true, demo: true, developmentPassword: password))
        {
            using var client = first.CreateClient();
            token = await Login(client, "operator", password);
            original = await db.OperatorAccounts.AsNoTracking().SingleAsync();
            business = await BusinessState(db);
            firstReceipt = await LatestReceipt(db);
            AssertEffects(firstReceipt, new(1, 1, 0, 0, false), password, token, original.PasswordHash);
            AssertPredicate(firstReceipt, "configured-development-credential", true);
        }
        await using var restarted = Factory(connection, development: true, demo: true,
            developmentPassword: Guid.NewGuid().ToString("N"));
        using var after = restarted.CreateClient();
        await Session(after, token, HttpStatusCode.OK);
        await Login(after, "operator", password);
        AssertAccountPreserved(original, await db.OperatorAccounts.AsNoTracking().SingleAsync());
        Assert.Equal(business, await BusinessState(db));
        var receipts = await Receipts(db);
        Assert.Contains(receipts, receipt => receipt.RunId == firstReceipt.RunId &&
            SeedContractJson.Serialize(receipt) == SeedContractJson.Serialize(firstReceipt));
        AssertEffects(Assert.Single(receipts, receipt => receipt.RunId != firstReceipt.RunId), new(0, 0, 0, 0, true), password, token);
    }

    [PostgresIntegrationFact]
    public async Task Generated_development_credential_is_delivered_once_and_survives_real_login_and_restart()
    {
        var connection = await CreateDatabase();
        await using var db = Context(connection);
        var originalOutput = Console.Out;
        var privateOutput = new PrivateGeneratedCredentialOutput(originalOutput);
        Console.SetOut(privateOutput);
        try
        {
            OperatorAccount original;
            string token;
            string[] business;
            await using (var first = Factory(connection, development: true, demo: true))
            {
                using var client = first.CreateClient();
                Assert.Equal(1, privateOutput.Deliveries);
                Assert.NotNull(privateOutput.Password);
                token = await Login(client, "operator", privateOutput.Password!);
                original = await db.OperatorAccounts.AsNoTracking().SingleAsync();
                business = await BusinessState(db);
                AssertEffects(await LatestReceipt(db), new(1, 1, 0, 0, false), privateOutput.Password!, token, original.PasswordHash);
                AssertPredicate(await LatestReceipt(db), "configured-development-credential", false);
            }
            await using var restarted = Factory(connection, development: true, demo: true);
            using var after = restarted.CreateClient();
            await Session(after, token, HttpStatusCode.OK);
            await Login(after, "operator", privateOutput.Password!);
            Assert.Equal(1, privateOutput.Deliveries);
            AssertAccountPreserved(original, await db.OperatorAccounts.AsNoTracking().SingleAsync());
            Assert.Equal(business, await BusinessState(db));
            AssertEffects(await LatestReceipt(db), new(0, 0, 0, 0, true), privateOutput.Password!, token);
        }
        finally { Console.SetOut(originalOutput); }
    }

    [PostgresIntegrationFact]
    public async Task Retired_development_credential_rotates_once_and_rejects_the_real_prior_password_and_session()
    {
        var connection = await CreateDatabase();
        await using var db = Context(connection);
        var replacement = Guid.NewGuid().ToString("N");
        OperatorAccount retired;
        string token;
        string[] business;
        await using (var first = Factory(connection, development: true, demo: true,
            developmentPassword: Guid.NewGuid().ToString("N")))
        {
            using var client = first.CreateClient();
            retired = await InstallRetiredFixture(db);
            token = await Login(client, "operator", "lab-operator");
            await Session(client, token, HttpStatusCode.OK);
            business = await BusinessState(db);
        }
        OperatorAccount current;
        string replacementToken;
        await using (var recovered = Factory(connection, development: true, demo: true, developmentPassword: replacement))
        {
            using var after = recovered.CreateClient();
            await Session(after, token, HttpStatusCode.Unauthorized);
            await LoginRejected(after, "operator", "lab-operator");
            replacementToken = await Login(after, "operator", replacement);
            current = await db.OperatorAccounts.AsNoTracking().SingleAsync();
            Assert.Equal(retired.Id, current.Id);
            Assert.Equal(retired.SessionGeneration + 1, current.SessionGeneration);
            Assert.True(current.Enabled);
            Assert.Equal(business, await BusinessState(db));
            AssertEffects(await LatestReceipt(db), new(0, 1, 1, 0, false), replacement, token, current.PasswordHash);
            AssertPredicate(await LatestReceipt(db), "retired-credential", true);
        }
        await using var repeat = Factory(connection, development: true, demo: true, developmentPassword: replacement);
        using var again = repeat.CreateClient();
        await Session(again, replacementToken, HttpStatusCode.OK);
        await Session(again, token, HttpStatusCode.Unauthorized);
        AssertAccountPreserved(current, await db.OperatorAccounts.AsNoTracking().SingleAsync());
        Assert.Equal(business, await BusinessState(db));
        AssertEffects(await LatestReceipt(db), new(0, 0, 0, 0, true), replacement, token, replacementToken);
    }

    [PostgresIntegrationFact]
    public async Task Production_refuses_retired_only_startup_then_replaces_and_revokes_once_without_business_changes()
    {
        var connection = await CreateDatabase();
        await using var db = Context(connection);
        OperatorAccount retired;
        string oldToken;
        string[] business;
        await using (var first = Factory(connection, development: true, demo: true,
            developmentPassword: Guid.NewGuid().ToString("N")))
        {
            using var client = first.CreateClient();
            retired = await InstallRetiredFixture(db);
            oldToken = await Login(client, "operator", "lab-operator");
            business = await BusinessState(db);
        }
        await using (var refused = Factory(connection))
        {
            var error = Assert.ThrowsAny<Exception>(() => refused.CreateClient());
            Assert.Contains("Configure an explicit replacement", error.ToString(), StringComparison.Ordinal);
        }
        AssertAccountPreserved(retired, await db.OperatorAccounts.AsNoTracking().SingleAsync());
        Assert.Equal(business, await BusinessState(db));
        AssertEffects(await LatestReceipt(db, failed: true), new(0, 0, 0, 0, true), oldToken);
        var password = Guid.NewGuid().ToString("N");
        var username = "replacement-" + Guid.NewGuid().ToString("N");
        OperatorAccount replacement;
        string newToken;
        await using (var recovered = Factory(connection, username: username, password: password))
        {
            using var client = recovered.CreateClient();
            await Session(client, oldToken, HttpStatusCode.Unauthorized);
            await LoginRejected(client, "operator", "lab-operator");
            newToken = await Login(client, username, password);
            replacement = await db.OperatorAccounts.AsNoTracking().SingleAsync(row => row.Username == username);
            var disabled = await db.OperatorAccounts.AsNoTracking().SingleAsync(row => row.Id == retired.Id);
            Assert.False(disabled.Enabled);
            Assert.Equal(retired.SessionGeneration + 1, disabled.SessionGeneration);
            Assert.Equal(business, await BusinessState(db));
            AssertEffects(await LatestReceipt(db), new(1, 1, 1, 1, false), oldToken, newToken, password);
        }
        await using var repeat = Factory(connection, username: username, password: password);
        using var again = repeat.CreateClient();
        await Session(again, newToken, HttpStatusCode.OK);
        await Session(again, oldToken, HttpStatusCode.Unauthorized);
        AssertAccountPreserved(replacement, await db.OperatorAccounts.AsNoTracking().SingleAsync(row => row.Id == replacement.Id));
        Assert.Equal(retired.SessionGeneration + 1,
            (await db.OperatorAccounts.AsNoTracking().SingleAsync(row => row.Id == retired.Id)).SessionGeneration);
        Assert.Equal(business, await BusinessState(db));
        AssertEffects(await LatestReceipt(db), new(0, 0, 0, 0, true), password, oldToken, newToken);
    }

    [PostgresIntegrationFact]
    public async Task Invalid_bootstrap_names_and_existing_name_collision_refuse_without_changing_persisted_accounts()
    {
        foreach (var username in new[] { "x", "operator", " leading", "trailing ", "line\nbreak", new string('x', 65), "occupied-admin" })
        {
            var connection = await CreateDatabase();
            await using var db = Context(connection);
            await DatabaseBaseline.MigrateAsync(db);
            var occupied = new OperatorAccount { Username = "occupied-admin", DisplayName = "Fixture account",
                PasswordHash = OperatorPassword.Hash(Guid.NewGuid().ToString("N")), Role = OperatorRole.Operator };
            db.OperatorAccounts.Add(occupied);
            await db.SaveChangesAsync();
            var before = await db.OperatorAccounts.AsNoTracking().SingleAsync();
            var business = await BusinessState(db);
            var password = Guid.NewGuid().ToString("N");
            await using var refused = Factory(connection, username: username, password: password);
            var error = Assert.ThrowsAny<Exception>(() => refused.CreateClient());
            Assert.Contains(username == "occupied-admin" ? "already in use" : "explicit bootstrap administrator username", error.ToString(), StringComparison.Ordinal);
            AssertAccountPreserved(before, await db.OperatorAccounts.AsNoTracking().SingleAsync());
            Assert.Equal(business, await BusinessState(db));
            AssertEffects(await LatestReceipt(db, failed: true), new(0, 0, 0, 0, true), password);
        }
    }

    [PostgresIntegrationFact]
    public async Task Production_without_bootstrap_and_demo_disabled_development_create_no_implicit_account()
    {
        foreach (var development in new[] { false, true })
        {
            var connection = await CreateDatabase();
            await using var db = Context(connection);
            await using var factory = Factory(connection, development: development);
            using var client = factory.CreateClient();
            Assert.Empty(await db.OperatorAccounts.AsNoTracking().ToArrayAsync());
            await LoginRejected(client, "operator", "lab-operator");
            var receipt = await LatestReceipt(db);
            AssertEffects(receipt, new(0, 0, 0, 0, true));
            AssertPredicate(receipt, "bootstrap-requested", false);
            if (development) AssertPredicate(receipt, "demo-enabled", false);
        }
    }

    [PostgresIntegrationFact]
    public async Task Existing_administrator_ignores_one_time_bootstrap_settings_and_keeps_the_actual_session()
    {
        var connection = await CreateDatabase();
        await using var db = Context(connection);
        var username = "initial-" + Guid.NewGuid().ToString("N");
        var password = Guid.NewGuid().ToString("N");
        string token;
        OperatorAccount before;
        string[] business;
        await using (var first = Factory(connection, username: username, password: password))
        {
            using var client = first.CreateClient();
            token = await Login(client, username, password);
            before = await db.OperatorAccounts.AsNoTracking().SingleAsync();
            business = await BusinessState(db);
        }
        await using var repeat = Factory(connection, username: "ignored-replacement", password: "short");
        using var again = repeat.CreateClient();
        await Session(again, token, HttpStatusCode.OK);
        await Login(again, username, password);
        AssertAccountPreserved(before, await db.OperatorAccounts.AsNoTracking().SingleAsync());
        Assert.Equal(business, await BusinessState(db));
        AssertEffects(await LatestReceipt(db), new(0, 0, 0, 0, true), password, token);
        AssertPredicate(await LatestReceipt(db), "enabled-admin-exists", true);
    }

    [PostgresIntegrationFact]
    public async Task Unavailable_failure_evidence_sink_preserves_the_original_startup_error_and_uncommitted_account_state()
    {
        foreach (var failAccountWrite in new[] { false, true })
        {
            var connection = await CreateDatabase();
            await using var db = Context(connection);
            await DatabaseBaseline.MigrateAsync(db);
            // Sequences retain attempted-write counts across the rejected
            // transactions, independently of the application's error receipt.
            await db.Database.ExecuteSqlRawAsync("""
                CREATE SEQUENCE lifecycle_account_attempts;
                CREATE SEQUENCE lifecycle_evidence_attempts;
                ALTER TABLE "OperatorAccounts" ADD CONSTRAINT lifecycle_account_refusal
                  CHECK ("Username" <> 'refused-admin' OR nextval('lifecycle_account_attempts') = 0);
                ALTER TABLE "AuditEvents" ADD CONSTRAINT lifecycle_evidence_refusal
                  CHECK ("Category" <> 'seed-execution' OR nextval('lifecycle_evidence_attempts') = 0);
                """);
            await using var factory = Factory(connection, username: "refused-admin",
                password: failAccountWrite ? Guid.NewGuid().ToString("N") : "short");
            var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
            Assert.Contains(failAccountWrite ? "lifecycle_account_refusal" : "at least 12 characters", error.ToString(), StringComparison.Ordinal);
            Assert.DoesNotContain("lifecycle_evidence_refusal", error.ToString(), StringComparison.Ordinal);
            Assert.Empty(await db.OperatorAccounts.AsNoTracking().ToArrayAsync());
            Assert.Empty(await db.AuditEvents.AsNoTracking().ToArrayAsync());
            var accountAttempts = await db.Database.SqlQueryRaw<long>(
                "SELECT CASE WHEN is_called THEN last_value ELSE 0 END AS \"Value\" FROM lifecycle_account_attempts").SingleAsync();
            var evidenceAttempts = await db.Database.SqlQueryRaw<long>(
                "SELECT CASE WHEN is_called THEN last_value ELSE 0 END AS \"Value\" FROM lifecycle_evidence_attempts").SingleAsync();
            Assert.Equal(failAccountWrite ? 1L : 0L, accountAttempts);
            Assert.Equal(1L, evidenceAttempts);
        }
    }

    [PostgresIntegrationFact]
    public async Task Explicit_reset_replays_once_refuses_missing_committed_receipt_and_rejects_superseded_requests()
    {
        var connection = await CreateDatabase();
        await using var db = Context(connection);
        await DatabaseBaseline.MigrateAsync(db);
        var directory = Path.Combine(Path.GetTempPath(), "coinline-credential-lifecycle", Guid.NewGuid().ToString("N"));
        SeedContractFiles.EnsurePrivateDirectory(directory);
        var manifest = new SeedContractManifest { GraphIdentityVersion = 2 };
        await SeedContractService.ApplyAsync(db, manifest, directory,
            ct => SeedContractCommand.ProvisionAsync(db, manifest.InteractiveUsername, Path.Combine(directory, "login.json"), false, ct));
        var originalLogin = ReadLogin();
        await using var host = Factory(connection);
        using var client = host.CreateClient();
        var originalToken = await Login(client, originalLogin.Username, originalLogin.Password);
        var originalAccount = await db.OperatorAccounts.AsNoTracking().SingleAsync();
        var business = await BusinessState(db);
        var before = await SeedContractService.ReportAsync(db);
        var firstRequest = Guid.NewGuid();
        db.ChangeTracker.Clear();
        await SeedContractCommand.ResetAsync(db, firstRequest, directory);
        var firstLogin = ReadLogin();
        await LoginRejected(client, originalLogin.Username, originalLogin.Password);
        await Session(client, originalToken, HttpStatusCode.Unauthorized);
        var firstToken = await Login(client, firstLogin.Username, firstLogin.Password);
        var firstAccount = await db.OperatorAccounts.AsNoTracking().SingleAsync();
        Assert.Equal(originalAccount.Id, firstAccount.Id);
        Assert.Equal(originalAccount.SessionGeneration + 1, firstAccount.SessionGeneration);
        Assert.Equal(business, await BusinessState(db));

        db.ChangeTracker.Clear();
        await SeedContractCommand.ResetAsync(db, firstRequest, directory);
        AssertAccountPreserved(firstAccount, await db.OperatorAccounts.AsNoTracking().SingleAsync());
        await Session(client, firstToken, HttpStatusCode.OK);

        var receiptPath = Path.Combine(directory, "login-resets", firstRequest.ToString("D") + ".json");
        var heldReceipt = receiptPath + ".retained";
        File.Move(receiptPath, heldReceipt);
        var marker = (await SeedContractService.FindAsync(db, default))!.Value.Marker.DetailJson;
        db.ChangeTracker.Clear();
        var missing = await Assert.ThrowsAsync<InvalidOperationException>(() => SeedContractCommand.ResetAsync(db, firstRequest, directory));
        Assert.Contains("Committed reset receipt is missing", missing.Message, StringComparison.Ordinal);
        AssertAccountPreserved(firstAccount, await db.OperatorAccounts.AsNoTracking().SingleAsync());
        Assert.True(marker == (await SeedContractService.FindAsync(db, default))!.Value.Marker.DetailJson,
            "A missing committed receipt changed reset ownership.");
        await Session(client, firstToken, HttpStatusCode.OK);
        Assert.True(File.Exists(heldReceipt), "The retained private receipt was lost.");
        Assert.True(SeedContractJson.Serialize(firstLogin) == SeedContractJson.Serialize(ReadLogin()),
            "A refused replay changed the delivered credential receipt.");

        var secondRequest = Guid.NewGuid();
        var mainReceipt = Path.Combine(directory, "login.json");
        File.Move(mainReceipt, Path.Combine(directory, "login-before-delivery-failure.json"));
        Directory.CreateDirectory(mainReceipt);
        db.ChangeTracker.Clear();
        var deliveryError = await Record.ExceptionAsync(() => SeedContractCommand.ResetAsync(db, secondRequest, directory));
        Assert.True(deliveryError is IOException or UnauthorizedAccessException,
            "The controlled post-commit private-file delivery failure was not reached.");
        var committedReceipt = Path.Combine(directory, "login-resets", secondRequest.ToString("D") + ".json");
        Assert.True(File.Exists(committedReceipt), "The committed request's private receipt was not retained.");
        var secondLogin = JsonSerializer.Deserialize<SeedContractCommand.LoginReceipt>(
            File.ReadAllText(committedReceipt), SeedContractJson.Options)!;
        await LoginRejected(client, firstLogin.Username, firstLogin.Password);
        await Session(client, firstToken, HttpStatusCode.Unauthorized);
        var secondToken = await Login(client, secondLogin.Username, secondLogin.Password);
        var secondAccount = await db.OperatorAccounts.AsNoTracking().SingleAsync();
        Assert.Equal(originalAccount.Id, secondAccount.Id);
        Assert.Equal(originalAccount.SessionGeneration + 2, secondAccount.SessionGeneration);
        // Preserve the empty fault directory; no receipt or run tree is removed.
        var retainedDirectory = Path.GetFullPath(Path.Combine(directory, "retained-delivery-fault-directory"));
        var privateRoot = Path.GetFullPath(directory) + Path.DirectorySeparatorChar;
        Assert.StartsWith(privateRoot, Path.GetFullPath(mainReceipt), StringComparison.Ordinal);
        Assert.StartsWith(privateRoot, retainedDirectory, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFileSystemEntries(mainReceipt));
        Directory.Move(mainReceipt, retainedDirectory);
        db.ChangeTracker.Clear();
        await SeedContractCommand.ResetAsync(db, secondRequest, directory);
        AssertAccountPreserved(secondAccount, await db.OperatorAccounts.AsNoTracking().SingleAsync());
        Assert.True(SeedContractJson.Serialize(secondLogin) == SeedContractJson.Serialize(ReadLogin()),
            "Replay did not deliver the exact committed credential receipt.");
        await Session(client, secondToken, HttpStatusCode.OK);
        db.ChangeTracker.Clear();
        var superseded = await Assert.ThrowsAsync<InvalidOperationException>(() => SeedContractCommand.ResetAsync(db, firstRequest, directory));
        Assert.Contains("superseded", superseded.Message, StringComparison.Ordinal);
        AssertAccountPreserved(secondAccount, await db.OperatorAccounts.AsNoTracking().SingleAsync());
        await Session(client, secondToken, HttpStatusCode.OK);
        Assert.Equal(business, await BusinessState(db));
        var after = await SeedContractService.ReportAsync(db);
        Assert.Empty(after.Drift);
        Assert.Equal(before.Mappings, after.Mappings);
        Assert.Equal(before.Payloads, after.Payloads);

        SeedContractCommand.LoginReceipt ReadLogin() => JsonSerializer.Deserialize<SeedContractCommand.LoginReceipt>(
            File.ReadAllText(Path.Combine(directory, "login.json")), SeedContractJson.Options)!;
    }

    private static async Task<OperatorAccount> InstallRetiredFixture(HostPlatformDbContext db)
    {
        // Retained credential setup happens before the restart under test.
        var account = await db.OperatorAccounts.SingleAsync(row => row.Username == "operator");
        account.PasswordHash = OperatorPassword.Hash("lab-operator");
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return await db.OperatorAccounts.AsNoTracking().SingleAsync(row => row.Username == "operator");
    }

    private static void AssertAccountPreserved(OperatorAccount before, OperatorAccount after)
    {
        Assert.Equal(before.Id, after.Id);
        Assert.Equal(before.Username, after.Username);
        Assert.Equal(before.Enabled, after.Enabled);
        Assert.Equal(before.Role, after.Role);
        Assert.Equal(before.SessionGeneration, after.SessionGeneration);
        Assert.True(before.PasswordHash == after.PasswordHash, "The persisted credential changed unexpectedly.");
    }

    private static async Task<string[]> BusinessState(HostPlatformDbContext db) =>
        (await SeedContractGraph.ReadAllAsync(db, default))
        .Where(row => row.Entity is not OperatorAccount && !SeedContractGraph.IsOwnership(row))
        .Select(row => row.Name + ":" + SeedContractJson.Hash(new { row.RuntimeId,
            Values = row.Type.GetProperties().ToDictionary(property => property.Name, property => row.Read(property.Name)) }))
        .Order(StringComparer.Ordinal).ToArray();

    private static async Task<SeedExecutionReceipt[]> Receipts(HostPlatformDbContext db) =>
        (await db.AuditEvents.AsNoTracking().Where(row => row.Category == SeedExecutionEvidence.Category)
            .OrderBy(row => row.CreatedAtUtc).Select(row => row.DetailJson).ToArrayAsync())
        .Select(json => JsonSerializer.Deserialize<SeedExecutionReceipt>(json, SeedContractJson.Options)!).ToArray();

    private static async Task<SeedExecutionReceipt> LatestReceipt(HostPlatformDbContext db, bool failed = false) =>
        (await Receipts(db)).Last(receipt => receipt.EntryPoint == (failed ? "api-startup-failed" : "api-startup"));

    private static void AssertEffects(SeedExecutionReceipt receipt, SeedCredentialEffects effects, params string[] protectedValues)
    {
        SeedExecutionEvidence.Validate(receipt);
        Assert.Equal(effects, receipt.CredentialEffects);
        Assert.Equal("partial-producer-observations", receipt.CoverageStatus);
        var encoded = SeedContractJson.Serialize(receipt);
        foreach (var value in protectedValues)
            Assert.False(encoded.Contains(value, StringComparison.Ordinal), "A receipt exposed protected credential material.");
    }

    private static void AssertPredicate(SeedExecutionReceipt receipt, string id, bool expected) =>
        Assert.Equal(expected, Assert.Single(Assert.Single(receipt.Observations, row => row.Id == "OperatorAccountBootstrap")
            .Predicates, predicate => predicate.Id == id).Value);

    private static async Task<string> Login(HttpClient client, string username, string password)
    {
        using var response = await client.PostAsJsonAsync("/api/auth/login", new { username, password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
    }

    private static async Task LoginRejected(HttpClient client, string username, string password)
    {
        using var response = await client.PostAsJsonAsync("/api/auth/login", new { username, password });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static async Task Session(HttpClient client, string token, HttpStatusCode expected)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request);
        Assert.Equal(expected, response.StatusCode);
    }

    private static WebApplicationFactory<Program> Factory(string connection, bool development = false, bool demo = false,
        string username = "", string password = "", string developmentPassword = "") =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(web => web
            .UseEnvironment(development ? "Development" : "Production").UseSetting("ConnectionStrings:Default", connection)
            .UseSetting("Security:OperatorTokenKey", TestOperatorAuthentication.SigningKey).UseSetting("Security:Mode", "Token")
            .UseSetting("COINLINE_BOOTSTRAP_ADMIN_USERNAME", username).UseSetting("Security:BootstrapAdminUsername", "")
            .UseSetting("COINLINE_BOOTSTRAP_ADMIN_PASSWORD", password).UseSetting("Security:BootstrapAdminPassword", "")
            .UseSetting("COINLINE_DEV_OPERATOR_PASSWORD", developmentPassword).UseSetting("Security:DevelopmentOperatorPassword", "")
            .UseSetting("Ncc:Listen", "0").UseSetting("IncomingCodeServer:Enabled", "false")
            .UseSetting("Observability:MetricsEnabled", "false").UseSetting("Platform:Seed:EnableDemoData", demo ? "true" : "false"));

    private static HostPlatformDbContext Context(string connection) =>
        new(new DbContextOptionsBuilder<HostPlatformDbContext>().UseNpgsql(connection).Options);

    private static async Task<string> CreateDatabase()
    {
        var builder = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable(PostgresIntegrationFact.ConnectionVariable));
        var name = "credential_lifecycle_" + Guid.NewGuid().ToString("N");
        await using var connection = new NpgsqlConnection(builder.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", connection);
        await command.ExecuteNonQueryAsync();
        builder.Database = name;
        return builder.ConnectionString;
    }

    private sealed class PrivateGeneratedCredentialOutput(TextWriter original) : TextWriter
    {
        private const string Prefix = "Development operator password (shown only when created or rotated): ";
        public int Deliveries { get; private set; }
        public string? Password { get; private set; }
        public override Encoding Encoding => original.Encoding;
        public override void Write(char value) => original.Write(value);
        public override void WriteLine(string? value)
        {
            if (value?.StartsWith(Prefix, StringComparison.Ordinal) == true)
            {
                Deliveries++;
                Password = value[Prefix.Length..];
            }
            else original.WriteLine(value);
        }
    }
}
