using Microsoft.Extensions.Configuration.EnvironmentVariables;

namespace HostPlatform.Api.Hosting;

/// <summary>Applies explicit environment values over saved settings without treating appsettings defaults as overrides.</summary>
public static class SerialModemStartupConfiguration
{
    public static string? EnvironmentValue(IConfiguration source, string key)
    {
        if (source is not IConfigurationRoot root) return null;
        foreach (var provider in root.Providers.Reverse())
        {
            if (provider is EnvironmentVariablesConfigurationProvider && provider.TryGet(key, out var value)) return value;
        }
        return null;
    }

    public static SerialModemConfiguration Resolve(SerialModemConfiguration saved, IConfiguration source, IHostEnvironment environment)
    {
        var result = saved;
        var enabled = EnvironmentValue(source, "SerialModem:Enabled");
        if (enabled is not null)
        {
            if (!bool.TryParse(enabled, out var parsed)) throw new ArgumentException("SerialModem__Enabled must be true or false.");
            result = result with { Enabled = parsed };
        }
        var device = EnvironmentValue(source, "SerialModem:PortName");
        if (device is not null) result = result with { PortName = device };
        var flag = source["COINLINE_SERIAL_MODEM"];
        if (!string.IsNullOrEmpty(flag))
        {
            if (flag is not ("0" or "1")) throw new ArgumentException("COINLINE_SERIAL_MODEM must be 0 or 1. No serial inlet was opened.");
            result = result with { Enabled = flag == "1" };
        }
        var nccPort = source["COINLINE_NCC_PORT"];
        if (!string.IsNullOrEmpty(nccPort))
        {
            if (!int.TryParse(nccPort, out var parsed) || parsed is < 1 or > 65535)
                throw new ArgumentException("COINLINE_NCC_PORT must be between 1 and 65535. No serial inlet was opened.");
            result = result with { NccPort = parsed };
        }
        if (environment.IsEnvironment("Testing") && flag != "1") result = result with { Enabled = false };
        result.Validate();
        return result;
    }
}
