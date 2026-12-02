using System.Net;
using System.Net.Sockets;
using System.Net.Http.Json;
using System.Text.Json;
using HostPlatform.Domain;
using HostPlatform.Infrastructure;
using HostPlatform.Infrastructure.Persistence;
using HostPlatform.Infrastructure.Tables;
using HostPlatform.Protocols.Dlog;
using HostPlatform.Protocols.Ncc;
using HostPlatform.Protocols.Tables;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HostPlatform.Tests.Integration;

[Collection("PostgreSQL integration")]
public sealed class PostgresCallInClockTests
{
    [PostgresIntegrationFact]
    public Task Ordinary_call_in_offers_current_time_before_end_of_data() => ClockBeforeEnd(8);

    [PostgresIntegrationFact]
    public Task Ordinary_callback_return_offers_current_time_before_end_of_data() => ClockBeforeEnd(9);

    [PostgresIntegrationFact]
    public Task Installation_without_pending_tables_offers_time_before_end() => ClockBeforeEnd(44, installReason: 2);

    [PostgresIntegrationFact]
    public Task Memory_recovery_without_pending_tables_offers_time_before_end() => ClockBeforeEnd(44, installReason: 6);

    [PostgresIntegrationFact]
    public Task Craft_without_pending_tables_offers_time_before_end() => ClockBeforeEnd(44, installReason: 1);

    [PostgresIntegrationFact]
    public Task Explicit_time_request_without_updates_offers_time_before_end() => ClockBeforeEnd(36);

    [PostgresIntegrationFact]
    public Task Installation_retries_retain_time_and_ignore_wrong_sequence_controls() => ClockBeforeEnd(44, retries: true, installReason: 2);

    [PostgresIntegrationFact]
    public async Task New_install_call_in_callback_and_time_dialogues_offer_fresh_calendars()
    {
        foreach (var type in new byte[] { 44, 8, 9, 36 })
            await ClockBeforeEnd(type, installReason: 2, freshAgain: true);
    }

    [PostgresIntegrationFact]
    public Task Call_in_retries_retain_time_and_ignore_wrong_sequence_controls() => ClockBeforeEnd(8, retries: true);

    [PostgresIntegrationFact]
    public Task Callback_return_retries_retain_time_and_ignore_wrong_sequence_controls() => ClockBeforeEnd(9, retries: true);

    [PostgresIntegrationFact]
    public Task Call_in_starts_only_the_original_selected_schedule_after_time_ack() => ClockBeforeEnd(8, retries: true, scheduled: true);

    [PostgresIntegrationFact]
    public Task Callback_return_starts_only_the_original_selected_schedule_after_time_ack() => ClockBeforeEnd(9, retries: true, scheduled: true);

    [PostgresIntegrationFact]
    public Task Acknowledged_Craft_download_then_new_same_connection_call_in_gets_fresh_time() =>
        ClockBeforeEnd(44, scheduled: true, installReason: 1, freshAgain: true, afterCompletedRequest: 8);

    [PostgresIntegrationFact]
    public Task Acknowledged_Craft_download_then_new_same_connection_callback_return_gets_fresh_time() =>
        ClockBeforeEnd(44, scheduled: true, installReason: 1, freshAgain: true, afterCompletedRequest: 9);

