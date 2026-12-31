namespace NxtHUD.Core.Stats;

/// <summary>What one app uses: all its processes together.</summary>
/// <param name="Image">The file name of its program, such as "chrome.exe".</param>
/// <param name="Name">What people call it, such as "Google Chrome".</param>
/// <param name="Path">Where the program is, for its icon; null when unknown.</param>
/// <param name="Value">Percent of the processor, or bytes of memory.</param>
public sealed record AppUsage(string Image, string Name, string? Path, double Value);

/// <summary>One process as Windows reports it.</summary>
/// <param name="Id">Its process id, which Windows gives to another process later.</param>
/// <param name="Started">When it started, which tells the two apart.</param>
/// <param name="Image">The file name of its program.</param>
/// <param name="CpuTime">Processor time it has used since it started, over all cores.</param>
/// <param name="MemoryBytes">Memory only it uses, as Task Manager counts it.</param>
public readonly record struct ProcessSample(int Id, long Started, string Image, TimeSpan CpuTime, long MemoryBytes);

/// <summary>Finds the apps that use the most processor time and memory.</summary>
/// <param name="cores">Logical processors: an app that keeps all of them busy uses 100%.</param>
/// <param name="describe">Finds the name and path of a process.</param>
public sealed class TopApps(int cores, Func<ProcessSample, (string Name, string? Path)> describe)
{
    /// <summary>How many there are in each list.</summary>
    public const int Count = 3;

    /// <summary>Pages Windows has squeezed, on behalf of all apps. Nothing anyone could close.</summary>
    private const string Compression = "Memory Compression";

    private readonly Dictionary<string, (string Name, string? Path)> _described = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<(int Id, long Started), TimeSpan> _before = [];
    private TimeSpan? _beforeAt;

    /// <summary>The apps that use the most, most first. There is no processor list the first time: it takes two readings.</summary>
    /// <param name="processes">All processes there are.</param>
    /// <param name="now">Time on a clock that never goes back.</param>
    public (IReadOnlyList<AppUsage>? Cpu, IReadOnlyList<AppUsage> Memory) Read(IReadOnlyList<ProcessSample> processes, TimeSpan now)
    {
        ArgumentNullException.ThrowIfNull(processes);
        if (processes.Count == 0)
        {
            // Windows did not say. Comparing the next reading with nothing would give every app all
            // the time it has used since it started.
            Reset();
            return (null, []);
        }

        var elapsed = now - _beforeAt;
        var cpu = new Dictionary<string, (double Used, ProcessSample Process)>(StringComparer.OrdinalIgnoreCase);
        var memory = new Dictionary<string, (double Used, ProcessSample Process)>(StringComparer.OrdinalIgnoreCase);
        var times = new Dictionary<(int, long), TimeSpan>(processes.Count);
        foreach (var process in processes)
        {
            // Id 0 stands for the time nobody used.
            if (process.Id == 0)
            {
                continue;
            }

            times[(process.Id, process.Started)] = process.CpuTime;

            // A process that is new since last time has used all of its time since then.
            var used = process.CpuTime - _before.GetValueOrDefault((process.Id, process.Started));
            Add(cpu, process, used.Ticks);
            if (process.Image != Compression)
            {
                Add(memory, process, process.MemoryBytes);
            }
        }

        _before = times;
        _beforeAt = now;

        return (
            elapsed is { } time && time > TimeSpan.Zero ? Top(cpu, used => Math.Clamp(100 * used / (time.Ticks * (double)cores), 0, 100)) : null,
            Top(memory, used => used));
    }

    /// <summary>Forgets the last reading, which is too old to compare with.</summary>
    public void Reset()
    {
        _before = [];
        _beforeAt = null;
    }

    private static void Add(Dictionary<string, (double Used, ProcessSample Process)> apps, ProcessSample process, double used)
    {
        // The name is asked of the process that uses the most: it is the one most likely still there.
        apps[process.Image] = apps.TryGetValue(process.Image, out var app)
            ? (app.Used + used, used > app.Used ? process : app.Process)
            : (used, process);
    }

    private List<AppUsage> Top(Dictionary<string, (double Used, ProcessSample Process)> apps, Func<double, double> toValue) =>
        apps.Where(app => app.Value.Used > 0)
            .OrderByDescending(app => app.Value.Used)
            .ThenBy(app => app.Key, StringComparer.OrdinalIgnoreCase)
            .Take(Count)
            .Select(app =>
            {
                var (name, path) = Describe(app.Value.Process);
                return new AppUsage(app.Key, name, path, toValue(app.Value.Used));
            })
            .ToList();

    private (string Name, string? Path) Describe(ProcessSample process)
    {
        if (!_described.TryGetValue(process.Image, out var known))
        {
            known = describe(process);
            _described[process.Image] = known;
        }

        return known;
    }
}
