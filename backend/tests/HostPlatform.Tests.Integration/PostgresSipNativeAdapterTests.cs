using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HostPlatform.Domain;
using HostPlatform.Infrastructure.Persistence;
using HostPlatform.Protocols.Ncc;
using HostPlatform.SipModem;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace HostPlatform.Tests.Integration;

[Collection("PostgreSQL integration")]
public sealed class PostgresSipNativeAdapterTests
{
    private const string PeerHead = "b56e00723ec76caf783bf7c6f61a22c29b271aea";
    private static readonly IReadOnlyDictionary<string, string> PeerModules = new Dictionary<string, string>
    {
        ["modem_bridge.py"] = "fc3d9d331e7a00247d9d22e286dfdefb6a3d3af30e773153ac8ac5f64a8310ef",
        ["modem_minimodem.py"] = "6d738194c10c5599f26d21ba02aa44c2775634273f68a0815e99361b20e35061",
        ["modem_protocol.py"] = "50e8ad8d12193db6bae8be8acd1ccc2a6162c9af511c09f4ba5219b6d7cebb0c",
        ["modem_serial.py"] = "36fe75b05188dd9ebb164f678fd703bda32bce7357bf7463f1e12ec6abcb1718",
        ["modem_sip.py"] = "7faabd1799acfbf3d8fff5ef9f68180192365051e8d59c9373b08e115f07bcab",
        ["modem_environment.py"] = "4886c535dc6c6841a67c3ee2c5b753591888cfaf72fb39e7a82be0170a4351f8",
        ["serial_ports.py"] = "d49e9c4ae7f40532d7211f449d13e68fe268e14e62584171721ffaaf9ae3f39b"
    };

