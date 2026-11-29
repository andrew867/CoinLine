using System.Net;
using System.Net.Sockets;
using System.Buffers.Binary;
using System.Text.Json;
using System.Text.RegularExpressions;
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

// Shared opt-in host for native selected-record observations. No terminal is launched here.
internal sealed class NativeSelectedTableBench(
    WebApplicationFactory<Program> factory, HttpClient client, string directory,
    FirmwareVersion profile, Terminal terminal, TableDefinition[] definitions, int port) : IAsyncDisposable
{
    internal int Port { get; } = port;

    internal static async Task<NativeSelectedTableBench> StartAsync(string directory, string wireId,
        string profileId, string familyId, int tableNumber, string label, TimeProvider? testClock = null)
        => await StartAsync(directory, wireId, profileId, familyId, [tableNumber], label, testClock);

    internal static async Task<NativeSelectedTableBench> StartAsync(string directory, string wireId,
        string profileId, string familyId, int[] tableNumbers, string label, TimeProvider? testClock = null)
    {
        Assert.True(Regex.IsMatch(wireId, @"^(?:202|709)55501[0-9]{2}$"), "Use an independently isolated fictional bench wire ID.");
        Assert.NotEmpty(tableNumbers);
        Assert.Equal(tableNumbers.Length, tableNumbers.Distinct().Count());
        Assert.True(Directory.Exists(directory));
        Assert.Empty(Directory.EnumerateFileSystemEntries(directory));
        var probe = new TcpListener(IPAddress.Loopback, 0); probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
        var apiKey = Guid.NewGuid().ToString("N");
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(web =>
        {
            web.UseEnvironment("Production").UseSetting("Security:OperatorTokenKey", TestOperatorAuthentication.SigningKey)
                .UseSetting("Security:Mode", "ApiKey").UseSetting("Security:ApiKeys:0", apiKey)
                .UseSetting("ConnectionStrings:Default", Environment.GetEnvironmentVariable(PostgresIntegrationFact.ConnectionVariable))
                .UseSetting("Ncc:BindAddress", "127.0.0.1").UseSetting("Ncc:Port", port.ToString())
                .UseSetting("Ncc:MaxConcurrentConnections", "2").UseSetting("Ncc:IdleTimeoutSeconds", "180")
                .UseSetting("SipModem:Enabled", "false").UseSetting("CardPayments:ShadyBankAuthorization:Enabled", "false")
                .UseSetting("CardPayments:LabAuthorization:Enabled", "false")
                .UseSetting("Observability:MetricsEnabled", "false").UseSetting("Platform:Seed:EnableDemoData", "false");
            if (testClock != null) web.ConfigureServices(services => services.AddSingleton<TimeProvider>(testClock));
        });
        HttpClient? client = null;
        try
        {
            client = factory.CreateClient();
            var profile = new FirmwareVersion { Label = $"Independent {label} bench", TableProfileId = profileId };
            var terminal = new Terminal { DisplayName = $"Independent {label} bench", TerminalIdHex = wireId, FirmwareVersion = profile,
                TerminalFamilyId = familyId, Site = new Site { Name = "Fixture site", Code = $"NATIVE{tableNumbers[0]}",
                    Customer = new Customer { Name = "Fixture customer", Code = $"NATIVE{tableNumbers[0]}" } } };
            var definitions = tableNumbers.Select(number => new TableDefinition { Name = $"{label} MT{number}", TableNumber = number }).ToArray();
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            Assert.True(db.Database.IsNpgsql());
            Assert.False(await db.Terminals.AnyAsync());
            db.AddRange(profile, terminal);
            db.AddRange(definitions);
            await db.SaveChangesAsync();
            return new NativeSelectedTableBench(factory, client, directory, profile, terminal, definitions, port);
        }
        catch
        {
            client?.Dispose();
            await factory.DisposeAsync();
            throw;
        }
    }

    internal Task<DownloadBatch> QueueAsync(byte[] payload, int revision) =>
        QueueAsync(new Dictionary<int, byte[]> { [Assert.Single(definitions).TableNumber] = payload }, revision);

    internal async Task<DownloadBatch> QueueAsync(IReadOnlyDictionary<int, byte[]> payloads, int revision)
    {
        Assert.Equal(definitions.Select(row => row.TableNumber).Order().ToArray(), payloads.Keys.Order().ToArray());
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
        var tables = scope.ServiceProvider.GetRequiredService<TableDistributionService>();
        var set = new TableSet { Name = $"Independent selected-record candidate {revision}", TargetFirmwareVersionId = profile.Id };
        db.Add(set); await db.SaveChangesAsync();
        foreach (var (definition, index) in definitions.Select((value, index) => (value, index)))
        {
            var payload = payloads[definition.TableNumber];
            Assert.Equal(definition.TableNumber, (int)payload[0]);
            var version = await tables.UpsertVersionAsync(set.Id, definition.Id, revision, payload, index + 1, null, CancellationToken.None);
            Assert.True(version.ValidationPassed);
        }
        set.Status = TableSetStatus.Published;
        await db.SaveChangesAsync();
        var (batch, _) = await tables.PrepareDownloadBatchAsync(terminal.Id, set.Id, DownloadScope.Partial,
            definitions.Select(row => row.Id).ToArray(), CancellationToken.None);
        await db.SaveChangesAsync();
        Assert.Equal(definitions.Length, batch.Items.Count);
        return batch;
    }

    internal async Task<DownloadBatch> QueueRecordsAsync(IReadOnlyDictionary<int, byte[]> payloads, int revision)
    {
        Assert.NotEmpty(payloads);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
        var tables = scope.ServiceProvider.GetRequiredService<TableDistributionService>();
        var set = new TableSet { Name = $"Independent {definitions[0].Name} candidate {revision}", TargetFirmwareVersionId = profile.Id };
        db.Add(set);
        await db.SaveChangesAsync();
        var ids = new List<Guid>();
        foreach (var (number, payload) in payloads.OrderBy(pair => pair.Key))
        {
            Assert.NotEmpty(payload);
            Assert.Equal(number, payload[0]);
            var recordDefinition = await db.TableDefinitions.SingleOrDefaultAsync(row => row.TableNumber == number);
            if (recordDefinition == null)
            {
                recordDefinition = new() { TableNumber = number, Name = $"Independent record {number}" };
                db.Add(recordDefinition);
                await db.SaveChangesAsync();
            }
            var version = await tables.UpsertVersionAsync(set.Id, recordDefinition.Id, revision,
                payload, ids.Count + 1, null, CancellationToken.None);
            Assert.True(version.ValidationPassed);
            ids.Add(recordDefinition.Id);
        }
        set.Status = TableSetStatus.Published;
        await db.SaveChangesAsync();
        var (batch, _) = await tables.PrepareDownloadBatchAsync(terminal.Id, set.Id, DownloadScope.Partial,
            ids, CancellationToken.None);
        await db.SaveChangesAsync();
        Assert.Equal(payloads.Count, batch.Items.Count);
        return batch;
    }

    internal async Task<Guid> ConfigureInternationalFallbackQuoteAsync(string[] exactAlternatives)
    {
        // The independently observed 25-byte international rate request contained
        // this six-digit rating key, not either form of the full keypad destination.
        // Keep the isolated quote rule exact; it is not a voice routing permission.
        Assert.Equal(new[] { "447700" }, exactAlternatives);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
        var customerId = await db.Terminals.Where(row => row.Id == terminal.Id).Select(row => row.Site!.CustomerId).SingleAsync();
        Assert.False(await db.RatePlans.AnyAsync());
        var plan = new RatePlan { CustomerId = customerId, Name = "Independent exact international quote", Mode = RatingMode.RealTimeRated };
        var version = new RatePlanVersion { RatePlanId = plan.Id, VersionNumber = 1,
            Status = RatePlanVersionStatus.Published, PublishedAtUtc = DateTime.UtcNow };
        db.AddRange(plan, version);
        foreach (var exact in exactAlternatives)
            db.Add(new RateRule { RatePlanVersionId = version.Id, Priority = 1000, MatchKind = RateRuleMatchKind.Exact,
                Pattern = exact, Outcome = RateRuleOutcome.Rated, PricingMode = CallPricingMode.FirstAndFollowingMinutes,
                InitialChargeUsd = 0.90m, RatePerMinuteUsd = 0.30m });
        await db.SaveChangesAsync();
        plan.PublishedVersionId = version.Id;
        await db.SaveChangesAsync();
        return version.Id;
    }

    internal async Task<Guid[]> CaptureRateContactIdsAsync(string label)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
        var ids = await db.CallRecords.AsNoTracking().Where(row => row.TerminalId == terminal.Id && row.Mode == RatingMode.RealTimeRated)
            .Select(row => row.Id).ToArrayAsync();
        Write(label + "-rate-count.json", new { count = ids.Length });
        return ids;
    }

    internal async Task VerifyNewInternationalRateAsync(Guid[] earlier, Guid version, string[] exactAlternatives)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
        var records = await db.CallRecords.AsNoTracking().Include(row => row.Results)
            .Where(row => row.TerminalId == terminal.Id && row.Mode == RatingMode.RealTimeRated && !earlier.Contains(row.Id)).ToListAsync();
        var call = Assert.Single(records);
        Assert.Equal(Assert.Single(exactAlternatives), call.DialedDigits);
        Assert.Equal(version, call.AppliedRatePlanVersionId);
        var result = Assert.Single(call.Results);
        Assert.Equal(RatingDecisionKind.Allowed, result.DecisionKind);
        Assert.Equal(0.90m, result.Amount);
        Assert.Equal(DlogRateWire.RequestLength, call.RequestRaw.Length);
        Assert.True(DlogRateWire.TryParseRequest(call.RequestRaw, out var request));
        Assert.True(request.International);
        Assert.Equal(call.DialedDigits, request.DialedDigits);
        var expected = DlogRateWire.EncodeResponse(DlogRateWire.QuoteFromPricing(0.90m, 0.30m, false, request.CallType));
        Assert.Equal(expected, call.ResponseRaw);
        var responseAudits = await db.AuditEvents.AsNoTracking().CountAsync(row => row.TerminalId == terminal.Id &&
            row.Category == "ncc" && row.Action == "rate_response");
        Assert.Equal(earlier.Length + 1, responseAudits);
        // Keep only non-identifying, decoded rate evidence, not raw NCC frames.
        Write("actual-international-rate.json", new { count = records.Count, international = request.International, keyDigits = request.DialedDigits.Length,
            rateInfo = call.ResponseRaw[1], firstPeriod = BinaryPrimitives.ReadUInt16LittleEndian(call.ResponseRaw.AsSpan(2)),
            firstCents = BinaryPrimitives.ReadUInt16LittleEndian(call.ResponseRaw.AsSpan(4)),
            nextPeriod = BinaryPrimitives.ReadUInt16LittleEndian(call.ResponseRaw.AsSpan(14)),
            nextCents = BinaryPrimitives.ReadUInt16LittleEndian(call.ResponseRaw.AsSpan(16)),
            result.Amount, decision = result.DecisionKind.ToString(), responseAudits });
    }

    internal async Task ObserveBatchAsync(Guid batchId, string label, IReadOnlyDictionary<int, byte[]> expected,
        TimeSpan? acceptanceWindow = null)
    {
        var deadline = DateTime.UtcNow + (acceptanceWindow ?? TimeSpan.FromMinutes(12));
        string? previous = null;
        while (DateTime.UtcNow < deadline)
        {
            Assert.False(File.Exists(Path.Combine(directory, "stop.ready")), "Bench stopped by operator.");
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            var batch = await db.DownloadBatches.AsNoTracking().Include(row => row.Items)
                .ThenInclude(item => item.TableVersion).ThenInclude(version => version!.TablePayload)
                .SingleAsync(row => row.Id == batchId);
            Assert.Equal(expected.Count, batch.Items.Count);
            var records = batch.Items.Select(item =>
            {
                var payload = TableDistributionService.GetEffectivePayload(item.TableVersion!);
                var number = (int)payload[0];
                Assert.Equal(expected[number], payload);
                return new { number, sha256 = TablePayloadHasher.Sha256Hex(payload), ack = item.LastAckStatus,
                    phase = item.HostDownloadPhase.ToString(), item.Succeeded };
            }).OrderBy(row => row.number).ToArray();
            Assert.Equal(expected.Keys.Order().ToArray(), records.Select(row => row.number).ToArray());
            var session = batch.NccSessionId is { } sessionId
                ? await db.NccSessions.AsNoTracking().SingleOrDefaultAsync(row => row.Id == sessionId) : null;
            var terminalClear = session != null && await db.NccSessionFrames.AsNoTracking().AnyAsync(frame =>
                frame.NccSessionId == session.Id && !frame.SentByHost && ((frame.LinkControl ?? 0) & NccControl.Clr) != 0);
            var state = new { batchId, status = batch.Status.ToString(), records, sessionClosed = session?.EndedAtUtc != null, terminalClear };
            var serialized = JsonSerializer.Serialize(state);
            if (serialized != previous) { Write(label + "-progress.json", state); previous = serialized; }
            Assert.NotEqual(DownloadBatchStatus.Failed, batch.Status);
            if (batch.Status == DownloadBatchStatus.Completed && session?.EndedAtUtc != null)
            {
                Assert.All(records, row => { Assert.True(row.Succeeded); Assert.Equal("ack", row.ack); Assert.Equal("Completed", row.phase); });
                Assert.True(terminalClear);
                Write(label + "-acknowledged.json", state);
                return;
            }
            await Task.Delay(TimeSpan.FromSeconds(1));
        }
        Assert.Fail($"Timed out waiting for the selected {label} records and ordinary terminal clear.");
    }

    internal async Task ObserveGraphicalUsageAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
        var rows = await db.UploadBatches.AsNoTracking().Include(batch => batch.Records)
            .Where(batch => batch.TerminalId == terminal.Id && batch.IdempotencyKey.StartsWith(TerminalUploads.StatisticsPrefix))
            .ToListAsync();
        var reports = rows.SelectMany(batch => batch.Records).Select(row =>
        {
            Assert.Empty(row.RawPayload);
            return TerminalUploads.ReadMetadata<DlogTerminalStatisticsWire.Report>(row.DecodedMetadataJson);
        }).Where(report => report?.MessageType == 153).ToArray();
        Write("graphical-usage-observed.json", new { reportCount = reports.Length, reports });
    }

    internal async Task ObserveAsync(Guid batchId, string label, byte[] expected, TimeSpan? observationTimeout = null)
    {
        var deadline = DateTime.UtcNow + (observationTimeout ?? TimeSpan.FromMinutes(12));
        string? previous = null;
        while (DateTime.UtcNow < deadline)
        {
            Assert.False(File.Exists(Path.Combine(directory, "stop.ready")), "Bench stopped by operator.");
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            var batch = await db.DownloadBatches.AsNoTracking().Include(row => row.Items)
                .ThenInclude(item => item.TableVersion).ThenInclude(version => version!.TablePayload)
                .SingleAsync(row => row.Id == batchId);
            var item = Assert.Single(batch.Items);
            Assert.Equal(expected, TableDistributionService.GetEffectivePayload(item.TableVersion!));
            var session = batch.NccSessionId is { } sessionId
                ? await db.NccSessions.AsNoTracking().SingleOrDefaultAsync(row => row.Id == sessionId) : null;
            var terminalClear = session != null && await db.NccSessionFrames.AsNoTracking().AnyAsync(frame =>
                frame.NccSessionId == session.Id && !frame.SentByHost && ((frame.LinkControl ?? 0) & NccControl.Clr) != 0);
            var state = new { batchId, status = batch.Status.ToString(), ack = item.LastAckStatus,
                phase = item.HostDownloadPhase.ToString(), item.Succeeded, sessionClosed = session?.EndedAtUtc != null, terminalClear };
            var serialized = JsonSerializer.Serialize(state);
            if (serialized != previous) { Write(label + "-progress.json", state); previous = serialized; }
            Assert.NotEqual(DownloadBatchStatus.Failed, batch.Status);
            if (batch.Status == DownloadBatchStatus.Completed && session?.EndedAtUtc != null)
            {
                Assert.True(item.Succeeded);
                Assert.Equal("ack", item.LastAckStatus);
                Assert.Equal(TableDownloadHostPhase.Completed, item.HostDownloadPhase);
                Assert.True(terminalClear, "A closed transport alone is not a terminal clear.");
                Write(label + "-acknowledged.json", state);
                return;
            }
            await Task.Delay(TimeSpan.FromSeconds(1));
        }
        Assert.Fail($"Timed out waiting for the selected {label} record and ordinary terminal clear.");
    }

    internal async Task ObserveRecordsAsync(Guid batchId, string label, IReadOnlyDictionary<int, byte[]> expected,
        TimeSpan observationTimeout)
    {
        var deadline = DateTime.UtcNow + observationTimeout;
        string? previous = null;
        while (DateTime.UtcNow < deadline)
        {
            Assert.False(File.Exists(Path.Combine(directory, "stop.ready")), "Bench stopped by operator.");
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            var batch = await db.DownloadBatches.AsNoTracking().Include(row => row.Items)
                .ThenInclude(item => item.TableVersion).ThenInclude(version => version!.TablePayload)
                .Include(row => row.Items).ThenInclude(item => item.TableVersion).ThenInclude(version => version!.TableDefinition)
                .SingleAsync(row => row.Id == batchId);
            var actual = batch.Items.OrderBy(item => item.StepIndex).ToArray();
            Assert.Equal(expected.Keys.Order(), actual.Select(item => item.TableVersion!.TableDefinition!.TableNumber).Order());
            foreach (var item in actual)
                Assert.Equal(expected[item.TableVersion!.TableDefinition!.TableNumber], TableDistributionService.GetEffectivePayload(item.TableVersion));
            var session = batch.NccSessionId is { } sessionId
                ? await db.NccSessions.AsNoTracking().SingleOrDefaultAsync(row => row.Id == sessionId) : null;
            var terminalClear = session != null && await db.NccSessionFrames.AsNoTracking().AnyAsync(frame =>
                frame.NccSessionId == session.Id && !frame.SentByHost && ((frame.LinkControl ?? 0) & NccControl.Clr) != 0);
            var state = new { batchId, status = batch.Status.ToString(), records = actual.Select(item => new
            {
                number = item.TableVersion!.TableDefinition!.TableNumber, ack = item.LastAckStatus,
                phase = item.HostDownloadPhase.ToString(), item.Succeeded
            }).ToArray(), sessionClosed = session?.EndedAtUtc != null, terminalClear };
            var serialized = JsonSerializer.Serialize(state);
            if (serialized != previous) { Write(label + "-progress.json", state); previous = serialized; }
            Assert.NotEqual(DownloadBatchStatus.Failed, batch.Status);
            if (batch.Status == DownloadBatchStatus.Completed && session?.EndedAtUtc != null)
            {
                Assert.All(actual, item =>
                {
                    Assert.True(item.Succeeded);
                    Assert.Equal("ack", item.LastAckStatus);
                    Assert.Equal(TableDownloadHostPhase.Completed, item.HostDownloadPhase);
                });
                Assert.True(terminalClear, "A closed transport alone is not a terminal clear.");
                Write(label + "-acknowledged.json", state);
                return;
            }
            await Task.Delay(TimeSpan.FromSeconds(1));
        }
        Assert.Fail($"Timed out waiting for the selected {label} records and ordinary terminal clear.");
    }

    internal async Task WaitForGateAsync(string file, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!File.Exists(Path.Combine(directory, file)) && DateTime.UtcNow < deadline)
        {
            Assert.False(File.Exists(Path.Combine(directory, "stop.ready")), "Bench stopped by operator.");
            await Task.Delay(TimeSpan.FromSeconds(1));
        }
        Assert.True(File.Exists(Path.Combine(directory, file)), "The independent second-phase gate was not released.");
    }

    internal async Task<Guid[]> CaptureCallDetailIdsAsync(string label)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
        var ids = await db.UploadBatches.AsNoTracking().Where(row => row.TerminalId == terminal.Id &&
            row.IdempotencyKey.StartsWith(TerminalUploads.CallDetailPrefix)).Select(row => row.Id).OrderBy(id => id).ToArrayAsync();
        Write(label + "-call-detail-count.json", new { count = ids.Length });
        return ids;
    }

    internal async Task<Guid[]> CaptureRoutineContactsAsync(string label)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
        var observation = await NativeRoutineObservationReader.ReadAsync(db, terminal.Id, terminal.TerminalIdHex);
        Write(label + "-routine-observation.json", new { count = observation.ContactIds.Length,
            contacts = observation.Contacts, clockOffers = observation.ClockOffers });
        return observation.ContactIds;
    }

    internal async Task<PerformanceObservation> CapturePerformanceAsync(string label)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
        var observation = await NativePerformanceObservationReader.ReadAsync(db, terminal.Id);
        Write(label + "-performance-observation.json", observation);
        return observation;
    }

    internal void Write(string name, object data)
    {
        var destination = Path.Combine(directory, name);
        var staging = destination + ".tmp";
        File.WriteAllText(staging, JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
        NativeBenchEvidenceWriter.ReplaceWithRetry(staging, destination);
    }

    public async ValueTask DisposeAsync()
    {
        client.Dispose();
        await factory.DisposeAsync();
    }
}
