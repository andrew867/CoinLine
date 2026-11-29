using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using HostPlatform.Domain;
using HostPlatform.Infrastructure.Persistence;
using HostPlatform.Infrastructure.Tables;
using HostPlatform.Infrastructure.Uploads;
using HostPlatform.Protocols.Dlog;
using HostPlatform.Protocols.Ncc;
using HostPlatform.Protocols.Tables;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HostPlatform.Tests.Integration;

internal sealed class NativeGraphicalUsagePeriodFact : FactAttribute
{
    internal const string DirectoryVariable = "COINLINE_NATIVE_GRAPHICAL_USAGE_PERIOD_RUN_DIR";
    internal const string BatchVariable = "COINLINE_NATIVE_GRAPHICAL_USAGE_PERIOD_BATCH_ID";

    public NativeGraphicalUsagePeriodFact()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DirectoryVariable)) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(BatchVariable)) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(PostgresIntegrationFact.ConnectionVariable)))
            Skip = "Requires a retained isolated graphical menu database and an independently operated native terminal.";
    }
}

[Collection("PostgreSQL integration")]
public sealed class NativeGraphicalUsagePeriodBenchTests
{
    private sealed record SessionLink(Guid NccSessionId);
    private sealed record ObservedReport(Guid UploadId, Guid SessionId, DlogTerminalStatisticsWire.Report Report);

    [NativeGraphicalUsagePeriodFact]
    public async Task Menu_usage_is_reported_after_an_actual_selected_collection_configuration_refresh()
    {
        var directory = Environment.GetEnvironmentVariable(NativeGraphicalUsagePeriodFact.DirectoryVariable)!;
        var batchId = Guid.Parse(Environment.GetEnvironmentVariable(NativeGraphicalUsagePeriodFact.BatchVariable)!);
        var previousRefreshText = Environment.GetEnvironmentVariable("COINLINE_NATIVE_GRAPHICAL_USAGE_PERIOD_PREVIOUS_REFRESH_ID");
        var previousRefreshId = string.IsNullOrWhiteSpace(previousRefreshText) ? (Guid?)null : Guid.Parse(previousRefreshText);
        var previousDays = previousRefreshId == null ? 1 : 2;
        var nextDays = previousRefreshId == null ? 2 : 1;
        Assert.True(Directory.Exists(directory));
        Assert.Empty(Directory.EnumerateFileSystemEntries(directory));
        var requestedPort = int.TryParse(Environment.GetEnvironmentVariable("COINLINE_NATIVE_GRAPHICAL_USAGE_PERIOD_PORT"), out var fixedPort) ? fixedPort : 0;
        using var probe = new TcpListener(IPAddress.Loopback, requestedPort);
        probe.Start(); var port = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();

        var apiKey = Guid.NewGuid().ToString("N");
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(web => web
            .UseEnvironment("Production").UseSetting("Security:OperatorTokenKey", TestOperatorAuthentication.SigningKey)
            .UseSetting("Security:Mode", "ApiKey").UseSetting("Security:ApiKeys:0", apiKey)
            .UseSetting("ConnectionStrings:Default", Environment.GetEnvironmentVariable(PostgresIntegrationFact.ConnectionVariable))
            .UseSetting("Platform:Seed:EnableDemoData", "false").UseSetting("Observability:MetricsEnabled", "false")
            .UseSetting("Ncc:Listen", "1").UseSetting("Ncc:BindAddress", "127.0.0.1").UseSetting("Ncc:Port", port.ToString())
            .UseSetting("SipModem:Enabled", "false").UseSetting("CardPayments:ShadyBankAuthorization:Enabled", "false")
            .UseSetting("CardPayments:LabAuthorization:Enabled", "false"));
        using var client = TestOperatorAuthentication.CreateAuthenticatedClient(factory);
        client.DefaultRequestHeaders.Add("X-API-Key", apiKey);
        Guid terminalId, definitionId, firmwareVersionId;
        DateTime startedAt;
        var expected = NativeGraphicalMenuBenchTests.BuildRecords();
        var layout = NativeTableLayouts.Find(131, expected[131])!;
        var original = layout.Apply(expected[131], new Dictionary<string, string> { ["statDuration"] = previousDays.ToString() });
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            Assert.True(db.Database.IsNpgsql());
            var terminal = Assert.Single(await db.Terminals.AsNoTracking().ToListAsync());
            Assert.Matches(@"^(?:202|709)55501[0-9]{2}$", terminal.TerminalIdHex);
            terminalId = terminal.Id;
            firmwareVersionId = terminal.FirmwareVersionId!.Value;
            var batch = await db.DownloadBatches.AsNoTracking().Include(row => row.Items)
                .ThenInclude(row => row.TableVersion).ThenInclude(row => row!.TablePayload)
                .SingleAsync(row => row.Id == batchId && row.TerminalId == terminalId);
            Assert.Equal(DownloadBatchStatus.Completed, batch.Status);
            Assert.Equal(expected.Count, batch.Items.Count);
            foreach (var item in batch.Items)
            {
                var payload = TableDistributionService.GetEffectivePayload(item.TableVersion!);
                Assert.Equal(expected[payload[0]], payload);
                Assert.True(item.Succeeded); Assert.Equal("ack", item.LastAckStatus);
            }
            definitionId = Assert.Single(batch.Items, item => TableDistributionService.GetEffectivePayload(item.TableVersion!)[0] == 131)
                .TableVersion!.TableDefinitionId;
            Assert.NotNull(batch.NccSessionId);
            Assert.NotNull((await db.NccSessions.SingleAsync(row => row.Id == batch.NccSessionId)).EndedAtUtc);
            if (previousRefreshId is { } priorId)
            {
                var prior = await db.DownloadBatches.AsNoTracking().Include(row => row.Items).ThenInclude(row => row.TableVersion)
                    .ThenInclude(row => row!.TablePayload).SingleAsync(row => row.Id == priorId && row.TerminalId == terminalId);
                Assert.Equal(DownloadBatchStatus.Completed, prior.Status);
                var priorItem = Assert.Single(prior.Items);
                Assert.True(priorItem.Succeeded); Assert.Equal("ack", priorItem.LastAckStatus);
                Assert.Equal(original, TableDistributionService.GetEffectivePayload(priorItem.TableVersion!));
                Assert.NotNull(prior.NccSessionId);
                Assert.NotNull((await db.NccSessions.SingleAsync(row => row.Id == prior.NccSessionId)).EndedAtUtc);
            }
            Assert.False(await db.NccSessions.AnyAsync(row => row.Status == NccSessionStatus.Active));
            Assert.False(await db.DownloadBatches.AnyAsync(row => row.Status == DownloadBatchStatus.Pending || row.Status == DownloadBatchStatus.Running));
            startedAt = DateTime.UtcNow;
        }
        Write("ready-period.json", new { port, batchId, previousRefreshId, previousDays, startedAt });

