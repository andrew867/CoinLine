using System.Globalization;
using HostPlatform.Infrastructure.Persistence;
using HostPlatform.Infrastructure.Tables;
using HostPlatform.Protocols.Tables;
using Microsoft.EntityFrameworkCore;

namespace HostPlatform.Tests.Integration;

internal sealed class NativeRoutineScheduleFact : FactAttribute
{
    internal const string DirectoryVariable = "COINLINE_NATIVE_ROUTINE_RUN_DIR";
    internal const string WireIdVariable = "COINLINE_NATIVE_ROUTINE_WIRE_ID";
    internal const string RecordVariable = "COINLINE_NATIVE_ROUTINE_RECORD";
    internal const string DigestVariable = "COINLINE_NATIVE_ROUTINE_SHA256";

    public NativeRoutineScheduleFact()
    {
        if (new[] { DirectoryVariable, WireIdVariable, RecordVariable, DigestVariable,
                PostgresIntegrationFact.ConnectionVariable }.Any(variable =>
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable))))
            Skip = "Requires fresh isolated PostgreSQL, verified MT35 and independent native clock and idle controls.";
    }
}

internal sealed class NativeRoutineEvidenceFact : FactAttribute
{
    internal const string ReplayVariable = "COINLINE_NATIVE_ROUTINE_REPLAY";

    public NativeRoutineEvidenceFact()
    {
        if (Environment.GetEnvironmentVariable(ReplayVariable) != "1" ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(NativeRoutineScheduleFact.WireIdVariable)) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(PostgresIntegrationFact.ConnectionVariable)))
            Skip = "Requires the retained isolated native routine evidence database, read only.";
    }
}

[Collection("PostgreSQL integration")]
public sealed class NativeRoutineScheduleBenchTests
{
    [Fact]
    public void Routine_time_edit_does_not_change_date_interval_retry_threshold_or_adjustment()
    {
        var layout = Assert.Single(NativeTableLayouts.DraftTemplates(35));
        var source = NativeTableLayouts.CreateDraftTemplate(layout);
        source[20] = 0x53;
        Edit(source, new TimeOnly(12, 3, 4));
    }

    [Fact]
    public void Redacted_clock_audit_requires_an_explicit_valid_non_retry_offer()
    {
        var session = Guid.NewGuid();
        Assert.Equal(new NativeRoutineClockOffer(session, 3, new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc)),
            NativeRoutineObservationReader.ReadOffer(session, """{"sequence":3,"offeredClockUtc":"2026-01-02T03:04:05Z","retransmission":false}"""));
        Assert.Null(NativeRoutineObservationReader.ReadOffer(session, """{"sequence":3,"offeredClockUtc":"2026-01-02T03:04:05Z","retransmission":true}"""));
        Assert.Null(NativeRoutineObservationReader.ReadOffer(session, """{"sequence":3,"offeredClockUtc":"2026-01-02T03:04:05Z"}"""));
        Assert.Null(NativeRoutineObservationReader.ReadOffer(session, """{"sequence":3,"offeredClockUtc":"2026-01-02T03:04:05","retransmission":false}"""));
    }

    [NativeRoutineEvidenceFact]
    public async Task Retained_native_observation_replays_routine_contact_and_redacted_clock_offers()
    {
        var options = new DbContextOptionsBuilder<HostPlatformDbContext>()
            .UseNpgsql(Environment.GetEnvironmentVariable(PostgresIntegrationFact.ConnectionVariable)).Options;
        await using var db = new HostPlatformDbContext(options);
        Assert.True(db.Database.IsNpgsql());
        var terminal = Assert.Single(await db.Terminals.AsNoTracking().ToListAsync());
        Assert.Equal("Independent Routine call schedule bench", terminal.DisplayName);
        Assert.Equal(Environment.GetEnvironmentVariable(NativeRoutineScheduleFact.WireIdVariable), terminal.TerminalIdHex);
        var observed = await NativeRoutineObservationReader.ReadAsync(db, terminal.Id, terminal.TerminalIdHex);
        Assert.Single(observed.ContactIds);
        Assert.True(observed.ClockOffers.Length >= 2, "Both normal selected transfer clock offers must survive redaction.");
        Assert.All(observed.ClockOffers, offer => Assert.Equal(DateTimeKind.Utc, offer.Offered.Kind));
    }

    [NativeRoutineScheduleFact]
    public async Task Selected_routine_schedule_edit_produces_independent_terminal_contact()
    {
        var source = await File.ReadAllBytesAsync(Environment.GetEnvironmentVariable(NativeRoutineScheduleFact.RecordVariable)!);
        Assert.Equal(Environment.GetEnvironmentVariable(NativeRoutineScheduleFact.DigestVariable)!.ToLowerInvariant(),
            TablePayloadHasher.Sha256Hex(source).ToLowerInvariant());
        var directory = Environment.GetEnvironmentVariable(NativeRoutineScheduleFact.DirectoryVariable)!;
        var wireId = Environment.GetEnvironmentVariable(NativeRoutineScheduleFact.WireIdVariable)!;
        await using var bench = await NativeSelectedTableBench.StartAsync(directory, wireId,
            FirmwareTableProfiles.GraphicalMultiPay180, "mtr20-multipay-graphical", 35, "Routine call schedule");

        // The independent panel controller observes the real terminal clock and chooses a future
        // local time. No injected command or host callback counts as a routine MT8.
        var normal = await DeliverAndObserve(source, 1, "baseline");
        Assert.True(TimeOnly.TryParseExact((await File.ReadAllTextAsync(Path.Combine(directory, "edit-time.txt"))).Trim(),
            "HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var editedTime));
        var edited = Edit(source, editedTime);
        var scheduled = await DeliverAndObserve(edited, 2, "edited");
        Assert.Empty(normal);
        Assert.Single(scheduled);

        async Task<Guid[]> DeliverAndObserve(byte[] payload, int revision, string label)
        {
            var batch = await bench.QueueAsync(payload, revision);
            bench.Write("ready-" + label + ".json", new { port = bench.Port, batchId = batch.Id,
                sha256 = TablePayloadHasher.Sha256Hex(payload), recordNumber = 35 });
            await bench.ObserveAsync(batch.Id, label, payload, TimeSpan.FromMinutes(24));
            await bench.WaitForGateAsync(label + "-idle.ready", TimeSpan.FromMinutes(24));
            var before = await bench.CaptureRoutineContactsAsync(label + "-before");
            await bench.WaitForGateAsync(label + "-window.ready", TimeSpan.FromMinutes(24));
            var after = await bench.CaptureRoutineContactsAsync(label + "-after");
            Assert.All(before, id => Assert.Contains(id, after));
            return after.Except(before).ToArray();
        }
    }

    private static byte[] Edit(byte[] source, TimeOnly time)
    {
        Assert.Equal(21, source.Length);
        Assert.Equal(35, source[0]);
        var layout = NativeTableLayouts.Find(35, source)!;
        Assert.Equal(source, layout.Apply(source, new Dictionary<string, string>()));
        var edited = layout.Apply(source, new Dictionary<string, string> { ["startTime"] = time.ToString("HH:mm:ss", CultureInfo.InvariantCulture) });
        var expected = source.ToArray();
        expected[4] = (byte)time.Hour; expected[5] = (byte)time.Minute; expected[6] = (byte)time.Second;
        Assert.Equal(expected, edited);
        Assert.False(source.SequenceEqual(edited), "Choose a different routine time from the reference.");
        Assert.Equal(edited, layout.Apply(edited, new Dictionary<string, string>()));
        return edited;
    }
}
