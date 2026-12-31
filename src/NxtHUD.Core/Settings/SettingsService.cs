using System.Text.Json;

namespace NxtHUD.Core.Settings;

/// <summary>
/// Stores <see cref="AppSettings"/> as JSON in a single file.
/// </summary>
/// <remarks>
/// <para>Changes are published immediately but written to disk after a short delay, so
/// dragging a slider does not cause a write per tick. <see cref="Flush"/> and
/// <see cref="Dispose"/> write anything still pending.</para>
/// <para>Writes go to a temporary file that then replaces the real one, so a crash or
/// power loss mid-write cannot leave a half-written settings file behind.</para>
/// <para>A file that exists but cannot be read (another program has it locked) is never
/// overwritten: changes wait in memory until <see cref="RetryLoad"/> or the next change can read
/// it, and are then applied on top of what was in it.</para>
/// </remarks>
public sealed class SettingsService : ISettingsService, IDisposable
{
    public static readonly TimeSpan DefaultSaveDelay = TimeSpan.FromMilliseconds(500);

    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    private readonly object _gate = new();
    private readonly string _filePath;
    private readonly TimeSpan _saveDelay;
    private readonly Timer _saveTimer;

    private AppSettings _current = new();
    /// <summary>Waits between tries when the file is locked, for example by a virus scan at sign-in.</summary>
    private static readonly int[] ReadRetryDelaysMs = { 50, 100, 200, 400 };

    /// <summary>True while the file on disk exists but has not been read.</summary>
    private bool _unread;

    /// <summary>Changes made while <see cref="_unread"/>, to repeat once the file can be read.</summary>
    private readonly List<Func<AppSettings, AppSettings>> _changesWhileUnread = new();

    private bool _dirty;
    private bool _disposed;

    /// <param name="filePath">Full path of the settings file. Its directory is created on first save.</param>
    /// <param name="saveDelay">
    /// How long to wait after a change before writing. <see cref="TimeSpan.Zero"/> writes
    /// synchronously on every change. Defaults to <see cref="DefaultSaveDelay"/>.
    /// </param>
    public SettingsService(string filePath, TimeSpan? saveDelay = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        var delay = saveDelay ?? DefaultSaveDelay;
        if (delay < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(saveDelay), "The save delay cannot be negative.");
        }

