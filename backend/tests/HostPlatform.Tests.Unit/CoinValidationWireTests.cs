using System.Buffers.Binary;
using HostPlatform.Protocols.Tables;

namespace HostPlatform.Tests.Unit;

public sealed class CoinValidationWireTests
{
    [Fact]
    public void Review_identifies_another_payable_slot_for_a_partly_disabled_denomination()
    {
        var record = new byte[CoinValidationWire.RecordLength];
        record[0] = CoinValidationWire.MessageType;
        BinaryPrimitives.WriteInt16LittleEndian(record.AsSpan(1), 5);
        BinaryPrimitives.WriteInt16LittleEndian(record.AsSpan(5), 10);
        BinaryPrimitives.WriteInt16LittleEndian(record.AsSpan(13), 10);
        record[65] = 3;
        record[67] = 3;
        record[71] = 3;
        var records = new Dictionary<int, byte[]> { [50] = record };
        Assert.Empty(NativeTableSetReview.Build(records).Findings);
        record[67] = 1; // A single acceptance flag is off; the other dime is payable.
        var finding = Assert.Single(NativeTableSetReview.Build(records).Findings);
        Assert.Equal(50, finding.TableNumber);
        Assert.Contains("10-cent denomination", finding.Message);
        Assert.Contains("enabled acceptance in slot(s) 7", finding.Message);
        Assert.Contains("inactive slot(s) 3", finding.Message);
        record[67] = 0;
        record[71] = 0;
        Assert.Empty(NativeTableSetReview.Build(records).Findings);
        Assert.Equal(1, NativeTableSetReview.Build(records).AcceptedCoinSlots);
    }

    [Fact]
    public void Reads_sixteen_configured_slot_values_without_assuming_currency_or_rewriting_flags()
    {
        var record = new byte[CoinValidationWire.RecordLength];
        record[0] = CoinValidationWire.MessageType;
        BinaryPrimitives.WriteInt16LittleEndian(record.AsSpan(1), 25);
        BinaryPrimitives.WriteInt16LittleEndian(record.AsSpan(3), -17);
        BinaryPrimitives.WriteInt16LittleEndian(record.AsSpan(31), 200);
        record[65] = 0xFF;
        record[66] = 0x82;
        record[67] = 0xC1;
        record[80] = 0x40;
        record[97] = 0xAB;
        var before = record.ToArray();
        var slots = CoinValidationWire.ReadSlots(record)!;
        Assert.Equal(Enumerable.Range(1, 16), slots.Select(slot => slot.Number));
        Assert.Equal(new CoinValidationWire.Slot(1, 25, true, true), slots[0]);
        Assert.Equal(new CoinValidationWire.Slot(2, null, false, true), slots[1]);
        Assert.Equal(new CoinValidationWire.Slot(3, null, true, false), slots[2]);
        Assert.Equal(new CoinValidationWire.Slot(16, 200, false, false), slots[15]);
        Assert.Equal(before, record);

        var layout = NativeTableLayouts.Find(50, record)!;
        var value = layout.Sections.SelectMany(section => section.Fields).Single(field => field.Key == "coin-15.value");
        Assert.Equal("200", value.Read(record));
        var changed = layout.Apply(record, new Dictionary<string, string> { [value.Key] = "100" });
        Assert.Equal(100, CoinValidationWire.ReadSlots(changed)![15].ValueMinorUnits);
        Assert.Equal(before[..31], changed[..31]);
        Assert.Equal(before[33..], changed[33..]);
    }

    [Fact]
    public void Rejects_wrong_type_short_and_long_records()
    {
        var record = new byte[105];
        Assert.Null(CoinValidationWire.ReadSlots(record));
        record[0] = 50;
        Assert.Null(CoinValidationWire.ReadSlots(record[..104]));
        Assert.Null(CoinValidationWire.ReadSlots([.. record, 0]));
        Assert.NotNull(CoinValidationWire.ReadSlots(record));
    }
}
