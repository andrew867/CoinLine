using System.Runtime.InteropServices;
using System.Text;
using HostPlatform.Api.Hosting;
using HostPlatform.Api.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace HostPlatform.Tests.Integration;

public sealed class SerialModemSettingsPortAccessTests
{
    [LinuxSerialAccessFact]
    public async Task A_saved_owned_pty_is_opened_by_the_actual_inlet_and_receives_its_AT_initialization()
    {
        using var terminal = new OwnedPty();
        var directory = Path.Combine(Path.GetTempPath(), "coinline-serial-open", Guid.NewGuid().ToString("N"));
        var settings = new SerialModemSettings(Options.Create(new SerialModemOptions { SettingsPath = Path.Combine(directory, "settings.json") }),
            Options.Create(new PlatformOptions()), new Catalog(terminal.Device));
        settings.Save(new(true, terminal.Device, 9600, "127.0.0.1", 4000, "none", false, false));
        using var process = new SerialAtModemService(settings, new ConfigurationBuilder().Build(), new Host(), NullLogger<SerialAtModemService>.Instance);
        await process.StartAsync(CancellationToken.None);
        try
        {
            var actualBytes = await terminal.ReadUntil("ATS0=0\r");
            Assert.Contains("ATZ\r", actualBytes);
            Assert.Equal(terminal.Device, process.ActiveConfiguration!.PortName);
            Assert.Equal(9600, process.ActiveConfiguration.BaudRate);
            Assert.Equal("watching", process.Snapshot.Phase);
            Assert.Null(process.Snapshot.ErrorKind);
            Assert.Equal(0, process.Snapshot.ActiveBridges);
            Console.WriteLine("Actual inlet opened its saved owned PTY and emitted ATZ and ATS0=0; physical modem communication is untested.");
        }
        finally { await process.StopAsync(CancellationToken.None); }
        Assert.Equal("off", process.Snapshot.Phase);
    }

    [LinuxSerialAccessFact]
    public async Task Selected_owned_pty_with_denied_permissions_reports_access_failure_without_another_device()
    {
        using var terminal = new OwnedPty();
        var original = File.GetUnixFileMode(terminal.Device);
        try
        {
            File.SetUnixFileMode(terminal.Device, UnixFileMode.None);
            await ObserveAccessFailure(terminal.Device, "permission-denied");
        }
        finally { File.SetUnixFileMode(terminal.Device, original); }
    }

    [LinuxSerialAccessFact]
    public async Task Selected_owned_pty_with_an_exclusive_lease_reports_in_use_without_another_device()
    {
        using var terminal = new OwnedPty();
        var lease = Native.Open(terminal.Device, 2 | 0x100 | 0x80000);
        Assert.True(lease >= 0, "Open only the slave allocated by this test.");
        try
        {
            Assert.Equal(0, Native.Ioctl(lease, 0x540C)); // TIOCEXCL, held only on this owned slave.
            await ObserveAccessFailure(terminal.Device, "exclusive-lease");
        }
        finally { Native.Close(lease); }
    }

