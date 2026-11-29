using HostPlatform.Protocols.Tables;

namespace HostPlatform.Tests.Unit;

public sealed class DiscountCalendarWireTests
{
    private static byte[] NewRecord() => NativeTableLayouts.CreateDraftTemplate(Assert.Single(NativeTableLayouts.DraftTemplates(152)));
    private static TableReviewFinding[] Review(byte[] record) => NativeTableSetReview.Build(new Dictionary<int, byte[]> { [152] = record }).Findings.ToArray();

    [Fact]
    public void Period_review_distinguishes_overlap_touching_endpoints_and_inactive_periods()
    {
        var record = NewRecord();
        record[21] = 8; record[23] = 12; record[29] = 11; record[31] = 18;
        record[85] = 0xA5; record[94] = 0x5A;
        var original = record.ToArray();
        var overlap = Assert.Single(Review(record));
        Assert.Equal(152, overlap.TableNumber); Assert.Contains("periods overlap", overlap.Message);
        Assert.Contains("terminal precedence is not established", overlap.Message);
        Assert.Equal(original, record);
        var layout = NativeTableLayouts.Find(152, record)!;
        var corrected = layout.Apply(record, new Dictionary<string, string> { ["period-0.endHour"] = "11" });
        var expected = original.ToArray(); expected[23] = 11;
        Assert.Equal(expected, corrected); Assert.Contains("documented order", Assert.Single(Review(corrected)).Message);
        Assert.Equal(corrected, layout.Apply(corrected, new Dictionary<string, string> { ["period-0.endHour"] = "11" }));
        corrected[23] = 10;
        Assert.Empty(Review(corrected));
        corrected[23] = 11;
        corrected[21] = 11;
        Assert.Empty(Review(corrected));
    }

    [Fact]
    public void Reversed_windows_are_unqualified_and_invalid_imports_are_retained()
    {
        var record = NewRecord();
        // A reversed Saturday window must not be interpreted as a verified wrap.
        record[37] = 22; record[39] = 2; record[45] = 1; record[47] = 3;
        // Sunday is a different day class. A matching time there is independent.
        record[53] = 1; record[55] = 3;
        var reversed = Assert.Single(Review(record));
        Assert.Contains("Saturday", reversed.Message);
        Assert.Contains("Overnight selection is not qualified", reversed.Message);
        record[45] = 2;
        Assert.Contains("ending before its start", Assert.Single(Review(record)).Message);
        record[47] = 24; record[48] = 1;
        var original = record.ToArray();
        var invalid = Assert.Single(Review(record)); Assert.Contains("out-of-range", invalid.Message);
        var layout = NativeTableLayouts.Find(152, record)!;
        Assert.Equal(original, layout.Apply(record, new Dictionary<string, string>()));
        Assert.Equal(original, record);
    }

    [Fact]
    public void Ordered_enabled_second_period_retains_bytes_and_warns_about_native_selection()
    {
        var record = NewRecord();
        // The actual holiday discriminator used an earlier disabled 00:00 to 01:00
        // interval and an enabled 02:00 to 08:00 second local interval.
        record[15] = 11; record[16] = 29;
        record[71] = 1; record[77] = 2; record[79] = 8; record[81] = 0x10;
        record[94] = 0x57;
        var original = record.ToArray();
        var findings = Review(record);
        var warning = Assert.Single(findings, item => item.Message.Contains("enabled second discount period"));
        Assert.Contains("Holidays", warning.Message);
        Assert.Contains("did not apply", warning.Message);
        Assert.DoesNotContain(findings, item => item.Message.Contains("periods overlap"));
        Assert.Equal(original, NativeTableLayouts.Find(152, record)!.Apply(record, new Dictionary<string, string>()));
        Assert.Equal(original, record);
    }

    [Fact]
    public void Partial_holiday_first_period_is_preserved_and_selection_is_unqualified()
    {
        var record = NewRecord();
        record[15] = 11; record[16] = 29;
        record[69] = 2; record[71] = 8; record[73] = 0x90;
        record[94] = 0x57;
        var original = record.ToArray();
        var findings = Review(record);
        Assert.Contains(findings, item => item.Message.Contains("enabled partial-day first discount period"));
        Assert.DoesNotContain(findings, item => item.Message.Contains("enabled second discount period"));
        var layout = NativeTableLayouts.Find(152, record)!;
        Assert.Equal(original, layout.Apply(record, new Dictionary<string, string>()));
        Assert.Equal(original, record);
        var allDay = layout.Apply(record, new Dictionary<string, string> { ["period-6.startHour"] = "0", ["period-6.endHour"] = "24" });
        Assert.DoesNotContain(Review(allDay), item => item.Message.Contains("partial-day first discount period"));
        Assert.Equal(0x90, allDay[73]);
    }

    [Fact]
    public void Partial_ordinary_Sunday_has_the_same_advisory_and_preserves_every_other_byte()
    {
        var record = NewRecord();
        record[15] = 11; record[16] = 11;
        record[55] = 24; record[57] = 0x10; record[94] = 0x57;
        var original = record.ToArray();
        Assert.DoesNotContain(Review(record), item => item.Message.Contains("partial-day first discount period"));
        var layout = NativeTableLayouts.Find(152, record)!;
        var edited = layout.Apply(record, new Dictionary<string, string> { ["period-4.startHour"] = "2", ["period-4.endHour"] = "8" });
        var expected = original.ToArray(); expected[53] = 2; expected[55] = 8;
        Assert.Equal(expected, edited);
        var warning = Assert.Single(Review(edited), item => item.Message.Contains("partial-day first discount period"));
        Assert.Contains("Sunday", warning.Message);
        Assert.Contains("their all-day controls did", warning.Message);
        Assert.Equal(edited, layout.Apply(edited, new Dictionary<string, string>()));
        Assert.Equal(original, record);
    }
}
