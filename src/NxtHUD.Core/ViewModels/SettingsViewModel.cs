using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NxtHUD.Core.Audio;
using NxtHUD.Core.Devices;
using NxtHUD.Core.Localization;
using NxtHUD.Core.Services;
using NxtHUD.Core.Settings;
using NxtHUD.Core.Stats;
using NxtHUD.Core.Updates;

namespace NxtHUD.Core.ViewModels;

/// <summary>
/// Backs the settings window. Every property reads from and writes straight through to
/// <see cref="ISettingsService"/>, so there is no "Apply" button and no second copy of the
/// state to keep in sync.
/// </summary>
public sealed class SettingsViewModel : ObservableObject, IDisposable
{
    private readonly ISettingsService _settings;
    private readonly IStartupService _startup;
    private readonly UpdateChecker? _updates;
    private readonly UpdateInstallation? _installation;

    private bool _applyingOwnChange;
    private string _backupMessage = string.Empty;
    private string _errorTitle = string.Empty;
    private IBluetoothBatterySource? _bluetooth;
    private string? _errorMessage;
    private string? _installingVersion;

    public SettingsViewModel(
        ISettingsService settings,
        IStartupService startup,
        string appVersion = "",
        string settingsFilePath = "",
        UpdateChecker? updates = null,
        Action? openReleasePage = null,
        UpdateInstallation? installation = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(startup);

        _settings = settings;
        _startup = startup;
        _updates = updates;
        _installation = installation;
        AppVersion = appVersion;
        SettingsFilePath = settingsFilePath;

        ResetToDefaultsCommand = new RelayCommand(ResetToDefaults);
        CheckForUpdatesNowCommand = new AsyncRelayCommand(CheckForUpdatesNowAsync, () => _updates is not null && !IsInstallingUpdate);
        InstallUpdateCommand = new RelayCommand(InstallUpdate, () => CanInstallUpdate && !IsInstallingUpdate);
        OpenReleasePageCommand = new RelayCommand(() => openReleasePage?.Invoke());
        _settings.Changed += OnSettingsChanged;
        Localizer.Instance.PropertyChanged += OnLanguageChanged;
        if (_updates is not null)
        {
            _updates.PropertyChanged += OnUpdatesChanged;
        }

        if (_installation is not null)
        {
            _installation.PropertyChanged += OnUpdatesChanged;
        }

        MicrophoneShortcut = new ShortcutOption(
            "Flyouts_MicHotkey", MicrophoneFlyoutViewModel.OnGlyph, () => _settings.Current.MicrophoneHotkey, keys => Apply(s => s.MicrophoneHotkey = keys));
        OutputShortcut = new ShortcutOption(
            "Shortcut_Output", AudioDeviceOption.HeadphonesGlyph, () => _settings.Current.OutputHotkey, keys => Apply(s => s.OutputHotkey = keys));
        StatsShortcut = new ShortcutOption(
            "Shortcut_Stats", "\uE9D2", () => _settings.Current.StatsHotkey, keys => Apply(s => s.StatsHotkey = keys));
        MixerShortcut = new ShortcutOption(
            "Shortcut_Mixer", "\uE767", () => _settings.Current.MixerHotkey, keys => Apply(s => s.MixerHotkey = keys));
        Shortcuts = [MicrophoneShortcut, MixerShortcut, StatsShortcut, OutputShortcut];

        RefreshStatsItems();
    }

    // ----- Updates -----

    public bool CheckForUpdates
    {
        get => _settings.Current.CheckForUpdates;
        set => Apply(s => s.CheckForUpdates = value);
    }

    public IAsyncRelayCommand CheckForUpdatesNowCommand { get; }

    /// <summary>Opens the latest release's page, where the installer is.</summary>
    public IRelayCommand OpenReleasePageCommand { get; }

    /// <summary>Downloads the update and runs its installer, which closes and restarts the app.</summary>
    public IRelayCommand InstallUpdateCommand { get; }

    public bool IsUpdateAvailable => _updates?.Status == UpdateStatus.Available;

    /// <summary>True when the app can install the update itself; a portable copy can't.</summary>
    public bool CanInstallUpdate => IsUpdateAvailable && _installation is not null;

    /// <summary>True when the user has to download the update.</summary>
    public bool MustDownloadUpdate => IsUpdateAvailable && _installation is null;

