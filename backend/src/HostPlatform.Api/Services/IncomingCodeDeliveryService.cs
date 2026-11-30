using System.Data;
using System.Text;
using System.Text.Json;
using HostPlatform.Api.Audit;
using HostPlatform.Api.Firmware;
using HostPlatform.Api.Hosting;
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
    IOptions<DlTransportEnvironmentOptions> transportOptions, IOptions<PlatformOptions> platform, TimeProvider clock,
    IConfiguration configuration)
{
    private sealed record Claim(Guid JobId, int Attempt, int Limit, DlaAuthorizedPayload Grant,
        byte[] ApprovedBlocks, byte[] AcknowledgedBefore, Guid SessionId, byte RequestReason, Guid? CutpointId);
    private static int StepIndex(int attempt) => 100 + (attempt - 1) * 10;

    public async Task<DlaAuthorizedSessionResult> ServeAsync(IAsyncDuplexTransport io, DlaAuthorizedSessionOptions options,
        CancellationToken ct, Guid? acceptedSessionId = null)
    {
        var sessionId = acceptedSessionId ?? Guid.NewGuid();
        if (sessionId == Guid.Empty) throw new ArgumentException("A code session needs a nonzero identity.", nameof(acceptedSessionId));
        Claim? claim = null;
        var result = await DlaAuthorizedCodeServerSession.RunAsync(io, async (request, token) =>
        {
            claim = await AuthorizeAsync(request, sessionId, token);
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

    private async Task<Claim?> AuthorizeAsync(ReadOnlyMemory<byte> request, Guid sessionId, CancellationToken ct)
    {
        if (!policy.AllowLiveFlashing || !transportOptions.Value.LiveDlaEnabled || !db.Database.IsRelational())
            return null;
        var terminalIdentity = IncomingCodeRequest.TerminalIdentity(request.Span);
        if (terminalIdentity == null) return null;
        var requestReason = request.Span[1];

        try
        {
            var cutpoint = configuration.GetSection(IncomingCodePacket2CutpointOptions.SectionName)
                .Get<IncomingCodePacket2CutpointOptions>() ?? new();
            if (!cutpoint.IsValid) return null;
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
            if (!await db.FirmwareCompatibilityRules.AnyAsync(rule => rule.FirmwarePackageId == package.Id &&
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
            var cutThisAttempt = cutpoint.Enabled && cutpoint.JobId == job.Id && attempt == 1;
            if (cutThisAttempt && (requestReason != 1 || await db.AuditEvents.AnyAsync(row => row.Id == cutpoint.ArmId, ct)))
                return null;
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
            if (cutThisAttempt)
            {
                // The existing primary key atomically reserves the stable arm across jobs.
                AddSessionAudit(cutpoint.ArmId, "firmware.qualification", "packet2_cutpoint_armed", job.Id, job.TerminalId,
                    new { schemaVersion = 1, cutpointId = cutpoint.ArmId, jobId = job.Id, sessionId, attempt, requestReason, packetOrdinal = 2 }, cutpoint.ArmId);
            }
            AddSessionAudit(sessionId, "firmware.job", "incoming_code_claim", job.Id, job.TerminalId,
                new { job.CodeTransitionId, job.CodeScheduleId, selectedBlockCount = blocks.Length, approvedBlockCount = approvedBlocks.Length,
                    priorAcknowledgedBlockCount = acknowledgedBefore.Length, attempt, maximumAttempts = job.IncomingAttemptLimit, repeat, requestReason,
                    sessionId, cutpointId = cutThisAttempt ? (Guid?)cutpoint.ArmId : null });
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return new Claim(job.Id, attempt, job.IncomingAttemptLimit,
                new DlaAuthorizedPayload(image, job.ApprovedArtifactSha256Hex, blocks) { CloseAfterSecondPacket = cutThisAttempt },
                approvedBlocks, acknowledgedBefore, sessionId, requestReason, cutThisAttempt ? cutpoint.ArmId : null);
        }
        catch (InvalidOperationException) { return null; }
        catch (Exception ex) when (ex is DbUpdateConcurrencyException || ex.GetBaseException() is PostgresException
            { SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.UniqueViolation }) { return null; }
    }

    private void AddSessionAudit(Guid id, string category, string action, Guid jobId, Guid terminalId, object detail, Guid? correlation = null) =>
        db.AuditEvents.Add(new AuditEvent
        {
            Id = id, Category = category, Action = action, Actor = "system", Resource = $"FirmwareUpdateJob:{jobId}",
            TerminalId = terminalId, CorrelationId = correlation?.ToString("D"), DetailJson = JsonSerializer.Serialize(detail)
        });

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
        var complete = result.TransportCompleted && acknowledgedBlocks.SequenceEqual(claim.ApprovedBlocks);
        var cutpointFired = claim.CutpointId.HasValue && result.RequestedInterruptionOccurred && result.PacketsSent == 2 &&
            result.PacketsAttempted == 2 && result.PacketsAcknowledged == 1 &&
            result.Events.Any(item => item.Direction == "out" && item.Kind == "packet" && item.Packet == 2);
        if (result.RequestedInterruptionOccurred && !cutpointFired)
            throw new InvalidOperationException("The requested cutpoint outcome needs reconciliation.");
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
        job.SafetyStateJson = JsonSerializer.Serialize(new { mode = "incoming_code", TransportCompleted = complete, result.ApplicationResponseSeen,
            result.PacketsSent, result.RequestedBlockCount, deliveredBlockCount = result.DeliveredBlocks.Count,
            result.ExpectedPackets, result.PacketsAttempted, result.PacketsAcknowledged, result.LastTransferControl, result.DefinitivelyIncomplete,
            RequestedBlocks = claim.Grant.Blocks.Select(block => (int)block).ToArray(),
            PriorAcknowledgedBlocks = claim.AcknowledgedBefore.Select(block => (int)block).ToArray(),
            AcknowledgedBlocks = acknowledgedBlocks.Select(block => (int)block).ToArray(), approvedBlockCount = claim.ApprovedBlocks.Length,
            outcomeDetail = result.Detail,
            sessionId = claim.SessionId, requestReason = claim.RequestReason, cutpointId = claim.CutpointId,
            packet2CutpointFired = cutpointFired, result.PacketsWritten,
            attempt = claim.Attempt, maximumAttempts = claim.Limit, retryEligible = job.IncomingRetryEligible,
            targetVersionVerified = false, serviceVerified = false });
        ApiAudit.Write(db, null, "firmware.job", "incoming_code_outcome", $"FirmwareUpdateJob:{id}",
            new { TransportCompleted = complete, result.ApplicationResponseSeen, result.PacketsSent, result.RequestedBlockCount,
                result.ExpectedPackets, result.PacketsAttempted, result.PacketsAcknowledged, result.LastTransferControl, result.DefinitivelyIncomplete,
                approvedBlockCount = claim.ApprovedBlocks.Length, acknowledgedBlockCount = acknowledgedBlocks.Length,
                outcomeDetail = result.Detail,
                sessionId = claim.SessionId, requestReason = claim.RequestReason, cutpointId = claim.CutpointId,
                packet2CutpointFired = cutpointFired, result.PacketsWritten,
                attempt = claim.Attempt, retryEligible = job.IncomingRetryEligible }, job.TerminalId);
        if (cutpointFired)
        {
            var fired = ApiAudit.Write(db, null, "firmware.qualification", "packet2_cutpoint_fired", $"FirmwareUpdateJob:{id}",
                new { schemaVersion = 1, cutpointId = claim.CutpointId, jobId = id, sessionId = claim.SessionId,
                    attempt = claim.Attempt, requestReason = claim.RequestReason, packetOrdinal = 2,
                    packetsWritten = result.PacketsWritten, packetsAcknowledged = result.PacketsAcknowledged,
                    closeBoundary = "after_packet_2_write_before_ack_read" }, job.TerminalId);
            fired.CorrelationId = claim.CutpointId!.Value.ToString("D");
        }
        await db.SaveChangesAsync(ct);
    }
}
