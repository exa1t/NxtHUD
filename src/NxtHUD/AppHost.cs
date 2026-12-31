using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using NxtHUD.Core.Audio;
using NxtHUD.Core.Flyouts;
using NxtHUD.Core.Input;
using NxtHUD.Core.Localization;
using NxtHUD.Core.Media;
using NxtHUD.Core.Migration;
using NxtHUD.Core.Settings;
using NxtHUD.Core.Updates;
using NxtHUD.Core.ViewModels;
using NxtHUD.Interop;
using NxtHUD.Services;
using NxtHUD.Services.MouseBattery;
using NxtHUD.Views;

namespace NxtHUD;

/// <summary>
/// The composition root: creates the app's long-lived services, wires them together and
/// tears them down again. There is deliberately no DI container; a handful of objects with
/// explicit lifetimes keeps start-up fast and memory low for something that sits in the tray.
/// </summary>
internal sealed class AppHost : IDisposable
{
    /// <summary>First Windows build whose window manager offers Mica and Acrylic to any window (11 22H2).</summary>
    private const int FirstBuildWithSystemBackdrops = 22621;

    /// <summary>How long Windows needs to apply a key press before its effect can be read back.</summary>
    private static readonly TimeSpan KeySettleDelay = TimeSpan.FromMilliseconds(50);

    private readonly Application _app;
    private readonly bool _startedAtSignIn;
    private readonly FlyoutCoordinator _coordinator;
    private readonly FlyoutPresenter[] _presenters;
    /// <summary>The first update check waits until start-up (and sign-in) has settled.</summary>
    private static readonly TimeSpan FirstUpdateCheckDelay = TimeSpan.FromSeconds(30);

    /// <summary>How often to look for a playback device while the volume keys are left to Windows for lack of one.</summary>
    private static readonly TimeSpan VolumeRetryInterval = TimeSpan.FromSeconds(5);

    /// <summary>Longest wait before taking the volume keys back after changing the volume failed.</summary>
    private static readonly TimeSpan LongestVolumeRetry = TimeSpan.FromMinutes(5);

    /// <summary>How often to look whether the microphone was muted or unmuted elsewhere, while that is shown.</summary>
    private static readonly TimeSpan MicrophoneInterval = TimeSpan.FromSeconds(2);

    /// <summary>How long a volume key may take before Windows gets the keys back.</summary>
    private static readonly TimeSpan VolumeKeyPatience = TimeSpan.FromSeconds(1);

    /// <summary>How often to try a settings file again that could not be read at start-up.</summary>
    private static readonly TimeSpan SettingsRetryInterval = TimeSpan.FromSeconds(5);

    private readonly GitHubReleaseSource _releaseSource;
    private readonly UpdateSetup _updateSetup;
    private readonly UpdateSchedule _updateSchedule = new();
    private readonly DispatcherTimer _updateTimer;
    private readonly DispatcherTimer _volumeRetryTimer;
    private readonly DispatcherTimer _settingsRetryTimer;
    private readonly AudioWorker _audioWorker = new();
    private readonly AudioDeviceService _outputs;

    /// <summary>The system volume has a worker of its own, so that nothing holds up the volume keys.</summary>
    private readonly AudioWorker _volumeWorker = new();

    /// <summary>Whether the app can change the volume; until it is known, the keys stay with Windows.</summary>
    private bool _volumeWorks;
    private bool _volumeKeysLost;

    /// <summary>What each shortcut in the settings does, and where its keys are stored.</summary>
    private readonly (ShortcutOption Option, Func<AppSettings, string> Keys, HotkeyService Service)[] _shortcuts;
    private readonly DispatcherTimer _microphoneTimer;

    private TimeSpan _nextVolumeRetry = VolumeRetryInterval;
    private SettingsWindow? _settingsWindow;
    private bool _disposed;