    [NativeModemPostgresFact]
    public async Task Actual_emulator_adapter_preserves_native_frames_and_closes_the_durable_ncc_session()
    {
        var adapter = Path.GetFullPath(Environment.GetEnvironmentVariable("COINLINE_NATIVE_MODEM_ADAPTER")!);
        var peerRoot = Environment.GetEnvironmentVariable("COINLINE_NATIVE_MODEM_SOURCE_ROOT")
            ?? Path.GetFullPath(Path.Combine(Path.GetDirectoryName(adapter)!, "../.."));
        Assert.Equal(PeerHead, (await Command("git", ["-C", peerRoot, "rev-parse", "HEAD"])).Trim());
        var packageOriginPath = Environment.GetEnvironmentVariable("COINLINE_NATIVE_MODEM_PACKAGE_ORIGIN");
        Assert.True(File.Exists(packageOriginPath), "Requires the exact portable archive extraction receipt.");
        using var packageOrigin = JsonDocument.Parse(await File.ReadAllBytesAsync(packageOriginPath!));
        Assert.Equal(PeerHead, packageOrigin.RootElement.GetProperty("sourceHead").GetString());
        Assert.Equal("a101e0898d8e4fb10abb5621e66b21c4b0a7499c62b60804c0bdc1060f95b9df",
            packageOrigin.RootElement.GetProperty("archiveSha256").GetString());
        Assert.Equal(18783489, packageOrigin.RootElement.GetProperty("archiveLength").GetInt32());
        var actualModules = new List<object>();
        foreach (var (name, expectedSha256) in PeerModules)
        {
            var bytes = await File.ReadAllBytesAsync(Path.Combine(Path.GetDirectoryName(adapter)!, name));
            var sha256 = Hash(bytes);
            Assert.Equal(expectedSha256, sha256);
            actualModules.Add(new { name, length = bytes.Length, sha256 });
        }
        var evidenceRoot = Environment.GetEnvironmentVariable("COINLINE_TRANSPORT_EVIDENCE_DIRECTORY") ?? Path.GetTempPath();
        var directory = Path.Combine(evidenceRoot, "native-sip-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        using var reserve = new TcpListener(IPAddress.Loopback, 0);
        reserve.Start();
        var nccPort = ((IPEndPoint)reserve.LocalEndpoint).Port;
        reserve.Stop();
        var apiKey = Guid.NewGuid().ToString("N");
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(web => web.UseEnvironment("Production")
            .UseSetting("Security:OperatorTokenKey", TestOperatorAuthentication.SigningKey)
            .UseSetting("Security:Mode", "ApiKey").UseSetting("Security:ApiKeys:0", apiKey)
            .UseSetting("ConnectionStrings:Default", Environment.GetEnvironmentVariable(PostgresIntegrationFact.ConnectionVariable))
            .UseSetting("Platform:Seed:EnableDemoData", "false").UseSetting("Observability:MetricsEnabled", "false")
            .UseSetting("Ncc:Listen", "1").UseSetting("Ncc:Port", nccPort.ToString()));
        using var client = TestOperatorAuthentication.CreateAuthenticatedClient(factory);
        client.DefaultRequestHeaders.Add("X-API-Key", apiKey);
        var customer = new Customer { Name = "Transport fixture", Code = Guid.NewGuid().ToString("N")[..8] };
        var site = new Site { Name = "Transport fixture", Code = Guid.NewGuid().ToString("N")[..8], Customer = customer };
        var terminal = new Terminal { Site = site, DisplayName = "Native adapter fixture", TerminalIdHex = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant() };
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            Assert.Equal("Npgsql.EntityFrameworkCore.PostgreSQL", db.Database.ProviderName);
            db.Add(terminal); await db.SaveChangesAsync(deadline.Token);
        }
        await using var gateway = new SipAudioGateway(new SipModemOptions
        {
            Enabled = true, SipPort = 0, RtpPortStart = 0, PublicAddress = "127.0.0.1",
            NccHost = "127.0.0.1", NccPort = nccPort
        }, NullLogger.Instance);
        gateway.Start();
        var configPath = Path.Combine(directory, "peer.json");
        var readyPath = Path.Combine(directory, "ready.json");
        var reportPath = Path.Combine(directory, "peer-report.jsonl");
        await File.WriteAllTextAsync(configPath, JsonSerializer.Serialize(new
        {
            backend = "sip-minimodem", session_seconds = 90, connect_seconds = 30,
            peer_role = "actual-emulator-adapter-to-backend-gateway-and-postgresql-ncc",
            sip_peer_host = "127.0.0.1", sip_peer_port = gateway.SipPort,
            sip_bind_host = "127.0.0.1", sip_advertise_host = "127.0.0.1",
            sip_targets = new { ncc = "ncc" }, fsk_mode = "bell202-1200", minimodem_path = "/usr/bin/minimodem"
        }), deadline.Token);
        var start = new ProcessStartInfo("python3") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in new[] { adapter, "--config", configPath, "--port", "0", "--ready", readyPath, "--report", reportPath }) start.ArgumentList.Add(arg);
        using var peer = Process.Start(start)!;
        var stdout = peer.StandardOutput.ReadToEndAsync();
        var stderr = peer.StandardError.ReadToEndAsync();
        try
        {
            while (!File.Exists(readyPath))
            {
                Assert.False(peer.HasExited, "Actual adapter exited before publishing its ready file.");
                await Task.Delay(20, deadline.Token);
            }
            using var ready = JsonDocument.Parse(await File.ReadAllTextAsync(readyPath, deadline.Token));
            using var bridge = new TcpClient();
            await bridge.ConnectAsync(IPAddress.Loopback, ready.RootElement.GetProperty("port").GetInt32(), deadline.Token);
            using var stream = bridge.GetStream();
            await WriteControl(stream, 1, "ncc:0000000000"u8.ToArray(), deadline.Token);
            var answered = await ReadControl(stream, deadline.Token); Assert.Equal(5, answered.Kind); Assert.Empty(answered.Data);
            var carrier = await ReadControl(stream, deadline.Token); Assert.Equal(3, carrier.Kind); Assert.Equal(new byte[] { 1 }, carrier.Data);
            var version = new byte[28]; version[0] = 60; "LABROM "u8.CopyTo(version.AsSpan(1)); "A001"u8.CopyTo(version.AsSpan(8));
            var bundle = new byte[48]; bundle[0] = 7; bundle[7] = 22; bundle[8] = 10; version.CopyTo(bundle, 19); bundle[^1] = 13;
            var id = Convert.FromHexString(terminal.TerminalIdHex);
            var request = NccFrameCodec.Encode(new NccWirePacket { TerminalId = id, Data = bundle });
            await WriteControl(stream, 2, request, deadline.Token);
            var incoming = new Queue<byte>();
            var actualFromHost = new List<byte>();
            var ack = await ReadPacket(); Assert.NotEqual(0, ack.Control & NccControl.Ack);
            var end = await ReadPacket(); Assert.Equal(new byte[] { 16, 22, 13 }, end.Data);
            var clear = NccFrameCodec.Encode(new NccWirePacket { TerminalId = id, Control = (byte)(NccControl.Ack | NccControl.Clr | end.Control) });
            await WriteControl(stream, 2, clear, deadline.Token);
            var extra = new byte[1];
            Assert.Equal(0, await stream.ReadAsync(extra, deadline.Token));
            while (!File.Exists(reportPath) || new FileInfo(reportPath).Length == 0) await Task.Delay(20, deadline.Token);
            var lines = await File.ReadAllLinesAsync(reportPath, deadline.Token);
            Assert.Single(lines);
            using var report = JsonDocument.Parse(lines[0]);
            Assert.Equal("external_eof", report.RootElement.GetProperty("close_cause").GetString());
            Assert.True(report.RootElement.GetProperty("external_carrier_observed").GetBoolean());
            Assert.False(report.RootElement.TryGetProperty("error_class", out _));
            Assert.False(report.RootElement.TryGetProperty("cleanup_error_class", out _));
            Assert.Equal(0, gateway.ActiveCalls);
            NccSession session;
            NccSessionFrame[] frames;
            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
                session = await db.NccSessions.SingleAsync(row => row.TerminalId == terminal.Id, deadline.Token);
                Assert.Equal(NccSessionStatus.Closed, session.Status); Assert.NotNull(session.EndedAtUtc);
                var transaction = await db.DlogTransactions.SingleAsync(row => row.TerminalId == terminal.Id && row.MessageType == 60, deadline.Token);
                Assert.Equal(session.Id, transaction.NccSessionId); Assert.Equal(version, transaction.RawPayload);
                Assert.True(await db.NccVersionObservations.AnyAsync(row => row.TransactionId == transaction.Id, deadline.Token));
                frames = await db.NccSessionFrames.Where(row => row.NccSessionId == session.Id).OrderBy(row => row.Sequence).ToArrayAsync(deadline.Token);
            }
            var actualToHost = request.Concat(clear).ToArray();
            Assert.Equal(actualToHost, frames.Where(row => !row.SentByHost).SelectMany(row => row.RawBytes).ToArray());
            var sent = frames.Where(row => row.SentByHost).ToArray();
            Assert.All(sent, row => Assert.Empty(row.RawBytes)); // Existing host captures retain metadata only.
            Assert.Equal(actualFromHost.Count, sent.Sum(row => row.WireLength));
            Assert.Equal(new byte?[] { ack.Control, end.Control }, sent.Select(row => row.LinkControl));
            var received = frames.Where(row => !row.SentByHost).ToArray();
            Assert.Equal(2, received.Length);
            Assert.True(received[0].TerminalMatched);
            Assert.Equal(terminal.TerminalIdHex, received[0].TerminalIdHex);
            Assert.False(received[1].TerminalMatched); // The header-only clear carries no terminal identifier.
            Assert.NotEqual(0, received[1].LinkControl.GetValueOrDefault() & NccControl.Clr);
            Assert.Equal(Hash(actualToHost), report.RootElement.GetProperty("directions").GetProperty("to_modem").GetProperty("sha256").GetString());
            Assert.Equal(Hash(actualFromHost.ToArray()), report.RootElement.GetProperty("directions").GetProperty("from_modem").GetProperty("sha256").GetString());
            await File.WriteAllTextAsync(Path.Combine(directory, "native-session-evidence.json"), JsonSerializer.Serialize(new
            {
                actualAdapterSourceHead = PeerHead, adapterSha256 = Hash(await File.ReadAllBytesAsync(adapter, deadline.Token)),
                adapterModules = actualModules,
                packageOrigin = packageOrigin.RootElement,
                actualPeerRole = "Pinned packaged emulator adapter process, actual SIP gateway, PostgreSQL-backed NCC; framed native caller is a test driver.",
                sessionId = session.Id, session.Status, session.StartedAtUtc, session.EndedAtUtc, frameCount = frames.Length,
                toNccBytes = actualToHost.Length, toNccSha256 = Hash(actualToHost), fromNccBytes = actualFromHost.Count,
                fromNccSha256 = Hash(actualFromHost.ToArray()), nativeVersionPayloadSha256 = Hash(version),
                hostDatabaseFrameCaptureRole = "Metadata only; strict actual peer wire decoding and adapter direction digests are separate byte evidence.",
                adapterReportSha256 = Hash(await File.ReadAllBytesAsync(reportPath, deadline.Token)),
                nativeMameApplicationExercised = false, physicalIoQualified = false, bell212aQualified = false
            }, new JsonSerializerOptions { WriteIndented = true }), deadline.Token);
            Console.WriteLine($"Actual adapter/NCC matched durable session {session.Id}: {frames.Length} frames, TCP EOF propagated through SIP teardown.");

