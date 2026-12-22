using NxtHUD.Core.Devices;
using NxtHUD.Core.Settings;

namespace NxtHUD.Services.MouseBattery;

/// <summary>
/// What one reader found: which device, its battery if it answered, whether it is charging (false
/// when unknown), and whether the receiver says the mouse is away (asleep or off), in which case
/// <see cref="Percent"/> is the last level the receiver heard.
/// </summary>
internal sealed record MouseReading(string Device, int? Percent, bool IsCharging = false, bool Away = false);

/// <summary>Reads the battery of one kind of wireless mouse. Called on a worker thread, one call at a time.</summary>
internal interface IMouseBatteryReader
{
    MouseBrand Brand { get; }

    /// <summary>Null when no such receiver or mouse is plugged in.</summary>
    MouseReading? Read();
}

/// <summary>Mice on a Yichip 2.4 GHz receiver; see <see cref="YichipMouseBattery"/>.</summary>
internal sealed class YichipBatteryReader : IMouseBatteryReader
{
    /// <summary>Time the receiver needs to fill in its reply.</summary>
    private static readonly TimeSpan ReplyDelay = TimeSpan.FromMilliseconds(20);

    /// <summary>
    /// Set once the receiver has said the mouse is here; until then its away flag is not trusted,
    /// in case a mouse on the same receiver never clears it.
    /// </summary>
    private bool _seenAwake;

    public MouseBrand Brand => MouseBrand.Yichip;

    public MouseReading? Read()
    {
        var receiver = Hid.Enumerate(YichipMouseBattery.VendorId).FirstOrDefault(device =>
            device.ProductId == YichipMouseBattery.ReceiverProductId
            && device.InterfaceNumber == YichipMouseBattery.VendorInterface
            && device.FeatureLength == YichipMouseBattery.ReportLength + 1);
        if (receiver is null)
        {
            return null;
        }

        using var handle = Hid.OpenForFeatures(receiver.Path);
        if (handle.IsInvalid)
        {
            return new MouseReading("a Yichip receiver", null);
        }

        // Feature reports carry a leading report id; these receivers use none (0).
        var request = new byte[YichipMouseBattery.ReportLength + 1];
        YichipMouseBattery.BuildStatusRequest().CopyTo(request, 1);
        if (!Hid.SetFeature(handle, request))
        {
            return new MouseReading("a Yichip receiver", null);
        }

        Thread.Sleep(ReplyDelay);

        var reply = new byte[YichipMouseBattery.ReportLength + 1];
        if (!Hid.GetFeature(handle, reply))
        {
            return new MouseReading("a Yichip receiver", null);
        }

        var percent = YichipMouseBattery.ParseStatusReply(reply.AsSpan(1));
        var away = YichipMouseBattery.IsMouseAway(reply.AsSpan(1));
        _seenAwake |= percent is not null && !away;
        return new MouseReading("a Yichip receiver", percent, Away: away && _seenAwake);
    }
}

/// <summary>
/// Collects what a reader tried during its first look at a device and logs it in one go, so a
/// single log from someone with that mouse shows why it did or did not work.
/// </summary>
internal sealed class MouseTrace
{
    private readonly string _brand;
    private List<string>? _lines;
    private bool _done;

    public MouseTrace(string brand)
    {
        _brand = brand;
    }

    /// <summary>Starts collecting, the first time only.</summary>
    public void Begin()
    {
        if (!_done)
        {
            _lines = new List<string>();
        }
    }

    public void Add(string line) => _lines?.Add(line);

    /// <summary>Logs what was collected, if anything, and stops collecting for good.</summary>
    public void End()
    {
        if (_lines is { Count: > 0 } lines)
        {
            Log.Info($"Mouse battery ({_brand}) diagnostics:{Environment.NewLine}    " + string.Join(Environment.NewLine + "    ", lines));
            _done = true;
        }

        _lines = null;
    }

    public static string Hex(ReadOnlySpan<byte> bytes, int count) =>
        Convert.ToHexString(bytes[..Math.Min(count, bytes.Length)]);

    public static string Describe(HidInterface device) =>
        $"{device.VendorId:X4}:{device.ProductId:X4} mi={device.InterfaceNumber} usage={device.UsagePage:X4}/{device.Usage:X4} in={device.InputLength} out={device.OutputLength} feature={device.FeatureLength}";
}

/// <summary>Razer wireless mice; see <see cref="RazerProtocol"/>.</summary>
internal sealed class RazerBatteryReader : IMouseBatteryReader
{
    private const int FeatureLength = RazerProtocol.ReportLength + 1;
    private static readonly TimeSpan PollDelay = TimeSpan.FromMilliseconds(40);
    private const int MaxPolls = 6;

