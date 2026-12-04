using System.Security.Cryptography;
using System.Text.Json;
using HostPlatform.Domain;
using HostPlatform.Infrastructure;
using HostPlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace HostPlatform.Api.Security;

/// <summary>Explicit local-console commands; no HTTP endpoint exposes package contents or login receipts.</summary>
public static class SeedContractCommand
{
    public const int MaxBatchSize = 100;

    public static void ConfigurePostgres(NpgsqlDbContextOptionsBuilder postgres, string? command)
    {
        if (command == "apply") postgres.MaxBatchSize(MaxBatchSize);
    }

    public static async Task<bool> RunAsync(WebApplication app, CancellationToken ct = default)
    {
        var command = app.Configuration["seed-command"];
        var source = SeedArtifactIdentity.Read();
        source.Check(command == "verify-source" || app.Configuration.GetValue<bool>("seed-require-verified-source"),
            app.Configuration["seed-expected-source-commit"], app.Configuration["seed-expected-inventory-sha256"]);
        if (command == null) return false;
        if (command == "verify-source")
        {
            Console.WriteLine(JsonSerializer.Serialize(new { source.SourceCommit, source.SourceInventorySha256,
                verification = "matched-release-inputs" }, SeedContractJson.Options));
            return true;
        }
        if (command is not ("apply" or "export" or "report" or "reset-login"))
            throw new InvalidOperationException("Use apply, export, report, reset-login or verify-source.");
        var path = app.Configuration["seed-directory"] ?? throw new InvalidOperationException("Specify a seed directory.");
        var receiptPath = app.Configuration["seed-receipts"] ?? throw new InvalidOperationException("Specify a private receipt directory.");
        SeedContractFiles.EnsurePrivateDirectory(receiptPath);
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
        if (command == "apply")
        {
            var manifest = SeedContractFiles.ReadManifest(path);
            // Migrations manage their own transactions. A session lock covers the baseline check and migration,
            // then the existing import transaction takes the same advisory key on this open connection.
            await db.Database.OpenConnectionAsync(ct);
            var locked = false;
            try
            {
                await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_lock(764622613901)", ct);
                locked = true;
                await DatabaseBaseline.MigrateAsync(db, ct);
                await SeedContractService.ApplyAsync(db, manifest, path,
                    token => ProvisionAsync(db, manifest.InteractiveUsername, Path.Combine(receiptPath, "login.json"), false, token), ct);
            }
            finally
            {
                try
                {
                    if (locked) await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_unlock(764622613901)", CancellationToken.None);
                }
                finally { await db.Database.CloseConnectionAsync(); }
            }
        }
        else if (command == "export") await SeedContractService.ExportAsync(db, path, ct);
        else if (command == "reset-login")
        {
            if (!Guid.TryParse(app.Configuration["seed-reset-id"], out var request) || request == Guid.Empty)
                throw new InvalidOperationException("Specify a stable nonzero seed reset request UUID.");
            await ResetAsync(db, request, receiptPath, ct);
        }
        var report = await SeedContractService.ReportAsync(db, ct);
        foreach (var execution in report.ExecutionReceipts)
        {
            var evidencePath = Path.Combine(receiptPath, "executions", execution.RunId.ToString("D") + ".json");
            var json = SeedContractJson.Serialize(execution);
            if (File.Exists(evidencePath) && File.ReadAllText(evidencePath) != json)
                throw new InvalidOperationException("Existing seed execution evidence differs; no receipt was overwritten.");
            if (!File.Exists(evidencePath)) SeedContractFiles.WritePrivate(evidencePath, json);
        }
        var reportJson = SeedContractJson.Serialize(report);
        SeedContractFiles.WritePrivate(Path.Combine(receiptPath, "seed-report.json"), reportJson);
        Console.WriteLine(reportJson);
        return true;
    }

    public sealed record LoginReceipt(int SchemaVersion, string Username, string Password);

    public static async Task ProvisionAsync(HostPlatformDbContext db, string username, string path, bool reset,
        CancellationToken ct = default)
    {
        LoginReceipt receipt;
        if (File.Exists(path))
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("Login receipt cannot be linked.");
            if (!OperatingSystem.IsWindows() && (File.GetUnixFileMode(path) &
                (UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
                 UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute)) != 0)
                throw new InvalidOperationException("Existing login receipt must have private file permissions.");
            receipt = JsonSerializer.Deserialize<LoginReceipt>(File.ReadAllText(path), SeedContractJson.Options)
                ?? throw new InvalidOperationException("Invalid login receipt.");
            if (receipt.SchemaVersion != 1 || receipt.Username != username || receipt.Password.Length < 32)
                throw new InvalidOperationException("Login receipt does not match the declared operator.");
        }
        else
        {
            receipt = new(1, username, Convert.ToHexString(RandomNumberGenerator.GetBytes(24)));
            SeedContractFiles.WritePrivate(path, SeedContractJson.Serialize(receipt));
        }
        var user = await db.OperatorAccounts.SingleOrDefaultAsync(row => row.Username == username, ct);
        if (user == null)
        {
            if (reset) throw new InvalidOperationException("The declared operator is missing.");
            user = new OperatorAccount { Username = username, DisplayName = "Lab administrator", Role = OperatorRole.Admin };
            db.Add(user);
        }
        else if (!reset && user.PasswordHash.Length != 0 && !OperatorPassword.Verify(receipt.Password, user.PasswordHash))
            throw new InvalidOperationException("Interactive credential differs; use explicit reset-login.");
        if (reset || user.PasswordHash.Length == 0)
        {
            user.PasswordHash = OperatorPassword.Hash(receipt.Password);
            if (reset) user.SessionGeneration++;
            await db.SaveChangesAsync(ct);
        }
    }

    public static async Task ResetAsync(HostPlatformDbContext db, Guid request, string receipts, CancellationToken ct = default)
    {
        if (request == Guid.Empty) throw new InvalidOperationException("A nonzero credential reset request is required.");
        if (db.ChangeTracker.HasChanges()) throw new InvalidOperationException("Finish pending changes before resetting the declared login.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(764622613901)", ct);
        var installed = await SeedContractService.FindAsync(db, ct) ?? throw new InvalidOperationException("No seed ownership is installed.");
        var state = installed.State;
        if (state.CredentialResetIds.Contains(request) && state.LastCredentialResetId != request)
            throw new InvalidOperationException("Reset request was superseded; choose a new request UUID.");
        var receipt = Path.Combine(receipts, "login-resets", request.ToString("D") + ".json");
        if (state.LastCredentialResetId != request)
        {
            await ProvisionAsync(db, state.InteractiveUsername, receipt, true, ct);
            state.LastCredentialResetId = request;
            state.CredentialResetIds.Add(request);
            installed.Marker.DetailJson = SeedContractJson.Serialize(state);
            await db.SaveChangesAsync(ct);
        }
        else if (!File.Exists(receipt)) throw new InvalidOperationException("Committed reset receipt is missing; choose a new request UUID.");
        await transaction.CommitAsync(ct);
        SeedContractFiles.WritePrivate(Path.Combine(receipts, "login.json"), File.ReadAllText(receipt));
    }
}