    public bool IsInstallingUpdate => _installation?.IsBusy == true;

    /// <summary>One line under the update switch saying what the last check found.</summary>
    public string UpdateStatusText => _installation?.State switch
    {
        UpdateInstallState.Downloading => Format("About_Updates_Downloading", _installingVersion, _installation.Percent),
        UpdateInstallState.Installing => Format("About_Updates_Installing", _installingVersion),
        UpdateInstallState.Failed when IsUpdateAvailable => Localizer.Instance.Get("About_Updates_InstallFailed"),
        _ => UpdateCheckText,
    };

    private string UpdateCheckText => _updates?.Status switch
    {
        UpdateStatus.Checking => Localizer.Instance.Get("About_Updates_Checking"),
        UpdateStatus.UpToDate => Localizer.Instance.Get("About_Updates_UpToDate"),
        UpdateStatus.Available => Format("About_Updates_Available", _updates.AvailableVersion),
        UpdateStatus.Failed => Localizer.Instance.Get("About_Updates_Failed"),
        _ => Localizer.Instance.Get("About_Updates_Description"),
    };

    private Task CheckForUpdatesNowAsync() => _updates?.CheckAsync() ?? Task.CompletedTask;

    private void InstallUpdate()
    {
        if (_installation is not null && _updates?.AvailableVersion is { } version)
        {
            _installingVersion = version;
            _ = _installation.InstallAsync(version);
        }
    }

    private static string Format(string key, params object?[] values) =>
        string.Format(Localizer.Instance.Culture, Localizer.Instance.Get(key), values);

