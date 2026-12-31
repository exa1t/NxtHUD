using System.Text.Json;

namespace NxtHUD.Core.Devices;

/// <summary>Says how long batteries will last, where enough is known about them.</summary>
public interface IBatteryTimes
{
    /// <summary>Time left for the mouse on a 2.4 GHz receiver, in use; null when unknown.</summary>
    TimeSpan? MouseTimeLeft { get; }

    /// <summary>The same for a Bluetooth device, by its address.</summary>
    TimeSpan? TimeLeft(string bluetoothId);
}

/// <summary>What has been learned about how fast one device uses its battery.</summary>
public sealed class BatteryUseRecord
{
    /// <summary>The level last seen, in percent.</summary>
    public int Level { get; set; }

    /// <summary>Time in use since the level last went down, in seconds.</summary>
    public double SinceDrop { get; set; }

    /// <summary>
    /// Whether <see cref="SinceDrop"/> began at the moment the level went down. After charging it
    /// begins somewhere in the middle of a step, so the first drop after that says nothing.
    /// </summary>
    public bool FromDrop { get; set; }

    /// <summary>How far the level went down in the time that was measured from drop to drop.</summary>
    public double Dropped { get; set; }

    /// <summary>That time in use, in seconds.</summary>
    public double Seconds { get; set; }

    /// <summary>How many drops that were.</summary>
    public int Drops { get; set; }
}

/// <summary>
/// Learns how fast each device uses its battery and estimates how long it will last.
/// </summary>
/// <remarks>
/// <para>Only time the device is in use counts: a mouse that sleeps or headphones in their case are
/// not connected, and hardly use anything. Charging does not count either.</para>
/// <para>Many devices only report steps of 5 or 10 percent, so time is measured from one drop to
/// the next, never from the middle of a step. An estimate needs a few of those.</para>
/// </remarks>
public sealed class BatteryUse
{
    /// <summary>
    /// Longest time between two looks at a device that counts as use. After more than that it was
    /// away, or the PC was asleep.
    /// </summary>
    public static readonly TimeSpan LongestGap = TimeSpan.FromMinutes(3);

    /// <summary>What an estimate needs at least: this many drops, percent and time in use.</summary>
    private const int FewestDrops = 2;
    private const double LeastDropped = 5;
    private const double LeastSeconds = 20 * 60;

    /// <summary>Once this much was measured, what is older counts half: batteries age, and habits change.</summary>
    private const double EnoughDropped = 150;

    /// <summary>More devices than anyone has; keeps a damaged or ancient file from growing forever.</summary>
    private const int MostDevices = 50;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly Dictionary<string, TimeSpan> _seen = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, BatteryUseRecord> _records = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether something was learned since the last <see cref="Save"/>.</summary>
    public bool HasChanges { get; private set; }

    /// <summary>Call regularly, and at every change, for each device that is connected.</summary>
    /// <param name="id">Tells the devices apart.</param>
    /// <param name="level">Its level, 0 to 100.</param>
    /// <param name="isCharging">Whether it says it is charging.</param>
    /// <param name="now">Time on a clock that never goes back.</param>
    public void Observe(string id, int level, bool isCharging, TimeSpan now)
    {
        ArgumentNullException.ThrowIfNull(id);

        var gap = _seen.TryGetValue(id, out var before) ? now - before : TimeSpan.MaxValue;
        _seen[id] = now;
        if (!_records.TryGetValue(id, out var record))
        {
            if (_records.Count >= MostDevices)
            {
                return;
            }

            _records[id] = record = new BatteryUseRecord { Level = level };
            HasChanges = true;
            return;
        }

        if (isCharging || level > record.Level)
        {
            if (record.FromDrop || record.SinceDrop > 0 || record.Level != level)
            {
                record.Level = level;
                record.SinceDrop = 0;
                record.FromDrop = false;
                HasChanges = true;
            }

            return;
        }

        if (gap <= LongestGap)
        {
            record.SinceDrop += gap.TotalSeconds;
            HasChanges = true;
        }
        else if (level != record.Level)
        {
            // It went down while nobody was looking: headphones used with the phone, say.
            record.Level = level;
            record.SinceDrop = 0;
            record.FromDrop = false;
            HasChanges = true;
            return;
        }

        if (level == record.Level)
        {
            return;
        }

        if (record.FromDrop)
        {
            record.Dropped += record.Level - level;
            record.Seconds += record.SinceDrop;
            record.Drops++;
            if (record.Dropped > EnoughDropped)
            {
                record.Dropped /= 2;
                record.Seconds /= 2;
                record.Drops = Math.Max(FewestDrops, record.Drops / 2);
            }
        }

        record.Level = level;
        record.SinceDrop = 0;
        record.FromDrop = true;
        HasChanges = true;
    }

    /// <summary>How long a device will last in use, or null while too little is known.</summary>
    public TimeSpan? TimeLeft(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        if (!_records.TryGetValue(id, out var record)
            || record.Drops < FewestDrops
            || record.Dropped < LeastDropped
            || record.Seconds < LeastSeconds)
        {
            return null;
        }

        // Part of the current step is gone already, but never more than the whole step.
        var perPercent = record.Seconds / record.Dropped;
        var step = record.Seconds / record.Drops;
        return TimeSpan.FromSeconds(Math.Max(0, (record.Level * perPercent) - Math.Min(record.SinceDrop, step)));
    }

    /// <summary>Everything learned, as text for a file.</summary>
    public string Save()
    {
        HasChanges = false;
        return JsonSerializer.Serialize(_records, JsonOptions);
    }

    /// <summary>Takes over what <see cref="Save"/> wrote. Returns false, and starts empty, when it can't be read.</summary>
    public bool Load(string? text)
    {
        _seen.Clear();
        _records = new Dictionary<string, BatteryUseRecord>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var (id, record) in JsonSerializer.Deserialize<Dictionary<string, BatteryUseRecord?>>(text ?? "{}") ?? [])
            {
                if (record is { Level: >= 0 and <= 100, Drops: >= 0, Dropped: >= 0, Seconds: >= 0, SinceDrop: >= 0 } && _records.Count < MostDevices)
                {
                    _records[id] = record;
                }
            }

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