    private static async Task ClockBeforeEnd(byte requestType, bool retries = false, bool scheduled = false, byte installReason = 0, bool freshAgain = false, byte? afterCompletedRequest = null)
    {
        await using var ncc = new NccFactory();
        var key = Guid.NewGuid().ToString("N");
        await using var host = ncc.WithWebHostBuilder(web => web.UseEnvironment("Production")
            .UseSetting("ConnectionStrings:Default", Environment.GetEnvironmentVariable(PostgresIntegrationFact.ConnectionVariable))
            .UseSetting("Security:OperatorTokenKey", TestOperatorAuthentication.SigningKey)
            .UseSetting("Security:Mode", "ApiKey").UseSetting("Security:ApiKeys:0", key)
            .UseSetting("Observability:MetricsEnabled", "false").UseSetting("Platform:Seed:EnableDemoData", "false"));
        using var api = host.CreateClient();
        api.DefaultRequestHeaders.Add("X-API-Key", key);
        var wire = Convert.FromHexString(Guid.NewGuid().ToString("N")[..10]);
        var label = Guid.NewGuid().ToString("N")[..8];
        var username = "clock-fixture-" + label;
        var password = Guid.NewGuid().ToString("N");
        var phone = new Terminal { DisplayName = "Clock response fixture", TerminalIdHex = Convert.ToHexString(wire),
            Site = new Site { Name = "Fixture site", Code = label,
                Customer = new Customer { Name = "Clock fixture", Code = label } },
            FirmwareVersion = new FirmwareVersion { Label = "Clock response profile " + label, TableProfileId = FirmwareTableProfiles.LaterMultiPay180 } };
        var raw = NativeTableLayouts.CreateDraftTemplate(NativeTableLayouts.DraftTemplates(35).First());
        var set = new TableSet { Name = "Clock continuation fixture", Customer = phone.Site.Customer,
            TargetFirmwareVersion = phone.FirmwareVersion };
        set.Versions.Add(new TableVersion { TableDefinition = new TableDefinition { TableNumber = 35, Name = "Call-in fixture" },
            EmbeddedPayload = raw, PayloadSha256Hex = TablePayloadHasher.Sha256Hex(raw), TableRevision = 1, SortOrder = 1 });
        TableDistributionService.MarkPublished(set, DateTime.UtcNow);
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            Assert.True(db.Database.IsNpgsql());
            db.Add(phone);
            if (scheduled)
            {
                db.Add(set);
                db.OperatorAccounts.Add(new OperatorAccount { Username = username, DisplayName = "Clock fixture operator",
                    Role = OperatorRole.Admin, PasswordHash = OperatorPassword.Hash(password) });
            }
            await db.SaveChangesAsync();
        }
        Guid? originalBatch = null;
        if (scheduled)
        {
            using var login = await api.PostAsJsonAsync("/api/auth/login", new { username, password });
            login.EnsureSuccessStatusCode();
            api.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",
                (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString());
            using var queued = await api.PostAsJsonAsync($"/api/tables/sets/{set.Id}/schedules", new
                { targetType = "terminal", targetId = phone.Id, terminalIds = new[] { phone.Id }, recordNumbers = new[] { 35 } });
            Assert.True(queued.IsSuccessStatusCode, await queued.Content.ReadAsStringAsync());
            var schedules = await api.GetFromJsonAsync<JsonElement>($"/api/tables/sets/{set.Id}/schedules");
            originalBatch = Assert.Single(schedules.EnumerateArray()).GetProperty("lastBatchId").GetGuid();
        }
        using var tcp = new TcpClient();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await tcp.ConnectAsync(IPAddress.Loopback, ncc.Port, deadline.Token);
        var stream = tcp.GetStream();
        var before = DateTime.UtcNow;
        var request = requestType == 44 ? new byte[] { 44, installReason } : [requestType];
        await stream.WriteAsync(Packet(0, request), deadline.Token);
        var acknowledgement = await Read();
        Assert.True(NccControl.IsControlPacket(acknowledgement.Control));
        Assert.NotEqual(0, acknowledgement.Control & NccControl.Ack);
        var time = await Read();
        Assert.Equal(DlogTimeSyncWire.Response, time.Data[0]);
        var offered = DlogTimeSyncWire.DecodeResponse(time.Data);
        Assert.NotNull(offered);
        Assert.InRange(offered.Value, before.AddTicks(-(before.Ticks % TimeSpan.TicksPerSecond)), DateTime.UtcNow);
        if (retries)
        {
            var wrong = NccControl.PacketId((byte)(time.Control + 1));
            await stream.WriteAsync(Packet((byte)(NccControl.Ack | wrong)), deadline.Token);
            await Silence();
            await stream.WriteAsync(Packet((byte)(NccControl.Nack | wrong)), deadline.Token);
            await Silence();
            await Unclaimed();
            await stream.WriteAsync(Packet((byte)(NccControl.Nack | time.Control)), deadline.Token);
            SameOffer(await Read(), time);
            foreach (var control in new byte[] { 0, NccControl.ReTrans })
            {
                await stream.WriteAsync(Packet(control, request), deadline.Token);
                Assert.NotEqual(0, (await Read()).Control & NccControl.Ack);
                SameOffer(await Read(), time);
                await Unclaimed();
            }
        }
        await stream.WriteAsync(Packet((byte)(NccControl.Ack | time.Control)), deadline.Token);
        if (scheduled)
        {
            var header = await Read();
            Assert.Equal(new byte[] { 18 }, header.Data);
            // A late ACK of the earlier time frame cannot acknowledge this header.
            await stream.WriteAsync(Packet((byte)(NccControl.Ack | time.Control)), deadline.Token);
            await Silence();
            await stream.WriteAsync(Packet((byte)(NccControl.Ack | header.Control)), deadline.Token);
            var body = await Read();
            Assert.Equal(raw, body.Data);
            await stream.WriteAsync(Packet((byte)(NccControl.Ack | body.Control)), deadline.Token);
            await stream.WriteAsync(Packet(1, [14, 35]), deadline.Token);
            Assert.NotEqual(0, (await Read()).Control & NccControl.Ack);
        }
        var end = await Read();
        Assert.Equal(new byte[] { 13 }, end.Data);
        if (retries)
        {
            await stream.WriteAsync(Packet((byte)(NccControl.Nack | end.Control)), deadline.Token);
            SameOffer(await Read(), end);
        }
        await stream.WriteAsync(Packet((byte)(NccControl.Ack | (freshAgain ? 0 : NccControl.Clr) | end.Control)), deadline.Token);
        if (freshAgain)
        {
            ncc.Clock.Advance(TimeSpan.FromMinutes(2));
            var nextRequest = afterCompletedRequest is { } nextType ? new byte[] { nextType } : request;
            var nextControl = afterCompletedRequest != null ? (byte)0 : (byte)2;
            await stream.WriteAsync(Packet(nextControl, nextRequest), deadline.Token);
            Assert.NotEqual(0, (await Read()).Control & NccControl.Ack);
            var fresh = await Read();
            Assert.Equal(DlogTimeSyncWire.Response, fresh.Data[0]);
            var calendar = DlogTimeSyncWire.DecodeResponse(fresh.Data);
            Assert.NotNull(calendar);
            Assert.InRange(calendar.Value, offered.Value.AddMinutes(2), ncc.Clock.GetUtcNow().UtcDateTime);
            if (afterCompletedRequest != null)
            {
                // The previous end was acknowledged; this is a new application request.
                await stream.WriteAsync(Packet((byte)(NccControl.Ack | end.Control)), deadline.Token);
                await Silence();
                var wrong = NccControl.PacketId((byte)(fresh.Control + 1));
                await stream.WriteAsync(Packet((byte)(NccControl.Nack | wrong)), deadline.Token);
                await Silence();
                await stream.WriteAsync(Packet((byte)(NccControl.ReTrans | nextControl), nextRequest), deadline.Token);
                Assert.NotEqual(0, (await Read()).Control & NccControl.Ack);
                SameOffer(await Read(), fresh);
            }
            await stream.WriteAsync(Packet((byte)(NccControl.Ack | fresh.Control)), deadline.Token);
            var completed = await Read();
            Assert.Equal(new byte[] { 13 }, completed.Data);
            await stream.WriteAsync(Packet((byte)(NccControl.Ack | NccControl.Clr | completed.Control)), deadline.Token);
        }
        if (originalBatch is { } completedId)
        {
            for (var attempt = 0; attempt < 60; attempt++)
            {
                await using var scope = host.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
                if (await db.DownloadBatches.AnyAsync(row => row.Id == completedId && row.Status == DownloadBatchStatus.Completed)) break;
                Assert.True(attempt < 59, "The matching end acknowledgement did not complete the original batch.");
                await Task.Delay(50);
            }
        }
        await using var verification = host.Services.CreateAsyncScope();
        var stored = verification.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
        if (originalBatch is { } batchId)
        {
            var batch = Assert.Single(await stored.DownloadBatches.Include(row => row.Items).Where(row => row.TerminalId == phone.Id).ToArrayAsync());
            Assert.Equal(batchId, batch.Id);
            Assert.Equal(DownloadBatchStatus.Completed, batch.Status);
            Assert.True(Assert.Single(batch.Items).Succeeded);
        }
        else Assert.False(await stored.DownloadBatches.AnyAsync(row => row.TerminalId == phone.Id));