    [LinuxSerialAccessFact]
    public async Task A_selected_owned_pty_removed_before_open_is_unavailable_instead_of_denied_or_busy()
    {
        string device;
        using (var terminal = new OwnedPty()) device = terminal.Device;
        var directory = Path.Combine(Path.GetTempPath(), "coinline-serial-unplugged", Guid.NewGuid().ToString("N"));
        var settings = new SerialModemSettings(Options.Create(new SerialModemOptions { SettingsPath = Path.Combine(directory, "settings.json") }),
            Options.Create(new PlatformOptions()), new Catalog(device));
        settings.Save(new(true, device, 9600, "127.0.0.1", 4000, "none", false, false));
        Assert.False(File.Exists(device));
        using (var rawPort = settings.Read().CreatePort())
        {
            var actualError = Record.Exception(rawPort.Open);
            Assert.NotNull(actualError);
            Console.WriteLine($"Actual removed PTY provider error: {actualError.GetType().Name}: {actualError.Message}");
        }
        using var process = new SerialAtModemService(settings, new ConfigurationBuilder().Build(), new Host(), NullLogger<SerialAtModemService>.Instance);
        await process.StartAsync(CancellationToken.None);
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (process.Snapshot.Phase != "retrying") await Task.Delay(10, deadline.Token);
            Assert.Equal("unavailable", process.Snapshot.ErrorKind);
            Assert.Equal(device, process.Snapshot.PortName);
            Assert.False(process.Snapshot.Watching);
            Assert.Equal(0, process.Snapshot.ActiveBridges);
            Console.WriteLine($"Removed owned PTY inlet status: {process.Snapshot.ErrorKind}; {process.Snapshot.Note}");
        }
        finally { await process.StopAsync(CancellationToken.None); }
    }

    private static async Task ObserveAccessFailure(string device, string control)
    {
        var directory = Path.Combine(Path.GetTempPath(), "coinline-serial-access", Guid.NewGuid().ToString("N"));
        var settings = new SerialModemSettings(Options.Create(new SerialModemOptions { SettingsPath = Path.Combine(directory, "settings.json") }),
            Options.Create(new PlatformOptions()), new Catalog(device));
        settings.Save(new(true, device, 9600, "127.0.0.1", 4000, "none", false, false));
        using var process = new SerialAtModemService(settings, new ConfigurationBuilder().Build(), new Host(), NullLogger<SerialAtModemService>.Instance);
        await process.StartAsync(CancellationToken.None);
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (process.Snapshot.Phase != "retrying") await Task.Delay(10, deadline.Token);
            Assert.Equal(device, process.ActiveConfiguration!.PortName);
            Assert.Equal(device, process.Snapshot.PortName);
            Assert.Contains(device, process.Snapshot.Note);
            Assert.Equal("access-denied-or-in-use", process.Snapshot.ErrorKind);
            Assert.False(process.Snapshot.Watching);
            Assert.Equal(0, process.Snapshot.ActiveBridges);
            Console.WriteLine($"Owned PTY {control}: {process.Snapshot.ErrorKind}; {process.Snapshot.Note}");
        }
        finally { await process.StopAsync(CancellationToken.None); }
    }

    private sealed class OwnedPty : IDisposable
    {
        private readonly int _master;
        public string Device { get; }
        public OwnedPty()
        {
            _master = Native.PosixOpenPt(2 | 0x100 | 0x80000);
            Assert.True(_master >= 0);
            try
            {
                Assert.Equal(0, Native.GrantPt(_master));
                Assert.Equal(0, Native.UnlockPt(_master));
                var name = new StringBuilder(256);
                Assert.Equal(0, Native.PtsName(_master, name, (nuint)name.Capacity));
                Device = name.ToString();
                Assert.StartsWith("/dev/pts/", Device);
            }
            catch { Native.Close(_master); throw; }
        }
        public async Task<string> ReadUntil(string expected)
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var actual = new StringBuilder();
            var bytes = new byte[256];
            while (!actual.ToString().Contains(expected, StringComparison.Ordinal))
            {
                var count = Native.Read(_master, bytes, (nuint)bytes.Length);
                if (count > 0) actual.Append(Encoding.ASCII.GetString(bytes, 0, (int)count));
                else if (count < 0) Assert.Equal(11, Marshal.GetLastPInvokeError()); // EAGAIN on this nonblocking owned descriptor.
                await Task.Delay(10, deadline.Token);
            }
            return actual.ToString();
        }
        public void Dispose() => Native.Close(_master);
    }
    private sealed class Catalog(string device) : ISerialPortCatalog { public string[] GetPortNames() => [device]; }
    private sealed class Host : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "SerialAccessFixture";
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
    internal static class Native
    {
        [DllImport("libc", EntryPoint = "posix_openpt", SetLastError = true)] public static extern int PosixOpenPt(int flags);
        [DllImport("libc", EntryPoint = "grantpt", SetLastError = true)] public static extern int GrantPt(int descriptor);
        [DllImport("libc", EntryPoint = "unlockpt", SetLastError = true)] public static extern int UnlockPt(int descriptor);
        [DllImport("libc", EntryPoint = "ptsname_r", SetLastError = true)] public static extern int PtsName(int descriptor, StringBuilder name, nuint length);
        [DllImport("libc", EntryPoint = "open", SetLastError = true)] public static extern int Open(string path, int flags);
        [DllImport("libc", EntryPoint = "ioctl", SetLastError = true)] public static extern int Ioctl(int descriptor, nuint request);
        [DllImport("libc", EntryPoint = "close", SetLastError = true)] public static extern int Close(int descriptor);
        [DllImport("libc", EntryPoint = "read", SetLastError = true)] public static extern nint Read(int descriptor, byte[] buffer, nuint length);
        [DllImport("libc", EntryPoint = "geteuid")] public static extern uint EffectiveUser();
    }
}

public sealed class LinuxSerialAccessFactAttribute : FactAttribute
{
    public LinuxSerialAccessFactAttribute()
    {
        if (!OperatingSystem.IsLinux()) Skip = "Requires a test-owned Linux PTY for the access-control boundary.";
        else if (SerialModemSettingsPortAccessTests.Native.EffectiveUser() == 0) Skip = "Permission refusal requires an unprivileged test process.";
    }
}
