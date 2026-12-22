using NxtHUD.Core.Devices;

namespace NxtHUD.Tests;

public class AtkBitMouseTests
{
    [Fact]
    public void The_battery_request_matches_what_ATK_hub_sends()
    {
        // As sent to an ATK Zero dongle (373B:1155): report 08, checksum 7D, then 72 02 00 01 07 01.
        var request = AtkBitMouse.BuildRequest(AtkBitMouse.GetBatteryLevel, AtkBitMouse.TargetBehindDongle);

        Assert.Equal(64, request.Length);
        Assert.Equal(new byte[] { 0x08, 0x7D, 0x72, 0x02, 0x00, 0x01, 0x07, 0x01, 0x00 }, request[..9]);
    }

    [Fact]
    public void The_charging_request_has_its_own_checksum()
    {
        var request = AtkBitMouse.BuildRequest(AtkBitMouse.GetChargingStatus, AtkBitMouse.TargetBehindDongle);

        Assert.Equal(new byte[] { 0x08, 0x85, 0x72, 0x02, 0x00, 0x01, 0x0F, 0x01 }, request[..8]);
    }

    [Fact]
    public void The_dongle_is_asked_itself_whether_its_mouse_is_there()
    {
        var request = AtkBitMouse.BuildRequest(AtkBitMouse.GetDongleConnectStatus, AtkBitMouse.TargetCabled);

        Assert.Equal(new byte[] { 0x08, 0xF7, 0x72, 0x03, 0x00, 0x00, 0x81, 0x01 }, request[..8]);

        // As answered by an ATK Zero dongle with its mouse in use.
        byte[] reply = [0x08, 0x72, 0x00, 0x3A, 0x00, 0x81, 0x01, 0x01, 0x00, 0x00, 0x00, 0x00];
        Assert.Equal(AtkBitMouse.ReplyKind.Answer, AtkBitMouse.Match(reply, AtkBitMouse.GetDongleConnectStatus, out var connected));
        Assert.Equal(1, connected);
    }

    [Fact]
    public void The_battery_answer_carries_the_level()
    {
        // As answered by an ATK Zero at 96%.
        byte[] reply = [0x08, 0x72, 0x00, 0x3A, 0x00, 0x07, 0x01, 0x60, 0x00, 0x00, 0x00, 0x00, 0x08, 0x00];

        Assert.Equal(AtkBitMouse.ReplyKind.Answer, AtkBitMouse.Match(reply, AtkBitMouse.GetBatteryLevel, out var level));
        Assert.Equal(96, AtkBitMouse.ToPercent(level));
    }

    [Fact]
    public void Notifications_and_other_answers_are_skipped()
    {
        byte[] notification = [0x08, 0x72, 0x00, 0x3A, 0x00, 0x09, 0x11, 0x00, 0x00, 0x00];
        byte[] charging = [0x08, 0x72, 0x00, 0x3A, 0x00, 0x0F, 0x01, 0x00, 0x01, 0x00];

        Assert.Equal(AtkBitMouse.ReplyKind.Unrelated, AtkBitMouse.Match(notification, AtkBitMouse.GetBatteryLevel, out _));
        Assert.Equal(AtkBitMouse.ReplyKind.Unrelated, AtkBitMouse.Match(charging, AtkBitMouse.GetBatteryLevel, out _));
    }

    [Fact]
    public void An_error_status_is_an_error()
    {
        byte[] error = [0x08, 0x72, 0xFF, 0x00, 0x00, 0x07, 0x01, 0x00];

        Assert.Equal(AtkBitMouse.ReplyKind.Error, AtkBitMouse.Match(error, AtkBitMouse.GetBatteryLevel, out _));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void Only_status_1_means_charging(byte status, bool expected)
    {
        byte[] reply = [0x08, 0x72, 0x00, 0x3A, 0x00, 0x0F, 0x01, status, 0x01, 0x00];

        Assert.Equal(AtkBitMouse.ReplyKind.Answer, AtkBitMouse.Match(reply, AtkBitMouse.GetChargingStatus, out var value));
        Assert.Equal(expected, AtkBitMouse.IsCharging(value));
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(1, 1)]
    [InlineData(100, 100)]
    [InlineData(150, 100)]
    public void Levels_become_percentages(byte level, int? expected)
    {
        Assert.Equal(expected, AtkBitMouse.ToPercent(level));
    }
}
