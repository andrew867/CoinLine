using System.Data;
using System.Text;
using System.Text.Json;
using HostPlatform.Api.Audit;
using HostPlatform.Api.Firmware;
using HostPlatform.Api.Options;
using HostPlatform.Domain;
using HostPlatform.Firmware;
using HostPlatform.Infrastructure.Persistence;
using HostPlatform.Infrastructure.Tables;
using HostPlatform.Protocols.Dlog;
using HostPlatform.Protocols.Tables;
using HostPlatform.Transport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace HostPlatform.Api.Services;

// Request bytes are used only for comparison during the callback. Never persist
// the request, its digest, authentication field or any rejected field values.
internal static class IncomingCodeRequest
{
    public static string? TerminalIdentity(ReadOnlySpan<byte> request) =>
        request.Length == 69 && request[0] == 0 && request[1] is 1 or 2
            ? Convert.ToHexString(request.Slice(2, 5)) : null;

    public static bool MatchesImmutableFields(ReadOnlySpan<byte> request, string terminal, string sourceRom, ReadOnlySpan<byte> code)
    {
        if (TerminalIdentity(request) != terminal || !CodeDownloadWire.IsEnabled(code) ||
            ReadLabel(request.Slice(7, 7)) != sourceRom || ReadLabel(request.Slice(14, 4)) == null)
            return false;
        // Compare the two requested revision fields as delivered, not a
        // guessed version alias. The current download application is distinct
        // from the ordinary controller software report.
        if (!request.Slice(18, 11).SequenceEqual(code.Slice(19, 11)))
            return false;
        return CodeDownloadWire.MatchesServerAuthentication(code, request.Slice(29, 6));
    }

    public static byte[] RequestedBlocks(ReadOnlySpan<byte> request)
    {
        var blocks = new List<byte>();
        for (var number = 0; number < 256; number++)
            if ((request[37 + (number >> 3)] & (1 << (number & 7))) != 0) blocks.Add((byte)number);
        return blocks.ToArray();
    }

    private static string? ReadLabel(ReadOnlySpan<byte> bytes)
    {
        int length = bytes.Length;
        while (length > 0 && bytes[length - 1] is 0 or 0xff or 0x20) length--;
        if (length == 0) return null;
        foreach (byte value in bytes[..length]) if (value is < 0x20 or > 0x7e) return null;
        return Encoding.ASCII.GetString(bytes[..length]);
    }
}

