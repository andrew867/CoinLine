using System.IO.Ports;
using System.Net;
using System.Text.Json;
using HostPlatform.Api.Options;
using Microsoft.Extensions.Options;

namespace HostPlatform.Api.Hosting;

public sealed record SerialModemConfiguration(bool Enabled, string? PortName, int BaudRate,
    string NccHost, int NccPort, string FlowControl, bool DtrEnable, bool RtsEnable)
{
    public static SerialModemConfiguration FromOptions(SerialModemOptions options) => new(options.Enabled,
        options.PortName, options.BaudRate, options.NccHost, options.NccPort, options.FlowControl, options.DtrEnable, options.RtsEnable);

    public void Validate()
    {
        if (PortName is { Length: > 256 } || (PortName?.Any(char.IsControl) ?? false))
            throw new ArgumentException("Select a valid serial device name.");
        if (Enabled && string.IsNullOrWhiteSpace(PortName)) throw new ArgumentException("Select a serial port before enabling the inlet.");
        if (BaudRate is < 1 or > 4_000_000) throw new ArgumentException("Baud rate must be between 1 and 4000000.");
        if (NccPort is < 1 or > 65535)
            throw new ArgumentException("Specify an NCC port between 1 and 65535.");
        if (string.IsNullOrWhiteSpace(NccHost) || NccHost.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)) ||
            (!IPAddress.TryParse(NccHost, out _) && Uri.CheckHostName(NccHost) != UriHostNameType.Dns))
            throw new ArgumentException("Specify an NCC IP address or DNS host name, without a scheme, path or port.");
        if (FlowControl is not ("none" or "hardware" or "software"))
            throw new ArgumentException("Select no flow control, RTS/CTS, or XON/XOFF.");
    }

    public SerialPort CreatePort() => new(PortName!, BaudRate, Parity.None, 8, StopBits.One)
    {
        NewLine = "\r", DtrEnable = DtrEnable, RtsEnable = RtsEnable,
        Handshake = FlowControl switch { "hardware" => Handshake.RequestToSend, "software" => Handshake.XOnXOff,
            "none" => Handshake.None, _ => throw new ArgumentException("Unsupported serial flow control.") },
        ReadTimeout = 500, WriteTimeout = 2000
    };
}

public interface ISerialPortCatalog
{
    string[] GetPortNames();
}

/// <summary>Enumerates the service host through its native serial provider without opening a port.</summary>
public sealed class SerialPortCatalog : ISerialPortCatalog
{
    public static StringComparer DeviceComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    public string[] GetPortNames() => SerialPort.GetPortNames().Distinct(DeviceComparer).Order(DeviceComparer).ToArray();
    public static string HostPlatform => OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" :
        OperatingSystem.IsLinux() ? "Linux" : "Other";
}

/// <summary>Private settings for the next inlet process start. Saving never changes a running bridge.</summary>
public sealed class SerialModemSettings(IOptions<SerialModemOptions> options, IOptions<PlatformOptions> platform,
    ISerialPortCatalog ports)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly object _sync = new();

    private string SettingsPath
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(options.Value.SettingsPath)) return Path.GetFullPath(options.Value.SettingsPath);
            var root = platform.Value.PayloadStorage.RootPath;
            if (string.IsNullOrWhiteSpace(root)) root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CoinLine");
            return Path.Combine(root, "configuration", "serial-modem.json");
        }
    }

    public SerialModemConfiguration Read()
    {
        lock (_sync)
        {
            var path = SettingsPath;
            FileAttributes attributes;
            try { attributes = File.GetAttributes(path); }
            catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
            { return SerialModemConfiguration.FromOptions(options.Value); }
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("Saved serial settings cannot be a linked file.");
            var info = new FileInfo(path);
            if (info.Length > 16 * 1024) throw new InvalidOperationException("Saved serial settings are too large.");
            var configuration = JsonSerializer.Deserialize<SerialModemConfiguration>(File.ReadAllText(path), Json)
                ?? throw new InvalidOperationException("Saved serial settings are empty.");
            configuration.Validate();
            return configuration;
        }
    }

    public void Save(SerialModemConfiguration configuration)
    {
        configuration.Validate();
        if (!string.IsNullOrEmpty(configuration.PortName) && !ports.GetPortNames().Contains(configuration.PortName, SerialPortCatalog.DeviceComparer))
            throw new ArgumentException("The selected port is unavailable on the backend host. The saved selection has not changed.");
        lock (_sync)
        {
            var path = SettingsPath;
            var directory = Path.GetDirectoryName(path)!;
            Directory.CreateDirectory(directory);
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0 ||
                (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0))
                throw new InvalidOperationException("Serial settings cannot be written through a linked path.");
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".pending";
            var fileOptions = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows()) fileOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            try
            {
                using (var stream = new FileStream(temporary, fileOptions))
                {
                    JsonSerializer.Serialize(stream, configuration, Json);
                    stream.Flush(true);
                }
                File.Move(temporary, path, true);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }
}