    private readonly MouseTrace _trace = new("Razer");
    private (string Path, byte TransactionId)? _found;
    private MouseReading? _last;
    private string? _lastDevices;
    private TimeSpan _askedAt;

    public MouseBrand Brand => MouseBrand.Razer;

    public MouseReading? Read()
    {
        var devices = Hid.Enumerate(RazerProtocol.VendorId);
        if (devices.Count == 0)
        {
            _found = null;
            _lastDevices = null;
            return null;
        }

        // The question goes over the air to the mouse, so between questions its last answer stands.
        var now = TimeSpan.FromMilliseconds(Environment.TickCount64);
        var present = string.Join('|', devices.Select(device => device.Path));
        if (present == _lastDevices && now - _askedAt < MouseBatterySource.LevelInterval)
        {
            return _last;
        }

        _last = Ask(devices);
        _lastDevices = present;
        _askedAt = now;
        return _last;
    }

    private MouseReading? Ask(IReadOnlyList<HidInterface> devices)
    {
        _trace.Begin();
        try
        {
            foreach (var device in devices)
            {
                _trace.Add("collection " + MouseTrace.Describe(device));
            }

            // Only devices that are mice: a Razer keyboard or headset has the same control report.
            var mice = Hid.MouseProductIds(RazerProtocol.VendorId);
            var candidates = devices
                .Where(device => mice.Contains(device.ProductId) && device.FeatureLength == FeatureLength)
                .OrderByDescending(device => device.Path == _found?.Path)
                .ToList();
            if (candidates.Count == 0)
            {
                _trace.Add(mice.Count == 0 ? "no Razer mouse collection" : "no 91-byte feature collection on the mouse");
                _found = null;
                return null;
            }

            foreach (var device in candidates)
            {
                using var handle = Hid.OpenForFeatures(device.Path);
                if (handle.IsInvalid)
                {
                    _trace.Add($"{device.ProductId:X4} mi={device.InterfaceNumber}: could not open (error {System.Runtime.InteropServices.Marshal.GetLastWin32Error()})");
                    continue;
                }

                var transactionIds = RazerProtocol.TransactionIds
                    .OrderByDescending(id => _found is { } found && found.Path == device.Path && found.TransactionId == id);
                foreach (var transactionId in transactionIds)
                {
                    if (TryRead(handle, device, transactionId, out var percent))
                    {
                        _found = (device.Path, transactionId);
                        return new MouseReading($"a Razer mouse ({device.ProductId:X4})", percent);
                    }
                }
            }

            return new MouseReading("a Razer mouse", null);
        }
        finally
        {
            _trace.End();
        }
    }

    private bool TryRead(Microsoft.Win32.SafeHandles.SafeFileHandle handle, HidInterface device, byte transactionId, out int? percent)
    {
        percent = null;
        var where = $"{device.ProductId:X4} mi={device.InterfaceNumber} tid={transactionId:X2}";
        var request = new byte[FeatureLength];
        RazerProtocol.BuildGetBattery(transactionId).CopyTo(request, 1);
        if (!Hid.SetFeature(handle, request))
        {
            _trace.Add($"{where}: send failed (error {System.Runtime.InteropServices.Marshal.GetLastWin32Error()})");
            return false;
        }

        for (var poll = 0; poll < MaxPolls; poll++)
        {
            Thread.Sleep(PollDelay);

            var reply = new byte[FeatureLength];
            if (!Hid.GetFeature(handle, reply))
            {
                _trace.Add($"{where}: read failed (error {System.Runtime.InteropServices.Marshal.GetLastWin32Error()})");
                return false;
            }

            var kind = RazerProtocol.ParseBattery(reply.AsSpan(1), transactionId, out percent);
            _trace.Add($"{where}: reply {MouseTrace.Hex(reply.AsSpan(1), 12)} -> {kind}{(percent is { } p ? " " + p + "%" : string.Empty)}");
            switch (kind)
            {
                case RazerProtocol.ReplyKind.Battery:
                    return true;
                case RazerProtocol.ReplyKind.Failed:
                    return false;
            }
        }

        return false;
    }
}

/// <summary>ATK mice and dongles on ATK's "BitMouse" protocol; see <see cref="AtkBitMouse"/>.</summary>
internal sealed class AtkBatteryReader : IMouseBatteryReader
{
    private static readonly TimeSpan AnswerTimeout = TimeSpan.FromMilliseconds(600);

    private readonly MouseTrace _trace = new("ATK");
    private (string Path, byte Target)? _found;
    private (int Percent, bool IsCharging, TimeSpan AskedAt)? _level;

    public MouseBrand Brand => MouseBrand.Atk;

