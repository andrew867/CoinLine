using System.Text.Json;
using HostPlatform.Domain;
using HostPlatform.Infrastructure.Persistence;
using HostPlatform.Infrastructure.Tables;
using HostPlatform.Protocols.Ncc;
using HostPlatform.Protocols.Tables;
using Microsoft.EntityFrameworkCore;

namespace HostPlatform.Api.Services;

public sealed record DlaRecoveryImageBinding(Guid FirmwareVersionId, string FirmwareVersion, string DlaVersion, string Sha256);
public sealed record DlaRecoveryTargetBinding(Guid ArtifactId, string FirmwareVersion, string DlaVersion, string Sha256);
public sealed record DlaRecoveryCompatibilityBinding(Guid RuleId, Guid RequiredTerminalFirmwareVersionId);
public sealed record DlaRecoveryJobBinding(Guid Id, Guid FirmwareId, DlaRecoveryImageBinding Source,
    DlaRecoveryTargetBinding Target, DlaRecoveryCompatibilityBinding Compatibility, IReadOnlyList<int> ApprovedBlocks)
{
    public int? ApprovedAttemptLimit { get; init; }
    public int? AttemptsStarted { get; init; }
}
public sealed record DlaRecoveryMt94Original(Guid ScheduleId, Guid BatchId, Guid NccSessionId, int TableNumber,
    string PayloadSha256, bool Mt14Acknowledged);
public sealed record DlaRecoveryMt94Evidence(DlaRecoveryMt94Original Original, int AssignmentCount,
    int ReplacementAssignmentsBetweenSessions, bool NoReplacementAssignedBetweenSessions);
public sealed record DlaRecoveryInterruption(int ConfiguredPacket);
public sealed record DlaRecoverySessionEvidence(Guid SessionId, int Ordinal, DateTime AcceptedAtUtc, DateTime ClosedAtUtc,
    int RequestReason, IReadOnlyList<int> RequestedBlocks, IReadOnlyList<int> DeliveredBlocks,
    int XmodemPacketsWritten, int XmodemPacketsAcknowledged, int? ConfiguredInterruptionPacket,
    int? ObservedInterruptionPacket, bool Interrupted, bool Success, string CloseDisposition);
public sealed record DlaRecoveryReport(string Schema, string Source, DlaRecoveryJobBinding Job, DlaRecoveryMt94Evidence Mt94,
    DlaRecoveryInterruption Interruption, IReadOnlyList<DlaRecoverySessionEvidence> Sessions, string FinalDisposition);

public sealed class IncomingDlaRecoveryReportService(HostPlatformDbContext db)
{
    private static readonly HashSet<string> CloseDispositions =
        ["injected-after-packet", "transfer-complete", "peer-closed", "protocol-failure", "server-error"];

