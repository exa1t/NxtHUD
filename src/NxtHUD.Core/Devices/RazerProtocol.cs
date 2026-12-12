namespace NxtHUD.Core.Devices;

/// <summary>
/// The Razer control report, as far as reading a wireless mouse's battery needs it.
/// </summary>
/// <remarks>
/// <para>Razer mice take 90-byte feature reports (report id 0) on a collection of their mouse
/// interface: status, transaction id, two bytes of remaining packets, protocol type, data size,
/// command class, command id, 80 bytes of arguments, a checksum (XOR of bytes 2 to 87) and a
/// reserved byte. The mouse answers in the same shape, with the status set to
/// <see cref="StatusSuccess"/>.</para>
/// <para>Battery is class 0x07, command 0x80; argument 1 of the answer is the level from 0 to
/// 255. The transaction id differs between models (0x1F on most current ones, 0x3F or 0xFF on
/// others), so callers try each in <see cref="TransactionIds"/>.</para>
/// </remarks>
public static class RazerProtocol
{
    public const ushort VendorId = 0x1532;

    public const int ReportLength = 90;

    public const byte StatusNew = 0x00;
    public const byte StatusBusy = 0x01;
    public const byte StatusSuccess = 0x02;

    public const byte PowerClass = 0x07;
    public const byte GetBatteryCommand = 0x80;

    /// <summary>Transaction ids in the order to try them.</summary>
    public static IReadOnlyList<byte> TransactionIds { get; } = [0x1F, 0x3F, 0xFF];

    public static byte[] BuildRequest(byte transactionId, byte commandClass, byte commandId, byte dataSize)
    {
        var report = new byte[ReportLength];
        report[0] = StatusNew;
        report[1] = transactionId;
        report[5] = dataSize;
        report[6] = commandClass;
        report[7] = commandId;
        report[88] = Checksum(report);
        return report;
    }

    public static byte[] BuildGetBattery(byte transactionId) => BuildRequest(transactionId, PowerClass, GetBatteryCommand, 0x02);

    /// <summary>XOR of bytes 2 to 87.</summary>
    public static byte Checksum(ReadOnlySpan<byte> report)
    {
        byte crc = 0;
        for (var i = 2; i < 88 && i < report.Length; i++)
        {
            crc ^= report[i];
        }

        return crc;
    }

    /// <summary>What an answer to a battery request says.</summary>
    public enum ReplyKind
    {
        /// <summary>No answer yet, or the mouse is still working on it.</summary>
        Busy,
        Battery,

        /// <summary>Failed, not supported, wrong transaction id, or an answer to something else.</summary>
        Failed,
    }

    /// <summary>Reads a battery answer; <paramref name="percent"/> is 1 to 100, or null for an empty level.</summary>
    public static ReplyKind ParseBattery(ReadOnlySpan<byte> reply, byte transactionId, out int? percent)
    {
        percent = null;
        if (reply.Length < ReportLength)
        {
            return ReplyKind.Failed;
        }

        if (reply[0] is StatusNew or StatusBusy)
        {
            return ReplyKind.Busy;
        }

        if (reply[0] != StatusSuccess || reply[1] != transactionId || reply[6] != PowerClass || reply[7] != GetBatteryCommand)
        {
            return ReplyKind.Failed;
        }

        var level = reply[9];
        percent = level == 0 ? null : Math.Max(1, (int)Math.Round(level * 100 / 255.0));
        return ReplyKind.Battery;
    }
}