    private void OnUpdatesChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(UpdateStatusText));
        OnPropertyChanged(nameof(IsUpdateAvailable));
        OnPropertyChanged(nameof(CanInstallUpdate));
        OnPropertyChanged(nameof(MustDownloadUpdate));
        OnPropertyChanged(nameof(IsInstallingUpdate));
        InstallUpdateCommand.NotifyCanExecuteChanged();
        CheckForUpdatesNowCommand.NotifyCanExecuteChanged();
    }

    private void OnLanguageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        RefreshStatsItems();
        RefreshShortcuts();
        OnPropertyChanged(nameof(UpdateStatusText));
    }

    // ----- Choices offered by the pickers -----

    public IReadOnlyList<string> Languages => Localizer.SupportedLanguages;

    public IReadOnlyList<AppTheme> Themes { get; } = Enum.GetValues<AppTheme>();

    public IReadOnlyList<BackdropKind> Backdrops { get; } = Enum.GetValues<BackdropKind>();

    public IReadOnlyList<FlyoutVerticalPosition> VerticalPositions { get; } = Enum.GetValues<FlyoutVerticalPosition>();

    public IReadOnlyList<FlyoutHorizontalPosition> HorizontalPositions { get; } = Enum.GetValues<FlyoutHorizontalPosition>();

    public IReadOnlyList<AnimationSpeed> AnimationSpeeds { get; } = Enum.GetValues<AnimationSpeed>();

    public IReadOnlyList<FlyoutPosition> FlyoutPositions { get; } = Enum.GetValues<FlyoutPosition>();

    public IReadOnlyList<FlyoutDisplay> Displays { get; } = Enum.GetValues<FlyoutDisplay>();

    public IReadOnlyList<TaskbarDisplay> TaskbarDisplays { get; } = Enum.GetValues<TaskbarDisplay>();

    public IReadOnlyList<VisualizerColorMode> VisualizerColorModes { get; } = Enum.GetValues<VisualizerColorMode>();

    public IReadOnlyList<VisualizerAlignment> VisualizerAlignments { get; } = Enum.GetValues<VisualizerAlignment>();

    public IReadOnlyList<MouseBrand> MouseBrands { get; } = Enum.GetValues<MouseBrand>();

    public double MaxTaskbarWidgetOffset => AppSettings.MaxTaskbarWidgetOffset;

    public double MinVisualizerBars => AppSettings.MinVisualizerBars;

    public double MaxVisualizerBars => AppSettings.MaxVisualizerBars;

    public double MinTimeoutSeconds => AppSettings.MinTimeoutMs / 1000.0;

    public double MaxTimeoutSeconds => AppSettings.MaxTimeoutMs / 1000.0;

    // ----- About -----

    public string AppVersion { get; }

    public string SettingsFilePath { get; }

    public IRelayCommand ResetToDefaultsCommand { get; }

    /// <summary>What went wrong, above <see cref="ErrorMessage"/>.</summary>
    public string ErrorTitle
    {
        get => _errorTitle;
        private set => SetProperty(ref _errorTitle, value);
    }

    /// <summary>The last error worth showing to the user, or null.</summary>
    public string? ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => !string.IsNullOrEmpty(_errorMessage);

    // ----- General -----

    public bool StartWithWindows
    {
        get => _settings.Current.StartWithWindows;
        set
        {
            if (value == _settings.Current.StartWithWindows)
            {
                return;
            }

            try
            {
                _startup.SetEnabled(value);
                ErrorMessage = null;
            }
            catch (Exception ex) when (IsExpectedStartupFailure(ex))
            {
                // Leave the stored setting alone and make the switch snap back.
                ErrorTitle = Localizer.Instance.Get("General_Error_Title");
                ErrorMessage = ex.Message;
                OnPropertyChanged();
                return;
            }

            Apply(s => s.StartWithWindows = value);
        }
    }

    public string Language
    {
        get => _settings.Current.Language;
        set
        {
            if (value is null)
            {
                // A picker reports null while its item list is being rebuilt; ignore it.
                return;
            }

            Apply(s => s.Language = value);
        }
    }

    public bool DisableInFullscreen
    {
        get => _settings.Current.DisableInFullscreen;
        set => Apply(s => s.DisableInFullscreen = value);
    }

    // ----- Appearance -----

    public AppTheme Theme
    {
        get => _settings.Current.Theme;
        set => Apply(s => s.Theme = value);
    }

    public BackdropKind Backdrop
    {
        get => _settings.Current.Backdrop;
        set
        {
            Apply(s => s.Backdrop = value);
            OnPropertyChanged(nameof(IsTranslucentBackdrop));
        }
    }

    /// <summary>The opacity slider is only used by the Translucent backdrop.</summary>
    public bool IsTranslucentBackdrop => _settings.Current.Backdrop == BackdropKind.Translucent;

    public double MinTranslucentOpacity => AppSettings.MinTranslucentOpacity;

    public double MaxTranslucentOpacity => AppSettings.MaxTranslucentOpacity;

    /// <summary>Background opacity in percent; a slider supplies it as a double.</summary>
    public double TranslucentOpacity
    {
        get => _settings.Current.TranslucentOpacity;
        set
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                OnPropertyChanged();
                return;
            }

            var percent = (int)Math.Round(
                Math.Clamp(value, AppSettings.MinTranslucentOpacity, AppSettings.MaxTranslucentOpacity),
                MidpointRounding.AwayFromZero);
            Apply(s => s.TranslucentOpacity = percent);
        }
    }

    public FlyoutVerticalPosition VerticalPosition
    {
        get => _settings.Current.VerticalPosition;
        set => Apply(s => s.VerticalPosition = value);
    }

    public FlyoutHorizontalPosition HorizontalPosition
    {
        get => _settings.Current.HorizontalPosition;
        set => Apply(s => s.HorizontalPosition = value);
    }

    public bool CompactLayout
    {
        get => _settings.Current.CompactLayout;
        set => Apply(s => s.CompactLayout = value);
    }

    public AnimationSpeed AnimationSpeed
    {
        get => _settings.Current.AnimationSpeed;
        set => Apply(s => s.AnimationSpeed = value);
    }

    public FlyoutDisplay Display
    {
        get => _settings.Current.Display;
        set => Apply(s => s.Display = value);
    }

    /// <summary>The flyout timeout in seconds; stored in milliseconds and clamped to the allowed range.</summary>
    public double TimeoutSeconds
    {
        get => _settings.Current.FlyoutTimeoutMs / 1000.0;
        set
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                OnPropertyChanged();
                return;
            }

            var clampedSeconds = Math.Clamp(value, MinTimeoutSeconds, MaxTimeoutSeconds);
            var milliseconds = (int)Math.Round(clampedSeconds * 1000.0, MidpointRounding.AwayFromZero);
            Apply(s => s.FlyoutTimeoutMs = milliseconds);
        }
    }

    // ----- Flyouts -----

    public bool MediaFlyoutEnabled
    {
        get => _settings.Current.MediaFlyoutEnabled;
        set => Apply(s => s.MediaFlyoutEnabled = value);
    }

    public bool VolumeFlyoutEnabled
    {
        get => _settings.Current.VolumeFlyoutEnabled;
        set => Apply(s => s.VolumeFlyoutEnabled = value);
    }

    public bool UpNextFlyoutEnabled
    {
        get => _settings.Current.UpNextFlyoutEnabled;
        set => Apply(s => s.UpNextFlyoutEnabled = value);
    }

    public bool LockKeysFlyoutEnabled
    {
        get => _settings.Current.LockKeysFlyoutEnabled;
        set => Apply(s => s.LockKeysFlyoutEnabled = value);
    }

    public bool TaskbarWidgetEnabled
    {
        get => _settings.Current.TaskbarWidgetEnabled;
        set => Apply(s => s.TaskbarWidgetEnabled = value);
    }

    public TaskbarDisplay TaskbarWidgetDisplay
    {
        get => _settings.Current.TaskbarWidgetDisplay;
        set => Apply(s => s.TaskbarWidgetDisplay = value);
    }

    public TaskbarDisplay TaskbarStatsDisplay
    {
        get => _settings.Current.TaskbarStatsDisplay;
        set => Apply(s => s.TaskbarStatsDisplay = value);
    }

    // ----- Shortcuts -----

    public ShortcutOption MicrophoneShortcut { get; }

    public ShortcutOption OutputShortcut { get; }

    public ShortcutOption StatsShortcut { get; }

    public ShortcutOption MixerShortcut { get; }

    /// <summary>All of them, in the order they are listed.</summary>
    public IReadOnlyList<ShortcutOption> Shortcuts { get; }

    /// <summary>The connected playback devices, each with a box for whether <see cref="OutputShortcut"/> switches to it.</summary>
    public ObservableCollection<OutputDeviceOption> OutputDevices { get; } = new();

    /// <summary>True when there is something to choose from.</summary>
    public bool HasOutputDevices => OutputDevices.Count > 1;

    /// <summary>Lists the playback devices as they are now.</summary>
    public async Task RefreshOutputDevicesAsync(IAudioDeviceService outputs)
    {
        ArgumentNullException.ThrowIfNull(outputs);
        ShowOutputDevices(await outputs.GetDevicesAsync());
    }

    private void ShowOutputDevices(IReadOnlyList<AudioDevice> devices)
    {
        var skipped = OutputFlyoutViewModel.ParseSkipped(_settings.Current.SkippedOutputDevices);
        OutputDevices.Clear();
        foreach (var device in devices)
        {
            OutputDevices.Add(new OutputDeviceOption(
                device,
                !skipped.Contains(device.Id),
                (id, included) => Apply(
                    s => s.SkippedOutputDevices = OutputFlyoutViewModel.SetSkipped(s.SkippedOutputDevices, id, !included),
                    nameof(OutputDevices))));
        }

        OnPropertyChanged(nameof(HasOutputDevices));
    }

    private void RefreshShortcuts()
    {
        foreach (var shortcut in Shortcuts)
        {
            shortcut.Refresh();
        }
    }

    public bool WidgetScrollsVolume
    {
        get => _settings.Current.WidgetScrollsVolume;
        set => Apply(s => s.WidgetScrollsVolume = value);
    }

    public bool ShowMutedMicrophone
    {
        get => _settings.Current.ShowMutedMicrophone;
        set => Apply(s => s.ShowMutedMicrophone = value);
    }

    public FlyoutPosition VolumePosition
    {
        get => _settings.Current.VolumePosition;
        set => Apply(s => s.VolumePosition = value);
    }

    public FlyoutPosition LockKeysPosition
    {
        get => _settings.Current.LockKeysPosition;
        set => Apply(s => s.LockKeysPosition = value);
    }

    public FlyoutPosition UpNextPosition
    {
        get => _settings.Current.UpNextPosition;
        set => Apply(s => s.UpNextPosition = value);
    }

    public bool ReplaceNativeVolumeOverlay
    {
        get => _settings.Current.ReplaceNativeVolumeOverlay;
        set => Apply(s => s.ReplaceNativeVolumeOverlay = value);
    }

    /// <summary>Distance of the taskbar widget from the left end of the taskbar; stored as a whole number.</summary>
    public double TaskbarWidgetOffset
    {
        get => _settings.Current.TaskbarWidgetOffset;
        set
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                OnPropertyChanged();
                return;
            }

            var offset = (int)Math.Round(Math.Clamp(value, 0, AppSettings.MaxTaskbarWidgetOffset), MidpointRounding.AwayFromZero);
            Apply(s => s.TaskbarWidgetOffset = offset);
        }
    }

    public bool TaskbarVisualizerEnabled
    {
        get => _settings.Current.TaskbarVisualizerEnabled;
        set => Apply(s => s.TaskbarVisualizerEnabled = value);
    }

    /// <summary>Number of visualizer bars; a slider supplies it as a double.</summary>
    public double VisualizerBarCount
    {
        get => _settings.Current.VisualizerBarCount;
        set
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                OnPropertyChanged();
                return;
            }

            var count = (int)Math.Round(
                Math.Clamp(value, AppSettings.MinVisualizerBars, AppSettings.MaxVisualizerBars),
                MidpointRounding.AwayFromZero);
            Apply(s => s.VisualizerBarCount = count);
        }
    }

    public VisualizerColorMode VisualizerColorMode
    {
        get => _settings.Current.VisualizerColorMode;
        set
        {
            Apply(s => s.VisualizerColorMode = value);
            OnPropertyChanged(nameof(IsCustomVisualizerColor));
        }
    }

    public VisualizerAlignment VisualizerAlignment
    {
        get => _settings.Current.VisualizerAlignment;
        set => Apply(s => s.VisualizerAlignment = value);
    }

    /// <summary>The custom colour box is only editable when the Custom mode is picked.</summary>
    public bool IsCustomVisualizerColor => _settings.Current.VisualizerColorMode == VisualizerColorMode.Custom;

    /// <summary>"#RRGGBB" or "#AARRGGBB"; anything else is rejected and the box shows the stored value again.</summary>
    public string VisualizerCustomColor
    {
        get => _settings.Current.VisualizerCustomColor;
        set
        {
            if (!AppSettings.IsValidHexColor(value))
            {
                OnPropertyChanged();
                return;
            }

            var color = value.Trim();
            Apply(s => s.VisualizerCustomColor = color);
        }
    }

    public void Dispose()
    {
        if (_bluetooth is not null)
        {
            _bluetooth.Changed -= OnBluetoothChanged;
        }

        _settings.Changed -= OnSettingsChanged;
        Localizer.Instance.PropertyChanged -= OnLanguageChanged;
        if (_updates is not null)
        {
            _updates.PropertyChanged -= OnUpdatesChanged;
        }

        if (_installation is not null)
        {
            _installation.PropertyChanged -= OnUpdatesChanged;
        }
    }

    /// <summary>
    /// Writes one change through to the settings service and announces the property.
    /// The notification is raised even when the stored value did not change, so a control
    /// showing an out-of-range value snaps back to what was actually stored.
    /// </summary>
    private void Apply(Action<AppSettings> mutate, [CallerMemberName] string? propertyName = null)
    {
        _applyingOwnChange = true;
        try
        {
            _settings.Update(mutate);
        }
        finally
        {
            _applyingOwnChange = false;
        }

        OnPropertyChanged(propertyName);
    }

    // ----- Backup -----

    /// <summary>What came of the last backup or restore; empty before one.</summary>
    public string BackupMessage
    {
        get => _backupMessage;
        private set
        {
            if (SetProperty(ref _backupMessage, value))
            {
                OnPropertyChanged(nameof(HasBackupMessage));
            }
        }
    }

    public bool HasBackupMessage => BackupMessage.Length > 0;

    /// <summary>Writes the settings to a file the user picked.</summary>
    public void SaveBackup(string path)
    {
        ErrorMessage = null;
        try
        {
            File.WriteAllText(path, SettingsService.Export(_settings.Current));
            BackupMessage = Format("Backup_Saved", Path.GetFileName(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            BackupMessage = string.Empty;
            ShowBackupError(ex.Message);
        }
    }

    /// <summary>Takes over the settings from a file the user picked. Leaves everything as it is when it holds none.</summary>
    public void RestoreBackup(string path)
    {
        ErrorMessage = null;
        BackupMessage = string.Empty;
        try
        {
            // A settings file has a few kilobytes. Don't read a film someone clicked by mistake.
            const int Largest = 1024 * 1024;
            var restored = new FileInfo(path).Length > Largest ? null : SettingsService.Import(File.ReadAllText(path));
            if (restored is null)
            {
                ShowBackupError(Localizer.Instance.Get("Backup_NotSettings"));
                return;
            }

            // These two are about this PC and this copy, not about how the user likes things.
            restored.StartWithWindows = _settings.Current.StartWithWindows;
            restored.LastAnnouncedUpdate = _settings.Current.LastAnnouncedUpdate;

            // Not an "own change": OnSettingsChanged refreshes every bound property.
            _settings.Replace(restored);
            BackupMessage = Format("Backup_Restored", Path.GetFileName(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            ShowBackupError(ex.Message);
        }
    }

    private void ShowBackupError(string message)
    {
        ErrorMessage = message;
        ErrorTitle = Localizer.Instance.Get("Backup_Failed");
    }

    private void ResetToDefaults()
    {
        ErrorMessage = null;

        try
        {
            _startup.SetEnabled(false);
        }
        catch (Exception ex) when (IsExpectedStartupFailure(ex))
        {
            ErrorTitle = Localizer.Instance.Get("General_Error_Title");
            ErrorMessage = ex.Message;
        }

        // Not an "own change": OnSettingsChanged refreshes every bound property.
        _settings.Replace(new AppSettings());
    }

    // ----- Taskbar stats -----

    public bool TaskbarStatsEnabled
    {
        get => _settings.Current.TaskbarStatsEnabled;
        set => Apply(s => s.TaskbarStatsEnabled = value);
    }

    public bool StatsShowApps
    {
        get => _settings.Current.StatsShowApps;
        set => Apply(s => s.StatsShowApps = value);
    }

    /// <summary>Key of the row that places every Bluetooth device at once.</summary>
    private const string AllBluetoothKey = "BLUETOOTH";

    /// <summary>The figures in the order the panel shows them, with their on/off settings.</summary>
    private static readonly (string Key, string Label, Func<AppSettings, bool> IsShown, Action<AppSettings, bool> SetShown)[] StatsFigures =
    [
        (StatsPlacement.CpuKey, "Stats_Cpu", s => s.StatsShowCpu, (s, on) => s.StatsShowCpu = on),
        (StatsPlacement.RamKey, "Stats_Ram", s => s.StatsShowRam, (s, on) => s.StatsShowRam = on),
        (StatsPlacement.GpuKey, "Stats_Gpu", s => s.StatsShowGpu, (s, on) => s.StatsShowGpu = on),
        (StatsPlacement.VramKey, "Stats_Vram", s => s.StatsShowVram, (s, on) => s.StatsShowVram = on),
        (StatsPlacement.GpuTemperatureKey, "Stats_GpuTemperature", s => s.StatsShowGpuTemperature, (s, on) => s.StatsShowGpuTemperature = on),
        (StatsPlacement.NetworkKey, "Stats_Network", s => s.StatsShowNetwork, (s, on) => s.StatsShowNetwork = on),
        (StatsPlacement.DiskKey, "Stats_Disk", s => s.StatsShowDisk, (s, on) => s.StatsShowDisk = on),
        (StatsPlacement.MouseKey, "Stats_MouseBattery", s => s.StatsShowMouseBattery, (s, on) => s.StatsShowMouseBattery = on),
        (AllBluetoothKey, "Stats_BluetoothBattery", s => s.StatsShowBluetoothBattery, (s, on) => s.StatsShowBluetoothBattery = on),
    ];

    /// <summary>
    /// What the stats panel can show, each off or on one of its two lines. While Bluetooth
    /// batteries are on, the connected devices follow, each with a place of its own.
    /// </summary>
    public ObservableCollection<StatsItemOption> StatsItems { get; } = new();

    private void RefreshStatsItems()
    {
        var settings = _settings.Current;
        var places = StatsPlacement.Parse(settings.StatsBatteryLines);
        var rows = new List<(string Key, string Name, bool IsDevice, StatsPlace Place)>();
        foreach (var figure in StatsFigures)
        {
            var place = !figure.IsShown(settings) ? StatsPlace.Off
                : figure.Key == AllBluetoothKey ? settings.StatsBatteryLine
                : StatsPlacement.PlaceOf(places, figure.Key, settings.StatsBatteryLine);
            rows.Add((figure.Key, Localizer.Instance.Get(figure.Label), false, place));
        }

        if (settings.StatsShowBluetoothBattery)
        {
            var hidden = BluetoothBattery.ParseIds(settings.HiddenBluetoothDevices);
            foreach (var device in _bluetooth?.Devices ?? [])
            {
                var place = hidden.Contains(device.Id) ? StatsPlace.Off : StatsPlacement.PlaceOf(places, device.Id, settings.StatsBatteryLine);
                rows.Add((device.Id, device.Name, true, place));
            }
        }

        // Keep the rows that are still right: replacing one would take the keyboard focus away from it.
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (i < StatsItems.Count && StatsItems[i].Key == row.Key)
            {
                StatsItems[i].Refresh(row.Name, row.Place);
                continue;
            }

            while (StatsItems.Count > i)
            {
                StatsItems.RemoveAt(i);
            }

            StatsItems.Add(new StatsItemOption(row.Key, row.Name, row.IsDevice, row.Place, SetStatsPlace));
        }

        while (StatsItems.Count > rows.Count)
        {
            StatsItems.RemoveAt(rows.Count);
        }
    }

    private void SetStatsPlace(string key, StatsPlace place)
    {
        Apply(
            s =>
            {
                if (key == AllBluetoothKey)
                {
                    SetAllBluetooth(s, place);
                }
                else if (Array.Find(StatsFigures, f => f.Key == key) is { Key: not null } figure)
                {
                    // Switched off, a figure keeps its line for when it comes back.
                    figure.SetShown(s, place != StatsPlace.Off);
                    if (place != StatsPlace.Off)
                    {
                        s.StatsBatteryLines = StatsPlacement.Set(s.StatsBatteryLines, key, place);
                    }
                }
                else
                {
                    // "Off" here only leaves a device out of the panel; its low battery warning stays.
                    s.StatsBatteryLines = StatsPlacement.Set(s.StatsBatteryLines, key, place);
                    if (place != StatsPlace.Off)
                    {
                        s.HiddenBluetoothDevices = BluetoothBattery.SetHidden(s.HiddenBluetoothDevices, key, hidden: false);
                    }
                }
            },
            nameof(StatsItems));
        RebuildBluetoothDevices();
    }

    private static void SetAllBluetooth(AppSettings settings, StatsPlace place)
    {
        settings.StatsShowBluetoothBattery = place != StatsPlace.Off;
        if (place == StatsPlace.Off || place == settings.StatsBatteryLine)
        {
            return;
        }

        // The mouse battery used to share this default; write its line down before changing it.
        var mouse = StatsPlacement.PlaceOf(StatsPlacement.Parse(settings.StatsBatteryLines), StatsPlacement.MouseKey, settings.StatsBatteryLine);
        settings.StatsBatteryLines = StatsPlacement.Set(StatsPlacement.WithoutDevices(settings.StatsBatteryLines), StatsPlacement.MouseKey, mouse);
        settings.StatsBatteryLine = place;
    }

    // ----- Bluetooth battery -----

    public bool BluetoothLowBatteryAlert
    {
        get => _settings.Current.BluetoothLowBatteryAlert;
        set => Apply(s => s.BluetoothLowBatteryAlert = value);
    }

    /// <summary>Level below which the low Bluetooth battery warning appears; a slider supplies it in steps of 5.</summary>
    public double BluetoothLowBatteryPercent
    {
        get => _settings.Current.BluetoothLowBatteryPercent;
        set
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                OnPropertyChanged();
                return;
            }

            var percent = (int)Math.Round(
                Math.Clamp(value, AppSettings.MinMouseLowBatteryPercent, AppSettings.MaxMouseLowBatteryPercent),
                MidpointRounding.AwayFromZero);
            Apply(s => s.BluetoothLowBatteryPercent = percent);
        }
    }

    /// <summary>Connected Bluetooth devices that report a battery, each with a box to show or hide it.</summary>
    public ObservableCollection<BluetoothDeviceOption> BluetoothDevices { get; } = new();

    /// <summary>True while at least one connected Bluetooth device reports a battery.</summary>
    public bool HasBluetoothDevices => BluetoothDevices.Count > 0;

    /// <summary>True while none does, to show a hint instead of an empty list.</summary>
    public bool HasNoBluetoothDevices => BluetoothDevices.Count == 0;

    /// <summary>Lists the devices <paramref name="source"/> reports, and keeps the list current.</summary>
    public void AttachBluetooth(IBluetoothBatterySource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (_bluetooth is not null)
        {
            _bluetooth.Changed -= OnBluetoothChanged;
        }

        _bluetooth = source;
        _bluetooth.Changed += OnBluetoothChanged;
        RebuildBluetoothDevices();
    }

    private void OnBluetoothChanged(object? sender, EventArgs e) => RebuildBluetoothDevices();

    private void RebuildBluetoothDevices()
    {
        var hidden = BluetoothBattery.ParseIds(_settings.Current.HiddenBluetoothDevices);
        var devices = _bluetooth?.Devices ?? [];
        BluetoothDevices.Clear();
        foreach (var device in devices)
        {
            BluetoothDevices.Add(new BluetoothDeviceOption(
                device,
                !hidden.Contains(device.Id),
                SetBluetoothDeviceShown));
        }

        OnPropertyChanged(nameof(HasBluetoothDevices));
        OnPropertyChanged(nameof(HasNoBluetoothDevices));
        RefreshStatsItems();
    }

    private void SetBluetoothDeviceShown(string id, bool shown)
    {
        Apply(s => s.HiddenBluetoothDevices = BluetoothBattery.SetHidden(s.HiddenBluetoothDevices, id, !shown), nameof(BluetoothDevices));
        RefreshStatsItems();
    }

    // ----- Mouse battery -----

    public bool MouseLowBatteryAlert
    {
        get => _settings.Current.MouseLowBatteryAlert;
        set => Apply(s => s.MouseLowBatteryAlert = value);
    }

    /// <summary>Which kind of wireless mouse to read the battery from.</summary>
    public MouseBrand MouseBrand
    {
        get => _settings.Current.MouseBrand;
        set => Apply(s => s.MouseBrand = value);
    }

    public double MinMouseLowBatteryPercent => AppSettings.MinMouseLowBatteryPercent;

    public double MaxMouseLowBatteryPercent => AppSettings.MaxMouseLowBatteryPercent;

    /// <summary>Level below which the low mouse battery warning appears; a slider supplies it in steps of 5.</summary>
    public double MouseLowBatteryPercent
    {
        get => _settings.Current.MouseLowBatteryPercent;
        set
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                OnPropertyChanged();
                return;
            }

            var percent = (int)Math.Round(
                Math.Clamp(value, AppSettings.MinMouseLowBatteryPercent, AppSettings.MaxMouseLowBatteryPercent),
                MidpointRounding.AwayFromZero);
            Apply(s => s.MouseLowBatteryPercent = percent);
        }
    }

    public double MinStatsIntervalSeconds => AppSettings.MinStatsIntervalMs / 1000.0;

    public double MaxStatsIntervalSeconds => AppSettings.MaxStatsIntervalMs / 1000.0;

    /// <summary>How often the taskbar stats refresh, in seconds; a slider supplies it in half-second steps.</summary>
    public double StatsIntervalSeconds
    {
        get => _settings.Current.StatsIntervalMs / 1000.0;
        set
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                OnPropertyChanged();
                return;
            }

            var ms = (int)Math.Round(
                Math.Clamp(value * 1000, AppSettings.MinStatsIntervalMs, AppSettings.MaxStatsIntervalMs),
                MidpointRounding.AwayFromZero);
            Apply(s => s.StatsIntervalMs = ms);
        }
    }

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        if (_applyingOwnChange)
        {
            return;
        }

        // An empty property name tells bindings that every property may have changed.
        OnPropertyChanged(string.Empty);
        if (e.Previous.HiddenBluetoothDevices != e.Current.HiddenBluetoothDevices)
        {
            RebuildBluetoothDevices();
        }

        RefreshStatsItems();
        RefreshShortcuts();
    }

    private static bool IsExpectedStartupFailure(Exception ex)
    {
        return ex is UnauthorizedAccessException
            or System.Security.SecurityException
            or IOException
            or InvalidOperationException;
    }
}
