using System.Net;
using System.Net.Sockets;
using HostPlatform.Domain;
using HostPlatform.Infrastructure.Persistence;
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

    private static async Task ClockBeforeEnd(byte requestType)
    {
        await using var ncc = new NccFactory();
        var key = Guid.NewGuid().ToString("N");
        await using var host = ncc.WithWebHostBuilder(web => web.UseEnvironment("Production")
            .UseSetting("ConnectionStrings:Default", Environment.GetEnvironmentVariable(PostgresIntegrationFact.ConnectionVariable))
            .UseSetting("Security:OperatorTokenKey", TestOperatorAuthentication.SigningKey)
            .UseSetting("Security:Mode", "ApiKey").UseSetting("Security:ApiKeys:0", key)
            .UseSetting("Observability:MetricsEnabled", "false").UseSetting("Platform:Seed:EnableDemoData", "false"));
        using var api = host.CreateClient();
        var wire = Convert.FromHexString(Guid.NewGuid().ToString("N")[..10]);
        var label = Guid.NewGuid().ToString("N")[..8];
        var phone = new Terminal { DisplayName = "Clock response fixture", TerminalIdHex = Convert.ToHexString(wire),
            Site = new Site { Name = "Fixture site", Code = label,
                Customer = new Customer { Name = "Clock fixture", Code = label } },
            FirmwareVersion = new FirmwareVersion { Label = "Clock response profile " + label, TableProfileId = FirmwareTableProfiles.LaterMultiPay180 } };
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            Assert.True(db.Database.IsNpgsql());
            db.Add(phone);
            await db.SaveChangesAsync();
        }
        using var tcp = new TcpClient();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await tcp.ConnectAsync(IPAddress.Loopback, ncc.Port, deadline.Token);
        var stream = tcp.GetStream();
        var before = DateTime.UtcNow;
        await stream.WriteAsync(Packet(0, [requestType]), deadline.Token);
        var acknowledgement = await Read();
        Assert.True(NccControl.IsControlPacket(acknowledgement.Control));
        Assert.NotEqual(0, acknowledgement.Control & NccControl.Ack);
        var time = await Read();
        Assert.Equal(DlogTimeSyncWire.Response, time.Data[0]);
        var offered = DlogTimeSyncWire.DecodeResponse(time.Data);
        Assert.NotNull(offered);
        Assert.InRange(offered.Value, before.AddTicks(-(before.Ticks % TimeSpan.TicksPerSecond)), DateTime.UtcNow);
        await stream.WriteAsync(Packet((byte)(NccControl.Ack | time.Control)), deadline.Token);
        var end = await Read();
        Assert.Equal(new byte[] { 13 }, end.Data);
        await stream.WriteAsync(Packet((byte)(NccControl.Ack | NccControl.Clr | end.Control)), deadline.Token);
        await using var verification = host.Services.CreateAsyncScope();
        var stored = verification.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
        Assert.False(await stored.DownloadBatches.AnyAsync(row => row.TerminalId == phone.Id));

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
