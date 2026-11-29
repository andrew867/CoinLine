using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using HostPlatform.Domain;
using HostPlatform.Infrastructure.Persistence;
using HostPlatform.Protocols.Dlog;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HostPlatform.Tests.Integration;

internal sealed class NativeIncomingUpgradeResumeFact : FactAttribute
{
    public NativeIncomingUpgradeResumeFact()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("COINLINE_NATIVE_UPGRADE_RESUME_JOB")) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(PostgresIntegrationFact.ConnectionVariable)))
            Skip = "Requires a retained independent native job and its dedicated PostgreSQL and payload storage.";
    }
}

[Collection("PostgreSQL integration")]
public sealed class NativeIncomingUpgradeResumeBenchTests
{
    [NativeIncomingUpgradeResumeFact]
    public async Task Retained_native_job_resumes_without_reissuing_approval_and_observes_target_receipt()
    {
        string Env(string key) => Environment.GetEnvironmentVariable("COINLINE_NATIVE_UPGRADE_RESUME_" + key)
            ?? throw new InvalidOperationException($"Missing independent continuation setting {key}.");
        var directory = Env("DIR");
        Assert.Empty(Directory.EnumerateFileSystemEntries(directory));
        var jobId = Guid.Parse(Env("JOB"));
        var nccPort = Env("NCC_PORT"); var codePort = Env("CODE_PORT");
        var targetRom = Env("TARGET_ROM"); var targetSoftware = Env("TARGET_SOFTWARE");
        var targetSha256 = Env("TARGET_SHA256");
        var targetRecords = int.Parse(Env("TARGET_RECORDS"), CultureInfo.InvariantCulture);
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(web => web.UseEnvironment("Production")
            .UseSetting("Security:OperatorTokenKey", TestOperatorAuthentication.SigningKey).UseSetting("Security:Mode", "Token")
            .UseSetting("ConnectionStrings:Default", Environment.GetEnvironmentVariable(PostgresIntegrationFact.ConnectionVariable))
            .UseSetting("Platform:Seed:EnableDemoData", "false").UseSetting("Platform:PayloadStorage:RootPath", Env("PAYLOAD_ROOT"))
            .UseSetting("Observability:MetricsEnabled", "false").UseSetting("Ncc:Listen", "1").UseSetting("Ncc:BindAddress", "127.0.0.1")
            .UseSetting("Ncc:Port", nccPort).UseSetting("SipModem:Enabled", "false")
            .UseSetting("CardPayments:ShadyBankAuthorization:Enabled", "false").UseSetting("CardPayments:LabAuthorization:Enabled", "false")
            .UseSetting("Firmware:AllowLiveFlashing", "true").UseSetting("DlTransport:LiveDlaEnabled", "true")
            .UseSetting("IncomingCodeServer:Enabled", "true").UseSetting("IncomingCodeServer:BindAddress", "127.0.0.1")
            .UseSetting("IncomingCodeServer:Port", codePort).UseSetting("IncomingCodeServer:SessionTimeoutSeconds", "14400"));
        using var client = TestOperatorAuthentication.CreateAuthenticatedClient(factory);
        Guid terminalId, planId, targetVersionId;
        int initialAttempts, maxAttempts;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            Assert.True(db.Database.IsNpgsql()); Assert.Equal(1, await db.Terminals.CountAsync());
            var job = await db.FirmwareUpdateJobs.AsNoTracking().Include(row => row.FirmwareArtifact).Include(row => row.Steps).SingleAsync(row => row.Id == jobId);
            Assert.False(job.SimulationMode); Assert.Equal(FirmwareUpdateJobStatus.Failed, job.Status);
            Assert.True(job.IncomingRetryEligible); Assert.NotNull(job.ApprovedAtUtc);
            initialAttempts = job.IncomingAttemptCount; maxAttempts = job.IncomingAttemptLimit;
            Assert.InRange(initialAttempts, 1, maxAttempts - 1);
            Assert.Equal(targetSha256, job.ApprovedArtifactSha256Hex, ignoreCase: true);
            Assert.Equal(targetSha256, job.FirmwareArtifact!.Sha256Hex, ignoreCase: true);
            using var state = JsonDocument.Parse(job.SafetyStateJson);
            Assert.True(state.RootElement.GetProperty("DefinitivelyIncomplete").GetBoolean());
            Assert.False(state.RootElement.GetProperty("TransportCompleted").GetBoolean());
            Assert.DoesNotContain(job.Steps, row => row.Name == "dla_xmodem_transport" || row.Name == "live_code_transport" && row.Succeeded);
            terminalId = job.TerminalId; planId = job.CodeTransitionId!.Value;
            var plan = await db.FirmwareConfigurationTransitions.AsNoTracking().SingleAsync(row => row.Id == planId);
            Assert.Equal(terminalId, plan.TerminalId); Assert.Equal(job.CodeScheduleId, plan.CodeScheduleId);
            Assert.Equal(targetRom, plan.TargetControllerRom); Assert.Equal(targetSoftware, plan.TargetControllerSoftware);
            Assert.NotEqual(plan.SourceControllerRom, targetRom); Assert.Null(plan.ActivatedAtUtc); Assert.Null(plan.CancelledAtUtc);
            targetVersionId = plan.TargetFirmwareVersionId;
            var schedule = await db.ScheduledTableDownloads.AsNoTracking().SingleAsync(row => row.Id == plan.CodeScheduleId);
            Assert.NotNull(schedule.CompletedAtUtc);
            Write("ready-resume.json", new { nccPort, codePort, jobId, planId, initialAttempts, maxAttempts, targetRom, targetSoftware, targetSha256 });
        }
        await Wait("completed native continuation and target report", TimeSpan.FromHours(3), async db =>
        {
            var job = await db.FirmwareUpdateJobs.AsNoTracking().Include(row => row.Steps).SingleAsync(row => row.Id == jobId);
            var plan = await db.FirmwareConfigurationTransitions.AsNoTracking().SingleAsync(row => row.Id == planId);
            var observation = await LatestObservation(db);
            var observed = observation == null ? (Rom: (string?)null, Software: (string?)null) : FieldEventCatalog.ReadControllerVersion(observation.RawPayload);
            var delivered = job.Steps.Any(step => step.Name == "live_code_transport" && step.Succeeded);
            Assert.False(job.SimulationMode); Assert.Equal(maxAttempts, job.IncomingAttemptLimit);
            Assert.DoesNotContain(job.Steps, row => row.Name == "dla_xmodem_transport");
            using var state = JsonDocument.Parse(job.SafetyStateJson);
            int? Count(string name) => state.RootElement.TryGetProperty(name, out var value) && value.TryGetInt32(out var count) ? count : null;
            Write("resume-progress.json", new { jobStatus = job.Status.ToString(), job.IncomingAttemptCount, job.IncomingAttemptLimit,
                job.IncomingRetryEligible, transportCompleted = delivered, packetsAttempted = Count("PacketsAttempted"), packetsAcknowledged = Count("PacketsAcknowledged"),
                expectedPackets = Count("ExpectedPackets"), acknowledgedBlocks = state.RootElement.TryGetProperty("AcknowledgedBlocks", out var blocks) ? blocks.GetArrayLength() : (int?)null,
                observedRom = observed.Rom, observedSoftware = observed.Software, targetActivated = plan.ActivatedAtUtc != null, targetBatchId = plan.TargetBatchId });
            Assert.False(job.Status == FirmwareUpdateJobStatus.Failed && !job.IncomingRetryEligible && !delivered,
                "The retained native job exhausted its approved attempts without complete transport.");
            return delivered && job.IncomingAttemptCount > initialAttempts && observed == (targetRom, targetSoftware) && plan.ActivatedAtUtc != null;
        });
        await Wait("target configuration acknowledgements", TimeSpan.FromMinutes(40), async db =>
        {
            var plan = await db.FirmwareConfigurationTransitions.AsNoTracking().SingleAsync(row => row.Id == planId);
            if (plan.TargetBatchId == null) return false;
            var batch = await db.DownloadBatches.AsNoTracking().Include(row => row.Items).SingleAsync(row => row.Id == plan.TargetBatchId);
            Write("target-download-progress.json", new { status = batch.Status.ToString(), acknowledgements = batch.Items.Count(row => row.Succeeded), total = batch.Items.Count });
            if (batch.Status != DownloadBatchStatus.Completed) return false;
            Assert.Equal(targetRecords, batch.Items.Count); Assert.All(batch.Items, item => Assert.True(item.Succeeded));
            Assert.Equal(targetVersionId, (await db.Terminals.FindAsync(terminalId))!.FirmwareVersionId);
            if (batch.NccSessionId == null || await db.NccSessions.AnyAsync(row => row.Id == batch.NccSessionId && row.Status == NccSessionStatus.Active)) return false;
            var evidence = await client.GetFromJsonAsync<JsonElement>($"/api/firmware/jobs/{jobId}");
            Assert.True(evidence.GetProperty("firmwareUpdateVerified").GetBoolean());
            Assert.True(evidence.GetProperty("targetConfigurationAcknowledged").GetBoolean());
            var version = evidence.GetProperty("targetVersionObservation");
            Assert.Equal(targetRom, version.GetProperty("partNumber").GetString()); Assert.Equal(targetSoftware, version.GetProperty("software").GetString());
            var sessionId = version.GetProperty("nccSessionId").GetGuid();
            var report = await client.GetFromJsonAsync<JsonElement>($"/api/ncc/sessions/{sessionId}/firmware-update-observations");
            var matched = Assert.Single(report.GetProperty("observations").EnumerateArray());
            Assert.Equal(jobId, matched.GetProperty("jobId").GetGuid()); Assert.Equal(targetRom, matched.GetProperty("partNumber").GetString());
            Assert.Equal(targetSoftware, matched.GetProperty("software").GetString()); Assert.True(matched.GetProperty("firmwareUpdateVerified").GetBoolean());
            Write("target-acknowledged.json", new { targetRom, targetSoftware, acknowledgements = batch.Items.Count, sessionId,
                firmwareUpdateVerified = true, nativeServiceStillToBeObserved = true });
            return true;
        });
        Write("ready-for-restart.json", new { nccPort, targetRom, targetSoftware, nativeServiceStillToBeObserved = true });
        await Wait("independent restart readiness", TimeSpan.FromMinutes(30), _ => Task.FromResult(File.Exists(Path.Combine(directory, "restart.ready"))));
        var restartedAfter = DateTime.UtcNow;
        await Wait("fresh matched native contact after restart", TimeSpan.FromMinutes(30), async db =>
        {
            var contact = await db.NccSessions.AsNoTracking().Where(row => row.TerminalId == terminalId && row.StartedAtUtc >= restartedAfter &&
                row.Status == NccSessionStatus.Closed && db.DlogTransactions.Any(record => record.NccSessionId == row.Id &&
                    record.TerminalId == terminalId && record.Direction == (int)DlogDirection.TerminalToHost))
                .OrderByDescending(row => row.StartedAtUtc).FirstOrDefaultAsync();
            if (contact == null) return false;
            var observation = await LatestObservation(db);
            var versionOnThisContact = observation?.NccSessionId == contact.Id;
            if (versionOnThisContact) Assert.Equal((targetRom, targetSoftware), FieldEventCatalog.ReadControllerVersion(observation!.RawPayload));
            Write("fresh-contact.json", new { sessionId = contact.Id, contact.StartedAtUtc, contact.EndedAtUtc, versionOnThisContact, nativeServiceStillToBeObserved = true });
            return true;
        });

        Task<DlogTransaction?> LatestObservation(HostPlatformDbContext db) => db.DlogTransactions.AsNoTracking().Where(row => row.TerminalId == terminalId &&
            row.NccSessionId != null && row.NccSession!.TerminalId == terminalId && row.NccVersionObservation != null &&
            row.Direction == (int)DlogDirection.TerminalToHost && row.MessageType == 60)
            .OrderByDescending(row => row.CapturedAtUtc).ThenByDescending(row => row.Id).FirstOrDefaultAsync();
        async Task Wait(string label, TimeSpan duration, Func<HostPlatformDbContext, Task<bool>> check)
        {
            var deadline = DateTime.UtcNow + duration;
            while (DateTime.UtcNow < deadline)
            {
                Assert.False(File.Exists(Path.Combine(directory, "stop.ready")), "Independent continuation stopped.");
                await using var scope = factory.Services.CreateAsyncScope();
                if (await check(scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>())) return;
                await Task.Delay(TimeSpan.FromSeconds(3));
            }
            Assert.Fail("No verified " + label + " before the independent continuation deadline.");
        }
        void Write(string name, object value)
        {
            var path = Path.Combine(directory, name); var temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(value, json)); File.Move(temporary, path, overwrite: true);
        }
    }
}
