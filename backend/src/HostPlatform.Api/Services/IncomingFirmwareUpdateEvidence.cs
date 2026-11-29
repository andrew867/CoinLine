using HostPlatform.Domain;
using HostPlatform.Infrastructure.Persistence;
using HostPlatform.Protocols.Dlog;
using Microsoft.EntityFrameworkCore;

namespace HostPlatform.Api.Services;

internal sealed record MatchedTargetVersion(string PartNumber, string Software, DateTime ObservedAtUtc, Guid NccSessionId);

internal sealed record IncomingFirmwareUpdateEvidence(MatchedTargetVersion? TargetVersionObservation, bool TargetConfigurationAcknowledged)
{
    public bool FirmwareUpdateVerified => TargetVersionObservation != null && TargetConfigurationAcknowledged;

    // A completed host transfer is not a report of the running target. Use
    // the actual matched version record and exact activated configuration
    // batch instead of a registry label or a completed preparation status.
    public static async Task<IncomingFirmwareUpdateEvidence> ReadAsync(HostPlatformDbContext db, FirmwareUpdateJob job, CancellationToken ct)
    {
        var transport = job.Steps.Where(row => row.Name == "live_code_transport").MaxBy(row => row.StepIndex);
        var claim = transport == null ? null : job.Steps.SingleOrDefault(row => row.Name == "live_code_claim" && row.StepIndex == transport.StepIndex - 1);
        if (job.SimulationMode || job.CodeTransitionId is not { } planId || transport?.Succeeded != true || claim?.Succeeded != true)
            return new(null, false);

        var plan = await db.FirmwareConfigurationTransitions.AsNoTracking().SingleOrDefaultAsync(row => row.Id == planId &&
            row.TerminalId == job.TerminalId && row.CodeScheduleId == job.CodeScheduleId && row.ActivatedAtUtc != null && row.RecoveredAtUtc == null, ct);
        if (plan?.TargetObservationId is not { } observationId) return new(null, false);
        var observation = await db.DlogTransactions.AsNoTracking().SingleOrDefaultAsync(row => row.Id == observationId &&
            row.TerminalId == job.TerminalId && row.NccSessionId != null && row.NccSession!.TerminalId == job.TerminalId &&
            row.NccSession.Status != NccSessionStatus.Active && row.NccVersionObservation != null &&
            row.Direction == (int)DlogDirection.TerminalToHost && row.MessageType == FieldEventCatalog.SoftwareVersionMessageType &&
            row.RawPayload.Length == FieldEventCatalog.SoftwareVersionRecordLength && row.CapturedAtUtc >= claim.CreatedAtUtc, ct);
        if (observation == null || FieldEventCatalog.ReadControllerVersion(observation.RawPayload) !=
            (plan.TargetControllerRom, plan.TargetControllerSoftware)) return new(null, false);

        var target = new MatchedTargetVersion(plan.TargetControllerRom, plan.TargetControllerSoftware, observation.CapturedAtUtc,
            observation.NccSessionId!.Value);
        if (plan.TargetBatchId is not { } batchId) return new(target, false);
        var batch = await db.DownloadBatches.AsNoTracking().Include(row => row.Items).SingleOrDefaultAsync(row => row.Id == batchId &&
            row.TerminalId == job.TerminalId && row.TableSetId == plan.TargetTableSetId && row.Scope == DownloadScope.Full &&
            row.Status == DownloadBatchStatus.Completed && row.NccSessionId != null &&
            row.NccSession!.TerminalId == job.TerminalId && row.NccSession.Status != NccSessionStatus.Active, ct);
        return new(target, batch != null && batch.Items.Count > 0 && batch.Items.All(item => item.Succeeded));
    }
}
