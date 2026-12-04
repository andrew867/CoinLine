using HostPlatform.Api.Hosting;
using HostPlatform.Api.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HostPlatform.Api.Controllers;

[ApiController]
[Route("api/serial-modem")]
public sealed class SerialModemController(SerialAtModemService modem, SerialModemSettings settings, ISerialPortCatalog ports,
    IConfiguration configurationSource) : ControllerBase
{
    [HttpGet]
    public ActionResult<SerialModemSnapshot> Get() => Ok(modem.Snapshot);

    [HttpGet("ports")]
    public IActionResult Ports()
    {
        try { return Ok(new { hostPlatform = SerialPortCatalog.HostPlatform, observedAtUtc = DateTime.UtcNow, ports = ports.GetPortNames() }); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        { return StatusCode(503, new { error = "Serial ports could not be enumerated on the backend host. " + error.Message }); }
    }

    [HttpGet("configuration")]
    public IActionResult Configuration()
    {
        try
        {
            var configured = settings.Read();
            var effective = modem.ResolveForNextStart(configured);
            return Ok(new { configured, effective, active = modem.ActiveConfiguration, restartRequired = effective != modem.ActiveConfiguration,
                environmentOverride = configurationSource["COINLINE_SERIAL_MODEM"], nccPortOverride = configurationSource["COINLINE_NCC_PORT"],
                serialEnabledOverride = SerialModemStartupConfiguration.EnvironmentValue(configurationSource, "SerialModem:Enabled"),
                serialPortOverride = SerialModemStartupConfiguration.EnvironmentValue(configurationSource, "SerialModem:PortName") });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException or ArgumentException)
        { return StatusCode(503, new { error = "Saved serial settings could not be read. " + error.Message }); }
    }

    [HttpPut("configuration")]
    [Authorize(Policy = Policies.RequireOperator)]
    public IActionResult SaveConfiguration(SerialModemConfiguration configuration)
    {
        try { settings.Save(configuration); return Configuration(); }
        catch (ArgumentException error) { return BadRequest(new { error = error.Message }); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        { return StatusCode(503, new { error = "Serial settings could not be saved. " + error.Message }); }
    }
}
