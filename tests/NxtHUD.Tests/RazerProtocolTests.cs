using NxtHUD.Core.Devices;

namespace NxtHUD.Tests;

public class RazerProtocolTests
{
    [Fact]
    public void A_battery_request_has_the_power_class_command_and_checksum()
    {
        var request = RazerProtocol.BuildGetBattery(0x1F);

        Assert.Equal(90, request.Length);
        Assert.Equal(0x00, request[0]);
        Assert.Equal(0x1F, request[1]);
        Assert.Equal(0x02, request[5]);
        Assert.Equal(0x07, request[6]);
        Assert.Equal(0x80, request[7]);

        // XOR of bytes 2..87: 0x02 ^ 0x07 ^ 0x80.
        Assert.Equal(0x85, request[88]);
    }

    private static byte[] Answer(byte status, byte transactionId, byte level)
    {
        var reply = RazerProtocol.BuildGetBattery(transactionId);
        reply[0] = status;
        reply[9] = level;
        return reply;
    }

    [Fact]
    public void A_successful_answer_gives_the_level_as_a_percentage()
    {
        Assert.Equal(RazerProtocol.ReplyKind.Battery, RazerProtocol.ParseBattery(Answer(0x02, 0x1F, 255), 0x1F, out var full));
        Assert.Equal(100, full);

        RazerProtocol.ParseBattery(Answer(0x02, 0x1F, 128), 0x1F, out var half);
        Assert.Equal(50, half);
    }

    [Fact]
    public void An_empty_level_is_no_reading()
    {
        Assert.Equal(RazerProtocol.ReplyKind.Battery, RazerProtocol.ParseBattery(Answer(0x02, 0x1F, 0), 0x1F, out var percent));
        Assert.Null(percent);
    }

    [Fact]
    public void A_busy_mouse_is_asked_again()
    {
        Assert.Equal(RazerProtocol.ReplyKind.Busy, RazerProtocol.ParseBattery(Answer(0x01, 0x1F, 200), 0x1F, out _));
    }

    [Theory]
    [InlineData(0x03)] // failure
    [InlineData(0x05)] // not supported
    public void Failures_end_the_attempt(byte status)
    {
        Assert.Equal(RazerProtocol.ReplyKind.Failed, RazerProtocol.ParseBattery(Answer(status, 0x1F, 200), 0x1F, out _));
    }

    [Fact]
    public void An_answer_for_another_transaction_id_does_not_count()
    {
        Assert.Equal(RazerProtocol.ReplyKind.Failed, RazerProtocol.ParseBattery(Answer(0x02, 0x3F, 200), 0x1F, out _));
    }

    [Fact]
    public void Current_models_are_tried_first()
    {
        Assert.Equal(0x1F, RazerProtocol.TransactionIds[0]);
    }
}
