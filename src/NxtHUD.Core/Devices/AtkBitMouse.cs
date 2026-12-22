namespace NxtHUD.Core.Devices;

/// <summary>
/// The "BitMouse" protocol of ATK mice and their 2.4 GHz dongles (USB VID 0x373B), such as the
/// ATK Zero, as used by ATK's own hub.
/// </summary>
/// <remarks>
/// <para>Commands go out as output report 0x08 on the vendor collection (usage page 0xFF05) and
/// the answer comes back as input report 0x08 on the same collection. The 63-byte packet after
/// the report id is: checksum (sum of the other 62 bytes), 0x72, parameter length, sequence
/// number, target (1 = the mouse behind a dongle, 0 = the device on USB itself: a mouse on its
/// cable, or the dongle), command, command
/// length, parameters. The answer has the same layout without the checksum byte: 0x72, status
/// (0xFF on error), sequence, target, command, length, then the value.</para>
/// <para>Command 0x07 reads the battery level in percent; 0x0F the charging state (1 = charging).
/// 0x81 asks the dongle itself (target 0) whether the mouse is connected right now; the mouse is
/// not contacted for that, so it can be asked often without keeping the mouse awake.</para>
/// </remarks>
public static class AtkBitMouse
{
    public const ushort VendorId = 0x373B;

    public const ushort UsagePage = 0xFF05;

    public const byte ReportId = 0x08;

    /// <summary>Report length including the report id.</summary>
    public const int ReportLength = 64;

    public const byte CommandCode = 0x72;
    public const byte GetBatteryLevel = 0x07;
    public const byte GetChargingStatus = 0x0F;
    public const byte GetDongleConnectStatus = 0x81;

    public const byte TargetCabled = 0;
    public const byte TargetBehindDongle = 1;

    /// <summary>Builds a read command, report id included.</summary>
    public static byte[] BuildRequest(byte command, byte target)
    {
        var report = new byte[ReportLength];
        report[0] = ReportId;
        report[2] = CommandCode;
        report[3] = command == GetDongleConnectStatus ? (byte)3 : (byte)2; // parameter length, as ATK's hub sends it
        report[5] = target;
        report[6] = command;
        report[7] = 1; // command length

        var sum = 0;
        for (var i = 2; i < ReportLength; i++)
        {
            sum += report[i];
        }

        report[1] = (byte)sum;
        return report;
    }

    /// <summary>What an input report says about a command.</summary>
    public enum ReplyKind
    {
        /// <summary>Another report: a notification, or the answer to something else.</summary>
        Unrelated,
        Answer,
        Error,
    }

    /// <summary>Matches an input report (report id included) to <paramref name="command"/>; <paramref name="value"/> is its first data byte.</summary>
    public static ReplyKind Match(ReadOnlySpan<byte> report, byte command, out byte value)
    {
        value = 0;
        if (report.Length < 8 || report[0] != ReportId || report[1] != CommandCode || report[5] != command)
        {
            return ReplyKind.Unrelated;
        }

        if (report[2] == 0xFF)
        {
            return ReplyKind.Error;
        }

        value = report[7];
        return ReplyKind.Answer;
    }

    /// <summary>A battery level answer as a percentage, or null when it is empty (mouse off or asleep).</summary>
    public static int? ToPercent(byte level) => level == 0 ? null : Math.Min((int)level, 100);

    /// <summary>Whether a charging state answer says the mouse is charging; ATK's hub treats only 1 as charging.</summary>
    public static bool IsCharging(byte status) => status == 1;
}
