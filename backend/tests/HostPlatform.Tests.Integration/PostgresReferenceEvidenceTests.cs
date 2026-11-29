using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using HostPlatform.Domain;
using HostPlatform.Infrastructure.Persistence;
using HostPlatform.Protocols.Tables;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HostPlatform.Tests.Integration;

[Collection("PostgreSQL integration")]
public sealed class PostgresReferenceEvidenceTests
{
    [PostgresIntegrationFact]
    public async Task Registered_records_do_not_promote_or_hide_profile_specific_native_observations()
    {
        var key = Guid.NewGuid().ToString("N");
        var probe = new TcpListener(IPAddress.Loopback, 0); probe.Start();
        var nccPort = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(web => web
            .UseEnvironment("Production").UseSetting("Security:OperatorTokenKey", TestOperatorAuthentication.SigningKey)
            .UseSetting("ConnectionStrings:Default", Environment.GetEnvironmentVariable(PostgresIntegrationFact.ConnectionVariable))
            .UseSetting("Security:Mode", "ApiKey").UseSetting("Security:ApiKeys:0", key)
            .UseSetting("Ncc:BindAddress", "127.0.0.1").UseSetting("Ncc:Port", nccPort.ToString())
            .UseSetting("SipModem:Enabled", "false")
            .UseSetting("Observability:MetricsEnabled", "false").UseSetting("Platform:Seed:EnableDemoData", "false"));
        using var client = TestOperatorAuthentication.CreateAuthenticatedClient(factory);
        client.DefaultRequestHeaders.Add("X-API-Key", key);
        var definition = new TableDefinition { Name = "Fixture graphical choice", TableNumber = 133 };
        var custom = new TableDefinition { Name = "Fixture independent custom record", TableNumber = 249 };
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            Assert.True(db.Database.IsNpgsql());
            db.AddRange(definition, custom);
            await db.SaveChangesAsync();
        }

        var document = await client.GetFromJsonAsync<JsonElement>("/api/tables/reference-records");
        var rows = document.EnumerateArray().ToDictionary(row => row.GetProperty("number").GetInt32());
        var graphical = Profile(133, FirmwareTableProfiles.GraphicalMultiPay180);
        Assert.True(graphical.GetProperty("terminalAcknowledged").GetBoolean());
        Assert.Contains("one-bit marked choice permitted", graphical.GetProperty("behaviorObservation").GetString());
        Assert.Contains(rows[133].GetProperty("registeredDefinitions").EnumerateArray(), row =>
            row.GetProperty("id").GetGuid() == definition.Id);
        Assert.Equal(JsonValueKind.Null, Profile(58, FirmwareTableProfiles.LaterMultiPay180).GetProperty("behaviorObservation").ValueKind);
        Assert.Equal(JsonValueKind.Null, Profile(92, FirmwareTableProfiles.Mtr211MultiPay).GetProperty("behaviorObservation").ValueKind);
        Assert.Contains("did not outpulse", Profile(55, FirmwareTableProfiles.MultiPay200).GetProperty("behaviorObservation").GetString());
        Assert.Equal("registered_unclassified", rows[249].GetProperty("kind").GetString());
        Assert.Equal(JsonValueKind.Null, rows[249].GetProperty("behaviorObservation").ValueKind);
        Assert.Empty(rows[249].GetProperty("firmware").EnumerateArray());

        JsonElement Profile(int number, string id) => Assert.Single(rows[number].GetProperty("firmware").EnumerateArray(),
            row => row.GetProperty("profileId").GetString() == id);
    }
}
