namespace HostPlatform.Protocols.Tables;

public static partial class NativeTableLayouts
{
    private const int HolidaySlots = 10;
    private const int DiscountPeriods = 8;
    private const int DiscountPeriodStart = 21;
    private const int DiscountPeriodSize = 8;

    private static NativeTableSection[] TimeDiscountSections()
    {
        string[] days = ["Weekdays", "Saturday", "Sunday", "Holidays"];
        TableFieldChoice[] discounts = Enumerable.Range(0, DiscountCount).Select(index =>
            new TableFieldChoice(index, $"MT93 discount {index + 1}")).ToArray();
        return
        [
            .. Rows("holiday", HolidaySlots, i => $"Holiday {i + 1}", (i, key) =>
                [Field($"{key}.month", "Month", 1 + i * 2, max: 12),
                 Field($"{key}.day", "Day of month", 2 + i * 2, max: 31, help: "Set month and day to zero to clear the holiday.")]),
            .. Rows("period", DiscountPeriods, i => $"{days[i / 2]}, period {i % 2 + 1}", (i, key) =>
            {
                var offset = DiscountPeriodStart + i * DiscountPeriodSize;
                var fields = new List<NativeTableField>
                {
                    Hour($"{key}.startHour", "Starts at hour", offset), Minute($"{key}.startMinute", "Start minute", offset + 1),
                    Field($"{key}.endHour", "Ends at hour", offset + 2, max: 24, help: "An all-day period ends at 24:00."),
                    Minute($"{key}.endMinute", "End minute", offset + 3)
                };
                for (var zone = 0; zone < DiscountZones.Length; zone++)
                {
                    var (zoneKey, zoneLabel) = DiscountZones[zone];
                    var fieldKey = $"{key}.{zoneKey}";
                    var position = offset + 4 + zone;
                    fields.Add(Field(fieldKey, $"{zoneLabel} discount byte", position));
                    fields.Add(new NativeTableField($"{fieldKey}Index", $"{zoneLabel} discount", position,
                        TableFieldEncoding.Bits, Mask: 0x0F, Choices: discounts));
                    fields.Add(Bits($"{fieldKey}Payment", $"{zoneLabel} payment", position, 0x30,
                        (0, "Disabled"), (1, "Coins"), (2, "Cards"), (3, "Coins and cards")));
                    fields.AddRange(SpareFlags($"{fieldKey}.spare.flags", $"{zoneLabel} discount flags", position, 0xC0));
                }
                return fields.ToArray();
            }),
            Section("reserved", "Reserved configuration", SpareBytes("spare", 85, 10))
        ];
    }

    internal static void ValidateTimeDiscountChanges(ReadOnlySpan<byte> original, ReadOnlySpan<byte> edited)
    {
        for (var index = 0; index < HolidaySlots; index++)
        {
            var offset = 1 + index * 2;
            var month = edited[offset];
            var day = edited[offset + 1];
            if (original.Slice(offset, 2).SequenceEqual(edited.Slice(offset, 2)) || (month == 0 && day == 0))
                continue;
            if (month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(2000, month))
                throw new InvalidOperationException($"Enter a valid month and day for holiday {index + 1}.");
        }

        for (var index = 0; index < DiscountPeriods; index++)
        {
            var offset = DiscountPeriodStart + index * DiscountPeriodSize + 2;
            if (!original.Slice(offset, 2).SequenceEqual(edited.Slice(offset, 2)) && edited[offset] == 24 && edited[offset + 1] != 0)
                throw new InvalidOperationException("A discount period that ends at hour 24 must use minute 0.");
        }
    }

    internal static bool UsesTimeDiscountRates(ReadOnlySpan<byte> record)
    {
        for (var index = 0; index < DiscountPeriods; index++)
        {
            var period = record.Slice(DiscountPeriodStart + index * DiscountPeriodSize, DiscountPeriodSize);
            if (period[..2].SequenceEqual(period[2..4]))
                continue;
            foreach (var zone in period[4..])
                if ((zone & 0x30) != 0 && (zone & 0x0F) < DiscountCount)
                    return true;
        }
        return false;
    }

    internal static IReadOnlyList<string> TimeDiscountScheduleFindings(ReadOnlySpan<byte> record)
    {
        var findings = new List<string>();
        string[] days = ["Weekdays", "Saturday", "Sunday", "Holidays"];
        for (var day = 0; day < days.Length; day++)
        {
            var first = ReadDiscountWindow(record.Slice(DiscountPeriodStart + day * 2 * DiscountPeriodSize, 4));
            var second = ReadDiscountWindow(record.Slice(DiscountPeriodStart + (day * 2 + 1) * DiscountPeriodSize, 4));
            if (first is null || second is null)
            {
                findings.Add($"{days[day]} has an out-of-range discount period time. Review the stored hours and minutes; imported bytes are retained.");
                continue;
            }
            if (first.Value.Start > first.Value.End || second.Value.Start > second.Value.End)
            {
                findings.Add($"{days[day]} has a discount period ending before its start. Overnight selection is not qualified; review the stored times. Imported bytes are retained.");
                continue;
            }
            if (first.Value.Start < first.Value.End && second.Value.Start < second.Value.End && second.Value.Start <= first.Value.End)
            {
                var overlap = first.Value.Start < second.Value.End && second.Value.Start < first.Value.End;
                findings.Add(overlap
                    ? $"{days[day]} discount periods overlap. The documented order requires period 2 to start after period 1 ends; terminal precedence is not established."
                    : $"{days[day]} discount periods are not in the documented order. Period 2 must start after period 1 ends; terminal selection is not established.");
                continue;
            }
            if (second.Value.Start < second.Value.End)
            {
                var secondOffset = DiscountPeriodStart + (day * 2 + 1) * DiscountPeriodSize;
                var secondZones = record.Slice(secondOffset + 4, DiscountZones.Length);
                if (HasEnabledDiscount(secondZones))
                    findings.Add($"{days[day]} has an enabled second discount period. A tested graphical holiday schedule did not apply its second-period discount even with ordered daily intervals. Verify terminal selection before relying on this setting.");
            }
            if (first.Value.Start < first.Value.End && first.Value != (0, 1440))
            {
                var firstOffset = DiscountPeriodStart + day * 2 * DiscountPeriodSize;
                if (HasEnabledDiscount(record.Slice(firstOffset + 4, DiscountZones.Length)))
                    findings.Add($"{days[day]} schedule has an enabled partial-day first discount period. Tested graphical Sunday and holiday schedules did not apply the enabled 02:00 to 08:00 first-period discount; their all-day controls did. Verify terminal selection before relying on this setting.");
            }
        }
        return findings;
    }

    private static (int Start, int End)? ReadDiscountWindow(ReadOnlySpan<byte> time)
    {
        if (time[0] > 23 || time[1] > 59 || time[2] > 24 || time[3] > 59 || (time[2] == 24 && time[3] != 0))
            return null;
        return (time[0] * 60 + time[1], time[2] * 60 + time[3]);
    }

    private static bool HasEnabledDiscount(ReadOnlySpan<byte> zones)
    {
        foreach (var zone in zones)
            if ((zone & 0x30) != 0 && (zone & 0x0F) < DiscountCount)
                return true;
        return false;
    }
}
