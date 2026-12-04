using System.IO.Ports;
using System.Text.Json;
using HostPlatform.Api.Hosting;
using HostPlatform.Api.Controllers;
using HostPlatform.Api.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Mvc;

namespace HostPlatform.Tests.Integration;

public sealed class SerialModemSettingsTests
{
    [Fact]
    public void Saving_persists_the_selected_device_and_settings_without_opening_it()
    {
        var fixture = new Fixture();
        var selected = fixture.Configuration with { Enabled = true, BaudRate = 9600, FlowControl = "hardware", DtrEnable = false };
        fixture.Settings.Save(selected);
        var reloaded = fixture.NewSettings().Read();
        Assert.Equal(selected, reloaded);
        using var actualPort = reloaded.CreatePort();
        Assert.Equal(selected.PortName, actualPort.PortName);
        Assert.Equal(9600, actualPort.BaudRate);
        Assert.Equal(Handshake.RequestToSend, actualPort.Handshake);
        Assert.False(actualPort.IsOpen);
        Assert.False(actualPort.DtrEnable);
        Assert.Equal(8, actualPort.DataBits);
        Assert.Equal(Parity.None, actualPort.Parity);
        Assert.Equal(StopBits.One, actualPort.StopBits);
        Assert.Empty(Directory.GetFiles(fixture.Directory, "*.pending"));
    }

    [Fact]
    public void A_disconnected_saved_device_is_preserved_and_cannot_be_silently_replaced()
    {
        var fixture = new Fixture();
        fixture.Settings.Save(fixture.Configuration);
        var bytes = File.ReadAllBytes(fixture.Path);
        fixture.Ports.Names = [];
        Assert.Equal(fixture.Configuration.PortName, fixture.NewSettings().Read().PortName);
        var error = Assert.Throws<ArgumentException>(() => fixture.Settings.Save(fixture.Configuration with { Enabled = true }));
        Assert.Contains("unavailable", error.Message);
        Assert.Equal(bytes, File.ReadAllBytes(fixture.Path));
        Assert.Equal(fixture.Configuration, fixture.Settings.Read());
    }