        async Task Unclaimed()
        {
            await using var scope = host.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            var batches = await db.DownloadBatches.Where(row => row.TerminalId == phone.Id).ToArrayAsync();
            if (originalBatch is { } id)
            {
                var batch = Assert.Single(batches);
                Assert.Equal(id, batch.Id); Assert.Equal(DownloadBatchStatus.Pending, batch.Status); Assert.Null(batch.NccSessionId);
            }
            else Assert.Empty(batches);
        }
        async Task Silence()
        {
            using var quiet = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await stream.ReadExactlyAsync(new byte[1], quiet.Token));
        }
        static void SameOffer(NccWirePacket retry, NccWirePacket original)
        {
            Assert.Equal(original.Control, NccControl.PacketId(retry.Control));
            Assert.NotEqual(0, retry.Control & NccControl.ReTrans);
            Assert.Equal(original.TerminalId, retry.TerminalId); Assert.Equal(original.Data, retry.Data);
        }

        byte[] Packet(byte control, byte[]? data = null) => NccFrameCodec.Encode(new NccWirePacket
            { Control = control, TerminalId = wire, Data = data ?? [] });
        async Task<NccWirePacket> Read()
        {
            var header = new byte[3];
            await stream.ReadExactlyAsync(header, deadline.Token);
            var raw = new byte[NccFrameLayout.GetExpectedWireLength(header[2])];
            header.CopyTo(raw, 0);
            await stream.ReadExactlyAsync(raw.AsMemory(3), deadline.Token);
            var decoded = NccFrameCodec.TryDecode(raw, NccParseMode.Strict);
            Assert.True(decoded.Success);
            return decoded.Packet!;
        }
    }
}
