using HostPlatform.Domain;
using HostPlatform.Infrastructure.Persistence;
using HostPlatform.Infrastructure.Uploads;
using HostPlatform.Protocols.Dlog;
using Microsoft.EntityFrameworkCore;

namespace HostPlatform.Tests.Integration;

internal sealed record PerformanceReceipt(Guid BatchId, DlogTerminalStatisticsWire.Report Report);
internal sealed record PerformanceObservation(int RateRequests, int RateResponses, PerformanceReceipt[] Reports);

internal static class NativePerformanceObservationReader
{
    internal static async Task<PerformanceObservation> ReadAsync(HostPlatformDbContext db, Guid terminalId)
    {
        var batches = await db.UploadBatches.AsNoTracking().Include(row => row.Records)
            .Where(row => row.TerminalId == terminalId && row.IdempotencyKey.StartsWith(TerminalUploads.StatisticsPrefix))
            .OrderBy(row => row.CreatedAtUtc).ToListAsync();
        var reports = new List<PerformanceReceipt>();
        foreach (var batch in batches)
        {
            var record = Assert.Single(batch.Records);
            if (TerminalUploads.ReadMetadata<DlogTerminalStatisticsWire.Report>(record.DecodedMetadataJson) is not { MessageType: 37 } report) continue;
            Assert.Empty(batch.RawPayload);
            Assert.Empty(record.RawPayload);
            reports.Add(new(batch.Id, report));
        }

        // The isolated host has no other call creation path. Count only persisted real-time
        // rating records and their separate NCC response audits, not byte[] length expressions.
        var rateRequests = await db.CallRecords.AsNoTracking().CountAsync(row => row.TerminalId == terminalId && row.Mode == RatingMode.RealTimeRated);
        var rateResponses = await db.AuditEvents.AsNoTracking().CountAsync(row => row.TerminalId == terminalId &&
            row.Category == "ncc" && row.Action == "rate_response");
        return new(rateRequests, rateResponses, reports.ToArray());
    }
}
