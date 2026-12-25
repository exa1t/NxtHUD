using System.IO;
using System.Windows.Threading;
using NxtHUD.Core.Media;
using Windows.Foundation;
using Windows.Media;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace NxtHUD.Services;

/// <summary>
/// Follows the current media session through the System Media Transport Controls (SMTC),
/// the same source Windows uses for its own media overlay and lock screen.
/// </summary>
/// <remarks>
/// <para>Windows raises SMTC events on background threads. Every handler here hops to the UI
/// thread first, so all state is touched from one thread and no locking is needed.</para>
/// <para>Sessions can disappear at any moment (the player closes), which makes calls on them
/// throw. Those failures are expected and are swallowed at the call sites.</para>
/// </remarks>
internal sealed class SmtcMediaService : IMediaService, IDisposable
{
    private readonly Dispatcher _dispatcher;

    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private MediaSnapshot? _current;
    private IReadOnlyList<string> _players = [];
    private string? _preferredAppId;
    private int _mediaPropertiesVersion;
    private bool _disposed;

    public SmtcMediaService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
    }

    public MediaSnapshot? Current => _current;

    public IReadOnlyList<string> Players => _players;

    /// <summary>
    /// The player to follow while it is around, or null to follow the one Windows considers
    /// current. Without the preferred player, the current one is followed until it comes back.
    /// </summary>
    public string? PreferredAppId
    {
        get => _preferredAppId;
        set
        {
            if (string.Equals(_preferredAppId, value, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _preferredAppId = value;
            if (_manager is not null && !_disposed)
            {
                AttachSession(ChooseSession());
            }
        }
    }

    /// <summary>True while the preferred player is around and followed.</summary>
    public bool IsFollowingPreferred { get; private set; }

    public event EventHandler? Changed;

    /// <summary>Connects to SMTC and starts following the current session. Call on the UI thread.</summary>
    public async Task StartAsync()
    {
        var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        if (_disposed)
        {
            return;
        }

        _manager = manager;
        manager.CurrentSessionChanged += OnCurrentSessionChanged;
        manager.SessionsChanged += OnSessionsChanged;
        UpdatePlayers();
        AttachSession(ChooseSession());
    }

    public Task TogglePlayPauseAsync() => SendAsync(session => session.TryTogglePlayPauseAsync());

    public Task SkipNextAsync() => SendAsync(session => session.TrySkipNextAsync());

    public Task SkipPreviousAsync() => SendAsync(session => session.TrySkipPreviousAsync());

    public Task StopAsync() => SendAsync(session => session.TryStopAsync());

    public Task<bool> SeekAsync(TimeSpan position) => SendAsync(session =>
    {
        // Positions shown in the app count from the start of the track, which is not always zero.
        var start = session.GetTimelineProperties()?.StartTime ?? TimeSpan.Zero;
        return session.TryChangePlaybackPositionAsync((start + position).Ticks);
    });

    public Task ToggleShuffleAsync() => SendAsync(session =>
        session.TryChangeShuffleActiveAsync(session.GetPlaybackInfo()?.IsShuffleActive != true));

    public Task CycleRepeatAsync() => SendAsync(session =>
        session.TryChangeAutoRepeatModeAsync(session.GetPlaybackInfo()?.AutoRepeatMode switch
        {
            MediaPlaybackAutoRepeatMode.List => MediaPlaybackAutoRepeatMode.Track,
            MediaPlaybackAutoRepeatMode.Track => MediaPlaybackAutoRepeatMode.None,
            _ => MediaPlaybackAutoRepeatMode.List,
        }));

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_manager is not null)
        {
            _manager.CurrentSessionChanged -= OnCurrentSessionChanged;
            _manager.SessionsChanged -= OnSessionsChanged;
            _manager = null;
        }

        DetachSession();
    }

    // ----- Session tracking -----

    private void OnCurrentSessionChanged(
        GlobalSystemMediaTransportControlsSessionManager sender,
        CurrentSessionChangedEventArgs args)
    {
        _dispatcher.InvokeAsync(() =>
        {
            if (!_disposed)
            {
                AttachSession(ChooseSession());
            }
        });
    }

    private void OnSessionsChanged(
        GlobalSystemMediaTransportControlsSessionManager sender,
        SessionsChangedEventArgs args)
    {
        _dispatcher.InvokeAsync(() =>
        {
            if (_disposed)
            {
                return;
            }

            var changed = UpdatePlayers();
            if (_preferredAppId is not null)
            {
                // The preferred player may have come or gone, or replaced its session with a new
                // one. Windows only announces changes of its own current session.
                var before = _current;
                AttachSession(ChooseSession());
                changed &= ReferenceEquals(before, _current);
            }

            if (changed)
            {
                Changed?.Invoke(this, EventArgs.Empty);
            }
        });
    }

    /// <summary>The preferred player's session, or else the one Windows considers current.</summary>
    private GlobalSystemMediaTransportControlsSession? ChooseSession()
    {
        var current = GetCurrentSession();
        if (_preferredAppId is not { } preferred || IsFrom(current, preferred))
        {
            return current;
        }

        var own = GetSessions().Where(session => IsFrom(session, preferred)).ToList();
        return own.Find(IsPlaying) ?? own.FirstOrDefault() ?? current;
    }

    private static bool IsFrom(GlobalSystemMediaTransportControlsSession? session, string appId) =>
        session is not null && string.Equals(ReadAppId(session), appId, StringComparison.OrdinalIgnoreCase);

    private static bool IsPlaying(GlobalSystemMediaTransportControlsSession session) =>
        ReadPlayback(new MediaSnapshot(), session).PlaybackState == MediaPlaybackState.Playing;

    private static string ReadAppId(GlobalSystemMediaTransportControlsSession session)
    {
        try
        {
            return session.SourceAppUserModelId ?? string.Empty;
        }
        catch (Exception)
        {
            // The player closed between listing it and asking.
            return string.Empty;
        }
    }

    private IReadOnlyList<GlobalSystemMediaTransportControlsSession> GetSessions()
    {
        try
        {
            return _manager?.GetSessions() ?? [];
        }
        catch (Exception ex)
        {
            Log.Error("Listing the media sessions failed.", ex);
            return [];
        }
    }

    /// <summary>Lists the players again and returns whether the list changed.</summary>
    private bool UpdatePlayers()
    {
        var players = GetSessions()
            .Select(ReadAppId)
            .Where(id => id.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Keep the order they appeared in: Windows moves the current session to the front, and the
        // choices in the flyout would jump around under the pointer.
        var ordered = _players
            .Where(known => players.Contains(known, StringComparer.OrdinalIgnoreCase))
            .Concat(players.Where(id => !_players.Contains(id, StringComparer.OrdinalIgnoreCase)))
            .ToList();
        if (ordered.SequenceEqual(_players))
        {
            return false;
        }

        _players = ordered;
        return true;
    }

    private GlobalSystemMediaTransportControlsSession? GetCurrentSession()
    {
        try
        {
            return _manager?.GetCurrentSession();
        }
        catch (Exception ex)
        {
            Log.Error("Reading the current media session failed.", ex);
            return null;
        }
    }

    private void AttachSession(GlobalSystemMediaTransportControlsSession? session)
    {
        DetachSession();
        _session = session;
        IsFollowingPreferred = _preferredAppId is { } preferred && IsFrom(session, preferred);

        if (session is null)
        {
            Publish(null);
            return;
        }

        var sourceAppId = string.Empty;
        try
        {
            sourceAppId = session.SourceAppUserModelId ?? string.Empty;

            session.MediaPropertiesChanged += OnMediaPropertiesChanged;
            session.PlaybackInfoChanged += OnPlaybackInfoChanged;
            session.TimelinePropertiesChanged += OnTimelinePropertiesChanged;
        }
        catch (Exception ex)
        {
            Log.Error("Attaching to the media session failed.", ex);
        }

        // Windows sometimes re-announces the same player. Keep its title and art on screen
        // until the fresh ones arrive instead of flashing an empty flyout.
        var previous = _current;
        var snapshot = previous is not null && previous.SourceAppId == sourceAppId
            ? previous
            : new MediaSnapshot { SourceAppId = sourceAppId };

        snapshot = ReadPlayback(snapshot, session);
        snapshot = ReadTimeline(snapshot, session);
        Publish(snapshot);

        _ = RefreshMediaPropertiesAsync(session);
    }

    private void DetachSession()
    {
        var session = _session;
        _session = null;
        _mediaPropertiesVersion++;

        if (session is null)
        {
            return;
        }

        try
        {
            session.MediaPropertiesChanged -= OnMediaPropertiesChanged;
            session.PlaybackInfoChanged -= OnPlaybackInfoChanged;
            session.TimelinePropertiesChanged -= OnTimelinePropertiesChanged;
        }
        catch (Exception)
        {
            // The session is already gone; there is nothing left to unsubscribe from.
        }
    }

    // ----- Session events (raised on background threads) -----
    //
    // The handlers deliberately ignore their "sender" argument and work with the session this
    // service attached to: a notification that was already queued when the session changed
    // then simply causes one harmless extra refresh of the new session.

    private void OnMediaPropertiesChanged(
        GlobalSystemMediaTransportControlsSession sender,
        MediaPropertiesChangedEventArgs args)
    {
        _dispatcher.InvokeAsync(() =>
        {
            var session = _session;
            if (!_disposed && session is not null)
            {
                _ = RefreshMediaPropertiesAsync(session);
            }
        });
    }

    private void OnPlaybackInfoChanged(
        GlobalSystemMediaTransportControlsSession sender,
        PlaybackInfoChangedEventArgs args)
    {
        _dispatcher.InvokeAsync(() =>
        {
            var session = _session;
            if (!_disposed && session is not null && _current is not null)
            {
                Publish(ReadPlayback(_current, session));
            }
        });
    }

    private void OnTimelinePropertiesChanged(
        GlobalSystemMediaTransportControlsSession sender,
        TimelinePropertiesChangedEventArgs args)
    {
        _dispatcher.InvokeAsync(() =>
        {
            var session = _session;
            if (!_disposed && session is not null && _current is not null)
            {
                Publish(ReadTimeline(_current, session));
            }
        });
    }

    private bool IsCurrent(GlobalSystemMediaTransportControlsSession session)
    {
        return !_disposed && ReferenceEquals(session, _session);
    }

    // ----- Reading session state -----

    /// <summary>Waits before each new try at reading a player that is not ready to answer.</summary>
    private static readonly TimeSpan[] PropertiesRetryDelays =
    {
        TimeSpan.FromSeconds(0.5),
        TimeSpan.FromSeconds(1.5),
        TimeSpan.FromSeconds(4),
    };

    private async Task RefreshMediaPropertiesAsync(GlobalSystemMediaTransportControlsSession session, int attempt = 0)
    {
        // Track changes arrive in bursts; only the newest request may publish its result.
        var version = ++_mediaPropertiesVersion;

        try
        {
            var properties = await session.TryGetMediaPropertiesAsync();
            if (version != _mediaPropertiesVersion || !IsCurrent(session))
            {
                return;
            }

            byte[]? artwork = null;
            if (properties?.Thumbnail is { } thumbnail)
            {
                artwork = await ReadThumbnailAsync(thumbnail);
                if (version != _mediaPropertiesVersion || !IsCurrent(session))
                {
                    return;
                }
            }

            if (_current is null)
            {
                return;
            }

            var title = properties?.Title ?? string.Empty;
            Publish(_current with
            {
                Title = title,
                Artist = properties?.Artist ?? string.Empty,
                AlbumTitle = properties?.AlbumTitle ?? string.Empty,
                Artwork = artwork,
            });

            if (artwork is null && title.Length > 0)
            {
                _ = RetryArtworkAsync(session, version, title);
            }
        }
        catch (Exception ex)
        {
            if (attempt >= PropertiesRetryDelays.Length)
            {
                Log.Error("Reading media properties failed.", ex);
                return;
            }

            // A player that has only just opened often answers "not ready".
            await Task.Delay(PropertiesRetryDelays[attempt]);
            if (version == _mediaPropertiesVersion && IsCurrent(session))
            {
                await RefreshMediaPropertiesAsync(session, attempt + 1);
            }
        }
    }

    /// <summary>Waits before each new try for a cover that is not ready yet.</summary>
    private static readonly TimeSpan[] ArtworkRetryDelays =
    {
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(2.5),
        TimeSpan.FromSeconds(5),
    };

    /// <summary>
    /// Some players (Spotify among them) announce a new track before its cover is ready, hand
    /// out an empty image, and do not say when the real one arrives. Ask again a few times
    /// while the same track is still playing.
    /// </summary>
    private async Task RetryArtworkAsync(GlobalSystemMediaTransportControlsSession session, int version, string title)
    {
        foreach (var delay in ArtworkRetryDelays)
        {
            await Task.Delay(delay);
            if (version != _mediaPropertiesVersion || !IsCurrent(session) || _current?.Title != title || _current.Artwork is not null)
            {
                return;
            }

            try
            {
                var properties = await session.TryGetMediaPropertiesAsync();
                if (properties?.Title != title || properties.Thumbnail is not { } thumbnail)
                {
                    continue;
                }

                var artwork = await ReadThumbnailAsync(thumbnail);
                if (artwork is not null
                    && version == _mediaPropertiesVersion
                    && IsCurrent(session)
                    && _current is { } current
                    && current.Title == title
                    && current.Artwork is null)
                {
                    Publish(current with { Artwork = artwork });
                    return;
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Art is optional; give up quietly and keep the player icon.
                return;
            }
        }
    }

    private static async Task<byte[]?> ReadThumbnailAsync(IRandomAccessStreamReference thumbnail)
    {
        try
        {
            using var source = await thumbnail.OpenReadAsync();
            if (source is null || source.Size == 0)
            {
                return null;
            }

            using var input = source.AsStreamForRead();
            using var buffer = new MemoryStream();
            await input.CopyToAsync(buffer);
            return buffer.Length == 0 ? null : buffer.ToArray();
        }
        catch (Exception)
        {
            // Art is optional; some players hand out thumbnails that cannot be opened.
            return null;
        }
    }

    private static MediaSnapshot ReadPlayback(MediaSnapshot snapshot, GlobalSystemMediaTransportControlsSession session)
    {
        try
        {
            var info = session.GetPlaybackInfo();
            if (info is null)
            {
                return snapshot;
            }

            var controls = info.Controls;
            return snapshot with
            {
                PlaybackState = ToPlaybackState(info.PlaybackStatus),
                PlaybackRate = info.PlaybackRate ?? 1.0,
                CanTogglePlayPause = controls is not null
                    && (controls.IsPlayPauseToggleEnabled || controls.IsPlayEnabled || controls.IsPauseEnabled),
                CanGoNext = controls is not null && controls.IsNextEnabled,
                CanGoPrevious = controls is not null && controls.IsPreviousEnabled,
                CanSeek = controls is not null && controls.IsPlaybackPositionEnabled,
                CanShuffle = controls is not null && controls.IsShuffleEnabled,
                IsShuffling = info.IsShuffleActive == true,
                CanRepeat = controls is not null && controls.IsRepeatEnabled,
                RepeatMode = info.AutoRepeatMode switch
                {
                    MediaPlaybackAutoRepeatMode.List => MediaRepeatMode.List,
                    MediaPlaybackAutoRepeatMode.Track => MediaRepeatMode.Track,
                    _ => MediaRepeatMode.None,
                },
            };
        }
        catch (Exception)
        {
            return snapshot;
        }
    }

    private static MediaSnapshot ReadTimeline(MediaSnapshot snapshot, GlobalSystemMediaTransportControlsSession session)
    {
        try
        {
            var timeline = session.GetTimelineProperties();
            if (timeline is null)
            {
                return snapshot;
            }

            var duration = timeline.EndTime - timeline.StartTime;
            return snapshot with
            {
                Position = timeline.Position - timeline.StartTime,
                Duration = duration > TimeSpan.Zero ? duration : TimeSpan.Zero,
                PositionUpdatedAt = timeline.LastUpdatedTime,
            };
        }
        catch (Exception)
        {
            return snapshot;
        }
    }

    private static MediaPlaybackState ToPlaybackState(GlobalSystemMediaTransportControlsSessionPlaybackStatus status)
    {
        return status switch
        {
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed => MediaPlaybackState.Closed,
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Opened => MediaPlaybackState.Opened,
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Changing => MediaPlaybackState.Changing,
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped => MediaPlaybackState.Stopped,
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing => MediaPlaybackState.Playing,
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused => MediaPlaybackState.Paused,
            _ => MediaPlaybackState.Unknown,
        };
    }

    // ----- Publishing and commands -----

    private void Publish(MediaSnapshot? snapshot)
    {
        if (Equals(snapshot, _current))
        {
            return;
        }

        _current = snapshot;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Sends a command to the followed player; returns whether it was accepted.</summary>
    private async Task<bool> SendAsync(Func<GlobalSystemMediaTransportControlsSession, IAsyncOperation<bool>> command)
    {
        var session = _session;
        if (session is null)
        {
            return false;
        }

        try
        {
            return await command(session);
        }
        catch (Exception ex)
        {
            Log.Error("Sending a media command failed.", ex);
            return false;
        }
    }
}