    public AppHost(Application app, IReadOnlyList<string> args)
    {
        _app = app;
        _startedAtSignIn = args.Contains(AppInfo.AutostartArgument, StringComparer.OrdinalIgnoreCase);

        var dispatcher = app.Dispatcher;

        Settings = new SettingsService(AppInfo.SettingsPath);
        Startup = new StartupService(AppInfo.Name, AppInfo.GetAutostartCommand());
        Theme = new ThemeService(Settings, dispatcher);
        Tray = new TrayIconService();
        _releaseSource = new GitHubReleaseSource();
        Updates = new UpdateChecker(_releaseSource, AppInfo.Version);
        _updateTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = FirstUpdateCheckDelay };
        _volumeRetryTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher);
        _volumeRetryTimer.Tick += OnVolumeRetryTimerTick;
        _settingsRetryTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = SettingsRetryInterval };
        _settingsRetryTimer.Tick += OnSettingsRetryTimerTick;
        _updateSetup = new UpdateSetup(StartsWithWindows);
        UpdateInstallation = UpdateSetup.IsInstalled()
            ? new UpdateInstallation(_updateSetup.DownloadAsync, _updateSetup.RunAsync)
            : null;
        SettingsViewModel = new SettingsViewModel(Settings, Startup, AppInfo.Version, AppInfo.SettingsPath, Updates, OpenReleasePage, UpdateInstallation);

        Media = new SmtcMediaService(dispatcher);
        Volume = new CoreAudioVolumeService(_volumeWorker);

        // Windows sends the media keys to the player it considers current. Once the user has picked
        // another one, the keys should go there too.
        KeyboardHook = new KeyboardHookService(dispatcher) { TakesMediaKeys = () => Media.IsFollowingPreferred };

        Func<bool> isFullscreen = FullscreenDetector.IsFullscreenAppActive;

        MediaFlyout = new MediaFlyoutViewModel(Media, Settings, new DispatcherDelayTimer(dispatcher), null, isFullscreen);
        Microphone = new MicrophoneFlyoutViewModel(
            new CoreAudioMicrophoneService(_volumeWorker),
            Settings,
            new DispatcherDelayTimer(dispatcher),
            Localizer.Instance,
            isFullscreen);
        _microphoneTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = MicrophoneInterval };
        _outputs = new AudioDeviceService(_audioWorker, CoreAudio.DataFlowRender);
        OutputFlyout = new OutputFlyoutViewModel(_outputs, Settings, new DispatcherDelayTimer(dispatcher), Localizer.Instance, isFullscreen);
        _shortcuts =
        [
            (SettingsViewModel.MicrophoneShortcut, s => s.MicrophoneHotkey, new HotkeyService(() => _ = Microphone.ToggleAsync(showFlyout: true))),
            (SettingsViewModel.OutputShortcut, s => s.OutputHotkey, new HotkeyService(() => _ = OutputFlyout.SwitchAsync())),
            (SettingsViewModel.StatsShortcut, s => s.StatsHotkey, new HotkeyService(() => StatsFlyout!.Toggle())),
            (SettingsViewModel.MixerShortcut, s => s.MixerHotkey, new HotkeyService(() => _ = VolumeFlyout!.ToggleMixerFlyoutAsync())),
        ];
        VolumeFlyout = new VolumeFlyoutViewModel(Volume, Settings, new DispatcherDelayTimer(dispatcher), isFullscreen, new CoreAudioMixerService(_audioWorker), _outputs, new AudioDeviceService(_audioWorker, CoreAudio.DataFlowCapture), Microphone);
        LockKeysFlyout = new LockKeysFlyoutViewModel(
            IsLockKeyOn,
            Settings,
            new DispatcherDelayTimer(dispatcher),
            Localizer.Instance,
            isFullscreen);
        UpNextFlyout = new UpNextFlyoutViewModel(
            Media,
            Settings,
            new DispatcherDelayTimer(dispatcher),
            () => MediaFlyout.IsVisible,
            isFullscreen);

        MouseBattery = new MouseBatterySource(dispatcher, () => Settings.Current.MouseBrand);
        BluetoothBattery = new BluetoothBatterySource(dispatcher);
        ReceiverMouseBattery = new NxtHUD.Core.Devices.ReceiverMouseBatterySource(MouseBattery, BluetoothBattery);
        BatteryUse = new BatteryUseService(Path.Combine(AppInfo.DataDirectory, "battery-use.json"), MouseBattery, BluetoothBattery, dispatcher);
        SettingsViewModel.AttachBluetooth(BluetoothBattery);
        MouseBatteryFlyout = new MouseBatteryFlyoutViewModel(
            ReceiverMouseBattery,
            Settings,
            new DispatcherDelayTimer(dispatcher),
            Localizer.Instance,
            isFullscreen,
            BluetoothBattery,
            new DispatcherDelayTimer(dispatcher),
            BatteryUse);

        Stats = new SystemStatsSource(dispatcher);
        StatsFlyout = new StatsFlyoutViewModel(
            Settings,
            Stats,
            new DispatcherDelayTimer(dispatcher),
            OpenTaskManager,
            Localizer.Instance,
            () => TimeSpan.FromMilliseconds(Environment.TickCount64),
            ReceiverMouseBattery,
            BluetoothBattery,
            BatteryUse);

        _coordinator = new FlyoutCoordinator(MediaFlyout, VolumeFlyout, LockKeysFlyout, UpNextFlyout, MouseBatteryFlyout, Microphone, OutputFlyout, StatsFlyout);
        _presenters = new[]
        {
            new FlyoutPresenter(MediaFlyout, () => new MediaFlyoutWindow(MediaFlyout, CreateFlyoutContext())),
            new FlyoutPresenter(VolumeFlyout, () => new VolumeFlyoutWindow(VolumeFlyout, CreateFlyoutContext())),
            new FlyoutPresenter(LockKeysFlyout, () => new LockKeysFlyoutWindow(LockKeysFlyout, CreateFlyoutContext())),
            new FlyoutPresenter(Microphone, () => new MicrophoneFlyoutWindow(Microphone, CreateFlyoutContext())),
            new FlyoutPresenter(OutputFlyout, () => new OutputFlyoutWindow(OutputFlyout, CreateFlyoutContext())),
            new FlyoutPresenter(UpNextFlyout, () => new UpNextFlyoutWindow(UpNextFlyout, CreateFlyoutContext())),
            new FlyoutPresenter(MouseBatteryFlyout, () => new MouseBatteryFlyoutWindow(MouseBatteryFlyout, CreateFlyoutContext())),
            new FlyoutPresenter(StatsFlyout, () => new StatsFlyoutWindow(StatsFlyout, CreateFlyoutContext())),
        };

        Spectrum = new LoopbackSpectrumSource(dispatcher);
        TaskbarWidget = new TaskbarWidgetViewModel(Media, Settings, MediaFlyout.ToggleAtPointer, Spectrum, steps => _ = VolumeFlyout.ScrollAsync(steps));

        TaskbarStats = new TaskbarStatsViewModel(Settings, Stats, StatsFlyout.ToggleAtPointer, ReceiverMouseBattery, BluetoothBattery, Microphone);
        TaskbarPanels = new TaskbarPanels(TaskbarWidget, TaskbarStats, Settings, dispatcher);
        DisplayWake = new DisplayWakeWatcher(dispatcher);
    }

    public SettingsService Settings { get; }

    public StartupService Startup { get; }

    public ThemeService Theme { get; }

    public TrayIconService Tray { get; }

    public SettingsViewModel SettingsViewModel { get; }

    public SmtcMediaService Media { get; }

    public CoreAudioVolumeService Volume { get; }

    public KeyboardHookService KeyboardHook { get; }

    public MediaFlyoutViewModel MediaFlyout { get; }

    public VolumeFlyoutViewModel VolumeFlyout { get; }

    public LockKeysFlyoutViewModel LockKeysFlyout { get; }

    /// <summary>Whether the microphone is muted, for the flyout, the mixer, the taskbar and the tray menu.</summary>
    public MicrophoneFlyoutViewModel Microphone { get; }

    /// <summary>Switches to the next playback device, and says which one it is.</summary>
    public OutputFlyoutViewModel OutputFlyout { get; }

    public UpNextFlyoutViewModel UpNextFlyout { get; }

    /// <summary>Battery of a supported wireless mouse, for the stats panel and the low battery warning.</summary>
    internal MouseBatterySource MouseBattery { get; }

    /// <summary>The receiver's mouse battery as shown: hidden while a Bluetooth mouse is connected.</summary>
    internal NxtHUD.Core.Devices.ReceiverMouseBatterySource ReceiverMouseBattery { get; }

    /// <summary>Battery levels of connected Bluetooth devices, for the stats panel, the warning and settings.</summary>
    internal BluetoothBatterySource BluetoothBattery { get; }

    /// <summary>Learns how long the batteries last.</summary>
    internal BatteryUseService BatteryUse { get; }

    public MouseBatteryFlyoutViewModel MouseBatteryFlyout { get; }

    /// <summary>Graphs of the last few minutes, which a click on the taskbar stats opens.</summary>
    public StatsFlyoutViewModel StatsFlyout { get; }

    /// <summary>Audio levels for the taskbar visualizer.</summary>
    internal LoopbackSpectrumSource Spectrum { get; }

    public TaskbarWidgetViewModel TaskbarWidget { get; }

    /// <summary>CPU, memory, GPU, network and disk figures for the stats panel.</summary>
    internal SystemStatsSource Stats { get; }

    public TaskbarStatsViewModel TaskbarStats { get; }

    /// <summary>The widget and the stats panel on every taskbar that has them.</summary>
    internal TaskbarPanels TaskbarPanels { get; }

    /// <summary>Looks for a newer release on GitHub.</summary>
    internal UpdateChecker Updates { get; }

    /// <summary>Installs that release; null when this copy can't (a portable one).</summary>
    internal UpdateInstallation? UpdateInstallation { get; }

    /// <summary>Asks the taskbar windows to rebuild after waking from sleep or a display change.</summary>
    internal DisplayWakeWatcher DisplayWake { get; }

    public void Start()
    {
        // Before anything reads the settings or the Run key: bring a user of the old NxtFlyout across.
        MigrateFromNxtFlyout();

        var loadResult = Settings.Load();
        Settings.SaveFailed += OnSettingsSaveFailed;
        Log.Info($"{AppInfo.Name} {AppInfo.Version} starting on Windows build {Environment.OSVersion.Version.Build} (settings: {loadResult}).");

        Localizer.Instance.SetLanguage(Settings.Current.Language);
        SyncStartupRegistration();
        Theme.Start();

        Settings.Changed += OnSettingsChanged;
        Tray.OpenSettingsRequested += OnOpenSettingsRequested;
        Tray.MixerRequested += OnMixerRequested;
        Tray.QuitRequested += OnQuitRequested;
        Tray.Show();

        KeyboardHook.MediaKeyPressed += OnMediaKeyPressed;
        KeyboardHook.VolumeKeyPressed += OnVolumeKeyPressed;
        KeyboardHook.LockKeyPressed += OnLockKeyPressed;
        UpdateKeyboardHook();
        _ = CheckVolumeAsync();

        Microphone.PropertyChanged += OnMicrophoneChanged;
        Tray.MicrophoneRequested += OnMicrophoneRequested;
        Tray.MenuOpening += OnTrayMenuOpening;
        _microphoneTimer.Tick += OnMicrophoneTimerTick;
        HotkeyBox.PickingChanged += OnShortcutPickingChanged;
        UpdateShortcuts();
        _ = Microphone.RefreshAsync();

        TaskbarPanels.Start();
        BatteryUse.Start();
        UpdateMouseBattery();
        UpdateBluetoothBattery();
        DisplayWake.RebuildRequested += OnRebuildTaskbarWindows;
        DisplayWake.Start();

        Tray.CanInstallUpdates = UpdateInstallation is not null;
        Tray.UpdateRequested += OnUpdateRequested;
        Tray.UpdateNoticeClicked += OnUpdateNoticeClicked;
        if (UpdateInstallation is not null)
        {
            UpdateInstallation.PropertyChanged += OnUpdateInstallationChanged;
        }

        Updates.PropertyChanged += OnUpdateStatusChanged;
        _updateTimer.Tick += OnUpdateTimerTick;
        _updateTimer.Start();

        Media.PreferredAppId = Settings.Current.PinnedMediaSessionId;
        _ = StartMediaAsync();

        if (UpdateSetup.JustUpdated())
        {
            Log.Info($"Updated to {AppInfo.Version}.");
            Tray.ShowUpdatedNotice(AppInfo.Version);
        }

        if (loadResult == SettingsLoadResult.Unreadable)
        {
            Log.Error("The settings file could not be read; using defaults until it can be.");
            _settingsRetryTimer.Start();
        }

        if (loadResult == SettingsLoadResult.CreatedDefaults)
        {
            // First run: write the defaults so the file exists, and show the user where the app lives.
            TrySaveSettings();

            if (!_startedAtSignIn)
            {
                ShowSettings();
            }
        }
    }

    /// <summary>Opens the settings window, or brings it forward if it is already open.</summary>
    public void ShowSettings()
    {
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow();
            _settingsWindow.Closed += OnSettingsWindowClosed;
            _app.MainWindow = _settingsWindow;

            // Once before showing, so the window opens with the right backdrop,
            // and once after, when it has a handle the light/dark frame can be applied to.
            Theme.ApplyTo(_settingsWindow);
            _settingsWindow.Show();
            Theme.ApplyTo(_settingsWindow);

            UpdateBluetoothBattery();
            BluetoothBattery.ReadSoon();
            _ = SettingsViewModel.RefreshOutputDevicesAsync(_outputs);
        }

        if (_settingsWindow.WindowState == WindowState.Minimized)
        {
            _settingsWindow.WindowState = WindowState.Normal;
        }

        _settingsWindow.Activate();

        // Activate() alone can be refused when another app owns the foreground
        // (for example when a second launch asked for this); a topmost blip gets past that.
        _settingsWindow.Topmost = true;
        _settingsWindow.Topmost = false;
    }

    /// <summary>Writes pending settings changes now; failures are logged, not thrown.</summary>
    public void TryFlushSettings()
    {
        try
        {
            Settings.RetryLoad();
            Settings.Flush();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Saving settings failed.", ex);
        }
    }

    private void OnRebuildTaskbarWindows(object? sender, EventArgs e)
    {
        TaskbarPanels.Rebuild();

        // Flyout windows are kept between shows; build them again too.
        foreach (var presenter in _presenters)
        {
            presenter.Refresh();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        Settings.Changed -= OnSettingsChanged;
        Settings.SaveFailed -= OnSettingsSaveFailed;
        Tray.OpenSettingsRequested -= OnOpenSettingsRequested;
        Tray.MixerRequested -= OnMixerRequested;
        Tray.QuitRequested -= OnQuitRequested;
        KeyboardHook.MediaKeyPressed -= OnMediaKeyPressed;
        KeyboardHook.VolumeKeyPressed -= OnVolumeKeyPressed;
        KeyboardHook.LockKeyPressed -= OnLockKeyPressed;

        // Unhook first: the volume keys must work normally again the moment the app stops handling them.
        KeyboardHook.Dispose();
        HotkeyBox.PickingChanged -= OnShortcutPickingChanged;
        foreach (var shortcut in _shortcuts)
        {
            shortcut.Service.Dispose();
        }

        _microphoneTimer.Stop();
        _microphoneTimer.Tick -= OnMicrophoneTimerTick;
        Microphone.PropertyChanged -= OnMicrophoneChanged;
        Tray.MicrophoneRequested -= OnMicrophoneRequested;
        Tray.MenuOpening -= OnTrayMenuOpening;

        _volumeRetryTimer.Stop();
        _volumeRetryTimer.Tick -= OnVolumeRetryTimerTick;
        _settingsRetryTimer.Stop();
        _settingsRetryTimer.Tick -= OnSettingsRetryTimerTick;
        _updateTimer.Stop();
        _updateTimer.Tick -= OnUpdateTimerTick;
        Updates.PropertyChanged -= OnUpdateStatusChanged;
        Tray.UpdateRequested -= OnUpdateRequested;
        Tray.UpdateNoticeClicked -= OnUpdateNoticeClicked;
        if (UpdateInstallation is not null)
        {
            UpdateInstallation.PropertyChanged -= OnUpdateInstallationChanged;
        }

        _releaseSource.Dispose();
        _updateSetup.Dispose();

        DisplayWake.RebuildRequested -= OnRebuildTaskbarWindows;
        DisplayWake.Dispose();
        TaskbarPanels.Dispose();
        TaskbarStats.Dispose();
        Stats.Dispose();
        BatteryUse.Dispose();
        ReceiverMouseBattery.Dispose();
        MouseBattery.Dispose();
        BluetoothBattery.Dispose();
        TaskbarWidget.Dispose();
        Spectrum.Dispose();

        foreach (var presenter in _presenters)
        {
            presenter.Dispose();
        }

        _coordinator.Dispose();

        if (_settingsWindow is not null)
        {
            _settingsWindow.Closed -= OnSettingsWindowClosed;
            _settingsWindow.Close();
            _settingsWindow = null;
        }

        MediaFlyout.Dispose();
        VolumeFlyout.Dispose();
        _audioWorker.Dispose();
        _volumeWorker.Dispose();
        LockKeysFlyout.Dispose();
        Microphone.Dispose();
        OutputFlyout.Dispose();
        UpNextFlyout.Dispose();
        MouseBatteryFlyout.Dispose();
        StatsFlyout.Dispose();
        Media.Dispose();

        Tray.Dispose();
        Theme.Dispose();
        SettingsViewModel.Dispose();

        // Flushes pending changes; a failure is reported through SaveFailed, which is already unhooked,
        // so flush explicitly first to get it into the log.
        TryFlushSettings();
        Settings.Dispose();
    }

    private void TrySaveSettings()
    {
        try
        {
            Settings.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Creating the settings file failed.", ex);
        }
    }

    /// <summary>
    /// The registry, not the settings file, is the truth for start-with-Windows: the user can
    /// switch the entry off in Task Manager while the app is not looking.
    /// </summary>
    /// <summary>
    /// The app used to be called NxtFlyout: copy its settings from %AppData%\NxtFlyout and move
    /// its start-with-Windows entry to the new name. Never stops the app from starting.
    /// </summary>
    private static void MigrateFromNxtFlyout()
    {
        try
        {
            var migration = new LegacyMigration(new MigrationFileSystem(), new StartupRegistry(), Log.Info);
            var legacyDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                LegacyMigration.LegacyName);

            migration.MigrateSettings(legacyDirectory, AppInfo.DataDirectory);
            migration.MigrateAutostart(AppInfo.Name, AppInfo.GetAutostartCommand());
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            // For example the path of the running executable is unknown.
            Log.Error("Migrating from NxtFlyout failed; continuing without it.", ex);
        }
    }

    private void SyncStartupRegistration()
    {
        try
        {
            var enabled = Startup.IsEnabled();
            if (enabled)
            {
                Startup.RefreshCommandIfRegistered();
            }

            if (enabled != Settings.Current.StartWithWindows)
            {
                Settings.Update(s => s.StartWithWindows = enabled);
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Log.Error("Reading the start-with-Windows registration failed.", ex);
        }
    }

    // ----- Flyouts -----

    /// <summary>
    /// Whether flyouts are drawn on a real Mica/Acrylic material. That needs the backdrop
    /// setting to ask for one and a Windows version that can supply it; otherwise flyouts
    /// fall back to a solid themed card.
    /// </summary>
    private static bool ShouldUseSystemBackdrop(AppSettings settings)
    {
        return settings.Backdrop is BackdropKind.Mica or BackdropKind.Acrylic
            && Environment.OSVersion.Version.Build >= FirstBuildWithSystemBackdrops;
    }

    private FlyoutWindowContext CreateFlyoutContext()
    {
        return new FlyoutWindowContext(Settings, () => Theme.IsDark, ShouldUseSystemBackdrop(Settings.Current));
    }

    /// <summary>Connects to the system media controls. The app works without them, minus the media features.</summary>
    private async Task StartMediaAsync()
    {
        try
        {
            await Media.StartAsync();
        }
        catch (Exception ex)
        {
            Log.Error("Connecting to the system media controls failed.", ex);
        }
    }

    /// <summary>
    /// Installs the keyboard hook only while a flyout that needs it is switched on, and decides
    /// whether the app takes over the volume keys.
    /// </summary>
    private void UpdateKeyboardHook()
    {
        var settings = Settings.Current;
        var needed = settings.MediaFlyoutEnabled
            || settings.VolumeFlyoutEnabled
            || settings.LockKeysFlyoutEnabled
            || settings.PinnedMediaSessionId is not null;

        // Only take the volume keys away from Windows if the app can actually change the volume.
        var wanted = settings.VolumeFlyoutEnabled && settings.ReplaceNativeVolumeOverlay;
        KeyboardHook.SuppressVolumeKeys = wanted && _volumeWorks;
        if (!wanted)
        {
            _volumeRetryTimer.Stop();
        }
        else if (!_volumeWorks && !_volumeRetryTimer.IsEnabled)
        {
            RetryVolumeKeysIn(VolumeRetryInterval);
        }

        try
        {
            if (needed && !KeyboardHook.IsRunning)
            {
                KeyboardHook.Start();
            }
            else if (!needed && KeyboardHook.IsRunning)
            {
                KeyboardHook.Stop();
            }
        }
        catch (Win32Exception ex)
        {
            Log.Error("Installing the keyboard hook failed.", ex);
        }
    }

    private void RetryVolumeKeysIn(TimeSpan delay)
    {
        _volumeRetryTimer.Stop();
        _volumeRetryTimer.Interval = delay;
        _volumeRetryTimer.Start();
    }

    /// <summary>Takes the volume keys over again once there is a playback device whose volume can be read.</summary>
    private void OnVolumeRetryTimerTick(object? sender, EventArgs e)
    {
        _volumeRetryTimer.Stop();
        _ = CheckVolumeAsync();
    }

    /// <summary>Finds out whether the volume can be read, and takes the volume keys over if so.</summary>
    private async Task CheckVolumeAsync()
    {
        try
        {
            var works = await Volume.GetStateAsync() is not null;
            if (_disposed)
            {
                return;
            }

            _volumeWorks = works;
            var hadKeys = KeyboardHook.SuppressVolumeKeys;
            UpdateKeyboardHook();
            if (_volumeKeysLost && KeyboardHook.SuppressVolumeKeys && !hadKeys)
            {
                _volumeKeysLost = false;
                Log.Info("The volume can be changed again; took the volume keys back from Windows.");
            }
        }
        catch (Exception ex)
        {
            Log.Error("Checking the volume failed.", ex);
        }
    }

    private void OnMediaKeyPressed(object? sender, MediaKeyPress press)
    {
        if (press.IsTaken)
        {
            // Failures are logged by the service; there is nothing to wait for here.
            _ = press.Key switch
            {
                MediaKey.Next => Media.SkipNextAsync(),
                MediaKey.Previous => Media.SkipPreviousAsync(),
                MediaKey.Stop => Media.StopAsync(),
                _ => Media.TogglePlayPauseAsync(),
            };
        }

        MediaFlyout.OnMediaKeyPressed(press.Key);
    }

    private async void OnVolumeKeyPressed(object? sender, VolumeKey key)
    {
        try
        {
            VolumeState? state;
            if (KeyboardHook.SuppressVolumeKeys)
            {
                // Windows never saw the key, so the app applies it.
                var change = key switch
                {
                    VolumeKey.Up => Volume.StepUpAsync(),
                    VolumeKey.Down => Volume.StepDownAsync(),
                    _ => Volume.ToggleMuteAsync(),
                };

                // A device that is waking up can keep Windows busy for many seconds.
                state = await Task.WhenAny(change, Task.Delay(VolumeKeyPatience)) == change ? await change : null;
                if (state is not null)
                {
                    _nextVolumeRetry = VolumeRetryInterval;
                }
                else if (!_disposed && KeyboardHook.SuppressVolumeKeys)
                {
                    // Never leave the user with dead volume keys: hand them back to Windows.
                    _volumeWorks = false;
                    _volumeKeysLost = true;
                    KeyboardHook.SuppressVolumeKeys = false;
                    Log.Error("Changing the volume failed or took too long; the volume keys were handed back to Windows for now.");

                    // Wait longer each time, or a device that never works would eat a key press every few seconds.
                    RetryVolumeKeysIn(_nextVolumeRetry);
                    _nextVolumeRetry = _nextVolumeRetry * 2 < LongestVolumeRetry ? _nextVolumeRetry * 2 : LongestVolumeRetry;
                }
            }
            else
            {
                await Task.Delay(KeySettleDelay);
                var reading = Volume.GetStateAsync();
                state = await Task.WhenAny(reading, Task.Delay(VolumeKeyPatience)) == reading ? await reading : null;
            }

            if (!_disposed)
            {
                VolumeFlyout.OnVolumeKeyHandled(state);
            }
        }
        catch (Exception ex)
        {
            Log.Error("Handling a volume key failed.", ex);
        }
    }

    private async void OnLockKeyPressed(object? sender, LockKey key)
    {
        try
        {
            // The hook runs before Windows flips the key's state.
            await Task.Delay(KeySettleDelay);

            if (!_disposed)
            {
                LockKeysFlyout.OnLockKeyPressed(key);
            }
        }
        catch (Exception ex)
        {
            Log.Error("Handling a lock key failed.", ex);
        }
    }

    /// <summary>The low bit of GetKeyState is the toggle state of a lock key.</summary>
    private static bool IsLockKeyOn(LockKey key)
    {
        return (NativeMethods.GetKeyState(SystemKeyMap.ToVirtualKey(key)) & 1) != 0;
    }

    // ----- Microphone -----

    /// <summary>
    /// Puts the shortcuts from the settings to work, and tells the settings which of them are taken.
    /// While the user picks keys none of them works, or pressing one would do its job instead of
    /// ending up in the box; they are only tried out then.
    /// </summary>
    private void UpdateShortcuts()
    {
        // All of them first: keys that move from one shortcut to another have to be free again.
        foreach (var (_, keys, service) in _shortcuts)
        {
            service.Release(unless: Hotkey.Parse(keys(Settings.Current)));
        }

        foreach (var (option, keys, service) in _shortcuts)
        {
            // Two of the app's own with the same keys: say so at both, whichever the user is looking at.
            var wanted = keys(Settings.Current);
            var works = service.Set(Hotkey.Parse(wanted));
            option.IsTaken = !works || (wanted.Length > 0 && _shortcuts.Count(other => other.Keys(Settings.Current) == wanted) > 1);
        }

        if (HotkeyBox.IsPicking)
        {
            foreach (var (_, _, service) in _shortcuts)
            {
                service.Release();
            }
        }

        UpdateMicrophoneTimer();
    }

    private void OnShortcutPickingChanged(object? sender, EventArgs e) => UpdateShortcuts();

    /// <summary>Other apps can mute it too. Only looks while someone uses the feature.</summary>
    private void UpdateMicrophoneTimer() =>
        _microphoneTimer.IsEnabled = Settings.Current.MicrophoneHotkey.Length > 0 || Microphone.IsMuted;

    private void OnMicrophoneRequested(object? sender, EventArgs e) => _ = Microphone.ToggleAsync(showFlyout: true);

    private void OnTrayMenuOpening(object? sender, EventArgs e) => _ = Microphone.RefreshAsync();

    private void OnMicrophoneTimerTick(object? sender, EventArgs e) => _ = Microphone.RefreshAsync();

    private void OnMicrophoneChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MicrophoneFlyoutViewModel.IsMuted) or nameof(MicrophoneFlyoutViewModel.IsAvailable))
        {
            Tray.IsMicrophoneMuted = Microphone.IsAvailable ? Microphone.IsMuted : null;
            UpdateMicrophoneTimer();
        }
    }

    // ----- Settings and tray -----

    /// <summary>Asks the mouse for its battery only while the stats panel shows it or the warning is on.</summary>
    private void UpdateMouseBattery()
    {
        var settings = Settings.Current;
        MouseBattery.SetActive(
            settings.MouseLowBatteryAlert || (settings.TaskbarStatsEnabled && settings.StatsShowMouseBattery));
    }

    /// <summary>
    /// Reads Bluetooth battery levels only while the stats panel shows them, the warning is on, or
    /// the settings window is open (to list the devices).
    /// </summary>
    private void UpdateBluetoothBattery()
    {
        var settings = Settings.Current;
        BluetoothBattery.SetActive(
            settings.BluetoothLowBatteryAlert
            || (settings.TaskbarStatsEnabled && settings.StatsShowBluetoothBattery)
            || _settingsWindow is not null);
    }

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        if (!_app.Dispatcher.CheckAccess())
        {
            _app.Dispatcher.InvokeAsync(() => OnSettingsChanged(sender, e));
            return;
        }

        var previous = e.Previous;
        var current = e.Current;

        UpdateMouseBattery();
        UpdateBluetoothBattery();
        Media.PreferredAppId = current.PinnedMediaSessionId;
        if (previous.MouseBrand != current.MouseBrand)
        {
            MouseBattery.ReadSoon();
        }

        if (_shortcuts.Any(shortcut => shortcut.Keys(previous) != shortcut.Keys(current)))
        {
            UpdateShortcuts();
        }

        if (previous.Language != current.Language)
        {
            Localizer.Instance.SetLanguage(current.Language);
        }

        if (previous.Theme != current.Theme || previous.Backdrop != current.Backdrop)
        {
            Theme.Apply();
        }

        if (ShouldUseSystemBackdrop(previous) != ShouldUseSystemBackdrop(current))
        {
            // Solid card versus system backdrop is fixed when a flyout window is created.
            foreach (var presenter in _presenters)
            {
                presenter.Reset();
            }
        }

        if (previous.MediaFlyoutEnabled != current.MediaFlyoutEnabled
            || previous.VolumeFlyoutEnabled != current.VolumeFlyoutEnabled
            || previous.LockKeysFlyoutEnabled != current.LockKeysFlyoutEnabled
            || (previous.PinnedMediaSessionId is null) != (current.PinnedMediaSessionId is null)
            || previous.ReplaceNativeVolumeOverlay != current.ReplaceNativeVolumeOverlay)
        {
            UpdateKeyboardHook();
        }

        if (!previous.CheckForUpdates && current.CheckForUpdates)
        {
            _ = Updates.CheckAsync();
        }
    }

    // ----- Updates -----

    private void OnUpdateTimerTick(object? sender, EventArgs e)
    {
        _updateTimer.Interval = UpdateSchedule.CheckInterval;

        // Not at start-up: right after an update, Setup is still on its way out.
        if (UpdateInstallation?.IsBusy != true)
        {
            UpdateSetup.CleanUp();
        }

        if (Settings.Current.CheckForUpdates)
        {
            _ = Updates.CheckAsync();
        }
    }

    private void OnUpdateStatusChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(UpdateChecker.Status))
        {
            return;
        }

        if (Updates.Status is UpdateStatus.Failed or UpdateStatus.UpToDate or UpdateStatus.Available)
        {
            // A failed check (often: no network yet after sign-in) is tried again much sooner.
            _updateTimer.Interval = _updateSchedule.NextAfter(Updates.Status);
        }

        switch (Updates.Status)
        {
            case UpdateStatus.Failed:
                Log.Info($"Checking for updates failed: {Updates.LastError?.Message ?? "the latest release has no version tag"}.");
                break;

            case UpdateStatus.UpToDate:
                Tray.SetAvailableUpdate(null);
                break;

            case UpdateStatus.Available when Updates.AvailableVersion is { } version:
                Tray.SetAvailableUpdate(version);

                // Announce each new version once, not at every start.
                if (UpdateChecker.IsNewer(version, Settings.Current.LastAnnouncedUpdate ?? AppInfo.Version))
                {
                    Log.Info($"NxtHUD {version} is available.");
                    Tray.ShowUpdateNotice(version);
                    Settings.Update(s => s.LastAnnouncedUpdate = version);
                }

                break;
        }
    }

    private void OnUpdateRequested(object? sender, EventArgs e)
    {
        if (UpdateInstallation is null)
        {
            OpenReleasePage();
            return;
        }

        // The About page shows how far the update is.
        ShowSettings();
        _settingsWindow?.ShowAbout();
        SettingsViewModel.InstallUpdateCommand.Execute(null);
    }

    private void OnUpdateNoticeClicked(object? sender, EventArgs e)
    {
        if (UpdateInstallation is null)
        {
            OpenReleasePage();
            return;
        }

        ShowSettings();
        _settingsWindow?.ShowAbout();
    }

    private void OnUpdateInstallationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(UpdateInstallation.State) || UpdateInstallation is null)
        {
            return;
        }

        switch (UpdateInstallation.State)
        {
            case UpdateInstallState.Installing:
                // Setup is about to close the app; have everything on disk by then.
                Log.Info($"Installing NxtHUD {Updates.AvailableVersion}.");
                TryFlushSettings();
                break;

            case UpdateInstallState.Failed when UpdateInstallation.LastError is { } error:
                Log.Error("Installing the update failed.", error);
                break;
        }
    }

    private bool StartsWithWindows()
    {
        try
        {
            return Startup.IsEnabled();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return Settings.Current.StartWithWindows;
        }
    }

    /// <summary>Opens the latest release's page in the browser, where the installer is.</summary>
    private static void OpenReleasePage()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(AppInfo.LatestReleaseUrl) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Log.Error("Opening the release page failed.", ex);
        }
    }

    private void OnSettingsRetryTimerTick(object? sender, EventArgs e)
    {
        if (Settings.RetryLoad())
        {
            _settingsRetryTimer.Stop();
            Log.Info("The settings file could be read after all; your settings are back.");
        }
    }

    private static void OnSettingsSaveFailed(object? sender, Exception exception)
    {
        Log.Error("Saving settings failed.", exception);
    }

    /// <summary>The button on the stats flyout: Task Manager has the full details.</summary>
    private static void OpenTaskManager()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("taskmgr.exe") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            // For example Task Manager is disabled by policy.
            Log.Error("Opening Task Manager failed.", ex);
        }
    }

    private void OnOpenSettingsRequested(object? sender, EventArgs e) => ShowSettings();

    private void OnMixerRequested(object? sender, EventArgs e) => _ = VolumeFlyout.ToggleMixerFlyoutAsync();

    private void OnQuitRequested(object? sender, EventArgs e)
    {
        // Deferred so the tray menu can finish closing before the app tears itself down.
        _app.Dispatcher.InvokeAsync(() => _app.Shutdown());
    }

    private void OnSettingsWindowClosed(object? sender, EventArgs e)
    {
        if (_settingsWindow is not null)
        {
            if (ReferenceEquals(_app.MainWindow, _settingsWindow))
            {
                _app.MainWindow = null;
            }

            _settingsWindow.Closed -= OnSettingsWindowClosed;
            _settingsWindow = null;
            UpdateBluetoothBattery();
        }

        TryFlushSettings();
    }
}