        // The operator exercises the physical menu before selecting a normal
        // new configuration to observe whether the existing reporting interval
        // closes. No usage counters or terminal clock are written here.
        var inputDeadline = startedAt.AddMinutes(6);
        while (!File.Exists(Path.Combine(directory, "refresh.ready")) && DateTime.UtcNow < inputDeadline)
        {
            Assert.False(File.Exists(Path.Combine(directory, "finish.ready")), "Native bench stopped before refresh.");
            await Task.Delay(TimeSpan.FromSeconds(1));
        }
        Assert.True(File.Exists(Path.Combine(directory, "refresh.ready")), "No operator refresh gate was received.");
        var refreshed = layout.Apply(original, new Dictionary<string, string> { ["statDuration"] = nextDays.ToString() });
        Assert.Equal(previousDays, original[1]); Assert.Equal(0, original[2]);
        Assert.Equal(nextDays, refreshed[1]); Assert.Equal(0, refreshed[2]);
        Assert.Equal(original.AsSpan(3).ToArray(), refreshed.AsSpan(3).ToArray());
        Guid refreshBatchId;
        Guid[] previousUploads;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            var tables = scope.ServiceProvider.GetRequiredService<TableDistributionService>();
            var set = new TableSet { Name = "Independent graphical period refresh", TargetFirmwareVersionId = firmwareVersionId };
            db.Add(set); await db.SaveChangesAsync();
            var version = await tables.UpsertVersionAsync(set.Id, definitionId, previousRefreshId == null ? 2 : 3, refreshed, 1, null, CancellationToken.None);
            Assert.True(version.ValidationPassed);
            set.Status = TableSetStatus.Published; await db.SaveChangesAsync();
            var (refreshBatch, _) = await tables.PrepareDownloadBatchAsync(terminalId, set.Id, DownloadScope.Partial, [definitionId], CancellationToken.None);
            await db.SaveChangesAsync(); Assert.Single(refreshBatch.Items);
            refreshBatchId = refreshBatch.Id;
            previousUploads = await db.UploadBatches.Select(row => row.Id).ToArrayAsync();
        }
        Write("ready-refresh.json", new { port, refreshBatchId, previousDays, nextDays, sha256 = TablePayloadHasher.Sha256Hex(refreshed) });

        var deadline = DateTime.UtcNow.AddMinutes(12);
        var last = "";
        while (DateTime.UtcNow < deadline)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            var refresh = await db.DownloadBatches.AsNoTracking().Include(row => row.Items).ThenInclude(row => row.TableVersion)
                .ThenInclude(row => row!.TablePayload).SingleAsync(row => row.Id == refreshBatchId);
            var item = Assert.Single(refresh.Items);
            Assert.Equal(refreshed, TableDistributionService.GetEffectivePayload(item.TableVersion!));
            var refreshCleared = refresh.NccSessionId is { } refreshSessionId && await db.NccSessionFrames.AnyAsync(frame =>
                frame.NccSessionId == refreshSessionId && !frame.SentByHost && ((frame.LinkControl ?? 0) & NccControl.Clr) != 0);
            var sessions = await db.NccSessions.AsNoTracking().Where(row => row.TerminalId == terminalId && row.StartedAtUtc >= startedAt)
                .Select(row => new { row.Id, row.StartedAtUtc, row.EndedAtUtc }).ToListAsync();
            var sessionIds = sessions.Select(row => row.Id.ToString()).ToArray();
            var offerData = await db.AuditEvents.AsNoTracking().Where(row => row.TerminalId == terminalId && row.Category == "ncc" &&
                row.Action == "clock_sync_offered" && row.TerminalSessionId != null && sessionIds.Contains(row.TerminalSessionId))
                .Select(row => row.DetailJson).ToArrayAsync();
            var offers = offerData.Select(text => JsonSerializer.Deserialize<JsonElement>(text))
                .Select(row => row.GetProperty("offeredClockUtc").GetDateTime()).ToArray();
            var uploads = await db.UploadBatches.AsNoTracking().Include(row => row.Records)
                .Where(row => row.TerminalId == terminalId && row.IdempotencyKey.StartsWith(TerminalUploads.StatisticsPrefix) &&
                    !previousUploads.Contains(row.Id)).ToListAsync();
            var reports = new List<ObservedReport>();
            foreach (var upload in uploads)
            {
                var session = TerminalUploads.ReadMetadata<SessionLink>(upload.DecodedMetadataJson);
                Assert.NotNull(session); Assert.Empty(upload.RawPayload);
                foreach (var entry in upload.Records)
                {
                    Assert.Empty(entry.RawPayload);
                    var report = TerminalUploads.ReadMetadata<DlogTerminalStatisticsWire.Report>(entry.DecodedMetadataJson);
                    if (report?.MessageType == 153) reports.Add(new(upload.Id, session.NccSessionId, report));
                }
            }
            var refreshComplete = refresh.Status == DownloadBatchStatus.Completed && item.Succeeded && item.LastAckStatus == "ack" && refreshCleared &&
                sessions.Any(s => s.Id == refresh.NccSessionId && s.EndedAtUtc != null);
            var state = new { refreshBatchId, refreshStatus = refresh.Status.ToString(), item.LastAckStatus, refreshComplete, sessions, clockOffers = offers, reportCount = reports.Count, reports };
            var serialized = JsonSerializer.Serialize(state);
            if (serialized != last) { Write("period-progress.json", state); last = serialized; }
            var matching = reports.FirstOrDefault(row => sessions.Any(s => s.Id == row.SessionId && s.EndedAtUtc != null) &&
                row.Report.PeriodStart is { } from && row.Report.PeriodEnd is { } to && from < to &&
                row.Report.GraphicalScreens?.Any(screen => screen.ScreenNumber == 21 && screen.OwnerCode == 410 &&
                    screen.Keys.Any(key => key.KeyNumber == 1 && key.OwnerCode == 411 && key.PressCount > 0) &&
                    screen.Keys.Any(key => key.KeyNumber == 2 && key.OwnerCode == 412 && key.PressCount > 0)) == true);
            if (refreshComplete && matching != null)
            {
                var detail = await client.GetFromJsonAsync<JsonElement>($"/api/uploads/{matching.UploadId}");
                var report = Assert.Single(detail.GetProperty("records").EnumerateArray()).GetProperty("terminalStatistics");
                Assert.Equal(153, report.GetProperty("messageType").GetInt32());
                var screen = Assert.Single(report.GetProperty("graphicalScreens").EnumerateArray(), row => row.GetProperty("screenNumber").GetInt32() == 21);
                Assert.Equal(410, screen.GetProperty("ownerCode").GetInt32());
                var keys = screen.GetProperty("keys").EnumerateArray().Where(key => key.GetProperty("keyNumber").GetInt32() is 1 or 2)
                    .OrderBy(key => key.GetProperty("keyNumber").GetInt32()).ToArray();
                Assert.Equal(new[] { 1, 2 }, keys.Select(key => key.GetProperty("keyNumber").GetInt32()));
                Assert.Equal(new[] { 411, 412 }, keys.Select(key => key.GetProperty("ownerCode").GetInt32()));
                Assert.All(keys, key => Assert.True(key.GetProperty("pressCount").GetInt32() > 0));
                Write("period-observed.json", state);
                return;
            }
            Assert.NotEqual(DownloadBatchStatus.Failed, refresh.Status);
            if (File.Exists(Path.Combine(directory, "finish.ready"))) break;
            await Task.Delay(TimeSpan.FromSeconds(2));
        }
        Assert.Fail("No completed selected refresh and matched native MT153 evidence with both observed key-owner counters. See retained period-progress.json.");

        void Write(string name, object value)
        {
            var path = Path.Combine(directory, name); var temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));
            NativeBenchEvidenceWriter.ReplaceWithRetry(temporary, path);
        }
    }
}