    [Fact]
    public async Task Saved_configuration_reaches_the_actual_inlet_start_and_saving_requires_a_new_process_start()
    {
        var fixture = new Fixture();
        var selected = fixture.Configuration with { Enabled = true, BaudRate = 19200 };
        fixture.Settings.Save(selected);
        var configuration = new ConfigurationBuilder().Build();
        using var service = new SerialAtModemService(fixture.NewSettings(), configuration, new Host(), NullLogger<SerialAtModemService>.Instance);
        await service.StartAsync(CancellationToken.None);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (service.Snapshot.Phase != "retrying") await Task.Delay(10, timeout.Token);
            Assert.Equal(selected, service.ActiveConfiguration);
            Assert.Equal(selected.PortName, service.Snapshot.PortName);
            Assert.Equal(19200, service.Snapshot.BaudRate);
            Assert.Contains(selected.PortName!, service.Snapshot.Note);
            Assert.NotNull(service.Snapshot.ErrorKind);
            Assert.False(service.Snapshot.Watching);
            Assert.Equal(0, service.Snapshot.ActiveBridges);
            fixture.Settings.Save(selected with { Enabled = false, BaudRate = 4800 });
            Assert.Equal(selected, service.ActiveConfiguration);
        }
        finally { await service.StopAsync(CancellationToken.None); }
        using var restarted = new SerialAtModemService(fixture.NewSettings(), configuration, new Host(), NullLogger<SerialAtModemService>.Instance);
        await restarted.StartAsync(CancellationToken.None);
        Assert.False(restarted.ActiveConfiguration!.Enabled);
        Assert.Equal(4800, restarted.ActiveConfiguration.BaudRate);
        Assert.Equal("off", restarted.Snapshot.Phase);
        await restarted.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task An_explicit_enable_override_remains_visible_in_the_effective_active_configuration()
    {
        var fixture = new Fixture();
        fixture.Settings.Save(fixture.Configuration);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["COINLINE_SERIAL_MODEM"] = "1" }).Build();
        using var service = new SerialAtModemService(fixture.Settings, configuration, new Host(), NullLogger<SerialAtModemService>.Instance);
        await service.StartAsync(CancellationToken.None);
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (service.Snapshot.Phase != "retrying") await Task.Delay(10, deadline.Token);
            Assert.True(service.ActiveConfiguration!.Enabled);
            Assert.Equal(fixture.Configuration.PortName, service.ActiveConfiguration.PortName);
            Assert.False(fixture.Settings.Read().Enabled);
            Assert.Equal(0, service.Snapshot.ActiveBridges);
        }
        finally { await service.StopAsync(CancellationToken.None); }
    }

    [Fact]
    public async Task Invalid_saved_settings_stop_the_inlet_without_falling_back_to_initial_options()
    {
        var fixture = new Fixture();
        File.WriteAllText(fixture.Path, "{incomplete");
        using var service = new SerialAtModemService(fixture.Settings, new ConfigurationBuilder().Build(), new Host(), NullLogger<SerialAtModemService>.Instance);
        await service.StartAsync(CancellationToken.None);
        Assert.Equal("configuration-error", service.Snapshot.Phase);
        Assert.Null(service.ActiveConfiguration);
        Assert.Equal(0, service.Snapshot.ActiveBridges);
        Assert.Equal("{incomplete", File.ReadAllText(fixture.Path));
        await service.StopAsync(CancellationToken.None);
    }

    [Theory]
    [InlineData("COINLINE_SERIAL_MODEM", "invalid")]
    [InlineData("COINLINE_NCC_PORT", "invalid")]
    public async Task Invalid_environment_overrides_refuse_instead_of_using_another_transport_configuration(string name, string value)
    {
        var fixture = new Fixture();
        fixture.Settings.Save(fixture.Configuration with { Enabled = true });
        var before = File.ReadAllBytes(fixture.Path);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [name] = value }).Build();
        using var service = new SerialAtModemService(fixture.Settings, configuration, new Host(), NullLogger<SerialAtModemService>.Instance);
        await service.StartAsync(CancellationToken.None);
        Assert.Equal("configuration-error", service.Snapshot.Phase);
        Assert.Contains(name, service.Snapshot.Note);
        Assert.Equal(0, service.Snapshot.ActiveBridges);
        Assert.Equal(before, File.ReadAllBytes(fixture.Path));
        await service.StopAsync(CancellationToken.None);
    }

    [Fact]
    public void Native_host_enumeration_reports_observed_devices_without_opening_them()
    {
        var ports = new SerialPortCatalog().GetPortNames();
        Assert.Equal(ports.Length, ports.Distinct(SerialPortCatalog.DeviceComparer).Count());
        Assert.All(ports, port =>
        {
            Assert.False(string.IsNullOrWhiteSpace(port));
            if (OperatingSystem.IsWindows()) Assert.StartsWith("COM", port, StringComparison.OrdinalIgnoreCase);
            else Assert.StartsWith("/dev/", port);
        });
        Console.WriteLine(JsonSerializer.Serialize(new { hostPlatform = SerialPortCatalog.HostPlatform, ports,
            count = ports.Length, operation = nameof(SerialPort.GetPortNames), physicalIoQualification = "not tested" }));
    }

    [Fact]
    public void A_disabled_save_cannot_store_an_unlisted_device_for_later_enablement()
    {
        var fixture = new Fixture();
        fixture.Settings.Save(fixture.Configuration);
        var before = File.ReadAllBytes(fixture.Path);
        var error = Assert.Throws<ArgumentException>(() => fixture.Settings.Save(fixture.Configuration with { PortName = "unlisted-device" }));
        Assert.Contains("unavailable", error.Message);
        Assert.Equal(before, File.ReadAllBytes(fixture.Path));
        fixture.Settings.Save(fixture.Configuration with { PortName = null });
        Assert.Null(fixture.Settings.Read().PortName);
    }

    [Theory]
    [InlineData("http://localhost")]
    [InlineData("host/path")]
    [InlineData("host:4000")]
    [InlineData("host name")]
    public void Ncc_destination_rejects_non_host_values_without_changing_the_file(string host)
    {
        var fixture = new Fixture();
        fixture.Settings.Save(fixture.Configuration);
        var before = File.ReadAllBytes(fixture.Path);
        Assert.Throws<ArgumentException>(() => fixture.Settings.Save(fixture.Configuration with { NccHost = host }));
        Assert.Equal(before, File.ReadAllBytes(fixture.Path));
    }

    [Fact]
    public async Task Explicit_typed_environment_overrides_saved_settings_and_restart_compares_effective_values()
    {
        var fixture = new Fixture();
        fixture.Settings.Save(fixture.Configuration with { Enabled = true });
        var prefix = "COINLINE_SERIAL_TEST_" + Guid.NewGuid().ToString("N") + "_";
        Environment.SetEnvironmentVariable(prefix + "SerialModem__Enabled", "false");
        Environment.SetEnvironmentVariable(prefix + "SerialModem__PortName", "environment-device");
        try
        {
            var configuration = new ConfigurationBuilder().AddEnvironmentVariables(prefix).Build();
            using var service = new SerialAtModemService(fixture.Settings, configuration, new Host(), NullLogger<SerialAtModemService>.Instance);
            await service.StartAsync(CancellationToken.None);
            try
            {
                Assert.False(service.ActiveConfiguration!.Enabled);
                Assert.Equal("environment-device", service.ActiveConfiguration.PortName);
                var controller = new SerialModemController(service, fixture.Settings, fixture.Ports, configuration);
                var result = Assert.IsType<OkObjectResult>(controller.Configuration());
                var body = JsonSerializer.SerializeToElement(result.Value);
                Assert.False(body.GetProperty("restartRequired").GetBoolean());
                fixture.Settings.Save(fixture.Configuration with { Enabled = false });
                result = Assert.IsType<OkObjectResult>(controller.Configuration());
                Assert.False(JsonSerializer.SerializeToElement(result.Value).GetProperty("restartRequired").GetBoolean());
                fixture.Settings.Save(fixture.Configuration with { BaudRate = 4800 });
                result = Assert.IsType<OkObjectResult>(controller.Configuration());
                Assert.True(JsonSerializer.SerializeToElement(result.Value).GetProperty("restartRequired").GetBoolean());
            }
            finally { await service.StopAsync(CancellationToken.None); }
        }
        finally
        {
            Environment.SetEnvironmentVariable(prefix + "SerialModem__Enabled", null);
            Environment.SetEnvironmentVariable(prefix + "SerialModem__PortName", null);
        }
    }

    [Fact]
    public async Task A_fresh_process_with_the_legacy_enable_override_does_not_require_another_restart()
    {
        var fixture = new Fixture();
        fixture.Settings.Save(fixture.Configuration);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["COINLINE_SERIAL_MODEM"] = "1" }).Build();
        using var service = new SerialAtModemService(fixture.Settings, configuration, new Host(), NullLogger<SerialAtModemService>.Instance);
        await service.StartAsync(CancellationToken.None);
        try
        {
            var controller = new SerialModemController(service, fixture.Settings, fixture.Ports, configuration);
            var body = JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(controller.Configuration()).Value);
            Assert.False(body.GetProperty("restartRequired").GetBoolean());
        }
        finally { await service.StopAsync(CancellationToken.None); }
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    [InlineData("localhost")]
    [InlineData("ncc.example.invalid")]
    public void Valid_ncc_host_names_and_addresses_remain_supported(string host)
    {
        var fixture = new Fixture();
        fixture.Settings.Save(fixture.Configuration with { NccHost = host });
        Assert.Equal(host, fixture.Settings.Read().NccHost);
    }

    [Fact]
    public async Task Appsettings_defaults_do_not_override_the_saved_enabled_choice()
    {
        var fixture = new Fixture();
        fixture.Settings.Save(fixture.Configuration with { Enabled = true });
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["SerialModem:Enabled"] = "false", ["SerialModem:PortName"] = "appsettings-default" }).Build();
        using var service = new SerialAtModemService(fixture.Settings, configuration, new Host(), NullLogger<SerialAtModemService>.Instance);
        await service.StartAsync(CancellationToken.None);
        try { Assert.True(service.ActiveConfiguration!.Enabled); Assert.Equal(fixture.Configuration.PortName, service.ActiveConfiguration.PortName); }
        finally { await service.StopAsync(CancellationToken.None); }
    }

    [Fact]
    public async Task Observed_host_port_selection_roundtrips_through_controller_store_and_a_fresh_disabled_process()
    {
        var fixture = new Fixture();
        var catalog = new SerialPortCatalog();
        var observed = catalog.GetPortNames();
        var selected = fixture.Configuration with { Enabled = false, PortName = observed.FirstOrDefault(), BaudRate = 9600 };
        var settings = new SerialModemSettings(Options.Create(new SerialModemOptions { SettingsPath = fixture.Path }), Options.Create(new PlatformOptions()), catalog);
        var configuration = new ConfigurationBuilder().Build();
        using var originalProcess = new SerialAtModemService(settings, configuration, new Host(), NullLogger<SerialAtModemService>.Instance);
        await originalProcess.StartAsync(CancellationToken.None);
        var controller = new SerialModemController(originalProcess, settings, catalog, configuration);
        Assert.IsType<OkObjectResult>(controller.Ports());
        Assert.IsType<OkObjectResult>(controller.SaveConfiguration(selected));
        Assert.Equal(selected, settings.Read());
        Assert.Equal(115200, originalProcess.ActiveConfiguration!.BaudRate);
        await originalProcess.StopAsync(CancellationToken.None);
        using var freshProcess = new SerialAtModemService(settings, configuration, new Host(), NullLogger<SerialAtModemService>.Instance);
        await freshProcess.StartAsync(CancellationToken.None);
        Assert.Equal(selected, freshProcess.ActiveConfiguration);
        Assert.Equal("off", freshProcess.Snapshot.Phase);
        Assert.Equal(0, freshProcess.Snapshot.ActiveBridges);
        await freshProcess.StopAsync(CancellationToken.None);
        Console.WriteLine(JsonSerializer.Serialize(new { hostPlatform = SerialPortCatalog.HostPlatform,
            observedDeviceCount = observed.Length, selectedDevice = selected.PortName,
            savedDevice = settings.Read().PortName, freshProcessDevice = freshProcess.ActiveConfiguration!.PortName,
            inletState = freshProcess.Snapshot.Phase }));
    }

    private sealed class Catalog : ISerialPortCatalog
    {
        public string[] Names { get; set; } = [];
        public string[] GetPortNames() => Names.ToArray();
    }
    private sealed class Fixture
    {
        public string Directory { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "coinline-serial-settings", Guid.NewGuid().ToString("N"));
        public string Path => System.IO.Path.Combine(Directory, "serial-modem.json");
        public Catalog Ports { get; } = new();
        public SerialModemConfiguration Configuration { get; }
        public SerialModemSettings Settings { get; }
        public Fixture()
        {
            System.IO.Directory.CreateDirectory(Directory);
            var device = OperatingSystem.IsWindows() ? "COM65432" : "/dev/coinline-missing-" + Guid.NewGuid().ToString("N");
            Ports.Names = [device];
            Configuration = new(false, device, 115200, "127.0.0.1", 4000, "none", true, true);
            Settings = NewSettings();
        }
        public SerialModemSettings NewSettings() => new(Options.Create(new SerialModemOptions { SettingsPath = Path }), Options.Create(new PlatformOptions()), Ports);
    }
    private sealed class Host : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "SerialModemSettingsTests";
        public string ContentRootPath { get; set; } = System.IO.Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