            async Task<NccWirePacket> ReadPacket()
            {
                async Task Fill(int count)
                {
                    while (incoming.Count < count)
                    {
                        var frame = await ReadControl(stream, deadline.Token); Assert.Equal(2, frame.Kind);
                        foreach (var value in frame.Data) { incoming.Enqueue(value); actualFromHost.Add(value); }
                    }
                }
                await Fill(3);
                var header = incoming.Take(3).ToArray();
                var length = NccFrameLayout.GetExpectedWireLength(header[2]); await Fill(length);
                var raw = Enumerable.Range(0, length).Select(_ => incoming.Dequeue()).ToArray();
                var decoded = NccFrameCodec.TryDecode(raw, NccParseMode.Strict); Assert.True(decoded.Success);
                return decoded.Packet!;
            }
        }
        finally
        {
            if (!peer.HasExited)
            {
                await Command("kill", ["-TERM", peer.Id.ToString()]);
                try { await peer.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8)); }
                catch (TimeoutException) { peer.Kill(true); await peer.WaitForExitAsync(); }
            }
            await File.WriteAllTextAsync(Path.Combine(directory, "peer.stdout.log"), await stdout);
            await File.WriteAllTextAsync(Path.Combine(directory, "peer.stderr.log"), await stderr);
            await File.WriteAllTextAsync(Path.Combine(directory, "peer-stopped.json"), JsonSerializer.Serialize(new { peer.ExitCode, stopped = peer.HasExited }));
        }
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    private static async Task<string> Command(string file, string[] args)
    {
        var start = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync(); var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(0, process.ExitCode); Assert.True((await error).Length < 65536);
        return await output;
    }
    private static async Task WriteControl(NetworkStream stream, byte kind, byte[] data, CancellationToken token)
    {
        Assert.True(data.Length <= 4096);
        var frame = new byte[6 + data.Length]; "CM"u8.CopyTo(frame); frame[2] = 1; frame[3] = kind;
        frame[4] = (byte)data.Length; frame[5] = (byte)(data.Length >> 8); data.CopyTo(frame, 6);
        await stream.WriteAsync(frame, token);
    }
    private static async Task<(int Kind, byte[] Data)> ReadControl(NetworkStream stream, CancellationToken token)
    {
        var header = new byte[6]; await stream.ReadExactlyAsync(header, token);
        Assert.Equal("CM"u8.ToArray(), header[..2]); Assert.Equal(1, header[2]);
        var length = header[4] | (header[5] << 8); Assert.InRange(length, 0, 4096);
        var data = new byte[length]; await stream.ReadExactlyAsync(data, token); return (header[3], data);
    }
}

public sealed class NativeModemPostgresFactAttribute : FactAttribute
{
    public NativeModemPostgresFactAttribute()
    {
        if (!OperatingSystem.IsLinux()) Skip = "Requires the pinned Linux minimodem peer process.";
        else if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(PostgresIntegrationFact.ConnectionVariable))) Skip = "Requires the PostgreSQL transport fixture.";
        else if (!File.Exists(Environment.GetEnvironmentVariable("COINLINE_NATIVE_MODEM_ADAPTER"))) Skip = "Requires the actual pinned emulator adapter, not a substitute peer.";
    }
}