    public MouseReading? Read()
    {
        var devices = Hid.Enumerate(AtkBitMouse.VendorId);
        if (devices.Count == 0)
        {
            Forget();
            return null;
        }

        _trace.Begin();
        try
        {
            foreach (var device in devices)
            {
                _trace.Add("collection " + MouseTrace.Describe(device));
            }

            // ATK's glasses and keyboards use the same vendor collection; only mice count.
            var mice = Hid.MouseProductIds(AtkBitMouse.VendorId);
            var candidates = devices
                .Where(device => mice.Contains(device.ProductId)
                    && device.UsagePage == AtkBitMouse.UsagePage
                    && device.OutputLength == AtkBitMouse.ReportLength
                    && device.InputLength == AtkBitMouse.ReportLength)
                .OrderByDescending(device => device.Path == _found?.Path)
                .ToList();
            if (candidates.Count == 0)
            {
                _trace.Add(mice.Count == 0 ? "no ATK mouse" : "no FF05 collection with 64-byte reports on the mouse");
                Forget();
                return null;
            }

            foreach (var device in candidates)
            {
                using var channel = HidChannel.Open(device);
                if (channel is null)
                {
                    _trace.Add($"{device.ProductId:X4}: could not open (error {System.Runtime.InteropServices.Marshal.GetLastWin32Error()})");
                    continue;
                }

                // A dongle forwards to the mouse (target 1); a mouse on its cable answers itself (0).
                byte[] targets = _found is { } found && found.Path == device.Path
                    ? [found.Target, (byte)(1 - found.Target)]
                    : [AtkBitMouse.TargetBehindDongle, AtkBitMouse.TargetCabled];

                // The dongle knows at once when its mouse has gone; no need to wait for the mouse.
                // A mouse on its cable has no such answer, so this only rules out the dongle's.
                var mouseGone = (_found is null || _found.Value.Path != device.Path || _found.Value.Target == AtkBitMouse.TargetBehindDongle)
                    && Ask(channel, device, AtkBitMouse.TargetCabled, AtkBitMouse.GetDongleConnectStatus) == 0;
                foreach (var target in targets)
                {
                    if (mouseGone && target == AtkBitMouse.TargetBehindDongle)
                    {
                        continue;
                    }

                    var now = TimeSpan.FromMilliseconds(Environment.TickCount64);
                    var known = _found == (device.Path, target) ? _level : null;
                    if (known is { } recent && now - recent.AskedAt < MouseBatterySource.LevelInterval)
                    {
                        return new MouseReading(Name(device), recent.Percent, recent.IsCharging);
                    }

                    // An empty level comes from a dongle whose mouse is off, asleep or on its cable:
                    // keep looking, the cabled mouse answers on its own.
                    if (Ask(channel, device, target, AtkBitMouse.GetBatteryLevel) is { } level
                        && AtkBitMouse.ToPercent(level) is { } percent)
                    {
                        // The odd answer goes missing while ATK's hub talks to the mouse too.
                        var charging = Ask(channel, device, target, AtkBitMouse.GetChargingStatus) is { } status
                            ? AtkBitMouse.IsCharging(status)
                            : known?.IsCharging == true;
                        _found = (device.Path, target);
                        _level = (percent, charging, now);
                        return new MouseReading(Name(device), percent, charging);
                    }
                }
            }

            // Ask the mouse again as soon as it is back.
            _level = null;
            return new MouseReading("an ATK mouse", null);
        }
        finally
        {
            _trace.End();
        }
    }

    private static string Name(HidInterface device) => $"an ATK mouse ({device.ProductId:X4})";

    private void Forget()
    {
        _found = null;
        _level = null;
    }

    /// <summary>Sends a read command and returns its value, or null on an error or no answer.</summary>
    private byte? Ask(HidChannel channel, HidInterface device, byte target, byte command)
    {
        var where = $"{device.ProductId:X4} target={target} command={command:X2}";
        var request = AtkBitMouse.BuildRequest(command, target);
        if (!channel.Write(request))
        {
            _trace.Add($"{where}: send failed");
            return null;
        }

        var deadline = DateTime.UtcNow + AnswerTimeout;
        while (DateTime.UtcNow < deadline)
        {
            var report = channel.Read(deadline - DateTime.UtcNow);
            if (report is null)
            {
                break;
            }

            switch (AtkBitMouse.Match(report, command, out var value))
            {
                case AtkBitMouse.ReplyKind.Answer:
                    _trace.Add($"{where}: reply {MouseTrace.Hex(report, 10)}");
                    return value;
                case AtkBitMouse.ReplyKind.Error:
                    _trace.Add($"{where}: error {MouseTrace.Hex(report, 10)}");
                    return null;
            }
        }

        _trace.Add($"{where}: no answer");
        return null;
    }
}