        _filePath = Path.GetFullPath(filePath);
        _saveDelay = delay;
        _saveTimer = new Timer(OnSaveTimer, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public string FilePath => _filePath;

    /// <summary>Where a settings file that failed to parse is copied before defaults take over.</summary>
    public string CorruptBackupPath => Path.ChangeExtension(_filePath, ".corrupt.json");

    public AppSettings Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    public event EventHandler<SettingsChangedEventArgs>? Changed;

    /// <summary>
    /// Raised when a background save fails (disk full, file locked, access denied).
    /// May be raised on a thread-pool thread. The change stays pending and is retried on
    /// the next change or <see cref="Flush"/>.
    /// </summary>
    public event EventHandler<Exception>? SaveFailed;

    /// <summary>
    /// Reads the settings file. Never throws for a missing, unreadable or malformed file:
    /// defaults are used instead and the return value says what happened.
    /// </summary>
    public SettingsLoadResult Load()
    {
        AppSettings previous;
        AppSettings loaded;
        SettingsLoadResult result;

        lock (_gate)
        {
            ThrowIfDisposed();

            previous = _current;
            (loaded, result) = ReadFromDisk();
            for (var i = 0; result == SettingsLoadResult.Unreadable && i < ReadRetryDelaysMs.Length; i++)
            {
                Thread.Sleep(ReadRetryDelaysMs[i]);
                (loaded, result) = ReadFromDisk();
            }

            loaded.Normalize();
            _unread = result == SettingsLoadResult.Unreadable;
            _changesWhileUnread.Clear();

            _current = loaded;
            _dirty = false;
            _saveTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        if (loaded != previous)
        {
            Changed?.Invoke(this, new SettingsChangedEventArgs(previous, loaded));
        }

        return result;
    }

    /// <summary>
    /// Tries again to read a file that <see cref="Load"/> found unreadable, and applies the
    /// changes made since on top of it. Returns true when there is nothing left to retry.
    /// </summary>
    public bool RetryLoad()
    {
        AppSettings previous;
        AppSettings next;

        lock (_gate)
        {
            if (!_unread || _disposed)
            {
                return true;
            }

            var (loaded, result) = ReadFromDisk();
            if (result == SettingsLoadResult.Unreadable)
            {
                return false;
            }

            loaded.Normalize();
            previous = _current;
            next = loaded;
            foreach (var change in _changesWhileUnread)
            {
                next = change(next);
                next.Normalize();
            }

            _unread = false;
            _changesWhileUnread.Clear();
            _current = next;
            _dirty = next != loaded;
            if (_dirty && _saveDelay > TimeSpan.Zero)
            {
                _saveTimer.Change(_saveDelay, Timeout.InfiniteTimeSpan);
            }
        }

        if (_saveDelay == TimeSpan.Zero)
        {
            FlushAndReportFailure();
        }

        if (next != previous)
        {
            Changed?.Invoke(this, new SettingsChangedEventArgs(previous, next));
        }

        return true;
    }

    public void Update(Action<AppSettings> mutate)
    {
        ArgumentNullException.ThrowIfNull(mutate);

        Commit(current =>
        {
            var next = current.Copy();
            mutate(next);
            return next;
        });
    }

    public void Replace(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        Commit(_ => settings.Copy());
    }

    /// <summary>Writes the current settings to disk now, whether or not anything is pending.</summary>
    /// <exception cref="IOException">The file could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The file could not be written.</exception>
    public void Save()
    {
        lock (_gate)
        {
            WriteToDisk(_current);
            _dirty = false;
        }
    }

    /// <summary>Writes pending changes to disk now. Does nothing if there are none.</summary>
    /// <exception cref="IOException">The file could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The file could not be written.</exception>
    public void Flush()
    {
        lock (_gate)
        {
            if (!_dirty)
            {
                return;
            }

            WriteToDisk(_current);
            _dirty = false;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        _saveTimer.Dispose();
        FlushAndReportFailure();
    }

    private void Commit(Func<AppSettings, AppSettings> produce)
    {
        AppSettings previous;
        AppSettings next;
        var saveNow = false;

        RetryLoad();

        lock (_gate)
        {
            ThrowIfDisposed();

            if (_unread)
            {
                _changesWhileUnread.Add(produce);
            }

            previous = _current;
            next = produce(previous);
            next.Normalize();

            if (next == previous)
            {
                return;
            }

            _current = next;
            _dirty = true;

            if (_saveDelay == TimeSpan.Zero)
            {
                saveNow = true;
            }
            else
            {
                _saveTimer.Change(_saveDelay, Timeout.InfiniteTimeSpan);
            }
        }

        if (saveNow)
        {
            FlushAndReportFailure();
        }

        Changed?.Invoke(this, new SettingsChangedEventArgs(previous, next));
    }

    private void OnSaveTimer(object? state) => FlushAndReportFailure();

    private void FlushAndReportFailure()
    {
        try
        {
            Flush();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SaveFailed?.Invoke(this, ex);
        }
    }

    /// <summary>The settings as text for a file the user keeps.</summary>
    public static string Export(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return JsonSerializer.Serialize(settings, JsonOptions);
    }

    /// <summary>
    /// Reads text written by <see cref="Export"/>, or the contents of a settings file; null when it
    /// is something else. Any other JSON object would read as "everything at its default" and wipe
    /// the user's settings, so it has to have the version number that all settings files have.
    /// </summary>
    public static AppSettings? Import(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        try
        {
            using (var document = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }))
            {
                if (document.RootElement.ValueKind != JsonValueKind.Object
                    || !document.RootElement.TryGetProperty("schemaVersion", out var version)
                    || version.ValueKind != JsonValueKind.Number)
                {
                    return null;
                }
            }

            var settings = JsonSerializer.Deserialize<AppSettings>(text, JsonOptions);
            settings?.Normalize();
            return settings;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private (AppSettings Settings, SettingsLoadResult Result) ReadFromDisk()
    {
        if (!File.Exists(_filePath))
        {
            return (new AppSettings(), SettingsLoadResult.CreatedDefaults);
        }

        try
        {
            // ReadAllText strips a UTF-8 byte-order mark, which editors such as Notepad may add.
            var json = File.ReadAllText(_filePath);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            if (settings is not null)
            {
                return (settings, SettingsLoadResult.Loaded);
            }
        }
        catch (JsonException)
        {
            // Fall through to the corrupt-file path below.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (new AppSettings(), SettingsLoadResult.Unreadable);
        }

        BackUpCorruptFile();
        return (new AppSettings(), SettingsLoadResult.RecoveredFromCorruptFile);
    }

    private void BackUpCorruptFile()
    {
        try
        {
            File.Copy(_filePath, CorruptBackupPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The backup is a courtesy; failing to make it must not stop the app from starting.
        }
    }

    private void WriteToDisk(AppSettings snapshot)
    {
        if (_unread)
        {
            throw new IOException("The settings file could not be read, so it is not overwritten.");
        }

        var directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = _filePath + ".tmp";
        File.WriteAllText(tempPath, JsonSerializer.Serialize(snapshot, JsonOptions));
        File.Move(tempPath, _filePath, overwrite: true);
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };
        options.Converters.Add(new TolerantEnumConverterFactory());
        return options;
    }
}
