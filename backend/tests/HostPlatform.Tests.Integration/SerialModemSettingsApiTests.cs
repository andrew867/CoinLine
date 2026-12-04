using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Security.Cryptography;
using HostPlatform.Api.Hosting;
using HostPlatform.Domain;
using HostPlatform.Infrastructure;
using HostPlatform.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HostPlatform.Tests.Integration;

public sealed class SerialModemSettingsApiTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("{\"transport\":3}")]
    public async Task Viewer_cannot_save_host_settings_even_with_a_legacy_or_update_profile(string? profile)
    {
        var settingsPath = Path.Combine(Path.GetTempPath(), "coinline-serial-viewer", Guid.NewGuid().ToString("N"), "settings.json");
        var password = Guid.NewGuid().ToString("N");
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(web => web
            .UseEnvironment("Testing").UseSetting("Security:OperatorTokenKey", TestOperatorAuthentication.SigningKey)
            .UseSetting("Platform:Seed:EnableDemoData", "false").UseSetting("SipModem:Enabled", "false")
            .UseSetting("COINLINE_SERIAL_MODEM", "0").UseSetting("SerialModem:SettingsPath", settingsPath)
            .ConfigureServices(services =>
            {
                services.RemoveAll<ISerialPortCatalog>(); services.AddSingleton<ISerialPortCatalog>(new Catalog());
            }));
        using var client = factory.CreateClient();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            db.Add(new OperatorAccount { Username = "serial-viewer", DisplayName = "Fixture viewer", Role = OperatorRole.Viewer,
                PasswordHash = OperatorPassword.Hash(password), PermissionProfileJson = profile });
            await db.SaveChangesAsync();
            scope.ServiceProvider.GetRequiredService<SerialModemSettings>().Save(new(false, "fixture-serial-device", 115200, "127.0.0.1", 4000, "none", false, false));
        }
        var original = await File.ReadAllBytesAsync(settingsPath);
        using var login = await client.PostAsJsonAsync("/api/auth/login", new { username = "serial-viewer", password });
        login.EnsureSuccessStatusCode();
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var attempted = await client.PutAsJsonAsync("/api/serial-modem/configuration", new SerialModemConfiguration(false, "fixture-serial-device", 4800, "127.0.0.1", 4000, "none", false, false));
        var actual = await File.ReadAllBytesAsync(settingsPath);
        Console.WriteLine(JsonSerializer.Serialize(new { role = "Viewer", permissionProfile = profile, actualStatus = (int)attempted.StatusCode,
            beforeSha256 = Convert.ToHexString(SHA256.HashData(original)), afterSha256 = Convert.ToHexString(SHA256.HashData(actual)) }));
        Assert.Equal(HttpStatusCode.Forbidden, attempted.StatusCode);
        Assert.Equal(original, actual);
    }

    [Fact]
    public async Task Actual_configuration_endpoint_requires_transport_update_and_persists_without_changing_active_settings()
    {
        var directory = Path.Combine(Path.GetTempPath(), "coinline-serial-api", Guid.NewGuid().ToString("N"));
        var settingsPath = Path.Combine(directory, "serial-modem.json");
        var password = Guid.NewGuid().ToString("N");
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(web => web
            .UseEnvironment("Testing").UseSetting("Security:OperatorTokenKey", TestOperatorAuthentication.SigningKey)
            .UseSetting("Platform:Seed:EnableDemoData", "false").UseSetting("SipModem:Enabled", "false")
            .UseSetting("COINLINE_SERIAL_MODEM", "0").UseSetting("SerialModem:SettingsPath", settingsPath)
            .ConfigureServices(services =>
            {
                services.RemoveAll<ISerialPortCatalog>();
                services.AddSingleton<ISerialPortCatalog>(new Catalog());
            }));
        using var client = factory.CreateClient();
        var reader = new OperatorAccount { Username = "serial-reader", DisplayName = "Fixture reader", Role = OperatorRole.Operator,
            PasswordHash = OperatorPassword.Hash(password), PermissionProfileJson = "{\"transport\":1}" };
        var writer = new OperatorAccount { Username = "serial-writer", DisplayName = "Fixture writer", Role = OperatorRole.Operator,
            PasswordHash = OperatorPassword.Hash(password), PermissionProfileJson = "{\"transport\":3}" };
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            db.AddRange(reader, writer);
            await db.SaveChangesAsync();
        }
        async Task SignIn(string username)
        {
            client.DefaultRequestHeaders.Authorization = null;
            using var response = await client.PostAsJsonAsync("/api/auth/login", new { username, password });
            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.GetProperty("token").GetString());
        }
        var selected = new SerialModemConfiguration(false, "fixture-serial-device", 4800, "127.0.0.1", 4000, "none", false, false);
        await SignIn(reader.Username);
        using (var observed = await client.GetAsync("/api/serial-modem/ports")) observed.EnsureSuccessStatusCode();
        using (var denied = await client.PutAsJsonAsync("/api/serial-modem/configuration", selected))
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.False(File.Exists(settingsPath));
        await SignIn(writer.Username);
        using (var saved = await client.PutAsJsonAsync("/api/serial-modem/configuration", selected)) saved.EnsureSuccessStatusCode();
        var actual = await client.GetFromJsonAsync<JsonElement>("/api/serial-modem/configuration");
        Assert.Equal(selected.PortName, actual.GetProperty("configured").GetProperty("portName").GetString());
        Assert.Equal(4800, actual.GetProperty("configured").GetProperty("baudRate").GetInt32());
        Assert.Equal(115200, actual.GetProperty("active").GetProperty("baudRate").GetInt32());
        Assert.True(actual.GetProperty("restartRequired").GetBoolean());
        var persisted = JsonSerializer.Deserialize<SerialModemConfiguration>(await File.ReadAllTextAsync(settingsPath), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal(selected, persisted);
        var beforeRefusals = await File.ReadAllBytesAsync(settingsPath);
        foreach (var invalid in new[] { selected with { PortName = "unlisted-device" }, selected with { NccHost = "http://localhost/path" } })
        {
            using var refused = await client.PutAsJsonAsync("/api/serial-modem/configuration", invalid);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal(beforeRefusals, await File.ReadAllBytesAsync(settingsPath));
        }
    }

    private sealed class Catalog : ISerialPortCatalog
    {
        public string[] GetPortNames() => ["fixture-serial-device"];
    }
}