    public async Task<DlaRecoveryReport> ReadAsync(Guid jobId, CancellationToken ct)
    {
        var job = await db.FirmwareUpdateJobs.AsNoTracking().Include(row => row.FirmwarePackage)
            .SingleOrDefaultAsync(row => row.Id == jobId, ct)
            ?? throw new InvalidOperationException("Firmware job not found.");
        ValidateRecoveryBinding(job.SimulationMode, job.CodeTransitionId, job.CodeScheduleId, job.FirmwareArtifactId,
            job.ApprovedCompatibilityRuleId, job.ApprovedSourceImageSha256Hex, job.ApprovedArtifactSha256Hex,
            job.IncomingInterruptAfterPackets);
        var sourceSha = job.ApprovedSourceImageSha256Hex!;
        var targetSha = job.ApprovedArtifactSha256Hex!;
        var artifactId = job.FirmwareArtifactId.GetValueOrDefault();

        var plan = await db.FirmwareConfigurationTransitions.AsNoTracking().SingleAsync(row => row.Id == job.CodeTransitionId, ct);
        var compatibility = await db.FirmwareCompatibilityRules.AsNoTracking().SingleOrDefaultAsync(row =>
            row.Id == job.ApprovedCompatibilityRuleId && row.FirmwarePackageId == job.FirmwarePackageId &&
            row.RequiredTerminalFirmwareVersionId == plan.SourceFirmwareVersionId, ct)
            ?? throw new InvalidOperationException("The approved compatibility binding is missing or changed.");
        var schedule = await db.ScheduledTableDownloads.AsNoTracking().Include(row => row.LastBatch)!.ThenInclude(row => row!.Items)
            .SingleAsync(row => row.Id == job.CodeScheduleId && row.TerminalId == job.TerminalId, ct);
        var batch = schedule.LastBatch;
        if (schedule.CompletedAtUtc == null || batch?.NccSessionId == null || batch.Id != schedule.LastBatchId ||
            batch.ScheduleId != schedule.Id || batch.Status != DownloadBatchStatus.Completed || batch.Items.Count != 1 ||
            !batch.Items.Single().Succeeded)
            throw new InvalidOperationException("The original MT94 delivery is not durably complete.");
        var mt14 = await db.NccSessionFrames.AsNoTracking().Where(row => row.NccSessionId == batch.NccSessionId &&
            !row.SentByHost && row.TerminalMatched).Select(row => row.RawBytes).ToListAsync(ct);
        if (!mt14.Any(raw => NccFrameCodec.TryDecode(raw, NccParseMode.Strict) is { Success: true, Packet.Data: [14, 94] }))
            throw new InvalidOperationException("The original MT94 has no retained MT14/94 acknowledgement.");

        var sessions = (await db.FirmwareUpdateSafetyChecks.AsNoTracking().Where(row => row.FirmwareUpdateJobId == job.Id &&
                row.Code == "dla_code_server_session").Select(row => row.DetailJson).ToListAsync(ct))
            .Select(ParseSession).OrderBy(row => row.Ordinal).ToArray();
        var approvedBlocks = await ReadApprovedBlocks(job, plan, ct);
        ValidateSessions(sessions, approvedBlocks.Select(value => (int)value).ToArray(), job.IncomingInterruptAfterPackets, job.IncomingAttemptLimit);
        var firstAccepted = sessions.SingleOrDefault(row => row.Ordinal == 1)?.AcceptedAtUtc;
        var retainedAccepted = sessions.Length > 1 ? sessions[^1].AcceptedAtUtc : (DateTime?)null;
        var replacements = firstAccepted == null || retainedAccepted == null ? 0 :
            await db.ScheduledTableDownloads.AsNoTracking().CountAsync(row =>
            row.TerminalId == job.TerminalId && row.Id != schedule.Id &&
            (row.CreatedAtUtc > firstAccepted && row.CreatedAtUtc <= retainedAccepted ||
             row.CompletedAtUtc > firstAccepted && row.CompletedAtUtc <= retainedAccepted) && row.TableSet!.Versions.Any(version =>
                version.TableDefinition!.TableNumber == CodeDownloadWire.MessageType), ct);
        var finalDisposition = job.Status switch
        {
            FirmwareUpdateJobStatus.Completed when sessions.Length >= 2 && sessions[^1].Success => "completed",
            FirmwareUpdateJobStatus.Completed => "retry-pending",
            FirmwareUpdateJobStatus.Cancelled => "cancelled",
            FirmwareUpdateJobStatus.Failed when job.IncomingRetryEligible => "retry-pending",
            FirmwareUpdateJobStatus.Failed => "failed",
            _ => "retry-pending"
        };
        return new DlaRecoveryReport("coinline.dla.recovery.v1", "coinline-production",
            new DlaRecoveryJobBinding(job.Id, job.FirmwarePackageId,
                new DlaRecoveryImageBinding(plan.SourceFirmwareVersionId, plan.SourceControllerRom,
                    plan.SourceControllerSoftware, sourceSha.ToLowerInvariant()),
                new DlaRecoveryTargetBinding(artifactId, plan.TargetControllerRom,
                    plan.TargetControllerSoftware, targetSha.ToLowerInvariant()),
                new DlaRecoveryCompatibilityBinding(compatibility.Id, compatibility.RequiredTerminalFirmwareVersionId!.Value),
                approvedBlocks.Select(value => (int)value).ToArray())
                { ApprovedAttemptLimit = job.IncomingAttemptLimit, AttemptsStarted = job.IncomingAttemptCount },
            new DlaRecoveryMt94Evidence(new DlaRecoveryMt94Original(schedule.Id, batch.Id, batch.NccSessionId.Value,
                CodeDownloadWire.MessageType, plan.CodeRecordSha256Hex.ToLowerInvariant(), true), 1 + replacements, replacements, replacements == 0),
            new DlaRecoveryInterruption(job.IncomingInterruptAfterPackets), sessions, finalDisposition);
    }

