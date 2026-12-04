using System.Text.Json;
using HostPlatform.Api.Services;

namespace HostPlatform.Tests.Integration;

public sealed class DlaRecoveryReportTests
{
    private static readonly DateTime Started = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
    private static readonly int[] Blocks = [4, 8];

    [Fact]
    public void Frozen_schema_serializes_packet_and_mt94_semantics_without_request_secrets()
    {
        var sessions = ValidSessions();
        var report = new DlaRecoveryReport("coinline.dla.recovery.v1", "coinline-production",
            new DlaRecoveryJobBinding(Guid.Parse("10000000-0000-0000-0000-000000000001"),
                Guid.Parse("10000000-0000-0000-0000-000000000002"),
                new DlaRecoveryImageBinding(Guid.Parse("10000000-0000-0000-0000-000000000003"), "SRC1", "V1.0", new string('1', 64)),
                new DlaRecoveryTargetBinding(Guid.Parse("10000000-0000-0000-0000-000000000004"), "DST2", "V2.0", new string('2', 64)),
                new DlaRecoveryCompatibilityBinding(Guid.Parse("10000000-0000-0000-0000-000000000005"),
                    Guid.Parse("10000000-0000-0000-0000-000000000003")), Blocks),
            new DlaRecoveryMt94Evidence(new DlaRecoveryMt94Original(
                    Guid.Parse("10000000-0000-0000-0000-000000000006"), Guid.Parse("10000000-0000-0000-0000-000000000007"),
                    Guid.Parse("10000000-0000-0000-0000-000000000008"), 94, new string('3', 64), true),
                1, 0, true), new DlaRecoveryInterruption(2), sessions, "completed");

        var json = JsonSerializer.Serialize(report, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        Assert.Equal("coinline.dla.recovery.v1", root.GetProperty("schema").GetString());
        Assert.Equal(94, root.GetProperty("mt94").GetProperty("original").GetProperty("tableNumber").GetInt32());
        Assert.True(root.GetProperty("mt94").GetProperty("original").GetProperty("mt14Acknowledged").GetBoolean());
        Assert.Equal(2, root.GetProperty("interruption").GetProperty("configuredPacket").GetInt32());
        Assert.Equal(2, root.GetProperty("sessions").GetArrayLength());
        Assert.Equal(2, root.GetProperty("sessions")[0].GetProperty("xmodemPacketsWritten").GetInt32());
        Assert.Equal(1, root.GetProperty("sessions")[0].GetProperty("xmodemPacketsAcknowledged").GetInt32());
        Assert.DoesNotContain("requestSha256", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("authentication", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Valid_two_session_recovery_is_accepted() =>
        IncomingDlaRecoveryReportService.ValidateSessions(ValidSessions(), Blocks, 2);

    [Fact]
    public void A_failed_retained_attempt_remains_reportable()
    {
        var sessions = ValidSessions();
        sessions[1] = sessions[1] with { DeliveredBlocks = [], XmodemPacketsWritten = 2, XmodemPacketsAcknowledged = 1,
            Success = false, CloseDisposition = "peer-closed" };
        IncomingDlaRecoveryReportService.ValidateSessions(sessions, Blocks, 2);
    }

    [Fact]
    public void A_third_attempt_after_a_failed_retained_attempt_remains_reportable()
    {
        var sessions = ValidSessions();
        var failed = sessions[1] with { DeliveredBlocks = [], XmodemPacketsWritten = 2, XmodemPacketsAcknowledged = 1,
            Success = false, CloseDisposition = "peer-closed" };
        var third = sessions[1] with { SessionId = Guid.NewGuid(), Ordinal = 3, AcceptedAtUtc = Started.AddMinutes(3), ClosedAtUtc = Started.AddMinutes(4) };
        IncomingDlaRecoveryReportService.ValidateSessions([sessions[0], failed, third], Blocks, 2);
        Assert.Throws<InvalidOperationException>(() => IncomingDlaRecoveryReportService.ValidateSessions([sessions[0], failed, third], Blocks, 2, 2));
        IncomingDlaRecoveryReportService.ValidateSessions([sessions[0], failed, third], Blocks, 2, 3);
    }

    [Fact]
    public void Additional_attempts_cannot_follow_a_success_or_relax_completion_evidence()
    {
        var sessions = ValidSessions();
        var third = sessions[1] with { SessionId = Guid.NewGuid(), Ordinal = 3, AcceptedAtUtc = Started.AddMinutes(3), ClosedAtUtc = Started.AddMinutes(4) };
        Assert.Throws<InvalidOperationException>(() => IncomingDlaRecoveryReportService.ValidateSessions([.. sessions, third], Blocks, 2, 3));
        Assert.Throws<InvalidOperationException>(() => IncomingDlaRecoveryReportService.ValidateSessions(
            [sessions[0], sessions[1] with { DeliveredBlocks = [4] }], Blocks, 2, 3));
        Assert.Throws<InvalidOperationException>(() => IncomingDlaRecoveryReportService.ValidateSessions(
            [sessions[0], sessions[1] with { Success = false }], Blocks, 2, 3));
    }

    [Fact]
    public void A_later_suffix_must_follow_the_cumulative_witnessed_prefix()
    {
        var sessions = ValidSessions();
        var partial = sessions[1] with { DeliveredBlocks = [4], Success = false, CloseDisposition = "peer-closed" };
        var third = sessions[1] with { SessionId = Guid.NewGuid(), Ordinal = 3, RequestedBlocks = [8], DeliveredBlocks = [8],
            AcceptedAtUtc = Started.AddMinutes(3), ClosedAtUtc = Started.AddMinutes(4) };
        IncomingDlaRecoveryReportService.ValidateSessions([sessions[0], partial, third], Blocks, 2, 3);
        Assert.Throws<InvalidOperationException>(() => IncomingDlaRecoveryReportService.ValidateSessions(
            [sessions[0], partial with { DeliveredBlocks = [] }, third], Blocks, 2, 3));
    }

    [Fact]
    public void The_supported_ten_attempt_boundary_is_reportable_but_an_eleventh_is_not()
    {
        var valid = ValidSessions();
        var failed = valid[1] with { DeliveredBlocks = [], Success = false, CloseDisposition = "peer-closed" };
        var sessions = new List<DlaRecoverySessionEvidence> { valid[0] };
        for (var ordinal = 2; ordinal < 10; ordinal++) sessions.Add(failed with { SessionId = Guid.NewGuid(), Ordinal = ordinal,
            AcceptedAtUtc = Started.AddMinutes(ordinal), ClosedAtUtc = Started.AddMinutes(ordinal).AddSeconds(1) });
        sessions.Add(valid[1] with { SessionId = Guid.NewGuid(), Ordinal = 10,
            AcceptedAtUtc = Started.AddMinutes(10), ClosedAtUtc = Started.AddMinutes(10).AddSeconds(1) });
        IncomingDlaRecoveryReportService.ValidateSessions(sessions, Blocks, 2, 10);
        Assert.Throws<InvalidOperationException>(() => IncomingDlaRecoveryReportService.ValidateSessions(sessions, Blocks, 2, 9));
        Assert.Throws<InvalidOperationException>(() => IncomingDlaRecoveryReportService.ValidateSessions([.. sessions, valid[1] with { Ordinal = 11 }], Blocks, 2, 10));
    }

    [Theory]
    [InlineData("second-reason-one")]
    [InlineData("second-cutoff")]
    [InlineData("mismatched-bitmap")]
    [InlineData("duplicate-session")]
    [InlineData("overwritten-first")]
    public void Invalid_recovery_evidence_is_rejected(string scenario)
    {
        var sessions = ValidSessions().ToList();
        sessions = scenario switch
        {
            "second-reason-one" => [sessions[0], sessions[1] with { RequestReason = 1 }],
            "second-cutoff" => [sessions[0], sessions[1] with { ConfiguredInterruptionPacket = 2 }],
            "mismatched-bitmap" => [sessions[0] with { RequestedBlocks = [4] }, sessions[1]],
            "duplicate-session" => [sessions[0], sessions[1] with { SessionId = sessions[0].SessionId }],
            "overwritten-first" => [sessions[1]],
            _ => throw new InvalidOperationException()
        };
        Assert.Throws<InvalidOperationException>(() =>
            IncomingDlaRecoveryReportService.ValidateSessions(sessions, Blocks, 2));
    }

    [Fact]
    public void Durable_session_parser_rejects_a_request_digest()
    {
        var json = JsonSerializer.Serialize(new
        {
            sessionId = Guid.NewGuid(), ordinal = 1, acceptedAtUtc = Started, closedAtUtc = Started.AddSeconds(1),
            requestReason = 1, requestedBlocks = Blocks, deliveredBlocks = Array.Empty<int>(),
            xmodemPacketsWritten = 2, xmodemPacketsAcknowledged = 1, configuredInterruptionPacket = 2,
            observedInterruptionPacket = 2, interrupted = true, success = false,
            closeDisposition = "injected-after-packet", requestSha256 = new string('a', 64)
        });
        Assert.Throws<InvalidOperationException>(() => IncomingDlaRecoveryReportService.ParseSession(json));
    }

    [Fact]
    public void Recovery_binding_requires_an_explicit_compatibility_identity()
    {
        Assert.Throws<InvalidOperationException>(() => IncomingDlaRecoveryReportService.ValidateRecoveryBinding(false,
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null, new string('1', 64), new string('2', 64), 2));
    }

    [Theory]
    [InlineData(0, 1, 2)]
    [InlineData(1, 2, 0)]
    public void Recovery_cutoff_is_scoped_to_first_reason_one_session(int completedAttempts, int reason, int expected) =>
        Assert.Equal(expected, IncomingCodeDeliveryService.ResolveInterruptionPacket(2, completedAttempts, reason));

    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 1)]
    public void Recovery_cutoff_rejects_wrong_reason_for_attempt(int completedAttempts, int reason) =>
        Assert.Null(IncomingCodeDeliveryService.ResolveInterruptionPacket(2, completedAttempts, reason));

    private static DlaRecoverySessionEvidence[] ValidSessions() =>
    [
        new(Guid.Parse("20000000-0000-0000-0000-000000000001"), 1, Started, Started.AddSeconds(1), 1,
            Blocks, [], 2, 1, 2, 2, true, false, "injected-after-packet"),
        new(Guid.Parse("20000000-0000-0000-0000-000000000002"), 2, Started.AddMinutes(1), Started.AddMinutes(2), 2,
            Blocks, Blocks, 10, 10, null, null, false, true, "transfer-complete")
    ];
}
