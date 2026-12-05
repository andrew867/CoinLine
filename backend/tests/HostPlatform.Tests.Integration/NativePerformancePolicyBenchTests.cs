using System.Globalization;
using System.Text.Json;
using HostPlatform.Infrastructure.Persistence;
using HostPlatform.Infrastructure.Tables;
using HostPlatform.Protocols.Tables;
using Microsoft.EntityFrameworkCore;

namespace HostPlatform.Tests.Integration;

internal sealed class NativePerformancePolicyFact : FactAttribute
{
    internal const string DirectoryVariable = "COINLINE_NATIVE_PERFORMANCE_RUN_DIR";
    internal const string WireIdVariable = "COINLINE_NATIVE_PERFORMANCE_WIRE_ID";
    internal const string RecordVariable = "COINLINE_NATIVE_PERFORMANCE_RECORD";
    internal const string DigestVariable = "COINLINE_NATIVE_PERFORMANCE_SHA256";
    internal const string WindowVariable = "COINLINE_NATIVE_PERFORMANCE_WINDOW";

    public NativePerformancePolicyFact()
    {
        if (new[] { DirectoryVariable, WireIdVariable, RecordVariable, DigestVariable, WindowVariable,
                PostgresIntegrationFact.ConnectionVariable }.Any(variable =>
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable))))
            Skip = "Requires fresh isolated PostgreSQL, verified MT32 and measured native communication and report windows.";
    }
}

internal sealed class NativePerformanceEvidenceFact : FactAttribute
{
    internal const string ReplayVariable = "COINLINE_NATIVE_PERFORMANCE_REPLAY";

    public NativePerformanceEvidenceFact()
    {
        if (Environment.GetEnvironmentVariable(ReplayVariable) != "1" ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(NativePerformancePolicyFact.WireIdVariable)) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(PostgresIntegrationFact.ConnectionVariable)))
            Skip = "Requires an independently retained performance bench database, read only.";
    }
}

internal sealed class NativePerformancePickupFact : FactAttribute
{
    internal const string DirectoryVariable = "COINLINE_NATIVE_PERFORMANCE_PICKUP_DIR";
    internal const string ClockVariable = "COINLINE_NATIVE_PERFORMANCE_PICKUP_CLOCK";
    internal const string ScheduleVariable = "COINLINE_NATIVE_PERFORMANCE_PICKUP_TIME";

    public NativePerformancePickupFact()
    {
        if (new[] { DirectoryVariable, ClockVariable, ScheduleVariable, NativeRoutineScheduleFact.RecordVariable,
                NativeRoutineScheduleFact.DigestVariable, NativePerformancePolicyFact.WireIdVariable,
                PostgresIntegrationFact.ConnectionVariable }.Any(variable =>
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable))))
            Skip = "Requires the independently retained native MT32 state and ordinary routine contact on fresh isolated PostgreSQL.";
    }
}

[Collection("PostgreSQL integration")]
public sealed class NativePerformancePolicyBenchTests
{
    public sealed record ReportWindow(string Start, string First, string Second,
        DateTimeOffset? BaselineClock = null, DateTimeOffset? EditedClock = null);