    private async Task<byte[]> ReadApprovedBlocks(FirmwareUpdateJob job, FirmwareConfigurationTransition plan, CancellationToken ct)
    {
        var record = await db.TableVersions.AsNoTracking().SingleAsync(row => row.Id == plan.CodeRecordVersionId, ct);
        if (!string.Equals(TableDistributionService.ComputePayloadSha256Hex(record), plan.CodeRecordSha256Hex,
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The approved MT94 record changed after job binding.");
        return CodeDownloadWire.SelectedBlocks(TableDistributionService.GetEffectivePayload(record));
    }

    public static DlaRecoverySessionEvidence ParseSession(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.TryGetProperty("requestSha256", out _) || root.TryGetProperty("authentication", out _))
                throw new InvalidOperationException("Recovery evidence must not retain request digests or authentication material.");
            var disposition = root.GetProperty("closeDisposition").GetString() ?? "";
            if (!CloseDispositions.Contains(disposition)) throw new InvalidOperationException("Unsupported recovery close disposition.");
            return new DlaRecoverySessionEvidence(root.GetProperty("sessionId").GetGuid(), root.GetProperty("ordinal").GetInt32(),
                root.GetProperty("acceptedAtUtc").GetDateTime(), root.GetProperty("closedAtUtc").GetDateTime(),
                root.GetProperty("requestReason").GetInt32(), ReadIntArray(root, "requestedBlocks"), ReadIntArray(root, "deliveredBlocks"),
                root.GetProperty("xmodemPacketsWritten").GetInt32(), root.GetProperty("xmodemPacketsAcknowledged").GetInt32(),
                ReadNullableInt(root, "configuredInterruptionPacket"), ReadNullableInt(root, "observedInterruptionPacket"),
                root.GetProperty("interrupted").GetBoolean(), root.GetProperty("success").GetBoolean(), disposition);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        { throw new InvalidOperationException("A durable recovery session record is malformed.", ex); }
    }

    private static int[] ReadIntArray(JsonElement root, string name) =>
        root.GetProperty(name).EnumerateArray().Select(item => item.GetInt32()).ToArray();
    private static int? ReadNullableInt(JsonElement root, string name) => root.GetProperty(name).ValueKind == JsonValueKind.Null
        ? null : root.GetProperty(name).GetInt32();

    public static void ValidateRecoveryBinding(bool simulationMode, Guid? transitionId, Guid? scheduleId, Guid? artifactId,
        Guid? compatibilityRuleId, string? sourceSha256, string? targetSha256, int configuredPacket)
    {
        if (simulationMode || transitionId == null || scheduleId == null || artifactId == null || compatibilityRuleId == null ||
            !ValidSha256(sourceSha256) || !ValidSha256(targetSha256) || configuredPacket < 1)
            throw new InvalidOperationException("The job has no complete production recovery binding.");
    }

    private static bool ValidSha256(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);

    public static void ValidateSessions(IReadOnlyList<DlaRecoverySessionEvidence> sessions,
        IReadOnlyList<int> approvedBlocks, int configuredPacket, int approvedAttemptLimit = 10)
    {
        if (configuredPacket < 1 || approvedAttemptLimit is < 2 or > 10 || sessions.Count > approvedAttemptLimit || approvedBlocks.Count == 0 ||
            approvedBlocks.Any(block => block is < 0 or > 255) ||
            approvedBlocks.Distinct().Count() != approvedBlocks.Count || !approvedBlocks.SequenceEqual(approvedBlocks.Order()))
            throw new InvalidOperationException("Recovery report configuration is invalid.");
        if (sessions.Select(row => row.SessionId).Distinct().Count() != sessions.Count ||
            sessions.Select(row => row.Ordinal).Distinct().Count() != sessions.Count)
            throw new InvalidOperationException("Recovery session evidence contains duplicate identities or ordinals.");
        for (var index = 0; index < sessions.Count; index++)
        {
            var session = sessions[index];
            if (session.Ordinal != index + 1 || session.AcceptedAtUtc > session.ClosedAtUtc ||
                index > 0 && sessions[index - 1].ClosedAtUtc > session.AcceptedAtUtc ||
                session.XmodemPacketsWritten < 0 || session.XmodemPacketsAcknowledged < 0 ||
                session.XmodemPacketsAcknowledged > session.XmodemPacketsWritten ||
                !session.DeliveredBlocks.SequenceEqual(session.RequestedBlocks.Take(session.DeliveredBlocks.Count)))
                throw new InvalidOperationException("Recovery session ordering or packet evidence is invalid.");
        }
        if (sessions.Count >= 1)
        {
            var first = sessions[0];
            if (first.RequestReason != 1 || !first.RequestedBlocks.SequenceEqual(approvedBlocks) ||
                first.ConfiguredInterruptionPacket != configuredPacket || first.ObservedInterruptionPacket != configuredPacket ||
                !first.Interrupted || first.Success || first.CloseDisposition != "injected-after-packet")
                throw new InvalidOperationException("The first recovery session is not the configured reason-1 interruption.");
        }
        var acknowledged = sessions.Count == 0 ? new HashSet<int>() : sessions[0].DeliveredBlocks.ToHashSet();
        for (var index = 1; index < sessions.Count; index++)
        {
            var retained = sessions[index];
            var remaining = approvedBlocks.Where(block => !acknowledged.Contains(block)).ToArray();
            if (retained.RequestReason != 2 || retained.ConfiguredInterruptionPacket != null ||
                retained.ObservedInterruptionPacket != null || retained.Interrupted || sessions[index - 1].Success || remaining.Length == 0 ||
                (!retained.RequestedBlocks.SequenceEqual(approvedBlocks) && !retained.RequestedBlocks.SequenceEqual(remaining)) ||
                retained.Success && (retained.CloseDisposition != "transfer-complete" ||
                    !retained.DeliveredBlocks.SequenceEqual(retained.RequestedBlocks) ||
                    approvedBlocks.Any(block => !acknowledged.Contains(block) && !retained.DeliveredBlocks.Contains(block))) ||
                !retained.Success && retained.CloseDisposition == "transfer-complete")
                throw new InvalidOperationException("The retained reason-2 recovery session is invalid.");
            acknowledged.UnionWith(retained.DeliveredBlocks);
        }
    }
}
