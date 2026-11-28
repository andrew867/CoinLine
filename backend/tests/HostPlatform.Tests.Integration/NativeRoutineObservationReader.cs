using System.Text.Json;
using HostPlatform.Infrastructure.Persistence;
using HostPlatform.Protocols.Ncc;
using Microsoft.EntityFrameworkCore;

namespace HostPlatform.Tests.Integration;

internal sealed record NativeRoutineContact(Guid SessionId, DateTime Received);
internal sealed record NativeRoutineClockOffer(Guid SessionId, int Sequence, DateTime Offered);
internal sealed record NativeRoutineObservation(NativeRoutineContact[] Contacts, NativeRoutineClockOffer[] ClockOffers)
{
    public Guid[] ContactIds => Contacts.Select(contact => contact.SessionId).Distinct().ToArray();
}

// Observe only matched routine requests and safe clock audit metadata. The outbound
// wire data is intentionally not retained; an audit offer is not proof of clock acceptance.
internal static class NativeRoutineObservationReader
{
    internal static async Task<NativeRoutineObservation> ReadAsync(HostPlatformDbContext db, Guid terminalId, string wireId)
    {
        wireId = wireId.ToUpperInvariant();
        var routineLength = NccFrameLayout.GetExpectedWireLength(NccConstants.MinMessagePacketCount);
        var clockLength = NccFrameLayout.GetExpectedWireLength((byte)(NccConstants.MinMessagePacketCount + 7));
        const int dataOffset = 3 + NccConstants.TerminalIdSize;
        var frames = await db.NccSessionFrames.AsNoTracking().Where(row => row.NccSession!.TerminalId == terminalId &&
                row.TerminalMatched && row.TerminalIdHex == wireId && !row.SentByHost && row.RawBytes.Length == routineLength)
            .OrderBy(row => row.CreatedAtUtc).ThenBy(row => row.Sequence)
            .Select(row => new { row.NccSessionId, row.CreatedAtUtc, row.RawBytes }).ToListAsync();
        var contacts = new List<NativeRoutineContact>();
        foreach (var frame in frames)
        {
            if (frame.RawBytes[dataOffset] != 8) continue;
            var decoded = NccFrameCodec.TryDecode(frame.RawBytes, NccParseMode.Strict);
            if (decoded.Success && decoded.Packet is { Data: [8] } packet &&
                Convert.ToHexString(packet.TerminalId) == wireId && (packet.Control & NccControl.ReTrans) == 0)
                contacts.Add(new(frame.NccSessionId, frame.CreatedAtUtc));
        }

        var clockFrames = await db.NccSessionFrames.AsNoTracking().Where(row => row.NccSession!.TerminalId == terminalId &&
                row.SentByHost && row.WireLength == clockLength && row.RawBytes.Length == 0)
            .Select(row => new { row.NccSessionId, row.Sequence, row.LinkControl }).ToListAsync();
        var eligible = clockFrames.Where(row => row.LinkControl.HasValue && (row.LinkControl.Value & NccControl.ReTrans) == 0)
            .Select(row => (row.NccSessionId, row.Sequence)).ToHashSet();
        var audit = await db.AuditEvents.AsNoTracking().Where(row => row.TerminalId == terminalId &&
                row.Category == "ncc" && row.Action == "clock_sync_offered")
            .OrderBy(row => row.CreatedAtUtc).Select(row => new { row.TerminalSessionId, row.DetailJson }).ToListAsync();
        var offers = new List<NativeRoutineClockOffer>();
        foreach (var row in audit)
            if (Guid.TryParse(row.TerminalSessionId, out var sessionId) && ReadOffer(sessionId, row.DetailJson) is { } offer &&
                eligible.Contains((sessionId, offer.Sequence)))
                offers.Add(offer);
        return new(contacts.ToArray(), offers.Distinct().ToArray());
    }

    internal static NativeRoutineClockOffer? ReadOffer(Guid sessionId, string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("sequence", out var sequence) || sequence.ValueKind != JsonValueKind.Number ||
                !sequence.TryGetInt32(out var number) || number <= 0 ||
                !root.TryGetProperty("offeredClockUtc", out var clock) || clock.ValueKind != JsonValueKind.String ||
                !clock.TryGetDateTime(out var offered) || offered.Kind != DateTimeKind.Utc ||
                offered.Ticks % TimeSpan.TicksPerSecond != 0 ||
                !root.TryGetProperty("retransmission", out var retry) || retry.ValueKind != JsonValueKind.False)
                return null;
            return new(sessionId, number, offered);
        }
        catch (JsonException) { return null; }
    }
}
