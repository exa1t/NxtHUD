using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using NxtHUD.Core.Localization;
using NxtHUD.Core.Media;
using NxtHUD.Core.Settings;

namespace NxtHUD.Core.ViewModels;

/// <summary>
/// Backs the media flyout: turns the current <see cref="MediaSnapshot"/> into display
/// properties and decides when the flyout is visible.
/// </summary>
/// <remarks>
/// Visibility rules (from <see cref="FlyoutViewModelBase"/>): a media key shows the flyout if
/// it is enabled, something is playing and no fullscreen app is in the way, and restarts the
/// auto-hide countdown, which is suspended while the pointer is over the flyout.
/// </remarks>
public sealed class MediaFlyoutViewModel : FlyoutViewModelBase
{
    private readonly IMediaService _media;
    private readonly Func<DateTimeOffset> _clock;

    private MediaSnapshot? _snapshot;

    // Where the track was, and when: the player's last report, or our own estimate at the moment
    // it paused, resumed or changed speed without reporting a new position.
    private TimeSpan _anchorPosition;
    private DateTimeOffset _anchorTime;

    private bool _isSeeking;
    private bool _isCompact;
    private bool _hasMedia;
    private string _title = string.Empty;
    private string _artist = string.Empty;
    private string _albumTitle = string.Empty;
    private string _sourceAppName = string.Empty;
    private string _sourceAppId = string.Empty;
    private byte[]? _artwork;
    private bool _isPlaying;
    private bool _canTogglePlayPause;
    private bool _canGoNext;
    private bool _canGoPrevious;
    private bool _hasTimeline;
    private bool _showTimeline;
    private bool _canSeek;
    private bool _hasSeveralPlayers;
    private bool _canShuffle;
    private bool _isShuffling;
    private bool _canRepeat;
    private MediaRepeatMode _repeatMode;
    private bool _showSourceApp;
    private double _durationSeconds;
    private double _positionSeconds;
    private string _durationText = string.Empty;
    private string _positionText = string.Empty;

    /// <param name="media">Source of the current media session.</param>
    /// <param name="settings">App settings (enabled, timeout, compact layout, fullscreen rule).</param>
    /// <param name="hideTimer">Timer that drives auto-hide.</param>
    /// <param name="clock">Returns the current time; defaults to the system clock.</param>
    /// <param name="isFullscreenAppActive">
    /// Returns true while a fullscreen game or app is in the foreground; defaults to "never".
    /// </param>
    public MediaFlyoutViewModel(
        IMediaService media,
        ISettingsService settings,
        IDelayTimer hideTimer,
        Func<DateTimeOffset>? clock = null,
        Func<bool>? isFullscreenAppActive = null)
        : base(settings, hideTimer, isFullscreenAppActive)
    {
        ArgumentNullException.ThrowIfNull(media);

        _media = media;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);

        PlayPauseCommand = new AsyncRelayCommand(_media.TogglePlayPauseAsync);
        NextCommand = new AsyncRelayCommand(_media.SkipNextAsync);
        PreviousCommand = new AsyncRelayCommand(_media.SkipPreviousAsync);
        ShuffleCommand = new AsyncRelayCommand(_media.ToggleShuffleAsync);
        RepeatCommand = new AsyncRelayCommand(_media.CycleRepeatAsync);

        _isCompact = Settings.Current.CompactLayout;

        _media.Changed += OnMediaChanged;

