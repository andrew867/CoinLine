using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using HostPlatform.Domain;
using HostPlatform.Infrastructure.Persistence;
using HostPlatform.Protocols.Ncc;
using HostPlatform.Protocols.Tables;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HostPlatform.Tests.Integration;

internal sealed class NativeCraftTechnicianFact : FactAttribute
{
    internal const string DirectoryVariable = "COINLINE_NATIVE_TECHNICIAN_RUN_DIR";
    internal const string SettingsVariable = "COINLINE_NATIVE_TECHNICIAN_SETTINGS_FILE";

    public NativeCraftTechnicianFact()
    {
        if (new[] { DirectoryVariable, SettingsVariable, PostgresIntegrationFact.ConnectionVariable }.Any(variable =>
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable))))
            Skip = "Requires isolated PostgreSQL and independently configured synthetic technician bench settings.";
    }
}

[Collection("PostgreSQL integration")]
public sealed class NativeCraftTechnicianBenchTests
{
    [NativeCraftTechnicianFact]
    public async Task Actual_maintenance_entry_is_attributed_and_identifier_is_not_retained()
    {
        var directory = Environment.GetEnvironmentVariable(NativeCraftTechnicianFact.DirectoryVariable)!;
        Assert.True(Directory.Exists(directory));
        Assert.Empty(Directory.EnumerateFileSystemEntries(directory));
        using var settings = JsonDocument.Parse(await File.ReadAllTextAsync(
            Environment.GetEnvironmentVariable(NativeCraftTechnicianFact.SettingsVariable)!));
        var wire = settings.RootElement.GetProperty("line").GetString()!;
        var identifier = settings.RootElement.GetProperty("pin").GetString()!;
        Assert.True(Regex.IsMatch(wire, @"^(?:202|709)55501[0-9]{2}$"), "Use an independent fictional terminal.");
        Assert.True(Regex.IsMatch(identifier, @"^[0-9]{5}$"), "Expected a configured synthetic reported identity.");

        var probe = new TcpListener(IPAddress.Loopback, 0); probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
        var apiKey = Guid.NewGuid().ToString("N");
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(web => web.UseEnvironment("Production")
            .UseSetting("Security:OperatorTokenKey", TestOperatorAuthentication.SigningKey)
            .UseSetting("Security:CraftIdentifierKey", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)))
            .UseSetting("Security:Mode", "ApiKey").UseSetting("Security:ApiKeys:0", apiKey)
            .UseSetting("ConnectionStrings:Default", Environment.GetEnvironmentVariable(PostgresIntegrationFact.ConnectionVariable))
            .UseSetting("Ncc:BindAddress", "127.0.0.1").UseSetting("Ncc:Port", port.ToString())
            .UseSetting("Ncc:MaxConcurrentConnections", "2").UseSetting("Ncc:IdleTimeoutSeconds", "180")
            .UseSetting("SipModem:Enabled", "false").UseSetting("CardPayments:ShadyBankAuthorization:Enabled", "false")
            .UseSetting("CardPayments:LabAuthorization:Enabled", "false")
            .UseSetting("Observability:MetricsEnabled", "false").UseSetting("Platform:Seed:EnableDemoData", "false"));
        using var client = TestOperatorAuthentication.CreateAuthenticatedClient(factory);
        client.DefaultRequestHeaders.Add("X-API-Key", apiKey);
        var profile = new FirmwareVersion { Label = "Independent earlier service bench", TableProfileId = FirmwareTableProfiles.MultiPay200 };
        var terminal = new Terminal { DisplayName = "Independent service bench", TerminalIdHex = wire,
            FirmwareVersion = profile, TerminalFamilyId = "mtr19-multipay", Site = new Site { Name = "Fixture site", Code = "NATIVETECH",
                Customer = new Customer { Name = "Fixture customer", Code = "NATIVETECH" } } };
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            Assert.True(db.Database.IsNpgsql()); Assert.False(await db.Terminals.AnyAsync());
            db.AddRange(profile, terminal); await db.SaveChangesAsync();
        }
        using var create = await client.PostAsJsonAsync("/api/technicians", new { displayName = "Bench technician", reportedIdentifier = identifier });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var created = await create.Content.ReadFromJsonAsync<JsonElement>();
        var tech = created.GetProperty("id").GetGuid();
        Assert.True(created.GetProperty("hasIdentifier").GetBoolean());
        Assert.False(created.TryGetProperty("reportedIdentifier", out _));
        Assert.False(created.TryGetProperty("identifierFingerprint", out _));
        Write("ready.json", new { port, terminalId = terminal.Id, technicianId = tech });

        var deadline = DateTime.UtcNow.AddMinutes(20);
        while (DateTime.UtcNow < deadline)
        {
            Assert.False(File.Exists(Path.Combine(directory, "stop.ready")), "Bench stopped by operator.");
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            var reports = await db.CraftMaintenanceAttributions.AsNoTracking().Include(row => row.Transaction)
                .Where(row => row.Transaction!.TerminalId == terminal.Id).ToArrayAsync();
            Assert.All(reports, row => Assert.True(row.Transaction!.RawPayload.Length == 3, "Maintenance payload must contain only type and opcode."));
            var entry = reports.OrderBy(row => row.Transaction!.CapturedAtUtc).FirstOrDefault(row => row.TechnicianId == tech && row.MatchStatus == "matched" &&
                row.Transaction!.RawPayload.SequenceEqual(new byte[] { 6, 0xE4, 3 }));
            Write("progress.json", new { reports = reports.Length, matched = reports.Count(row => row.MatchStatus == "matched"),
                confirmedEntry = entry != null });
            if (entry?.Transaction!.NccSessionId is { } sessionId)
            {
                var session = await db.NccSessions.AsNoTracking().SingleAsync(row => row.Id == sessionId);
                var frames = await db.NccSessionFrames.AsNoTracking().Where(row => row.NccSessionId == sessionId).ToArrayAsync();
                if (session.EndedAtUtc != null && frames.Any(frame => !frame.SentByHost && ((frame.LinkControl ?? 0) & NccControl.Clr) != 0))
                {
                    Assert.Contains(frames, frame => !frame.SentByHost && frame.RawBytes.Length == 0 && frame.WireLength > 6);
                    Assert.Equal("Bench technician", entry.DisplayNameSnapshot);
                    var activity = await client.GetFromJsonAsync<JsonElement>($"/api/technicians/activity?technicianId={tech}");
                    var row = Assert.Single(activity.GetProperty("items").EnumerateArray(), item => item.GetProperty("id").GetGuid() == entry.TransactionId);
                    Assert.Equal(terminal.Id, row.GetProperty("terminalId").GetGuid());
                    Assert.Equal("Independent service bench", row.GetProperty("terminalName").GetString());
                    Assert.Equal(996, row.GetProperty("opcode").GetInt32());
                    Assert.Equal("matched", row.GetProperty("matchStatus").GetString());
                    Assert.Equal("Bench technician", row.GetProperty("technicianName").GetString());
                    Assert.False(row.TryGetProperty("reportedIdentifier", out _));
                    Assert.False(row.TryGetProperty("identifierFingerprint", out _));
                    Assert.Empty(await db.DownloadBatches.AsNoTracking().Where(item => item.TerminalId == terminal.Id).ToArrayAsync());
                    Write("observed.json", new { opcode = 996, match = "matched", sessionClosed = true, terminalClear = true,
                        redacted = true, eventId = entry.TransactionId });
                    return;
                }
            }
            await Task.Delay(TimeSpan.FromSeconds(1));
        }
        Assert.Fail("No actual matched maintenance-entry report with normal terminal clear was observed.");

        void Write(string name, object value) => File.WriteAllText(Path.Combine(directory, name),
            JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));
    }
}
