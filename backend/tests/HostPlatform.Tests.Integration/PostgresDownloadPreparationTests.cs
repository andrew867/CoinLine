using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using HostPlatform.Domain;
using HostPlatform.Infrastructure;
using HostPlatform.Infrastructure.Persistence;
using HostPlatform.Infrastructure.Tables;
using HostPlatform.Protocols.Ncc;
using HostPlatform.Protocols.Tables;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HostPlatform.Tests.Integration;

[Collection("PostgreSQL integration")]
public sealed class PostgresDownloadPreparationTests
{
    private const string Preparation = "/api/downloads/preparation";

    [PostgresIntegrationFact]
    public async Task Selected_types_include_each_phones_dependencies_and_only_original_partial_batches_are_acknowledged()
        => await SelectedTypesFlow(routineCallIn: true);

    [PostgresIntegrationFact]
    public async Task Ordinary_craft_delivers_the_original_selected_batch()
        => await SelectedTypesFlow(routineCallIn: false, craftReason: 0x01);

    [PostgresIntegrationFact]
    public async Task Ordinary_craft_with_cashbox_flag_delivers_the_original_selected_batch()
        => await SelectedTypesFlow(routineCallIn: false, craftReason: 0x81);

    [PostgresIntegrationFact]
    public async Task Ordinary_craft_leaves_a_code_only_schedule_for_its_separate_call_in()
    {
        await using var ncc = new NccFactory();
        var key = Guid.NewGuid().ToString("N");
        await using var host = Factory(ncc, key);
        using var client = host.CreateClient();
        var fixture = await Seed(host.Services);
        var phone = fixture.Phones[0];
        var template = Assert.Single(NativeTableLayouts.DraftTemplates(94));
        var code = NativeTableLayouts.CreateDraftTemplate(template);
        Assert.False(CodeDownloadWire.IsEnabled(code));
        Assert.Null(CodeDownloadWire.DeliveryIssue(code, ncc.Clock.GetUtcNow().UtcDateTime));
        var definition = new TableDefinition { TableNumber = 94, Name = "Fixture code parameters" };
        var set = new TableSet { Name = "Separate code-only fixture" };
        set.Versions.Add(new TableVersion { TableDefinition = definition, EmbeddedPayload = code, TableRevision = 1,
            PayloadSha256Hex = TablePayloadHasher.Sha256Hex(code) });
        TableDistributionService.MarkPublished(set, ncc.Clock.GetUtcNow().UtcDateTime);
        var schedule = new ScheduledTableDownload { TerminalId = phone.Id, TableSet = set, AvailableAtUtc = ncc.Clock.GetUtcNow().UtcDateTime };
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>(); db.Add(schedule); await db.SaveChangesAsync();
        }
        var assigned = TableDistributionService.SelectDataDownloadRecords(fixture.First.Versions.ToArray(),
            fixture.First.Versions.Select(row => row.TableDefinition!.TableNumber).ToArray());
        await Transfer(ncc.Port, phone.TerminalIdHex, assigned.Select(TableDistributionService.GetEffectivePayload).ToArray());
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            var untouched = await db.ScheduledTableDownloads.AsNoTracking().SingleAsync(row => row.Id == schedule.Id);
            Assert.Null(untouched.NccSessionId); Assert.Null(untouched.StartedAtUtc); Assert.Null(untouched.CompletedAtUtc);
            Assert.Null(untouched.CancelledAtUtc);
            Assert.False(await db.DownloadBatches.AnyAsync(row => row.ScheduleId == schedule.Id && row.NccSessionId != null));
            var assignedBatch = await db.DownloadBatches.AsNoTracking().SingleAsync(row => row.TerminalId == phone.Id && row.ScheduleId == null);
            await WaitForBatch(host.Services, assignedBatch.Id);
        }
        await Transfer(ncc.Port, phone.TerminalIdHex, [code], routineCallIn: true);
        await WaitForSchedule(host.Services, schedule.Id);
    }

    [PostgresIntegrationFact]
    public async Task A_second_ordinary_session_cannot_take_a_selected_batch_from_its_live_owner()
    {
        await using var ncc = new NccFactory();
        var key = Guid.NewGuid().ToString("N");
        await using var host = Factory(ncc, key);
        using var client = host.CreateClient(); client.DefaultRequestHeaders.Add("X-API-Key", key);
        var fixture = await Seed(host.Services, selectedFixture: true);
        await SignIn(client, fixture.Username, fixture.Password);
        var phone = fixture.Phones[0];
        var preview = await Preview(client, [phone.Id], records: [29]);
        using var prepared = await Confirm(client, [phone.Id], preview, records: [29]); prepared.EnsureSuccessStatusCode();
        var batchId = (await prepared.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("downloads")[0].GetProperty("batchId").GetGuid();
        var claimed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var records = TableDistributionService.SelectDataDownloadRecords(fixture.First.Versions.ToArray(), [29]);
        var owner = Transfer(ncc.Port, phone.TerminalIdHex, records.Select(TableDistributionService.GetEffectivePayload).ToArray(),
            beforeHeaderAck: async () => { claimed.SetResult(); await release.Task.WaitAsync(TimeSpan.FromSeconds(10)); });
        Guid ownerSession;
        try
        {
            await claimed.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await using (var scope = host.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
                var running = await db.DownloadBatches.AsNoTracking().Include(row => row.NccSession).SingleAsync(row => row.Id == batchId);
                Assert.Equal(DownloadBatchStatus.Running, running.Status);
                ownerSession = running.NccSessionId!.Value; Assert.Equal(NccSessionStatus.Active, running.NccSession!.Status);
            }
            await Transfer(ncc.Port, phone.TerminalIdHex, [], endOnly: true);
            await using (var scope = host.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
                var stillOwned = await db.DownloadBatches.AsNoTracking().Include(row => row.Items).SingleAsync(row => row.Id == batchId);
                Assert.Equal(ownerSession, stillOwned.NccSessionId); Assert.Equal(DownloadBatchStatus.Running, stillOwned.Status);
                Assert.All(stillOwned.Items, row => Assert.False(row.Succeeded));
                Assert.Equal(1, await db.DownloadBatches.CountAsync(row => row.TerminalId == phone.Id));
            }
        }
        finally { release.TrySetResult(); await owner; }
        var completed = await WaitForBatch(host.Services, batchId);
        Assert.Equal(ownerSession, completed.NccSessionId);
    }

    [PostgresIntegrationFact]
    public async Task An_unreadable_selected_schedule_is_cancelled_without_false_delivery()
    {
        await using var ncc = new NccFactory();
        var key = Guid.NewGuid().ToString("N");
        await using var host = Factory(ncc, key);
        using var client = host.CreateClient(); client.DefaultRequestHeaders.Add("X-API-Key", key);
        var fixture = await Seed(host.Services, selectedFixture: true);
        await SignIn(client, fixture.Username, fixture.Password);
        var phone = fixture.Phones[0];
        var preview = await Preview(client, [phone.Id], records: [29]);
        using var prepared = await Confirm(client, [phone.Id], preview, records: [29]); prepared.EnsureSuccessStatusCode();
        var scheduleId = (await prepared.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("downloads")[0].GetProperty("scheduleId").GetGuid();
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            var selectedId = fixture.First.Versions.First(row => row.TableDefinition!.TableNumber == 29).Id;
            var selected = await db.TableVersions.SingleAsync(row => row.Id == selectedId);
            selected.EmbeddedPayload = []; await db.SaveChangesAsync();
        }
        await Transfer(ncc.Port, phone.TerminalIdHex, [], endOnly: true);
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            var schedule = await db.ScheduledTableDownloads.AsNoTracking().Include(row => row.LastBatch)!.ThenInclude(row => row!.Items).SingleAsync(row => row.Id == scheduleId);
            Assert.NotNull(schedule.CancelledAtUtc); Assert.False(string.IsNullOrWhiteSpace(schedule.CancellationReason));
            Assert.Null(schedule.CompletedAtUtc); Assert.Null(schedule.NccSessionId);
            Assert.Equal(DownloadBatchStatus.Cancelled, schedule.LastBatch!.Status);
            Assert.All(schedule.LastBatch.Items, row => Assert.False(row.Succeeded));
        }
    }

    [PostgresIntegrationFact]
    public async Task An_acknowledged_callback_offer_continues_into_the_original_selected_batch()
    {
        await using var ncc = new NccFactory();
        var key = Guid.NewGuid().ToString("N");
        await using var host = Factory(ncc, key);
        using var client = host.CreateClient(); client.DefaultRequestHeaders.Add("X-API-Key", key);
        var fixture = await Seed(host.Services, selectedFixture: true);
        await SignIn(client, fixture.Username, fixture.Password);
        var phone = fixture.Phones[0];
        var preview = await Preview(client, [phone.Id], records: [29]);
        using var prepared = await Confirm(client, [phone.Id], preview, records: [29]); prepared.EnsureSuccessStatusCode();
        var batchId = (await prepared.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("downloads")[0].GetProperty("batchId").GetGuid();
        var callback = new TerminalCallbackRequest { TerminalId = phone.Id, RequestedAtUtc = ncc.Clock.GetUtcNow().UtcDateTime,
            DueAtUtc = ncc.Clock.GetUtcNow().AddHours(1).UtcDateTime };
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>(); db.Add(callback); await db.SaveChangesAsync();
        }
        var selected = TableDistributionService.SelectDataDownloadRecords(fixture.First.Versions.ToArray(), [29]);
        await Transfer(ncc.Port, phone.TerminalIdHex, selected.Select(TableDistributionService.GetEffectivePayload).ToArray(), callbackOffer: true);
        var completed = await WaitForBatch(host.Services, batchId);
        await using var finalScope = host.Services.CreateAsyncScope();
        var finalDb = finalScope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
        var actual = await finalDb.TerminalCallbackRequests.AsNoTracking().SingleAsync(row => row.Id == callback.Id);
        Assert.NotNull(actual.AcknowledgedAtUtc); Assert.Equal(completed.NccSessionId, actual.AcknowledgedSessionId);
        Assert.Equal(1, await finalDb.DownloadBatches.CountAsync(row => row.TerminalId == phone.Id));
    }

    [PostgresIntegrationFact]
    public async Task A_selected_schedule_precedes_automatic_changes_then_the_next_refresh_delivers_the_change()
    {
        await using var ncc = new NccFactory();
        var key = Guid.NewGuid().ToString("N");
        await using var host = Factory(ncc, key);
        using var client = host.CreateClient(); client.DefaultRequestHeaders.Add("X-API-Key", key);
        var fixture = await Seed(host.Services, selectedFixture: true);
        await SignIn(client, fixture.Username, fixture.Password);
        var phone = fixture.Phones[0];
        var firmware = new FirmwareVersion { Label = "Synthetic precedence model", TableProfileId = FirmwareTableProfiles.LaterMultiPay180 };
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            var unregistered = await AcknowledgedTableChanges.SelectAsync(db, phone, fixture.First.Id, null, CancellationToken.None);
            Assert.Equal("unregistered_firmware", unregistered.Reason);
            Console.WriteLine("Original generic fixture selection reason: " + unregistered.Reason);
        }
        var source = new TableSet { Name = "Qualified precedence source", CustomerId = fixture.First.CustomerId, TargetFirmwareVersion = firmware };
        foreach (var (number, length) in new[] { (26, 72), (30, 68), (50, 105) })
        {
            var definition = new TableDefinition { TableNumber = number, Name = $"Synthetic precedence MT{number}" };
            var bytes = new byte[length]; bytes[0] = (byte)number; bytes[^1] = 1;
            source.Versions.Add(CarrierSchedulerSpareFixture.Version(definition, bytes, number));
        }
        source.Versions.Single(row => row.TableDefinition!.TableNumber == 30).DependsOnTableDefinitionId =
            source.Versions.Single(row => row.TableDefinition!.TableNumber == 26).TableDefinition!.Id;
        TableDistributionService.MarkPublished(source, ncc.Clock.GetUtcNow().UtcDateTime);
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>(); db.Add(source);
            var trackedPhone = await db.Terminals.SingleAsync(row => row.Id == phone.Id); trackedPhone.FirmwareVersionId = firmware.Id;
            var assignment = await db.TerminalTableAssignments.SingleAsync(row => row.TerminalId == phone.Id);
            assignment.TableSetId = source.Id; assignment.Version++; await db.SaveChangesAsync();
            var qualified = await AcknowledgedTableChanges.SelectAsync(db, trackedPhone, source.Id, null, CancellationToken.None);
            Assert.Equal("no_acknowledged_full_batch", qualified.Reason);
        }
        var original = TableDistributionService.SelectDataDownloadRecords(source.Versions.ToArray(), [26, 30, 50]);
        await Transfer(ncc.Port, phone.TerminalIdHex, original.Select(TableDistributionService.GetEffectivePayload).ToArray(), craftReason: 0x86);
        Guid baselineId;
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            var baseline = await db.DownloadBatches.AsNoTracking().SingleAsync(row => row.TerminalId == phone.Id);
            baselineId = baseline.Id;
            await WaitForBatch(host.Services, baseline.Id);
        }
        var preview = await Preview(client, [phone.Id], records: [30]);
        using var prepared = await Confirm(client, [phone.Id], preview, records: [30]); prepared.EnsureSuccessStatusCode();
        var batchId = (await prepared.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("downloads")[0].GetProperty("batchId").GetGuid();
        var changed = new TableSet { Name = "Changed assigned fixture", CustomerId = source.CustomerId, TargetFirmwareVersionId = firmware.Id };
        foreach (var version in source.Versions)
        {
            var bytes = TableDistributionService.GetEffectivePayload(version).ToArray();
            if (version.TableDefinition!.TableNumber == 50) bytes[^1] = 2;
            changed.Versions.Add(new TableVersion { TableDefinitionId = version.TableDefinitionId, TableDefinition = version.TableDefinition,
                DependsOnTableDefinitionId = version.DependsOnTableDefinitionId, EmbeddedPayload = bytes, TableRevision = 1,
                SortOrder = version.SortOrder, ValidationPassed = version.ValidationPassed, PayloadSha256Hex = TablePayloadHasher.Sha256Hex(bytes) });
        }
        TableDistributionService.MarkPublished(changed, ncc.Clock.GetUtcNow().UtcDateTime);
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            // Reuse existing definitions rather than inserting the detached fixture graph again.
            foreach (var version in changed.Versions) version.TableDefinition = null;
            db.Add(changed);
            var assignment = await db.TerminalTableAssignments.SingleAsync(row => row.TerminalId == phone.Id);
            assignment.TableSetId = changed.Id; assignment.Version++; await db.SaveChangesAsync();
        }
        var selected = TableDistributionService.SelectDataDownloadRecords(source.Versions.ToArray(), [30]);
        await Transfer(ncc.Port, phone.TerminalIdHex, selected.Select(TableDistributionService.GetEffectivePayload).ToArray());
        var completed = await WaitForBatch(host.Services, batchId);
        Assert.Equal(selected.Select(row => row.Id), completed.Items.OrderBy(row => row.StepIndex).Select(row => row.TableVersionId));
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            var currentPhone = await db.Terminals.AsNoTracking().SingleAsync(row => row.Id == phone.Id);
            var nextSelection = await AcknowledgedTableChanges.SelectAsync(db, currentPhone, changed.Id, null, CancellationToken.None);
            Assert.Equal("changed_records", nextSelection.Reason);
            Assert.Equal(baselineId, nextSelection.BaselineId);
            Assert.Equal(new[] { 50 }, nextSelection.SelectedNumbers);
            Console.WriteLine(JsonSerializer.Serialize(new { stage = "after-selected-before-next-refresh", nextSelection.Reason,
                nextSelection.BaselineId, nextSelection.SelectedNumbers, originalSelectedSessionClosed = completed.NccSession!.EndedAtUtc != null }));
        }
        var coin = changed.Versions.Single(row => row.TableDefinitionId == source.Versions.Single(v => v.TableDefinition!.TableNumber == 50).TableDefinitionId);
        await Transfer(ncc.Port, phone.TerminalIdHex, [coin.EmbeddedPayload]);
        await using var finalScope = host.Services.CreateAsyncScope();
        var finalDb = finalScope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
        var automatic = await finalDb.DownloadBatches.AsNoTracking().Include(row => row.Items)
            .SingleAsync(row => row.TerminalId == phone.Id && row.TableSetId == changed.Id);
        automatic = await WaitForBatch(host.Services, automatic.Id);
        Assert.Equal(coin.Id, Assert.Single(automatic.Items).TableVersionId);
        Assert.Equal(DownloadScope.Partial, automatic.Scope);
        Assert.False(await finalDb.AuditEvents.AnyAsync(row => row.TerminalSessionId == completed.NccSessionId.ToString() && row.Action == "automatic_download_selection"));
        var audit = await finalDb.AuditEvents.SingleAsync(row => row.TerminalSessionId == automatic.NccSessionId.ToString() && row.Action == "automatic_download_selection");
        using var detail = JsonDocument.Parse(audit.DetailJson);
        Assert.Equal("changed_records", detail.RootElement.GetProperty("Reason").GetString());
        Assert.Equal(baselineId, detail.RootElement.GetProperty("BaselineId").GetGuid());
    }

    [PostgresIntegrationFact]
    public async Task Install_memory_loss_and_unknown_reasons_do_not_claim_a_selected_schedule()
    {
        foreach (var reason in new byte[] { 0x82, 0x84, 0x86, 0x00, 0x80, 0x41 })
        {
            await using var ncc = new NccFactory();
            var key = Guid.NewGuid().ToString("N");
            await using var host = Factory(ncc, key);
            using var client = host.CreateClient();
            client.DefaultRequestHeaders.Add("X-API-Key", key);
            var fixture = await Seed(host.Services, selectedFixture: true);
            await SignIn(client, fixture.Username, fixture.Password);
            var phone = fixture.Phones[0];
            var preview = await Preview(client, [phone.Id], records: [29]);
            using var prepared = await Confirm(client, [phone.Id], preview, records: [29]);
            prepared.EnsureSuccessStatusCode();
            var originalId = (await prepared.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("downloads")[0].GetProperty("batchId").GetGuid();
            var all = TableDistributionService.SelectDataDownloadRecords(fixture.First.Versions.ToArray(),
                fixture.First.Versions.Select(row => row.TableDefinition!.TableNumber).ToArray());
            // A pure cashbox-status request ends its own dialogue without a
            // table header; it must leave the selected schedule untouched.
            var cashboxOnly = reason == 0x80;
            await Transfer(ncc.Port, phone.TerminalIdHex, cashboxOnly ? [] : all.Select(TableDistributionService.GetEffectivePayload).ToArray(),
                craftReason: reason, cashboxOnly: cashboxOnly);
            for (var attempt = 0; attempt < 60; attempt++)
            {
                await using var scope = host.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
                var rows = await db.DownloadBatches.AsNoTracking().Include(row => row.Items).Where(row => row.TerminalId == phone.Id).ToArrayAsync();
                if (cashboxOnly)
                {
                    var untouched = Assert.Single(rows);
                    Assert.Equal(originalId, untouched.Id);
                    Assert.Null(untouched.NccSessionId);
                    Assert.Equal(DownloadBatchStatus.Pending, untouched.Status);
                    Assert.All(untouched.Items, row => Assert.False(row.Succeeded));
                    Assert.Null((await db.ScheduledTableDownloads.SingleAsync(row => row.Id == untouched.ScheduleId)).CompletedAtUtc);
                    break;
                }
                var completed = rows.SingleOrDefault(row => row.Id != originalId && row.Status == DownloadBatchStatus.Completed);
                if (completed != null)
                {
                    Assert.Equal(DownloadScope.Full, completed.Scope);
                    Assert.Equal(all.Select(row => row.Id), completed.Items.OrderBy(row => row.StepIndex).Select(row => row.TableVersionId));
                    Assert.All(completed.Items, row => Assert.True(row.Succeeded));
                    var original = Assert.Single(rows, row => row.Id == originalId);
                    Assert.NotEqual(DownloadBatchStatus.Completed, original.Status);
                    Assert.Null(original.NccSessionId);
                    Assert.All(original.Items, row => Assert.False(row.Succeeded));
                    Assert.Equal(2, rows.Length);
                    break;
                }
                if (attempt == 59) Assert.Fail($"Non-ordinary reason 0x{reason:X2} did not complete its separate full transfer.");
                await Task.Delay(100);
            }
        }
    }

    private static async Task SelectedTypesFlow(bool routineCallIn, byte craftReason = 0x01)
    {
        await using var ncc = new NccFactory();
        var key = Guid.NewGuid().ToString("N");
        await using var host = Factory(ncc, key);
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("X-API-Key", key);
        var fixture = await Seed(host.Services, selectedFixture: true);
        await SignIn(client, fixture.Username, fixture.Password);
        var selected = fixture.Phones.Take(2).Select(phone => phone.Id).ToArray();
        var options = await client.GetFromJsonAsync<JsonElement>($"{Preparation}/options");
        var types = options.GetProperty("recordOptions").EnumerateArray().Select(row => row.GetProperty("tableNumber").GetInt32()).ToArray();
        Assert.Contains(29, types); Assert.Contains(50, types); Assert.DoesNotContain(94, types); Assert.DoesNotContain(14, types);
        foreach (int[] invalid in new int[][] { [], [29, 29], [0], [256], [94], [14] })
        {
            using var refusal = await client.PostAsJsonAsync($"{Preparation}/preview", new { terminalIds = selected, recordNumbers = invalid });
            Assert.Equal(HttpStatusCode.BadRequest, refusal.StatusCode);
        }
        var blocked = await Preview(client, selected, records: [32]);
        Assert.Equal(1, blocked.GetProperty("eligibleCount").GetInt32());
        Assert.Contains("exactly one MT32", blocked.GetProperty("phones")[1].GetProperty("reason").GetString());
        using (var refusal = await Confirm(client, selected, blocked, records: [32])) Assert.Equal(HttpStatusCode.BadRequest, refusal.StatusCode);
        var preview = await Preview(client, selected, records: [29]);
        Assert.Equal(2, preview.GetProperty("eligibleCount").GetInt32());
        Assert.Equal(29, Assert.Single(preview.GetProperty("recordNumbers").EnumerateArray()).GetInt32());
        var reviewed = preview.GetProperty("phones").EnumerateArray().ToArray();
        Assert.Equal(new[] { 50, 29 }, Numbers(reviewed[0]));
        Assert.Equal(new[] { 29 }, Numbers(reviewed[1]));
        using (var changed = await Confirm(client, selected, preview, records: [29, 50])) Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        using (var changed = await Confirm(client, selected, preview)) Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        var sameRecordsFull = await Preview(client, [selected[1]]);
        using (var changed = await Confirm(client, [selected[1]], sameRecordsFull, records: [29, 50]))
            Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            Assert.False(await db.ScheduledTableDownloads.AnyAsync(row => selected.Contains(row.TerminalId)));
            Assert.False(await db.DownloadBatches.AnyAsync(row => selected.Contains(row.TerminalId)));
        }
        using var prepared = await Confirm(client, selected, preview, records: [29]);
        Assert.Equal(HttpStatusCode.OK, prepared.StatusCode);
        var downloads = (await prepared.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("downloads").EnumerateArray().ToArray();
        for (var index = 0; index < selected.Length; index++)
        {
            var batchId = downloads[index].GetProperty("batchId").GetGuid();
            var set = index == 0 ? fixture.First : fixture.Second;
            var expected = TableDistributionService.SelectDataDownloadRecords(set.Versions.ToArray(), [29]);
            await Transfer(ncc.Port, fixture.Phones[index].TerminalIdHex, expected.Select(TableDistributionService.GetEffectivePayload).ToArray(), routineCallIn, craftReason);
            for (var attempt = 0; attempt < 60; attempt++)
            {
                await using var scope = host.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
                var batch = await db.DownloadBatches.AsNoTracking().Include(row => row.Items).SingleAsync(row => row.Id == batchId);
                if (batch.Status == DownloadBatchStatus.Completed)
                {
                    Assert.Equal(DownloadScope.Partial, batch.Scope);
                    Assert.Equal(expected.Select(row => row.Id), batch.Items.OrderBy(row => row.StepIndex).Select(row => row.TableVersionId));
                    Assert.All(batch.Items, item => Assert.True(item.Succeeded));
                    var schedule = await db.ScheduledTableDownloads.SingleAsync(row => row.Id == batch.ScheduleId);
                    Assert.Equal(new[] { 29 }, schedule.RecordNumbers);
                    Assert.Equal(set.Id, schedule.TableSetId);
                    Assert.NotNull(schedule.CompletedAtUtc);
                    Assert.Equal(1, await db.DownloadBatches.CountAsync(row => row.TerminalId == selected[index]));
                    break;
                }
                if (attempt == 59) Assert.Fail("The original selected batch did not complete.");
                await Task.Delay(100);
            }
        }
        var third = fixture.Phones[2].Id;
        var ready = ncc.Clock.GetUtcNow().AddHours(1);
        var future = await Preview(client, [third], ready, [29]);
        using var scheduled = await Confirm(client, [third], future, ready, [29]);
        Assert.Equal(HttpStatusCode.OK, scheduled.StatusCode);
        var futureId = Assert.Single((await scheduled.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("downloads").EnumerateArray()).GetProperty("scheduleId").GetGuid();
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            Assert.False(await db.DownloadBatches.AnyAsync(row => row.TerminalId == third));
            var assignment = await db.TerminalTableAssignments.SingleAsync(row => row.TerminalId == third);
            assignment.TableSetId = fixture.Second.Id; assignment.Version++;
            await db.SaveChangesAsync();
        }
        ncc.Clock.Advance(TimeSpan.FromHours(2));
        for (var attempt = 0; attempt < 60; attempt++)
        {
            await using var scope = host.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            var schedule = await db.ScheduledTableDownloads.AsNoTracking().Include(row => row.LastBatch).ThenInclude(row => row!.Items).SingleAsync(row => row.Id == futureId);
            if (schedule.LastBatch is { } batch)
            {
                Assert.Equal(fixture.First.Id, schedule.TableSetId);
                Assert.Equal(new[] { 29 }, schedule.RecordNumbers);
                Assert.Equal(DownloadScope.Partial, batch.Scope);
                Assert.Equal(TableDistributionService.SelectDataDownloadRecords(fixture.First.Versions.ToArray(), [29]).Select(row => row.Id),
                    batch.Items.OrderBy(row => row.StepIndex).Select(row => row.TableVersionId));
                Assert.Equal(DownloadBatchStatus.Pending, batch.Status);
                Assert.Null(batch.NccSessionId);
                break;
            }
            if (attempt == 59) Assert.Fail("Future selected preparation did not pack the original records.");
            await Task.Delay(200);
        }
        static int[] Numbers(JsonElement row) => row.GetProperty("records").EnumerateArray().Select(record => record.GetProperty("tableNumber").GetInt32()).ToArray();
    }

    [PostgresIntegrationFact]
    public async Task Different_assigned_sets_are_prepared_together_and_original_batches_receive_exact_phone_records()
    {
        await using var ncc = new NccFactory();
        var key = Guid.NewGuid().ToString("N");
        await using var host = Factory(ncc, key);
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("X-API-Key", key);
        var fixture = await Seed(host.Services);
        await SignIn(client, fixture.Username, fixture.Password);
        var options = await client.GetFromJsonAsync<JsonElement>($"{Preparation}/options?query={fixture.Phones[0].TerminalIdHex}");
        Assert.Equal(fixture.Phones[0].Id, Assert.Single(options.GetProperty("phones").EnumerateArray()).GetProperty("id").GetGuid());
        using (var denied = await client.GetAsync("/api/terminals")) Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using (var denied = await client.GetAsync("/api/tables/sets")) Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        var selected = fixture.Phones.Take(2).Select(phone => phone.Id).ToArray();
        var preview = await Preview(client, selected);
        Assert.Equal(2, preview.GetProperty("eligibleCount").GetInt32());
        var rows = preview.GetProperty("phones").EnumerateArray().ToArray();
        Assert.Equal(fixture.First.Id, rows[0].GetProperty("tableSetId").GetGuid());
        Assert.Equal(fixture.Second.Id, rows[1].GetProperty("tableSetId").GetGuid());
        Assert.Equal(new[] { 29, 50 }, rows[0].GetProperty("records").EnumerateArray().Select(record => record.GetProperty("tableNumber").GetInt32()));
        Assert.Equal(29, Assert.Single(rows[1].GetProperty("records").EnumerateArray()).GetProperty("tableNumber").GetInt32());
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            Assert.False(await db.ScheduledTableDownloads.AnyAsync(row => selected.Contains(row.TerminalId)));
            Assert.False(await db.DownloadBatches.AnyAsync(row => selected.Contains(row.TerminalId)));
        }
        var competing = await Task.WhenAll(Confirm(client, selected, preview), Confirm(client, selected, preview));
        using var prepared = Assert.Single(competing, response => response.StatusCode == HttpStatusCode.OK);
        using var concurrent = Assert.Single(competing, response => response.StatusCode == HttpStatusCode.Conflict);
        var downloads = (await prepared.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("downloads").EnumerateArray().ToArray();
        Assert.Equal(2, downloads.Length);
        var batches = downloads.ToDictionary(row => row.GetProperty("terminalId").GetGuid(), row => row.GetProperty("batchId").GetGuid());
        using (var duplicate = await Confirm(client, selected, preview)) Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        var busy = await Preview(client, selected);
        Assert.Equal(0, busy.GetProperty("eligibleCount").GetInt32());
        Assert.All(busy.GetProperty("phones").EnumerateArray(), row => Assert.Contains("pending or active download", row.GetProperty("reason").GetString()));
        for (var index = 0; index < selected.Length; index++)
        {
            var phone = fixture.Phones[index];
            var set = index == 0 ? fixture.First : fixture.Second;
            var expected = set.Versions.OrderBy(record => record.SortOrder).ToArray();
            await Transfer(ncc.Port, phone.TerminalIdHex, expected.Select(TableDistributionService.GetEffectivePayload).ToArray());
            var batchId = batches[phone.Id];
            for (var attempt = 0; attempt < 60; attempt++)
            {
                await using var scope = host.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
                var batch = await db.DownloadBatches.AsNoTracking().Include(row => row.Items).SingleAsync(row => row.Id == batchId);
                if (batch.Status == DownloadBatchStatus.Completed)
                {
                    Assert.Equal(set.Id, batch.TableSetId);
                    Assert.Equal(expected.Select(row => row.Id), batch.Items.OrderBy(row => row.StepIndex).Select(row => row.TableVersionId));
                    Assert.All(batch.Items, item => { Assert.True(item.Succeeded); Assert.Equal("ack", item.LastAckStatus); });
                    break;
                }
                if (attempt == 59) Assert.Fail("The original prepared batch did not complete.");
                await Task.Delay(100);
            }
        }
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            var ids = fixture.Phones.Select(phone => phone.Id).ToArray();
            Assert.Equal(2, await db.DownloadBatches.CountAsync(row => ids.Contains(row.TerminalId)));
            Assert.Equal(2, await db.ScheduledTableDownloads.CountAsync(row => ids.Contains(row.TerminalId) && row.CompletedAtUtc != null));
            Assert.Equal(2, await db.AuditEvents.CountAsync(row => row.TerminalId != null && ids.Contains(row.TerminalId.Value) && row.Action == "prepare_assigned"));
            var assignments = await db.TerminalTableAssignments.Where(row => ids.Contains(row.TerminalId)).ToDictionaryAsync(row => row.TerminalId);
            Assert.Equal(fixture.First.Id, assignments[ids[0]].TableSetId);
            Assert.Equal(fixture.Second.Id, assignments[ids[1]].TableSetId);
            Assert.Equal(fixture.First.Id, assignments[ids[2]].TableSetId);
        }
    }

    [PostgresIntegrationFact]
    public async Task Blocks_incomplete_or_stale_reviews_then_prepares_a_frozen_future_schedule_without_reassignment()
    {
        await using var ncc = new NccFactory();
        var key = Guid.NewGuid().ToString("N");
        await using var host = Factory(ncc, key);
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("X-API-Key", key);
        var fixture = await Seed(host.Services);
        await SignIn(client, fixture.ReadOnlyUsername, fixture.Password);
        using (var denied = await client.GetAsync($"{Preparation}/options")) Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using (var denied = await client.PostAsJsonAsync($"{Preparation}/preview", new { terminalIds = new[] { fixture.Phones[0].Id } }))
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        await SignIn(client, fixture.Username, fixture.Password);
        var ids = fixture.Phones.Select(phone => phone.Id).ToArray();
        using (var invalid = await client.PostAsJsonAsync($"{Preparation}/preview", new { terminalIds = new[] { ids[0], ids[0] } }))
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using (var invalid = await client.PostAsJsonAsync($"{Preparation}/preview", new { terminalIds = Enumerable.Range(0, 41).Select(_ => Guid.NewGuid()).ToArray() }))
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var missing = Guid.NewGuid();
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            var phone = await db.Terminals.SingleAsync(row => row.Id == ids[2]);
            phone.DeactivatedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }
        var blocked = await Preview(client, [ids[0], ids[2], missing]);
        Assert.Equal(1, blocked.GetProperty("eligibleCount").GetInt32());
        var blockedRows = blocked.GetProperty("phones").EnumerateArray().ToArray();
        Assert.Contains("deactivated", blockedRows[1].GetProperty("reason").GetString());
        Assert.Contains("no longer exists", blockedRows[2].GetProperty("reason").GetString());
        using (var refusal = await Confirm(client, [ids[0], ids[2], missing], blocked)) Assert.Equal(HttpStatusCode.BadRequest, refusal.StatusCode);
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            var phone = await db.Terminals.SingleAsync(row => row.Id == ids[2]);
            phone.DeactivatedAtUtc = null;
            db.TerminalTableAssignments.Remove(await db.TerminalTableAssignments.SingleAsync(row => row.TerminalId == ids[2]));
            await db.SaveChangesAsync();
            Assert.False(await db.ScheduledTableDownloads.AnyAsync(row => ids.Contains(row.TerminalId)));
        }
        var unassigned = await Preview(client, [ids[2]]);
        Assert.Equal("Phone has no assigned configuration.", Assert.Single(unassigned.GetProperty("phones").EnumerateArray()).GetProperty("reason").GetString());
        var selected = ids.Take(2).ToArray();
        var prior = await Preview(client, selected);
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            var assignment = await db.TerminalTableAssignments.SingleAsync(row => row.TerminalId == ids[0]);
            assignment.TableSetId = fixture.Second.Id; assignment.Version++;
            await db.SaveChangesAsync();
        }
        using (var stale = await Confirm(client, selected, prior)) Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var ready = ncc.Clock.GetUtcNow().AddHours(1);
        var future = await Preview(client, selected, ready);
        using (var differentTime = await Confirm(client, selected, future, ready.AddHours(1))) Assert.Equal(HttpStatusCode.Conflict, differentTime.StatusCode);
        using var scheduled = await Confirm(client, selected, future, ready);
        Assert.Equal(HttpStatusCode.OK, scheduled.StatusCode);
        var downloads = (await scheduled.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("downloads").EnumerateArray().ToArray();
        Assert.All(downloads, row => Assert.Equal(JsonValueKind.Null, row.GetProperty("batchId").ValueKind));
        var scheduleIds = downloads.Select(row => row.GetProperty("scheduleId").GetGuid()).ToArray();
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            Assert.Equal(2, await db.ScheduledTableDownloads.CountAsync(row => selected.Contains(row.TerminalId)));
            Assert.False(await db.DownloadBatches.AnyAsync(row => selected.Contains(row.TerminalId)));
            var assignment = await db.TerminalTableAssignments.SingleAsync(row => row.TerminalId == ids[0]);
            assignment.TableSetId = fixture.First.Id; assignment.Version++;
            await db.SaveChangesAsync();
        }
        ncc.Clock.Advance(TimeSpan.FromHours(2));
        for (var attempt = 0; attempt < 60; attempt++)
        {
            await using var scope = host.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            var schedules = await db.ScheduledTableDownloads.AsNoTracking().Include(row => row.LastBatch).ThenInclude(row => row!.Items)
                .Where(row => scheduleIds.Contains(row.Id)).ToArrayAsync();
            if (schedules.Length == 2 && schedules.All(row => row.LastBatch != null))
            {
                Assert.All(schedules, row =>
                {
                    Assert.Equal(fixture.Second.Id, row.TableSetId);
                    Assert.Equal(fixture.Second.Versions.Single().Id, Assert.Single(row.LastBatch!.Items).TableVersionId);
                    Assert.Equal(DownloadBatchStatus.Pending, row.LastBatch.Status);
                    Assert.NotNull(row.PreparedAtUtc);
                    Assert.Null(row.NccSessionId);
                });
                Assert.Equal(fixture.First.Id, (await db.TerminalTableAssignments.SingleAsync(row => row.TerminalId == ids[0])).TableSetId);
                return;
            }
            await Task.Delay(200);
        }
        Assert.Fail("The scheduled worker did not prepare the frozen configurations.");
    }

    private static WebApplicationFactory<Program> Factory(NccFactory ncc, string key) => ncc.WithWebHostBuilder(web => web
        .UseEnvironment("Production").UseSetting("ConnectionStrings:Default", Environment.GetEnvironmentVariable(PostgresIntegrationFact.ConnectionVariable))
        .UseSetting("Security:Mode", "ApiKey").UseSetting("Security:ApiKeys:0", key)
        .UseSetting("Security:OperatorTokenKey", Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)))
        .UseSetting("Ncc:LoopbackOnly", "true").UseSetting("Observability:MetricsEnabled", "false").UseSetting("Platform:Seed:EnableDemoData", "false"));

    private sealed record Fixture(Terminal[] Phones, TableSet First, TableSet Second, string Username, string ReadOnlyUsername, string Password);
    private static async Task<Fixture> Seed(IServiceProvider services, bool selectedFixture = false)
    {
        var label = Guid.NewGuid().ToString("N")[..8];
        var customer = new Customer { Name = "Preparation fixture", Code = label };
        var site = new Site { Customer = customer, Name = "Fixture site", Code = label };
        var phones = Enumerable.Range(0, 3).Select(index => new Terminal { Site = site, DisplayName = $"Fixture phone {index}",
            TerminalIdHex = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant() }).ToArray();
        var advertisement = new TableDefinition { TableNumber = 29, Name = "Fixture advertisement" };
        var coin = new TableDefinition { TableNumber = 50, Name = "Fixture coin settings" };
        var first = new TableSet { Name = "First assigned configuration", Customer = customer };
        var second = new TableSet { Name = "Second assigned configuration", Customer = customer };
        var slots = Enumerable.Repeat(new AdvertisingSlot("", 0, 0, false, true), AdvertisingTableWire.SlotCount).ToArray();
        slots[0] = new AdvertisingSlot("FIRST FIXTURE", 100, 0, false, false);
        var adOne = AdvertisingTableWire.Encode(slots);
        slots[0] = new AdvertisingSlot("SECOND FIXTURE", 100, 0, false, false);
        var adTwo = AdvertisingTableWire.Encode(slots);
        var coinRecord = NativeTableLayouts.CreateDraftTemplate(NativeTableLayouts.DraftTemplates(50).First());
        first.Versions.Add(Record(advertisement, adOne, 1));
        first.Versions.Add(Record(coin, coinRecord, 2));
        second.Versions.Add(Record(advertisement, adTwo, 1));
        if (selectedFixture)
        {
            // The same chosen type has a dependency in only one saved set. The other
            // records must not leak into either phone's partial batch.
            first.Versions.First(row => row.TableDefinition == advertisement).DependsOnTableDefinitionId = coin.Id;
            var statistics = new TableDefinition { TableNumber = 32, Name = "Fixture statistics settings" };
            first.Versions.Add(Record(statistics, NativeTableLayouts.CreateDraftTemplate(NativeTableLayouts.DraftTemplates(32).First()), 3));
            second.Versions.Add(Record(coin, coinRecord, 2));
        }
        TableDistributionService.MarkPublished(first, DateTime.UtcNow);
        TableDistributionService.MarkPublished(second, DateTime.UtcNow);
        var password = Guid.NewGuid().ToString("N");
        var username = "fixture-prepare-" + label;
        var readOnly = "fixture-reader-" + label;
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
        Assert.True(db.Database.IsNpgsql());
        db.AddRange(phones);
        db.AddRange(first, second);
        db.AddRange(phones.Select((phone, index) => new TerminalTableAssignment { Terminal = phone, TableSet = index == 1 ? second : first }));
        db.OperatorAccounts.AddRange(Account(username, 4), Account(readOnly, 1));
        await db.SaveChangesAsync();
        return new(phones, first, second, username, readOnly, password);

        OperatorAccount Account(string name, int operations) => new()
        {
            Username = name, DisplayName = "Fixture operator", Role = OperatorRole.Operator,
            PasswordHash = OperatorPassword.Hash(password), PermissionProfileJson = JsonSerializer.Serialize(new Dictionary<string, int> { ["downloads"] = operations })
        };
        static TableVersion Record(TableDefinition definition, byte[] raw, int order) => new()
        {
            TableDefinition = definition, EmbeddedPayload = raw, TableRevision = 1, SortOrder = order,
            PayloadSha256Hex = TablePayloadHasher.Sha256Hex(raw)
        };
    }

    private static async Task SignIn(HttpClient client, string username, string password)
    {
        client.DefaultRequestHeaders.Authorization = null;
        using var login = await client.PostAsJsonAsync("/api/auth/login", new { username, password });
        login.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString());
    }

    private static async Task<JsonElement> Preview(HttpClient client, Guid[] ids, DateTimeOffset? ready = null, int[]? records = null)
    {
        using var response = await client.PostAsJsonAsync($"{Preparation}/preview", new { terminalIds = ids, availableAtUtc = ready, recordNumbers = records });
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static Task<HttpResponseMessage> Confirm(HttpClient client, Guid[] ids, JsonElement preview, DateTimeOffset? ready = null, int[]? records = null) =>
        client.PostAsJsonAsync(Preparation, new { terminalIds = ids, availableAtUtc = ready, recordNumbers = records, previewToken = preview.GetProperty("previewToken").GetString() });

    private static async Task Transfer(int port, string wireId, IReadOnlyList<byte[]> expected, bool routineCallIn = false, byte craftReason = 0x01,
        bool cashboxOnly = false, bool endOnly = false, bool callbackOffer = false, Func<Task>? beforeHeaderAck = null)
    {
        using var tcp = new TcpClient();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await tcp.ConnectAsync(IPAddress.Loopback, port, deadline.Token);
        var wire = Convert.FromHexString(wireId);
        var stream = tcp.GetStream();
        await stream.WriteAsync(Packet(0, routineCallIn ? [8] : [44, craftReason]), deadline.Token);
        AssertAck(await Read());
        var header = await Read();
        if (callbackOffer)
        {
            Assert.Equal(19, header.Data[0]);
            await stream.WriteAsync(Packet((byte)(NccControl.Ack | header.Control)), deadline.Token);
            header = await Read();
        }
        if (cashboxOnly || endOnly)
        {
            Assert.Empty(expected);
            Assert.Equal(new byte[] { 13 }, header.Data);
            await stream.WriteAsync(Packet((byte)(NccControl.Ack | NccControl.Clr | header.Control)), deadline.Token);
            return;
        }
        Assert.Equal(new byte[] { 18 }, header.Data);
        if (beforeHeaderAck != null) await beforeHeaderAck();
        await stream.WriteAsync(Packet((byte)(NccControl.Ack | header.Control)), deadline.Token);
        byte id = 1;
        foreach (var record in expected)
        {
            var received = new List<byte>();
            while (received.Count < record.Length)
            {
                var fragment = await Read(); received.AddRange(fragment.Data);
                await stream.WriteAsync(Packet((byte)(NccControl.Ack | fragment.Control)), deadline.Token);
            }
            Assert.Equal(record, received);
            await stream.WriteAsync(Packet(id, [14, record[0]]), deadline.Token);
            AssertAck(await Read());
            id = NccControl.PacketId((byte)(id + 1));
        }
        var end = await Read();
        Assert.Equal(new byte[] { 13 }, end.Data);
        await stream.WriteAsync(Packet((byte)(NccControl.Ack | NccControl.Clr | end.Control)), deadline.Token);

        byte[] Packet(byte control, byte[]? data = null) => NccFrameCodec.Encode(new NccWirePacket { Control = control, TerminalId = wire, Data = data ?? [] });
        static void AssertAck(NccWirePacket packet) { Assert.True(NccControl.IsControlPacket(packet.Control)); Assert.NotEqual(0, packet.Control & NccControl.Ack); }
        async Task<NccWirePacket> Read()
        {
            var head = new byte[3]; await stream.ReadExactlyAsync(head, deadline.Token);
            var raw = new byte[NccFrameLayout.GetExpectedWireLength(head[2])]; head.CopyTo(raw, 0);
            await stream.ReadExactlyAsync(raw.AsMemory(3), deadline.Token);
            var decoded = NccFrameCodec.TryDecode(raw, NccParseMode.Strict);
            Assert.True(decoded.Success);
            return decoded.Packet!;
        }
    }

    private static async Task<DownloadBatch> WaitForBatch(IServiceProvider services, Guid id)
    {
        for (var attempt = 0; attempt < 60; attempt++)
        {
            await using var scope = services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            var batch = await db.DownloadBatches.AsNoTracking().Include(row => row.Items).Include(row => row.NccSession).SingleAsync(row => row.Id == id);
            if (batch.Status == DownloadBatchStatus.Completed && batch.Items.All(row => row.Succeeded) && batch.NccSession?.EndedAtUtc != null) return batch;
            await Task.Delay(100);
        }
        throw new TimeoutException("The original batch did not retain its completed application acknowledgements.");
    }

    private static async Task WaitForSchedule(IServiceProvider services, Guid id)
    {
        for (var attempt = 0; attempt < 60; attempt++)
        {
            await using var scope = services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<HostPlatformDbContext>();
            var schedule = await db.ScheduledTableDownloads.AsNoTracking().SingleAsync(row => row.Id == id);
            if (schedule.CompletedAtUtc != null) return;
            await Task.Delay(100);
        }
        throw new TimeoutException("The separate code-only schedule was not completed on routine call-in.");
    }
}
