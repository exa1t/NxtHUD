using NxtHUD.Core.Media;
using NxtHUD.Core.Settings;
using NxtHUD.Core.ViewModels;

namespace NxtHUD.Tests;

/// <summary>Seeking, shuffle, repeat and picking a player in the media flyout.</summary>
public sealed class MediaControlTests : IDisposable
{
    private readonly FakeMediaService _media = new();
    private readonly InMemorySettingsService _settings = new();
    private readonly FakeDelayTimer _timer = new();
    private readonly MediaFlyoutViewModel _viewModel;
    private DateTimeOffset _now = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);

    public MediaControlTests()
    {
        _viewModel = new MediaFlyoutViewModel(_media, _settings, _timer, () => _now);
    }

    public void Dispose() => _viewModel.Dispose();

    private MediaSnapshot Track(string title = "Song", double position = 10) => new()
    {
        SourceAppId = "Spotify.exe",
        Title = title,
        PlaybackState = MediaPlaybackState.Playing,
        Duration = TimeSpan.FromSeconds(200),
        Position = TimeSpan.FromSeconds(position),
        PositionUpdatedAt = _now,
        CanSeek = true,
    };

    [Fact]
    public async Task Dragging_previews_and_releasing_seeks_once()
    {
        _media.Set(Track());

        _viewModel.PreviewSeek(50);
        _viewModel.PreviewSeek(120);
        Assert.Equal("2:00", _viewModel.PositionText);
        Assert.Empty(_media.Seeks);

        // The clock keeps ticking during the drag; the bar must stay under the pointer.
        _now += TimeSpan.FromSeconds(3);
        _viewModel.RefreshPosition();
        Assert.Equal(120, _viewModel.PositionSeconds);

        await _viewModel.CommitSeekAsync();
        Assert.Equal([TimeSpan.FromSeconds(120)], _media.Seeks);

        // The song goes on from there, even before the player reports the new position.
        _now += TimeSpan.FromSeconds(5);
        _viewModel.RefreshPosition();
        Assert.Equal(125, _viewModel.PositionSeconds);
    }

    [Fact]
    public async Task A_refused_seek_goes_back_to_where_the_song_is()
    {
        _media.Set(Track());
        _media.SeekResult = Task.FromResult(false);
        _now += TimeSpan.FromSeconds(5);

        _viewModel.PreviewSeek(120);
        await _viewModel.CommitSeekAsync();

        Assert.Equal(15, _viewModel.PositionSeconds);
    }

    [Fact]
    public async Task A_report_that_arrives_while_the_seek_is_refused_wins()
    {
        _media.Set(Track());
        var answer = new TaskCompletionSource<bool>();
        _media.SeekResult = answer.Task;

        _viewModel.PreviewSeek(120);
        var seek = _viewModel.CommitSeekAsync();
        _now += TimeSpan.FromSeconds(1);
        _media.Set(Track(position: 40));
        answer.SetResult(false);
        await seek;

        Assert.Equal(40, _viewModel.PositionSeconds);
    }

    [Fact]
    public async Task Cancelling_or_a_new_track_drops_the_seek()
    {
        _media.Set(Track());
        _viewModel.PreviewSeek(120);
        _viewModel.CancelSeek();
        Assert.Equal(10, _viewModel.PositionSeconds);
        await _viewModel.CommitSeekAsync();

        _viewModel.PreviewSeek(120);
        _media.Set(Track("Next song", 0));
        Assert.Equal(0, _viewModel.PositionSeconds);
        await _viewModel.CommitSeekAsync();

        Assert.Empty(_media.Seeks);
    }

    [Fact]
    public async Task A_stream_that_keeps_growing_does_not_interrupt_a_drag()
    {
        _media.Set(Track());
        _viewModel.PreviewSeek(120);

        _media.Set(Track() with { Duration = TimeSpan.FromSeconds(205) });
        Assert.Equal(120, _viewModel.PositionSeconds);
        await _viewModel.CommitSeekAsync();

        Assert.Equal([TimeSpan.FromSeconds(120)], _media.Seeks);
    }

    [Fact]
    public async Task Seeking_is_only_offered_when_the_player_allows_it()
    {
        _media.Set(Track() with { CanSeek = false });
        Assert.False(_viewModel.CanSeek);

        _viewModel.PreviewSeek(120);
        await _viewModel.CommitSeekAsync();
        Assert.Empty(_media.Seeks);
        Assert.Equal(10, _viewModel.PositionSeconds);

        // Without a length there is nowhere to seek to.
        _media.Set(Track() with { Duration = TimeSpan.Zero });
        Assert.False(_viewModel.CanSeek);
    }

    [Theory]
    [InlineData(-5, 0)]
    [InlineData(900, 200)]
    [InlineData(double.NaN, 0)]
    public void A_seek_stays_inside_the_track(double seconds, double expected)
    {
        _media.Set(Track());
        _viewModel.PreviewSeek(seconds);
        Assert.Equal(expected, _viewModel.PositionSeconds);
    }

    [Fact]
    public void A_drag_cut_short_by_the_flyout_closing_does_not_freeze_the_bar()
    {
        _media.Set(Track());
        _viewModel.PreviewSeek(120);

        _viewModel.Show();

        Assert.Equal(10, _viewModel.PositionSeconds);
    }

    [Fact]
    public async Task Shuffle_and_repeat_follow_the_player()
    {
        _media.Set(Track() with { CanShuffle = true, IsShuffling = true, CanRepeat = true, RepeatMode = MediaRepeatMode.Track });

        Assert.True(_viewModel is { CanShuffle: true, IsShuffling: true, CanRepeat: true, RepeatMode: MediaRepeatMode.Track });
        await _viewModel.ShuffleCommand.ExecuteAsync(null);
        await _viewModel.RepeatCommand.ExecuteAsync(null);
        Assert.Equal((1, 1), (_media.ShuffleCalls, _media.RepeatCalls));

        _media.Set(null);
        Assert.True(_viewModel is { CanShuffle: false, IsShuffling: false, CanRepeat: false, RepeatMode: MediaRepeatMode.None, CanSeek: false });
    }

    [Fact]
    public void Shuffle_shows_without_a_timeline_but_not_in_the_compact_layout()
    {
        _media.Set(Track() with { Duration = TimeSpan.Zero, CanShuffle = true });
        Assert.True(_viewModel.ShowTimeline);
        Assert.False(_viewModel.HasTimeline);

        _settings.Update(s => s.CompactLayout = true);
        Assert.False(_viewModel.ShowTimeline);
    }

    [Fact]
    public void One_player_leaves_nothing_to_pick()
    {
        _media.SetPlayers("Spotify.exe");
        Assert.False(_viewModel.HasSeveralPlayers);

        _media.SetPlayers("Spotify.exe", "Chrome");
        Assert.True(_viewModel.HasSeveralPlayers);
        Assert.Equal([null, "Spotify.exe", "Chrome"], _viewModel.Players.Select(p => p.AppId));
        Assert.Equal(["Spotify", "Google Chrome"], _viewModel.Players.Skip(1).Select(p => p.Name));
        Assert.True(_viewModel.Players[0].IsSelected);
    }

    [Fact]
    public void Picking_a_player_is_saved_and_can_be_undone()
    {
        _media.SetPlayers("Spotify.exe", "Chrome");
        var chrome = _viewModel.Players[2];

        chrome.SelectCommand.Execute(null);
        Assert.Equal("Chrome", _settings.Current.PinnedMediaSessionId);
        Assert.Equal([false, false, true], _viewModel.Players.Select(p => p.IsSelected));
        Assert.Same(chrome, _viewModel.Players[2]);

        _viewModel.Players[0].SelectCommand.Execute(null);
        Assert.Null(_settings.Current.PinnedMediaSessionId);
        Assert.True(_viewModel.Players[0].IsSelected);
    }

    [Fact]
    public void While_the_picked_player_is_closed_auto_applies()
    {
        _settings.Update(s => s.PinnedMediaSessionId = "vlc.exe");
        _media.SetPlayers("Spotify.exe", "Chrome");
        Assert.True(_viewModel.Players[0].IsSelected);

        _media.SetPlayers("Spotify.exe", "Chrome", "vlc.exe");
        Assert.Equal([false, false, false, true], _viewModel.Players.Select(p => p.IsSelected));
    }

    [Fact]
    public void A_player_without_a_readable_name_still_gets_one()
    {
        _media.SetPlayers("Spotify.exe", "1234567890ABCDEF");
        Assert.False(string.IsNullOrWhiteSpace(_viewModel.Players[2].Name));
    }
}
