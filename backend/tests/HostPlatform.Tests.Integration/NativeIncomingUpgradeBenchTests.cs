using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using HostPlatform.Domain;
using HostPlatform.Infrastructure.Persistence;
using HostPlatform.Infrastructure.Tables;
using HostPlatform.Protocols.Dlog;
using HostPlatform.Protocols.Tables;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HostPlatform.Tests.Integration;

internal sealed class NativeIncomingUpgradeFact : FactAttribute
{
    public NativeIncomingUpgradeFact()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("COINLINE_NATIVE_UPGRADE_DIR")) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(PostgresIntegrationFact.ConnectionVariable)))
            Skip = "Requires an independently approved native terminal, private registered artifacts and dedicated PostgreSQL.";
    }
}

[Collection("PostgreSQL integration")]
public sealed class NativeIncomingUpgradeBenchTests
{
    private sealed record BundleRow(string WireId, int Number, string Sha256, string PayloadHex);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    [NativeIncomingUpgradeFact]
    public async Task Approved_incoming_update_observes_actual_target_identity_and_configuration_receipt()
    {
        string Env(string key) => Environment.GetEnvironmentVariable("COINLINE_NATIVE_UPGRADE_" + key)
            ?? throw new InvalidOperationException($"Missing isolated upgrade setting {key}.");
        var directory = Env("DIR");
        Assert.Empty(Directory.EnumerateFileSystemEntries(directory));
        var wireId = Env("WIRE_ID");
        Assert.Matches(@"^(?:202|709)55501[0-9]{2}$", wireId);
        var targetBundleId = Env("TARGET_BUNDLE_ID");
        Assert.Matches(@"^(?:202|709)55501[0-9]{2}$", targetBundleId);
        var sourceRom = Env("SOURCE_ROM"); var targetRom = Env("TARGET_ROM");
        var sourceSoftware = Env("SOURCE_SOFTWARE"); var targetSoftware = Env("TARGET_SOFTWARE");
        var targetApplication = Env("TARGET_APPLICATION");
        var maximumAttempts = int.Parse(Environment.GetEnvironmentVariable("COINLINE_NATIVE_UPGRADE_MAXIMUM_ATTEMPTS") ?? "3", CultureInfo.InvariantCulture);
        Assert.InRange(maximumAttempts, 1, 10);
        Assert.NotEqual(sourceRom, targetRom);
        var sourceBytes = File.ReadAllBytes(Env("SOURCE_ARTIFACT"));
        var targetBytes = File.ReadAllBytes(Env("TARGET_ARTIFACT"));
        Assert.Equal(1048576, sourceBytes.Length); Assert.Equal(sourceBytes.Length, targetBytes.Length);
        string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        Assert.Equal(Env("SOURCE_SHA256"), Hash(sourceBytes));
        Assert.Equal(Env("TARGET_SHA256"), Hash(targetBytes));
        var blocks = Enumerable.Range(0, sourceBytes.Length / CodeDownloadWire.CodeBlockBytes)
            .Where(index => !sourceBytes.AsSpan(index * CodeDownloadWire.CodeBlockBytes, CodeDownloadWire.CodeBlockBytes)
                .SequenceEqual(targetBytes.AsSpan(index * CodeDownloadWire.CodeBlockBytes, CodeDownloadWire.CodeBlockBytes))).ToArray();
        Assert.NotEmpty(blocks);
        var rows = JsonSerializer.Deserialize<BundleRow[]>(File.ReadAllText(Env("BUNDLE")), Json)!;
        Dictionary<int, byte[]> Read(string id) => rows.Where(row => row.WireId == id).ToDictionary(row => row.Number, row =>
        {
            var data = Convert.FromHexString(row.PayloadHex);
            Assert.Equal(row.Sha256, Hash(data)); Assert.Equal(row.Number, data[0]);
            return data;
        });
        var source = Read(wireId); var target = Read(targetBundleId);
        Assert.Equal(18, source.Count); Assert.Equal(18, target.Count);
        target[21] = source[21].ToArray();
        foreach (var number in new[] { 35, 85, 86 })
        {
            var bytes = File.ReadAllBytes(Path.Combine(Env("SUPPLEMENTS"), $"mt{number:000}.bin"));
            Assert.Equal(Env("MT" + number + "_SHA256"), Hash(bytes));
            Assert.Equal(number, bytes[0]); target.Add(number, bytes);
            if (number == 35)
            {
                // A normal recurring call-in gives the approved MT94 a
                // pickup opportunity after the cold installation. No clock
                // values or terminal responses are inserted into the host.
                var start = DateTime.UtcNow.AddMinutes(12);
                var layout = NativeTableLayouts.Find(number, bytes)!;
                source.Add(number, layout.Apply(bytes, new Dictionary<string, string>
                {
                    ["start.year"] = (start.Year % 100).ToString(CultureInfo.InvariantCulture),
                    ["start.month"] = start.Month.ToString(CultureInfo.InvariantCulture),
                    ["start.day"] = start.Day.ToString(CultureInfo.InvariantCulture),
                    ["startTime"] = start.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
                    ["intervalDays"] = "0", ["intervalHours"] = "0", ["intervalMinutes"] = "2",
                    ["adjustAt"] = "", ["adjustment"] = "0"
                }));
                target[number] = source[number].ToArray();
            }
        }
        using var nccProbe = new TcpListener(IPAddress.Loopback, 0);
        using var codeProbe = new TcpListener(IPAddress.Loopback, 0);
        nccProbe.Start(); codeProbe.Start();
        var nccPort = ((IPEndPoint)nccProbe.LocalEndpoint).Port; var codePort = ((IPEndPoint)codeProbe.LocalEndpoint).Port;
        nccProbe.Stop(); codeProbe.Stop();
        var storage = Path.Combine(directory, "private-payloads"); Directory.CreateDirectory(storage);
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(web => web.UseEnvironment("Production")
            .UseSetting("Security:OperatorTokenKey", TestOperatorAuthentication.SigningKey)
            .UseSetting("Security:Mode", "Token")
            .UseSetting("ConnectionStrings:Default", Environment.GetEnvironmentVariable(PostgresIntegrationFact.ConnectionVariable))
            .UseSetting("Platform:Seed:EnableDemoData", "false").UseSetting("Platform:PayloadStorage:RootPath", storage)
            .UseSetting("Observability:MetricsEnabled", "false").UseSetting("Ncc:Listen", "1").UseSetting("Ncc:BindAddress", "127.0.0.1")
            .UseSetting("Ncc:Port", nccPort.ToString(CultureInfo.InvariantCulture))
            .UseSetting("SipModem:Enabled", "false").UseSetting("CardPayments:ShadyBankAuthorization:Enabled", "false")
            .UseSetting("CardPayments:LabAuthorization:Enabled", "false")
            .UseSetting("Firmware:AllowLiveFlashing", "true").UseSetting("DlTransport:LiveDlaEnabled", "true")
            .UseSetting("IncomingCodeServer:Enabled", "true").UseSetting("IncomingCodeServer:BindAddress", "127.0.0.1")
            .UseSetting("IncomingCodeServer:Port", codePort.ToString(CultureInfo.InvariantCulture))
            .UseSetting("IncomingCodeServer:SessionTimeoutSeconds", "14400"));
        using var client = TestOperatorAuthentication.CreateAuthenticatedClient(factory);
        var customer = new Customer { Name = "Independent upgrade", Code = "NATIVEUP" };
        var site = new Site { Customer = customer, Name = "Independent test location", Code = "NATIVEUP" };
        var sourceVersion = new FirmwareVersion { Label = sourceRom + " " + sourceSoftware, TableProfileId = FirmwareTableProfiles.GraphicalMultiPay180 };
        var targetVersion = new FirmwareVersion { Label = targetRom + " " + targetSoftware, TableProfileId = FirmwareTableProfiles.GraphicalMultiPay180 };
        var phone = new Terminal { Site = site, FirmwareVersion = sourceVersion, TerminalFamilyId = "mtr20-multipay-graphical",
            DisplayName = "Independent upgrade", TerminalIdHex = wireId };
        var sourceSet = new TableSet { Name = "Independent source configuration", Customer = customer, TargetFirmwareVersion = sourceVersion };
        var targetSet = new TableSet { Name = "Independent target configuration", Customer = customer, TargetFirmwareVersion = targetVersion };
        var definitions = source.Keys.Union(target.Keys).Append(94).Distinct().ToDictionary(n => n,
            n => new TableDefinition { Name = $"MT{n}", TableNumber = n });
        void Add(TableSet set, int number, byte[] payload)
        {
            set.Versions.Add(new TableVersion { TableDefinition = definitions[number], TableRevision = 1, EmbeddedPayload = payload,
                SortOrder = set.Versions.Count + 1, PayloadSha256Hex = Hash(payload), ValidationPassed = true });
        }
        foreach (var (number, payload) in source) Add(sourceSet, number, payload);
        foreach (var (number, payload) in target) Add(targetSet, number, payload);
        TableDistributionService.MarkPublished(sourceSet, DateTime.UtcNow); TableDistributionService.MarkPublished(targetSet, DateTime.UtcNow);
        var assignment = new TerminalTableAssignment { Terminal = phone, TableSet = sourceSet, Customer = customer, Site = site };
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            Assert.True(db.Database.IsNpgsql()); Assert.False(await db.Terminals.AnyAsync());
            db.AddRange(phone, sourceSet, targetSet, assignment); db.AddRange(definitions.Values);
            await db.SaveChangesAsync();
        }
        Write("ready-source.json", new { nccPort, codePort, sourceRom, sourceSoftware, targetRom, targetSoftware,
            sourceRecords = source.Count, targetRecords = target.Count, changedBlocks = blocks.Length, targetSha256 = Hash(targetBytes) });
        await Wait("native source report and installation", TimeSpan.FromMinutes(40), async db =>
        {
            var observation = await LatestObservation(db);
            if (observation == null || FieldEventCatalog.ReadControllerVersion(observation.RawPayload) != (sourceRom, sourceSoftware))
                return false;
            var batch = await db.DownloadBatches.AsNoTracking().Include(row => row.Items)
                .Where(row => row.TerminalId == phone.Id && row.TableSetId == sourceSet.Id && row.Status == DownloadBatchStatus.Completed)
                .OrderByDescending(row => row.CompletedAtUtc).FirstOrDefaultAsync();
            if (batch == null || batch.Items.Count != source.Count || batch.Items.Any(item => !item.Succeeded) ||
                await db.NccSessions.AnyAsync(row => row.TerminalId == phone.Id && row.Status == NccSessionStatus.Active)) return false;
            Write("source-acknowledged.json", new { sourceRom, sourceSoftware, acknowledgements = batch.Items.Count,
                batchId = batch.Id, observationId = observation.Id, sessionId = observation.NccSessionId });
            return true;
        });
        var codeSet = new TableSet { Name = "Independent approved code schedule", CustomerId = customer.Id };
        var startAt = DateTime.UtcNow.AddMinutes(8);
        var codeLayout = Assert.Single(NativeTableLayouts.DraftTemplates(94));
        var settings = new Dictionary<string, string>
        {
            ["enabled"] = "true", ["startAt"] = startAt.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
            ["server"] = Env("CODE_SERVER_NUMBER"), ["targetRom"] = targetRom, ["targetApp"] = targetApplication,
            ["modemSpeed"] = "2", ["serverAuthentication"] = Convert.ToHexString(RandomNumberGenerator.GetBytes(6))
        };
        foreach (var block in blocks) settings["sector-" + block] = "true";
        var code = codeLayout.Apply(NativeTableLayouts.CreateDraftTemplate(codeLayout), settings);
        Assert.Equal(blocks, CodeDownloadWire.SelectedBlocks(code).Select(value => (int)value).ToArray());
        // This uses a new scoped DbContext. Assign existing foreign keys
        // rather than re-adding the original customer/definition graph.
        codeSet.Versions.Add(new TableVersion { TableDefinitionId = definitions[94].Id, TableRevision = 1,
            EmbeddedPayload = code, SortOrder = 1, PayloadSha256Hex = Hash(code), ValidationPassed = true });
        TableDistributionService.MarkPublished(codeSet, DateTime.UtcNow);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            db.Add(codeSet); await db.SaveChangesAsync();
        }
        using var scheduleResponse = await client.PostAsJsonAsync($"/api/tables/sets/{codeSet.Id}/schedules",
            new { targetType = "terminal", targetId = phone.Id, terminalIds = new[] { phone.Id } });
        Assert.True(scheduleResponse.IsSuccessStatusCode, await scheduleResponse.Content.ReadAsStringAsync());
        var schedules = await client.GetFromJsonAsync<JsonElement>($"/api/tables/sets/{codeSet.Id}/schedules");
        var scheduleId = Assert.Single(schedules.EnumerateArray()).GetProperty("id").GetGuid();
        const string endpoint = "/api/firmware/configuration-transitions";
        var request = new { terminalId = phone.Id, targetSetId = targetSet.Id, codeScheduleId = scheduleId,
            expectedControllerSoftware = targetSoftware, autoActivateOnContact = true };
        using var preview = await client.PostAsJsonAsync(endpoint + "/preview", request);
        Assert.True(preview.IsSuccessStatusCode, await preview.Content.ReadAsStringAsync());
        var token = (await preview.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reviewToken").GetString();
        using var stage = await client.PostAsJsonAsync(endpoint, new { request.terminalId, request.targetSetId, request.codeScheduleId,
            request.expectedControllerSoftware, request.autoActivateOnContact, reviewToken = token });
        Assert.True(stage.IsSuccessStatusCode, await stage.Content.ReadAsStringAsync());
        var planId = (await stage.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using var package = await client.PostAsJsonAsync("/api/firmware/packages", new
        { name = "Independent approved target", versionLabel = targetSoftware, checksumHex = Hash(targetBytes),
            artifactSizeBytes = targetBytes.Length, targetFirmwareVersionId = targetVersion.Id });
        package.EnsureSuccessStatusCode();
        var packageId = (await package.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var packagePath = $"/api/firmware/packages/{packageId}";
        using var body = new ByteArrayContent(targetBytes);
        body.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var upload = await client.PostAsync(packagePath + "/artifacts/upload", body);
        upload.EnsureSuccessStatusCode();
        var artifactId = (await upload.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using var rule = await client.PostAsJsonAsync(packagePath + "/compatibility-rules", new { requiredTerminalFirmwareVersionId = sourceVersion.Id });
        rule.EnsureSuccessStatusCode();
        using var creation = await client.PostAsJsonAsync($"/api/terminals/{phone.Id}/firmware-jobs", new
        { firmwarePackageId = packageId, firmwareArtifactId = artifactId, simulationMode = false });
        creation.EnsureSuccessStatusCode();
        var jobId = (await creation.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using var approval = await client.PostAsJsonAsync($"/api/firmware/jobs/{jobId}/approve", new
        { rollbackNotes = "Independently copied source state, registered target artifact and recovery reviewed.",
            codeTransitionId = planId, maximumIncomingAttempts = maximumAttempts });
        Assert.True(approval.IsSuccessStatusCode, await approval.Content.ReadAsStringAsync());
        Write("ready-schedule.json", new { nccPort, codePort, scheduleId, jobId, planId, startAt, selectedBlocks = blocks.Length, maximumAttempts, targetSha256 = Hash(targetBytes) });
        await Wait("actual completed code transfer and target report", TimeSpan.FromHours(3), async db =>
        {
            var job = await db.FirmwareUpdateJobs.AsNoTracking().Include(row => row.Steps).SingleAsync(row => row.Id == jobId);
            Assert.False(job.SimulationMode); Assert.DoesNotContain(job.Steps, row => row.Name == "dla_xmodem_transport");
            var plan = await db.FirmwareConfigurationTransitions.AsNoTracking().SingleAsync(row => row.Id == planId);
            var schedule = await db.ScheduledTableDownloads.AsNoTracking().SingleAsync(row => row.Id == scheduleId);
            var observation = await LatestObservation(db);
            var observed = observation == null ? (Rom: (string?)null, Software: (string?)null) : FieldEventCatalog.ReadControllerVersion(observation.RawPayload);
            Write("upgrade-progress.json", new { jobStatus = job.Status.ToString(), scheduleReceived = schedule.CompletedAtUtc != null,
                job.IncomingAttemptCount, job.IncomingAttemptLimit, job.IncomingRetryEligible,
                transportCompleted = job.Steps.Any(step => step.Name == "live_code_transport" && step.Succeeded),
                applicationResponse = job.Steps.Any(step => step.Name == "live_code_application_response" && step.Succeeded),
                observedRom = observed.Rom, observedSoftware = observed.Software, targetActivated = plan.ActivatedAtUtc != null,
                targetBatchId = plan.TargetBatchId });
            Assert.False(job.Status == FirmwareUpdateJobStatus.Failed && !job.IncomingRetryEligible,
                "The actual code transfer failed without an eligible approved repeat; reconcile the retained outcome.");
            return job.Steps.Any(step => step.Name == "live_code_transport" && step.Succeeded) &&
                observed == (targetRom, targetSoftware) && plan.ActivatedAtUtc != null;
        });
        await Wait("target configuration acknowledgements", TimeSpan.FromMinutes(40), async db =>
        {
            var plan = await db.FirmwareConfigurationTransitions.AsNoTracking().SingleAsync(row => row.Id == planId);
            if (plan.TargetBatchId == null) return false;
            var batch = await db.DownloadBatches.AsNoTracking().Include(row => row.Items).ThenInclude(row => row.TableVersion)
                .ThenInclude(row => row!.TableDefinition).SingleAsync(row => row.Id == plan.TargetBatchId);
            Write("target-download-progress.json", new { status = batch.Status.ToString(),
                acknowledgements = batch.Items.Count(row => row.Succeeded), total = batch.Items.Count });
            if (batch.Status != DownloadBatchStatus.Completed) return false;
            Assert.Equal(target.Count, batch.Items.Count); Assert.All(batch.Items, item => Assert.True(item.Succeeded));
            Assert.Equal(targetVersion.Id, (await db.Terminals.FindAsync(phone.Id))!.FirmwareVersionId);
            if (batch.NccSessionId == null || await db.NccSessions.AnyAsync(row => row.Id == batch.NccSessionId && row.Status == NccSessionStatus.Active))
                return false;
            var evidence = await client.GetFromJsonAsync<JsonElement>($"/api/firmware/jobs/{jobId}");
            Assert.True(evidence.GetProperty("firmwareUpdateVerified").GetBoolean());
            Assert.True(evidence.GetProperty("targetConfigurationAcknowledged").GetBoolean());
            var version = evidence.GetProperty("targetVersionObservation");
            Assert.Equal(targetRom, version.GetProperty("partNumber").GetString());
            Assert.Equal(targetSoftware, version.GetProperty("software").GetString());
            var sessionId = version.GetProperty("nccSessionId").GetGuid();
            var report = await client.GetFromJsonAsync<JsonElement>($"/api/ncc/sessions/{sessionId}/firmware-update-observations");
            var matched = Assert.Single(report.GetProperty("observations").EnumerateArray());
            Assert.Equal(jobId, matched.GetProperty("jobId").GetGuid());
            Assert.Equal(targetRom, matched.GetProperty("partNumber").GetString());
            Assert.Equal(targetSoftware, matched.GetProperty("software").GetString());
            Assert.True(matched.GetProperty("firmwareUpdateVerified").GetBoolean());
            Write("target-acknowledged.json", new { targetRom, targetSoftware, acknowledgements = batch.Items.Count, sessionId,
                firmwareUpdateVerified = true, nativeServiceStillToBeObserved = true });
            return true;
        });
        // Keep the same real NCC listener available for the operator's separate
        // power-cycle run. It must be launched from the original seed and the
        // normally saved active storage, not from a supplied target image.
        // This host test does not claim the independent persisted-image or
        // service observations; the native run must establish them.
        Write("ready-for-restart.json", new { nccPort, targetRom, targetSoftware, nativeServiceStillToBeObserved = true });
        await Wait("independent restart readiness", TimeSpan.FromMinutes(30), _ => Task.FromResult(File.Exists(Path.Combine(directory, "restart.ready"))));
        var restartedAfter = DateTime.UtcNow;
        await Wait("fresh matched native contact after restart", TimeSpan.FromMinutes(30), async db =>
        {
            var contact = await db.NccSessions.AsNoTracking().Where(row => row.TerminalId == phone.Id && row.StartedAtUtc >= restartedAfter &&
                row.Status == NccSessionStatus.Closed && db.DlogTransactions.Any(record => record.NccSessionId == row.Id &&
                    record.TerminalId == phone.Id && record.Direction == (int)DlogDirection.TerminalToHost))
                .OrderByDescending(row => row.StartedAtUtc).FirstOrDefaultAsync();
            if (contact == null) return false;
            var observation = await LatestObservation(db);
            var versionOnThisContact = observation?.NccSessionId == contact.Id;
            if (versionOnThisContact) Assert.Equal((targetRom, targetSoftware), FieldEventCatalog.ReadControllerVersion(observation!.RawPayload));
            Write("fresh-contact.json", new { sessionId = contact.Id, contact.StartedAtUtc, contact.EndedAtUtc,
                versionOnThisContact, nativeServiceStillToBeObserved = true });
            return true;
        });

        Task<DlogTransaction?> LatestObservation(HostPlatformDbContext db) =>
            db.DlogTransactions.AsNoTracking().Where(row => row.TerminalId == phone.Id && row.NccSessionId != null &&
                row.NccSession!.TerminalId == phone.Id && row.NccVersionObservation != null &&
                row.Direction == (int)DlogDirection.TerminalToHost && row.MessageType == 60)
                .OrderByDescending(row => row.CapturedAtUtc).ThenByDescending(row => row.Id).FirstOrDefaultAsync();

        async Task Wait(string label, TimeSpan duration, Func<HostPlatformDbContext, Task<bool>> check)
        {
            var deadline = DateTime.UtcNow + duration;
            while (DateTime.UtcNow < deadline)
            {
                Assert.False(File.Exists(Path.Combine(directory, "stop.ready")), "Independent bench stopped.");
                await using var scope = factory.Services.CreateAsyncScope();
                if (await check(scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>())) return;
                await Task.Delay(TimeSpan.FromSeconds(3));
            }
            Assert.Fail("No verified " + label + " before the isolated deadline.");
        }
        void Write(string name, object value)
        {
            var path = Path.Combine(directory, name); var temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(value, Json));
            File.Move(temporary, path, overwrite: true);
        }
    }
}