        ApplySnapshot();
    }

    public IAsyncRelayCommand PlayPauseCommand { get; }

    public IAsyncRelayCommand NextCommand { get; }

    public IAsyncRelayCommand PreviousCommand { get; }

    public IAsyncRelayCommand ShuffleCommand { get; }

    public IAsyncRelayCommand RepeatCommand { get; }

    // ----- Layout -----

    public bool IsCompact
    {
        get => _isCompact;
        private set => SetProperty(ref _isCompact, value);
    }

    // ----- What is playing -----

    /// <summary>True when there is a session worth showing.</summary>
    public bool HasMedia
    {
        get => _hasMedia;
        private set => SetProperty(ref _hasMedia, value);
    }

    /// <summary>The track title, or the player's name when the player gives no title.</summary>
    public string Title
    {
        get => _title;
        private set => SetProperty(ref _title, value);
    }

    public string Artist
    {
        get => _artist;
        private set => SetProperty(ref _artist, value);
    }

    public string AlbumTitle
    {
        get => _albumTitle;
        private set => SetProperty(ref _albumTitle, value);
    }

    public string SourceAppName
    {
        get => _sourceAppName;
        private set => SetProperty(ref _sourceAppName, value);
    }

    /// <summary>The player's app id, used by the view to look up the player's icon.</summary>
    public string SourceAppId
    {
        get => _sourceAppId;
        private set => SetProperty(ref _sourceAppId, value);
    }

    /// <summary>Encoded album art, or null. Only changes when the art itself changes.</summary>
    public byte[]? Artwork
    {
        get => _artwork;
        private set => SetProperty(ref _artwork, value);
    }

    public bool IsPlaying
    {
        get => _isPlaying;
        private set => SetProperty(ref _isPlaying, value);
    }

    public bool CanTogglePlayPause
    {
        get => _canTogglePlayPause;
        private set => SetProperty(ref _canTogglePlayPause, value);
    }

    public bool CanGoNext
    {
        get => _canGoNext;
        private set => SetProperty(ref _canGoNext, value);
    }

    public bool CanGoPrevious
    {
        get => _canGoPrevious;
        private set => SetProperty(ref _canGoPrevious, value);
    }

    public bool CanShuffle
    {
        get => _canShuffle;
        private set => SetProperty(ref _canShuffle, value);
    }

    public bool IsShuffling
    {
        get => _isShuffling;
        private set => SetProperty(ref _isShuffling, value);
    }

    public bool CanRepeat
    {
        get => _canRepeat;
        private set => SetProperty(ref _canRepeat, value);
    }

    public MediaRepeatMode RepeatMode
    {
        get => _repeatMode;
        private set => SetProperty(ref _repeatMode, value);
    }

    // ----- Players -----

    /// <summary>"Auto" and every player there is; the user picks the one to follow.</summary>
    public ObservableCollection<MediaPlayerOption> Players { get; } = new();

    /// <summary>With a single player there is nothing to pick.</summary>
    public bool HasSeveralPlayers
    {
        get => _hasSeveralPlayers;
        private set => SetProperty(ref _hasSeveralPlayers, value);
    }

    // ----- Timeline -----

    /// <summary>True when the player publishes a track length.</summary>
    public bool HasTimeline
    {
        get => _hasTimeline;
        private set => SetProperty(ref _hasTimeline, value);
    }

    /// <summary>True when the player lets others change the position.</summary>
    public bool CanSeek
    {
        get => _canSeek;
        private set => SetProperty(ref _canSeek, value);
    }

    /// <summary>
    /// The row with the progress bar, shuffle and repeat is shown when the player offers any of
    /// them and the layout is not compact.
    /// </summary>
    public bool ShowTimeline
    {
        get => _showTimeline;
        private set => SetProperty(ref _showTimeline, value);
    }

    /// <summary>The player's name is shown when it is known and the layout is not compact.</summary>
    public bool ShowSourceApp
    {
        get => _showSourceApp;
        private set => SetProperty(ref _showSourceApp, value);
    }

    public double DurationSeconds
    {
        get => _durationSeconds;
        private set => SetProperty(ref _durationSeconds, value);
    }

    /// <summary>The estimated live position; call <see cref="RefreshPosition"/> to advance it.</summary>
    public double PositionSeconds
    {
        get => _positionSeconds;
        private set => SetProperty(ref _positionSeconds, value);
    }

    public string DurationText
    {
        get => _durationText;
        private set => SetProperty(ref _durationText, value);
    }

    public string PositionText
    {
        get => _positionText;
        private set => SetProperty(ref _positionText, value);
    }

    // ----- Inputs -----

    /// <summary>Call when the user presses a media key.</summary>
    public void OnMediaKeyPressed(MediaKey key) => TryShow();

    /// <summary>As <see cref="Toggle"/>, on the display with the pointer: for clicks on the taskbar widget.</summary>
    public void ToggleAtPointer()
    {
        if (!IsVisible)
        {
            IsAtPointer = HasMedia;
        }

        Toggle();
    }

    /// <summary>
    /// Shows the flyout if it is hidden and hides it if it is showing. Used for an explicit
    /// request (a click on the taskbar widget), so it works even when key presses do not show it.
    /// </summary>
    public void Toggle()
    {
        if (IsVisible)
        {
            Hide();
        }
        else if (HasMedia)
        {
            Show();
        }
    }

    /// <summary>
    /// Shows a position while the user drags along the progress bar. Nothing is sent to the player
    /// until <see cref="CommitSeekAsync"/>.
    /// </summary>
    public void PreviewSeek(double seconds)
    {
        if (!CanSeek)
        {
            return;
        }

        _isSeeking = true;
        var position = TimeSpan.FromSeconds(Math.Clamp(double.IsFinite(seconds) ? seconds : 0, 0, DurationSeconds));
        PositionSeconds = position.TotalSeconds;
        PositionText = MediaFormat.FormatTime(position);
    }

    /// <summary>Jumps to the previewed position. Does nothing if the track changed in the meantime.</summary>
    public async Task CommitSeekAsync()
    {
        if (!_isSeeking)
        {
            return;
        }

        _isSeeking = false;
        var target = TimeSpan.FromSeconds(PositionSeconds);
        var before = (Position: _anchorPosition, Time: _anchorTime);

        // Count from the new position right away: players take a moment to report it, and some never do.
        var now = _clock();
        _anchorPosition = target;
        _anchorTime = now;

        if (!await _media.SeekAsync(target) && _anchorPosition == target && _anchorTime == now)
        {
            (_anchorPosition, _anchorTime) = before;
        }

        RefreshPosition();
    }

    /// <summary>Drops the previewed position and shows the live one again.</summary>
    public void CancelSeek()
    {
        if (_isSeeking)
        {
            _isSeeking = false;
            RefreshPosition();
        }
    }

    /// <summary>
    /// Re-estimates the live playback position. Players report their position only
    /// occasionally, so while playing it is extrapolated from the last report.
    /// The window calls this on a slow tick while the flyout is visible.
    /// </summary>
    public void RefreshPosition()
    {
        var snapshot = _snapshot;
        if (snapshot is null || !HasTimeline)
        {
            PositionSeconds = 0;
            PositionText = string.Empty;
            return;
        }

        if (_isSeeking)
        {
            return;
        }

        var position = EstimatePosition(snapshot);
        PositionSeconds = position.TotalSeconds;
        PositionText = MediaFormat.FormatTime(position);
    }

    private TimeSpan EstimatePosition(MediaSnapshot snapshot)
    {
        var position = _anchorPosition;

        if (snapshot.PlaybackState == MediaPlaybackState.Playing && _anchorTime != default)
        {
            var elapsed = _clock() - _anchorTime;
            if (elapsed > TimeSpan.Zero)
            {
                position += elapsed * snapshot.PlaybackRate;
            }
        }

        if (position < TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }

        return position > snapshot.Duration ? snapshot.Duration : position;
    }

    /// <summary>
    /// Decides where to count the position from. Some players do not report a position when they
    /// pause or resume; counting on from the old report would then include the pause.
    /// </summary>
    private void UpdateAnchor(MediaSnapshot? previous, MediaSnapshot? next)
    {
        if (next is null)
        {
            return;
        }

        var sameReport = previous is not null
            && previous.SourceAppId == next.SourceAppId
            && previous.Position == next.Position
            && previous.PositionUpdatedAt == next.PositionUpdatedAt
            && previous.Duration == next.Duration;
        if (!sameReport)
        {
            _anchorPosition = next.Position;
            _anchorTime = next.PositionUpdatedAt;
        }
        else if (_anchorTime != default
            && (previous!.PlaybackState != next.PlaybackState || previous.PlaybackRate != next.PlaybackRate))
        {
            _anchorPosition = EstimatePosition(previous);
            _anchorTime = _clock();
        }
    }

    protected override bool HasContent => HasMedia;

    protected override bool IsEnabled(AppSettings settings) => settings.MediaFlyoutEnabled;

    protected override void OnShowing()
    {
        // A drag cut short by the flyout closing must not freeze the bar.
        _isSeeking = false;
        RefreshPosition();

        // Texts follow the language, which may have changed since.
        UpdatePlayers();
    }

    protected override void OnSettingsChanged(SettingsChangedEventArgs e)
    {
        IsCompact = e.Current.CompactLayout;
        UpdateLayoutFlags();
        UpdatePlayers();
    }

    protected override void OnDisposed() => _media.Changed -= OnMediaChanged;

    private void OnMediaChanged(object? sender, EventArgs e) => ApplySnapshot();

    private void ApplySnapshot()
    {
        var snapshot = _media.Current;
        UpdateAnchor(_snapshot, snapshot);
        if (!IsSameTrack(_snapshot, snapshot))
        {
            // The position being dragged to belongs to the track before.
            _isSeeking = false;
        }

        _snapshot = snapshot;

        if (snapshot is null || snapshot.PlaybackState == MediaPlaybackState.Closed)
        {
            HasMedia = false;
            Title = string.Empty;
            Artist = string.Empty;
            AlbumTitle = string.Empty;
            SourceAppName = string.Empty;
            SourceAppId = string.Empty;
            Artwork = null;
            IsPlaying = false;
            CanTogglePlayPause = false;
            CanGoNext = false;
            CanGoPrevious = false;
            CanSeek = false;
            CanShuffle = false;
            IsShuffling = false;
            CanRepeat = false;
            RepeatMode = MediaRepeatMode.None;
            HasTimeline = false;
            DurationSeconds = 0;
            DurationText = string.Empty;
        }
        else
        {
            var appName = MediaFormat.FriendlyAppName(snapshot.SourceAppId);

            HasMedia = true;
            Title = string.IsNullOrWhiteSpace(snapshot.Title) ? appName : snapshot.Title;
            Artist = snapshot.Artist;
            AlbumTitle = snapshot.AlbumTitle;
            SourceAppName = appName;
            SourceAppId = snapshot.SourceAppId;
            Artwork = snapshot.Artwork;
            IsPlaying = snapshot.PlaybackState == MediaPlaybackState.Playing;
            CanTogglePlayPause = snapshot.CanTogglePlayPause;
            CanGoNext = snapshot.CanGoNext;
            CanGoPrevious = snapshot.CanGoPrevious;

            CanShuffle = snapshot.CanShuffle;
            IsShuffling = snapshot.IsShuffling;
            CanRepeat = snapshot.CanRepeat;
            RepeatMode = snapshot.RepeatMode;

            var hasTimeline = snapshot.Duration > TimeSpan.Zero;
            HasTimeline = hasTimeline;
            CanSeek = hasTimeline && snapshot.CanSeek;
            DurationSeconds = hasTimeline ? snapshot.Duration.TotalSeconds : 0;
            DurationText = hasTimeline ? MediaFormat.FormatTime(snapshot.Duration) : string.Empty;
        }

        UpdateLayoutFlags();
        UpdatePlayers();
        RefreshPosition();

        if (!HasMedia && IsVisible)
        {
            // The player went away while the flyout was up.
            Hide();
        }
    }

    private void UpdateLayoutFlags()
    {
        ShowTimeline = (HasTimeline || CanShuffle || CanRepeat) && !IsCompact;
        ShowSourceApp = SourceAppName.Length > 0 && !IsCompact;
    }

    private static bool IsSameTrack(MediaSnapshot? a, MediaSnapshot? b) =>
        a is not null && b is not null && a.SourceAppId == b.SourceAppId && a.Title == b.Title && a.Artist == b.Artist;

    private void UpdatePlayers()
    {
        var pinned = Settings.Current.PinnedMediaSessionId;
        var players = _media.Players;

        // While the picked player is closed, the app follows whichever is current, which is what "Auto" does.
        var isAutomatic = pinned is null || !players.Contains(pinned, StringComparer.OrdinalIgnoreCase);
        var options = new List<(string? AppId, string Name, bool IsSelected)>
        {
            (null, Localizer.Instance.Get("Media_Player_Auto"), isAutomatic),
        };
        foreach (var appId in players)
        {
            var name = MediaFormat.FriendlyAppName(appId);
            options.Add((
                appId,
                name.Length > 0 ? name : Localizer.Instance.Get("Media_Player_Unknown"),
                string.Equals(appId, pinned, StringComparison.OrdinalIgnoreCase)));
        }

        // Update in place when the players are the same, so a click does not replace the button under it.
        if (!options.Select(o => o.AppId).SequenceEqual(Players.Select(p => p.AppId)))
        {
            Players.Clear();
            foreach (var (appId, name, isSelected) in options)
            {
                Players.Add(new MediaPlayerOption(appId, name, isSelected, Follow));
            }
        }
        else
        {
            for (var i = 0; i < options.Count; i++)
            {
                Players[i].Name = options[i].Name;
                Players[i].IsSelected = options[i].IsSelected;
            }
        }

        HasSeveralPlayers = players.Count > 1;
    }

    private void Follow(string? appId) => Settings.Update(s => s.PinnedMediaSessionId = appId);
}