    private sealed class ControlledBenchClock(DateTimeOffset initial) : TimeProvider
    {
        private long ticks = initial.UtcTicks;
        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref ticks), TimeSpan.Zero);
        internal void Set(DateTimeOffset value) => Interlocked.Exchange(ref ticks, value.UtcTicks);
    }

    [Fact]
    public void Enabling_performance_collection_preserves_window_and_all_timing_pairs()
    {
        var layout = Assert.Single(NativeTableLayouts.DraftTemplates(32));
        var source = NativeTableLayouts.CreateDraftTemplate(layout);
        source[9] = 0x53; source[10] = 0x12;
        Prepare(source, new("08:00", "08:10", "08:20"));
    }

    [NativePerformanceEvidenceFact]
    public async Task Retained_isolated_performance_observer_reads_real_postgres_without_raw_call_data()
    {
        var options = new DbContextOptionsBuilder<HostPlatformDbContext>()
            .UseNpgsql(Environment.GetEnvironmentVariable(PostgresIntegrationFact.ConnectionVariable)).Options;
        await using var db = new HostPlatformDbContext(options);
        Assert.True(db.Database.IsNpgsql());
        var terminal = Assert.Single(await db.Terminals.AsNoTracking().ToListAsync());
        Assert.Equal("Independent Communications performance collection bench", terminal.DisplayName);
        Assert.Equal(Environment.GetEnvironmentVariable(NativePerformancePolicyFact.WireIdVariable), terminal.TerminalIdHex);
        var observed = await NativePerformanceObservationReader.ReadAsync(db, terminal.Id);
        Assert.Equal(observed.RateRequests, observed.RateResponses);
    }

    [NativePerformancePickupFact]
    public async Task Pending_performance_report_is_uploaded_at_an_independent_scheduled_routine_contact()
    {
        // This separate discriminator follows the measured autonomous-upload window.
        // MT32 is not sent again; the native terminal retains its earlier edited state.
        var source = await File.ReadAllBytesAsync(Environment.GetEnvironmentVariable(NativeRoutineScheduleFact.RecordVariable)!);
        Assert.Equal(Environment.GetEnvironmentVariable(NativeRoutineScheduleFact.DigestVariable)!.ToLowerInvariant(),
            TablePayloadHasher.Sha256Hex(source).ToLowerInvariant());
        Assert.Equal(21, source.Length);
        Assert.Equal(35, source[0]);
        var clock = DateTimeOffset.ParseExact(Environment.GetEnvironmentVariable(NativePerformancePickupFact.ClockVariable)!,
            "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
        var time = TimeOnly.ParseExact(Environment.GetEnvironmentVariable(NativePerformancePickupFact.ScheduleVariable)!,
            "HH:mm:ss", CultureInfo.InvariantCulture);
        Assert.True(TimeOnly.FromDateTime(clock.UtcDateTime) < time);
        var layout = NativeTableLayouts.Find(35, source)!;
        Assert.Equal(source, layout.Apply(source, new Dictionary<string, string>()));
        var edited = layout.Apply(source, new Dictionary<string, string> { ["startTime"] = time.ToString("HH:mm:ss", CultureInfo.InvariantCulture) });
        var expected = source.ToArray();
        expected[4] = (byte)time.Hour; expected[5] = (byte)time.Minute; expected[6] = (byte)time.Second;
        Assert.Equal(expected, edited);
        Assert.False(source.SequenceEqual(edited));
        Assert.Equal(edited, layout.Apply(edited, new Dictionary<string, string>()));

        var directory = Environment.GetEnvironmentVariable(NativePerformancePickupFact.DirectoryVariable)!;
        var wireId = Environment.GetEnvironmentVariable(NativePerformancePolicyFact.WireIdVariable)!;
        await using var bench = await NativeSelectedTableBench.StartAsync(directory, wireId,
            FirmwareTableProfiles.GraphicalMultiPay180, "mtr20-multipay-graphical", 35, "Performance routine pickup", new ControlledBenchClock(clock));
        var beforeRefresh = await bench.CapturePerformanceAsync("before-refresh");
        var batch = await bench.QueueAsync(edited, 1);
        bench.Write("ready-pickup.json", new { port = bench.Port, batchId = batch.Id,
            sha256 = TablePayloadHasher.Sha256Hex(edited), recordNumber = 35 });
        await bench.ObserveAsync(batch.Id, "pickup", edited, TimeSpan.FromMinutes(24));
        await bench.WaitForGateAsync("pickup-idle.ready", TimeSpan.FromMinutes(24));
        // A queued report may arrive during selected refresh rather than at the routine call.
        // Keep both observations, but still require a genuine routine contact for this trial.
        var beforeRoutine = await bench.CapturePerformanceAsync("before-routine");
        var priorContacts = await bench.CaptureRoutineContactsAsync("before-routine");
        await bench.WaitForGateAsync("pickup-window.ready", TimeSpan.FromMinutes(45));
        var afterRoutine = await bench.CapturePerformanceAsync("after-routine");
        var contacts = await bench.CaptureRoutineContactsAsync("after-routine");
        Assert.Single(contacts.Except(priorContacts));
        Assert.Empty(beforeRefresh.Reports);
        Assert.Equal(beforeRoutine.RateRequests, afterRoutine.RateRequests);
        Assert.Equal(beforeRoutine.RateResponses, afterRoutine.RateResponses);
        Assert.Contains(afterRoutine.Reports, receipt => receipt.Report.PeriodStart.HasValue && receipt.Report.PeriodEnd.HasValue &&
            receipt.Report.PeriodEnd.Value >= receipt.Report.PeriodStart.Value && receipt.Report.Groups
                .SelectMany(group => group.Counters).Any(counter => counter.Label == "Connection attempts" && counter.Value > 0));
    }

    [NativePerformancePolicyFact]
    public async Task Selected_performance_collection_enable_produces_native_report_after_real_communication()
    {
        var source = await File.ReadAllBytesAsync(Environment.GetEnvironmentVariable(NativePerformancePolicyFact.RecordVariable)!);
        Assert.Equal(Environment.GetEnvironmentVariable(NativePerformancePolicyFact.DigestVariable)!.ToLowerInvariant(),
            TablePayloadHasher.Sha256Hex(source).ToLowerInvariant());
        var window = JsonSerializer.Deserialize<ReportWindow>(await File.ReadAllTextAsync(
            Environment.GetEnvironmentVariable(NativePerformancePolicyFact.WindowVariable)!), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var config = Assert.IsType<ReportWindow>(window);
        var (baseline, edited) = Prepare(source, config);
        ControlledBenchClock? controlled = null;
        if (config.BaselineClock.HasValue || config.EditedClock.HasValue)
        {
            Assert.True(config.BaselineClock.HasValue && config.EditedClock.HasValue);
            var initial = config.BaselineClock.Value;
            var later = config.EditedClock.Value;
            Assert.Equal(TimeSpan.Zero, initial.Offset);
            Assert.Equal(TimeSpan.Zero, later.Offset);
            Assert.True(initial < later);
            var start = TimeOnly.ParseExact(config.Start, "HH:mm", CultureInfo.InvariantCulture);
            Assert.True(TimeOnly.FromDateTime(initial.UtcDateTime) < start);
            Assert.True(TimeOnly.FromDateTime(later.UtcDateTime) < start);
            controlled = new(initial);
        }
        var directory = Environment.GetEnvironmentVariable(NativePerformancePolicyFact.DirectoryVariable)!;
        var wireId = Environment.GetEnvironmentVariable(NativePerformancePolicyFact.WireIdVariable)!;
        await using var bench = await NativeSelectedTableBench.StartAsync(directory, wireId,
            FirmwareTableProfiles.GraphicalMultiPay180, "mtr20-multipay-graphical", 32, "Communications performance collection", controlled);

        // The independent native observer verifies normal service, an actual communication
        // attempt and the measured terminal-clock checkpoint for each phase. No fixture reports.
        var disabled = await DeliverAndObserve(baseline, 1, "baseline");
        if (controlled != null) controlled.Set(config.EditedClock!.Value);
        var enabled = await DeliverAndObserve(edited, 2, "edited");
        Assert.Empty(disabled);
        Assert.NotEmpty(enabled);
        Assert.Contains(enabled, receipt => receipt.Report.PeriodStart.HasValue && receipt.Report.PeriodEnd.HasValue &&
            receipt.Report.PeriodEnd.Value >= receipt.Report.PeriodStart.Value && receipt.Report.Groups
                .SelectMany(group => group.Counters).Any(counter => counter.Label == "Connection attempts" && counter.Value > 0));

        async Task<PerformanceReceipt[]> DeliverAndObserve(byte[] payload, int revision, string label)
        {
            var batch = await bench.QueueAsync(payload, revision);
            bench.Write("ready-" + label + ".json", new { port = bench.Port, batchId = batch.Id,
                sha256 = TablePayloadHasher.Sha256Hex(payload), recordNumber = 32 });
            await bench.ObserveAsync(batch.Id, label, payload, TimeSpan.FromMinutes(24));
            await bench.WaitForGateAsync(label + "-idle.ready", TimeSpan.FromMinutes(24));
            var before = await bench.CapturePerformanceAsync(label + "-before");
            // The checkpoint is in terminal time; a loaded emulation host can take longer
            // than wall-clock minutes to reach it. The observer still requires real evidence.
            await bench.WaitForGateAsync(label + "-window.ready", TimeSpan.FromMinutes(45));
            var after = await bench.CapturePerformanceAsync(label + "-after");
            Assert.True(after.RateRequests > before.RateRequests, "The terminal must have sent an actual rate request in this observation window.");
            Assert.True(after.RateResponses > before.RateResponses, "The Manager must have persisted an actual matching response audit.");
            var ids = before.Reports.Select(report => report.BatchId).ToHashSet();
            return after.Reports.Where(report => !ids.Contains(report.BatchId)).ToArray();
        }
    }

    private static (byte[] Baseline, byte[] Edited) Prepare(byte[] source, ReportWindow window)
    {
        Assert.Equal(33, source.Length);
        Assert.Equal(32, source[0]);
        var start = TimeOnly.ParseExact(window.Start, "HH:mm", CultureInfo.InvariantCulture);
        var first = TimeOnly.ParseExact(window.First, "HH:mm", CultureInfo.InvariantCulture);
        var second = TimeOnly.ParseExact(window.Second, "HH:mm", CultureInfo.InvariantCulture);
        Assert.True(start < first && first < second, "Choose two ordered same-day checkpoints after the collection start.");
        var layout = NativeTableLayouts.Find(32, source)!;
        Assert.Equal(source, layout.Apply(source, new Dictionary<string, string>()));
        var fields = new Dictionary<string, string> { ["threshold"] = "1", ["days"] = "0",
            ["startHour"] = start.Hour.ToString(CultureInfo.InvariantCulture), ["startMinute"] = start.Minute.ToString(CultureInfo.InvariantCulture),
            ["timestamp-0.hour"] = first.Hour.ToString(CultureInfo.InvariantCulture), ["timestamp-0.minute"] = first.Minute.ToString(CultureInfo.InvariantCulture),
            ["timestamp-1.hour"] = second.Hour.ToString(CultureInfo.InvariantCulture), ["timestamp-1.minute"] = second.Minute.ToString(CultureInfo.InvariantCulture),
            ["timestamp-2.hour"] = "0", ["timestamp-2.minute"] = "0", ["timestamp-3.hour"] = "0", ["timestamp-3.minute"] = "0" };
        var baseline = layout.Apply(source, fields);
        var expected = source.ToArray();
        expected[21] = 1; expected[22] = (byte)start.Hour; expected[23] = (byte)start.Minute; expected[24] = 0;
        expected[25] = (byte)first.Hour; expected[26] = (byte)first.Minute; expected[27] = (byte)second.Hour; expected[28] = (byte)second.Minute;
        Array.Clear(expected, 29, 4);
        Assert.Equal(expected, baseline);
        Assert.Equal(baseline, layout.Apply(baseline, new Dictionary<string, string>()));
        var edited = layout.Apply(baseline, new Dictionary<string, string> { ["days"] = "1" });
        expected[24] = 1;
        Assert.Equal(expected, edited);
        Assert.Equal(edited, layout.Apply(edited, new Dictionary<string, string>()));
        return (baseline, edited);
    }
}