/// <summary>Claims an exact independently approved delivery before returning any registered image bytes.</summary>
public sealed class IncomingCodeDeliveryService(HostPlatformDbContext db, IFirmwareExecutionPolicy policy,
    IOptions<DlTransportEnvironmentOptions> transportOptions, IOptions<PlatformOptions> platform, TimeProvider clock)
{
    private sealed record Claim(Guid JobId, Guid SessionId, DateTime AcceptedAtUtc, int Attempt, int Limit,
        int RequestReason, DlaAuthorizedPayload Grant, byte[] ApprovedBlocks, byte[] AcknowledgedBefore);
    private static int StepIndex(int attempt) => 100 + (attempt - 1) * 10;

    public static int? ResolveInterruptionPacket(int configuredPacket, int completedAttempts, int requestReason)
    {
        if (configuredPacket <= 0) return 0;
        if (completedAttempts == 0 && requestReason == 1) return configuredPacket;
        if (completedAttempts > 0 && requestReason == 2) return 0;
        return null;
    }

    public async Task<DlaAuthorizedSessionResult> ServeAsync(IAsyncDuplexTransport io, DlaAuthorizedSessionOptions options, CancellationToken ct)
    {
        var sessionId = Guid.NewGuid();
        var acceptedAtUtc = clock.GetUtcNow().UtcDateTime;
        Claim? claim = null;
        var result = await DlaAuthorizedCodeServerSession.RunAsync(io, async (request, token) =>
        {
            claim = await AuthorizeAsync(sessionId, acceptedAtUtc, request, token);
            return claim?.Grant;
        }, options, ct);
        if (claim != null)
        {
            // A cancelled/crashed listener leaves the durable claim Running
            // rather than making an unknown outcome eligible for another transfer.
            using var persist = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await RecordOutcomeAsync(claim, result, persist.Token);
        }
        return result;
    }

    private async Task<Claim?> AuthorizeAsync(Guid sessionId, DateTime acceptedAtUtc, ReadOnlyMemory<byte> request, CancellationToken ct)
    {
        if (!policy.AllowLiveFlashing || !transportOptions.Value.LiveDlaEnabled || !db.Database.IsRelational())
            return null;
        var terminalIdentity = IncomingCodeRequest.TerminalIdentity(request.Span);
        if (terminalIdentity == null) return null;
        var requestReason = request.Span[1];

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var candidates = await db.FirmwareUpdateJobs.AsNoTracking().Include(row => row.FirmwarePackage).Include(row => row.FirmwareArtifact)
                .Where(row => row.Terminal!.TerminalIdHex == terminalIdentity && row.Terminal.DeactivatedAtUtc == null &&
                    row.CodeTransitionId != null && row.CodeScheduleId != null && !row.SimulationMode &&
                    row.ApprovedAtUtc != null && row.IncomingAttemptLimit >= 1 && row.IncomingAttemptLimit <= 10 &&
                    ((row.Status == FirmwareUpdateJobStatus.Completed && row.IncomingAttemptCount == 0 &&
                        !row.Steps.Any(step => step.Name.StartsWith("live_"))) ||
                     (row.Status == FirmwareUpdateJobStatus.Failed && row.IncomingRetryEligible &&
                        row.IncomingAttemptCount > 0 && row.IncomingAttemptCount < row.IncomingAttemptLimit)))
                .Take(2).ToListAsync(ct);
            if (candidates.Count != 1) return null;
            var job = candidates[0];
            var repeat = job.IncomingAttemptCount > 0;
            var interrupt = ResolveInterruptionPacket(job.IncomingInterruptAfterPackets, job.IncomingAttemptCount, requestReason);
            if (interrupt == null) return null;
            if (job.IncomingAttemptCount > 0)
            {
                var last = StepIndex(job.IncomingAttemptCount);
                // A retry needs the persisted outcome of the previous attempt.
                // A Running claim or any completed transport is never reusable.
                if (!await db.FirmwareUpdateSteps.AnyAsync(step => step.FirmwareUpdateJobId == job.Id &&
                        step.Name == "live_code_claim" && step.StepIndex == last && step.Succeeded, ct) ||
                    !await db.FirmwareUpdateSteps.AnyAsync(step => step.FirmwareUpdateJobId == job.Id &&
                        step.Name == "live_code_transport" && step.StepIndex == last + 1 &&
                        step.StepStatus == FirmwareUpdateStepStatus.Failed && !step.Succeeded, ct) ||
                    await db.FirmwareUpdateSteps.AnyAsync(step => step.FirmwareUpdateJobId == job.Id &&
                        step.Name == "live_code_transport" && step.Succeeded, ct))
                    return null;
            }
            var plan = await db.FirmwareConfigurationTransitions.AsNoTracking().SingleOrDefaultAsync(row =>
                row.Id == job.CodeTransitionId && row.TerminalId == job.TerminalId && row.CodeScheduleId == job.CodeScheduleId, ct);
            var package = job.FirmwarePackage;
            var artifact = job.FirmwareArtifact;
            if (plan == null || package == null || artifact == null || package.TargetFirmwareVersionId != plan.TargetFirmwareVersionId ||
                package.PrimaryArtifactId != artifact.Id || artifact.FirmwarePackageId != package.Id || artifact.Kind != "primary" ||
                artifact.SizeBytes != job.ApprovedArtifactSizeBytes || artifact.SizeBytes <= 0 ||
                artifact.SizeBytes > 256L * CodeDownloadWire.CodeBlockBytes || artifact.SizeBytes % CodeDownloadWire.CodeBlockBytes != 0 ||
                job.ApprovedArtifactSha256Hex == null || !string.Equals(job.ApprovedArtifactSha256Hex, artifact.Sha256Hex, StringComparison.OrdinalIgnoreCase) ||
                package.ArtifactChecksum.Length != 32 || !string.Equals(Convert.ToHexString(package.ArtifactChecksum), artifact.Sha256Hex, StringComparison.OrdinalIgnoreCase))
                return null;
            if (!await db.FirmwareCompatibilityRules.AnyAsync(rule =>
                (job.ApprovedCompatibilityRuleId == null || rule.Id == job.ApprovedCompatibilityRuleId) && rule.FirmwarePackageId == package.Id &&
                rule.RequiredTerminalFirmwareVersionId == plan.SourceFirmwareVersionId &&
                (rule.RequiredTargetSkuContains == null || rule.RequiredTargetSkuContains == ""), ct))
                return null;
            var (config, code) = await FirmwareConfigurationTransitionService.VerifyStagedConfiguration(db, plan, ct);
            _ = await FirmwareConfigurationTransitionService.VerifyScheduleReceipt(db, plan, config, code, ct);
            await FirmwareConfigurationTransitionService.EnsureLatestDeliveredCodeSchedule(db, plan.TerminalId, code.Schedule.Id, ct);
            var observation = await FirmwareConfigurationTransitionService.LatestObservation(db, plan.TerminalId, ct);
            if (observation == null || FieldEventCatalog.ReadControllerVersion(observation.RawPayload) != (plan.SourceControllerRom, plan.SourceControllerSoftware))
                return null;
            var record = TableDistributionService.GetEffectivePayload(code.Record);
            var start = CodeDownloadWire.StartAt(record);
            var now = clock.GetUtcNow().UtcDateTime;
            if (start == null || now < start || code.Schedule.FirmwareSlotEndAtUtc is { } end && now >= end ||
                !IncomingCodeRequest.MatchesImmutableFields(request.Span, terminalIdentity, plan.SourceControllerRom, record))
                return null;
            var approvedBlocks = CodeDownloadWire.SelectedBlocks(record);
            var blocks = IncomingCodeRequest.RequestedBlocks(request.Span);
            byte[] acknowledgedBefore = [];
            if (approvedBlocks.Length == 0 || blocks.Length == 0 || approvedBlocks.Any(block => block >= artifact.SizeBytes / CodeDownloadWire.CodeBlockBytes))
                return null;
            if (!repeat)
            {
                if (!blocks.SequenceEqual(approvedBlocks)) return null;
            }
            else
            {
                var previous = ReadAcknowledgedPrefix(job, approvedBlocks);
                if (previous == null) return null;
                // A full reason-2 repeat starts the approved stream again.
                // Both observed request reasons may request precisely the
                // remaining suffix after fully acknowledged records, not an
                // arbitrary subset, a new block or an unaudited initial replay.
                if (requestReason == 2 && blocks.SequenceEqual(approvedBlocks)) acknowledgedBefore = [];
                else if ((requestReason is 1 or 2) && previous.Length > 0 && previous.Length < approvedBlocks.Length &&
                    blocks.SequenceEqual(approvedBlocks.Skip(previous.Length))) acknowledgedBefore = previous;
                else return null;
            }
            var image = await FirmwareArtifactStorage.ReadVerifiedAsync(platform.Value.PayloadStorage.RootPath,
                artifact.StorageRef, artifact.SizeBytes, job.ApprovedArtifactSha256Hex, ct);

            var attempt = job.IncomingAttemptCount + 1;
            var claimed = await db.FirmwareUpdateJobs.Where(row => row.Id == job.Id && row.Status == job.Status &&
                !row.SimulationMode && row.ApprovedAtUtc == job.ApprovedAtUtc && row.CodeTransitionId == plan.Id &&
                row.CodeScheduleId == code.Schedule.Id && row.IncomingAttemptCount == job.IncomingAttemptCount &&
                row.IncomingAttemptLimit == job.IncomingAttemptLimit &&
                ((row.IncomingAttemptCount == 0 && !row.Steps.Any(step => step.Name.StartsWith("live_"))) ||
                 (row.IncomingRetryEligible && row.IncomingAttemptCount < row.IncomingAttemptLimit)))
                .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Status, FirmwareUpdateJobStatus.Running)
                    .SetProperty(row => row.IncomingAttemptCount, attempt).SetProperty(row => row.IncomingRetryEligible, false), ct);
            if (claimed != 1) return null;
            db.FirmwareUpdateSteps.Add(new FirmwareUpdateStep { FirmwareUpdateJobId = job.Id, StepIndex = StepIndex(attempt),
                Name = "live_code_claim", StepStatus = FirmwareUpdateStepStatus.Succeeded, Succeeded = true,
                Detail = $"Attempt {attempt}: matched the delivered schedule and verified primary artifact for an independently approved job." });
            ApiAudit.Write(db, null, "firmware.job", "incoming_code_claim", $"FirmwareUpdateJob:{job.Id}",
                new { job.CodeTransitionId, job.CodeScheduleId, selectedBlockCount = blocks.Length, approvedBlockCount = approvedBlocks.Length,
                    priorAcknowledgedBlockCount = acknowledgedBefore.Length, attempt, maximumAttempts = job.IncomingAttemptLimit, repeat, requestReason }, job.TerminalId);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return new Claim(job.Id, sessionId, acceptedAtUtc, attempt, job.IncomingAttemptLimit, requestReason,
                new DlaAuthorizedPayload(image, job.ApprovedArtifactSha256Hex, blocks, interrupt.Value), approvedBlocks, acknowledgedBefore);
        }
        catch (InvalidOperationException) { return null; }
        catch (Exception ex) when (ex is DbUpdateConcurrencyException || ex.GetBaseException() is PostgresException
            { SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.UniqueViolation }) { return null; }
    }

    private static byte[]? ReadAcknowledgedPrefix(FirmwareUpdateJob job, byte[] approved)
    {
        try
        {
            using var document = JsonDocument.Parse(job.SafetyStateJson);
            var state = document.RootElement;
            if (state.ValueKind != JsonValueKind.Object || !ReadBoolean("DefinitivelyIncomplete", true) || !ReadBoolean("TransportCompleted", false) ||
                !ReadBoolean("ApplicationResponseSeen", false) || !ReadInt("attempt", out var attempt) || attempt != job.IncomingAttemptCount ||
                !ReadInt("RequestedBlockCount", out var requestedCount) || !ReadInt("ExpectedPackets", out var expected) ||
                !ReadInt("PacketsAttempted", out var attempted) || attempted < 0 || attempted >= expected)
                return null;

            byte[] prior = [], requested = approved;
            var hasBlockEvidence = state.TryGetProperty("RequestedBlocks", out _);
            if (hasBlockEvidence)
            {
                if (!ReadBlocks("PriorAcknowledgedBlocks", out prior) || !ReadBlocks("RequestedBlocks", out requested) ||
                    !prior.SequenceEqual(approved.Take(prior.Length)) || !requested.SequenceEqual(approved.Skip(prior.Length))) return null;
            }
            else if (job.IncomingAttemptCount != 1) return null;
            if (requested.Length != requestedCount || requested.Length == 0 ||
                DlaXmodemStreamSender.RequiredPacketCount(requested.Length * (DlaCodeServerSession.DataHeaderSize + DlaCodeServerSession.LogicalBlockSize)) != expected)
                return null;

            // Older retained initial attempts did not store an ACK counter.
            // The sender cannot attempt ordinal N until every preceding
            // ordinal was ACKed, so N-1 is a conservative witnessed prefix.
            var acknowledged = Math.Max(0, attempted - 1);
            if (state.TryGetProperty("PacketsAcknowledged", out var count) &&
                (!count.TryGetInt32(out acknowledged) || acknowledged < Math.Max(0, attempted - 1) || acknowledged > attempted)) return null;
            var completed = prior.Concat(CompleteBlocks(requested, acknowledged, false)).ToArray();
            if (!completed.SequenceEqual(approved.Take(completed.Length))) return null;
            if (hasBlockEvidence && (!ReadBlocks("AcknowledgedBlocks", out var retained) || !retained.SequenceEqual(completed))) return null;
            return completed;

            bool ReadBoolean(string name, bool expectedValue) => state.TryGetProperty(name, out var value) &&
                value.ValueKind == (expectedValue ? JsonValueKind.True : JsonValueKind.False);
            bool ReadInt(string name, out int value) { value = 0; return state.TryGetProperty(name, out var field) && field.TryGetInt32(out value); }
            bool ReadBlocks(string name, out byte[] value)
            {
                value = [];
                if (!state.TryGetProperty(name, out var field) || field.ValueKind != JsonValueKind.Array || field.GetArrayLength() > 256) return false;
                var list = new List<byte>();
                foreach (var item in field.EnumerateArray()) { if (!item.TryGetByte(out var block)) return false; list.Add(block); }
                value = list.ToArray(); return value.SequenceEqual(value.Distinct().Order());
            }
        }
        catch (JsonException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    private static byte[] CompleteBlocks(IReadOnlyList<byte> requested, int acknowledgedPackets, bool completed) => completed
        ? requested.ToArray()
        : requested.Take((int)Math.Min(requested.Count, (long)acknowledgedPackets * 1024 /
            (DlaCodeServerSession.DataHeaderSize + DlaCodeServerSession.LogicalBlockSize))).ToArray();

    private async Task RecordOutcomeAsync(Claim claim, DlaAuthorizedSessionResult result, CancellationToken ct)
    {
        var id = claim.JobId;
        db.ChangeTracker.Clear();
        var job = await db.FirmwareUpdateJobs.SingleAsync(row => row.Id == id && row.Status == FirmwareUpdateJobStatus.Running &&
            row.IncomingAttemptCount == claim.Attempt && row.IncomingAttemptLimit == claim.Limit, ct);
        var acknowledgedBlocks = claim.AcknowledgedBefore.Concat(CompleteBlocks(claim.Grant.Blocks, result.PacketsAcknowledged, result.TransportCompleted)).ToArray();
        var deliveredThisSession = CompleteBlocks(claim.Grant.Blocks, result.PacketsAcknowledged, result.TransportCompleted);
        var complete = result.TransportCompleted && acknowledgedBlocks.SequenceEqual(claim.ApprovedBlocks);
        job.IncomingRetryEligible = !complete && result.DefinitivelyIncomplete && claim.Attempt < claim.Limit;
        var step = StepIndex(claim.Attempt);
        db.FirmwareUpdateSteps.Add(new FirmwareUpdateStep { FirmwareUpdateJobId = id, StepIndex = step + 1,
            Name = "live_code_transport", Succeeded = complete,
            StepStatus = complete ? FirmwareUpdateStepStatus.Succeeded : FirmwareUpdateStepStatus.Failed,
            Detail = $"Attempt {claim.Attempt}: " + (complete ? "approved code transport completed." :
                result.DefinitivelyIncomplete ? $"incomplete delivery; {result.PacketsAttempted} of {result.ExpectedPackets} packets attempted, {result.PacketsAcknowledged} acknowledged. {result.Detail}" :
                $"transport outcome requires reconciliation. {result.Detail}") });
        db.FirmwareUpdateSteps.Add(new FirmwareUpdateStep { FirmwareUpdateJobId = id, StepIndex = step + 2,
            Name = "live_code_application_response", Succeeded = result.ApplicationResponseSeen,
            StepStatus = result.ApplicationResponseSeen ? FirmwareUpdateStepStatus.Succeeded : FirmwareUpdateStepStatus.Pending,
            Detail = $"Attempt {claim.Attempt}: " + (result.ApplicationResponseSeen ? "application response observed." : "application response not observed.") });
        job.Status = complete && result.Success ? FirmwareUpdateJobStatus.Completed : FirmwareUpdateJobStatus.Failed;
        var closeDisposition = result.ObservedInterruptionPacket.HasValue ? "injected-after-packet" :
            complete && result.Success ? "transfer-complete" : result.LastTransferControl == "peer_closed" ? "peer-closed" :
            result.RequestReceived && result.AuthorizationMatched ? "protocol-failure" : "peer-closed";
        var closedAtUtc = clock.GetUtcNow().UtcDateTime;
        db.FirmwareUpdateSafetyChecks.Add(new FirmwareUpdateSafetyCheck
        {
            FirmwareUpdateJobId = id,
            Code = "dla_code_server_session",
            Passed = complete && result.Success,
            EvaluatedAtUtc = closedAtUtc,
            DetailJson = JsonSerializer.Serialize(new
            {
                sessionId = claim.SessionId,
                ordinal = claim.Attempt,
                acceptedAtUtc = claim.AcceptedAtUtc,
                closedAtUtc,
                requestReason = claim.RequestReason,
                requestedBlocks = claim.Grant.Blocks.Select(block => (int)block).ToArray(),
                deliveredBlocks = deliveredThisSession.Select(block => (int)block).ToArray(),
                xmodemPacketsWritten = result.PacketsAttempted,
                xmodemPacketsAcknowledged = result.PacketsAcknowledged,
                configuredInterruptionPacket = result.ConfiguredInterruptionPacket == 0 ? (int?)null : result.ConfiguredInterruptionPacket,
                observedInterruptionPacket = result.ObservedInterruptionPacket,
                interrupted = result.ObservedInterruptionPacket.HasValue,
                success = complete && result.Success,
                closeDisposition
            })
        });
        job.SafetyStateJson = JsonSerializer.Serialize(new { mode = "incoming_code", TransportCompleted = complete, result.ApplicationResponseSeen,
            result.PacketsSent, result.RequestedBlockCount, deliveredBlockCount = result.DeliveredBlocks.Count,
            result.ExpectedPackets, result.PacketsAttempted, result.PacketsAcknowledged, result.LastTransferControl, result.DefinitivelyIncomplete,
            RequestedBlocks = claim.Grant.Blocks.Select(block => (int)block).ToArray(),
            PriorAcknowledgedBlocks = claim.AcknowledgedBefore.Select(block => (int)block).ToArray(),
            AcknowledgedBlocks = acknowledgedBlocks.Select(block => (int)block).ToArray(), approvedBlockCount = claim.ApprovedBlocks.Length,
            outcomeDetail = result.Detail,
            attempt = claim.Attempt, maximumAttempts = claim.Limit, retryEligible = job.IncomingRetryEligible,
            sessionId = claim.SessionId,
            targetVersionVerified = false, serviceVerified = false });
        ApiAudit.Write(db, null, "firmware.job", "incoming_code_outcome", $"FirmwareUpdateJob:{id}",
            new { TransportCompleted = complete, result.ApplicationResponseSeen, result.PacketsSent, result.RequestedBlockCount,
                result.ExpectedPackets, result.PacketsAttempted, result.PacketsAcknowledged, result.LastTransferControl, result.DefinitivelyIncomplete,
                approvedBlockCount = claim.ApprovedBlocks.Length, acknowledgedBlockCount = acknowledgedBlocks.Length,
                outcomeDetail = result.Detail,
                attempt = claim.Attempt, retryEligible = job.IncomingRetryEligible }, job.TerminalId);
        await db.SaveChangesAsync(ct);
    }
}
