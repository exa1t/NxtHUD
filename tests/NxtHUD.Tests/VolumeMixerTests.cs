using NxtHUD.Core.Audio;
using NxtHUD.Core.Settings;
using NxtHUD.Core.ViewModels;

namespace NxtHUD.Tests;

public sealed class VolumeMixerTests : IDisposable
{
    /// <summary>Apps the test sets by hand; changes are applied to them like Windows would.</summary>
    private sealed class FakeMixer : IAudioMixerService
    {
        public List<AppVolume> Apps { get; set; } = new();

        public int Reads { get; private set; }

        public int Releases { get; private set; }

        public List<string> Changes { get; } = new();

        /// <summary>When set, reads stay under way until <see cref="Answer"/>.</summary>
        public bool IsSlow { get; set; }

        private readonly Queue<Action> _waiting = new();

        public Task<IReadOnlyList<AppVolume>> GetAppsAsync()
        {
            Reads++;
            IReadOnlyList<AppVolume> apps = Apps.ToList();
            if (!IsSlow)
            {
                return Task.FromResult(apps);
            }

            var answer = new TaskCompletionSource<IReadOnlyList<AppVolume>>();
            _waiting.Enqueue(() => answer.SetResult(apps));
            return answer.Task;
        }

        /// <summary>Ends the oldest read under way, with the apps as they were when it began.</summary>
        public void Answer() => _waiting.Dequeue()();

        public void SetLevel(string id, double level)
        {
            Changes.Add($"{id} level {level:0.00}");
            Change(id, app => app with { Level = level });
        }

        public void SetMuted(string id, bool muted)
        {
            Changes.Add($"{id} muted {muted}");
            Change(id, app => app with { IsMuted = muted });
        }

        public void Release() => Releases++;

        private void Change(string id, Func<AppVolume, AppVolume> change)
        {
            var index = Apps.FindIndex(app => app.Id == id);
            if (index >= 0)
            {
                Apps[index] = change(Apps[index]);
            }
        }
    }

    private static readonly AppVolume Game = new("game", "Game", @"C:\game.exe", 1.0, false, true);
    private static readonly AppVolume Chat = new("chat", "Chat", @"C:\chat.exe", 0.5, false, false);
    private static readonly AppVolume System = new("sys", "", null, 0.8, false, true, IsSystemSounds: true);

    private readonly FakeVolumeService _volume = new();
    private readonly FakeMixer _mixer = new();
    private readonly InMemorySettingsService _settings = new();
    private readonly FakeDelayTimer _timer = new();
    private readonly VolumeFlyoutViewModel _viewModel;

    public VolumeMixerTests()
    {
        _settings.Update(s => s.VolumeFlyoutEnabled = true);
        _mixer.Apps = [System, Chat, Game];
        _viewModel = new VolumeFlyoutViewModel(_volume, _settings, _timer, null, _mixer);
    }

    public void Dispose() => _viewModel.Dispose();

    private void Open()
    {
        // Answers are then dealt with at once instead of on one of the test runner's threads.
        SynchronizationContext.SetSynchronizationContext(null);
        _viewModel.OnVolumeKeyHandled(_volume.State);
        _viewModel.ToggleMixerCommand.Execute(null);
    }

    [Fact]
    public void Closed_by_default_and_costs_nothing()
    {
        _viewModel.OnVolumeKeyHandled(_volume.State);
        _viewModel.RefreshMixer();

        Assert.True(_viewModel.HasMixer);
        Assert.False(_viewModel.IsMixerOpen);
        Assert.Empty(_viewModel.Apps);
        Assert.Equal(0, _mixer.Reads);
    }

    [Fact]
    public void Opening_lists_playing_apps_first_and_system_sounds_last()
    {
        Open();

        Assert.Equal(["game", "chat", "sys"], _viewModel.Apps.Select(a => a.Id));
        Assert.Equal([100, 50, 80], _viewModel.Apps.Select(a => a.Percent));
        Assert.False(string.IsNullOrWhiteSpace(_viewModel.Apps[2].Name));
        Assert.True(_settings.Current.VolumeMixerOpen);
    }

    [Fact]
    public void The_choice_is_remembered_for_the_next_time()
    {
        Open();
        _viewModel.Hide();
        Assert.True(_mixer.Releases > 0);

        _mixer.Apps = [Chat with { IsPlaying = true }, Game with { IsPlaying = false }];
        _viewModel.OnVolumeKeyHandled(_volume.State);

        Assert.Equal(["chat", "game"], _viewModel.Apps.Select(a => a.Id));

        using var restarted = new VolumeFlyoutViewModel(_volume, _settings, new FakeDelayTimer(), null, _mixer);
        Assert.True(restarted.IsMixerOpen);
    }

    [Fact]
    public void No_app_moves_while_the_mixer_is_open()
    {
        Open();
        var chat = _viewModel.Apps[1];

        _mixer.Apps = [new AppVolume("music", "A music app", null, 1, false, true), Chat with { Level = 0.3, IsPlaying = true }, System];
        _viewModel.RefreshMixer();

        // The game is gone, and the newcomer goes last but for the system sounds.
        Assert.Equal(["chat", "music", "sys"], _viewModel.Apps.Select(a => a.Id));
        Assert.Same(chat, _viewModel.Apps[0]);
        Assert.Equal(30, chat.Percent);
        Assert.Empty(_mixer.Changes);
    }

    [Fact]
    public void Dragging_a_slider_changes_only_that_app()
    {
        Open();

        _viewModel.Apps[1].Percent = 20;
        _viewModel.Apps[1].Percent = 20;

        Assert.Equal(["chat level 0.20"], _mixer.Changes);
        Assert.Equal(0.5, _volume.State!.Value.Level);
    }

    [Fact]
    public void Raising_a_muted_app_unmutes_it()
    {
        _mixer.Apps = [Chat with { IsMuted = true }];
        Open();
        var chat = _viewModel.Apps[0];
        Assert.Equal(VolumeFlyoutViewModel.MutedGlyph, chat.Glyph);

        chat.Percent = 60;

        Assert.False(chat.IsMuted);
        Assert.Equal(["chat level 0.60", "chat muted False"], _mixer.Changes);
    }

    [Fact]
    public void Muting_keeps_the_level()
    {
        Open();
        var game = _viewModel.Apps[0];

        game.ToggleMuteCommand.Execute(null);
        Assert.True(game.IsMuted);
        Assert.Equal(100, game.Percent);

        game.ToggleMuteCommand.Execute(null);
        Assert.False(game.IsMuted);
    }

    [Fact]
    public void An_app_that_closed_leaves_with_the_next_read()
    {
        Open();
        _mixer.Apps.Clear();

        _viewModel.Apps[0].Percent = 20;
        _viewModel.RefreshMixer();

        Assert.Empty(_viewModel.Apps);
        Assert.True(_viewModel.IsMixerEmpty);
    }

    [Fact]
    public void An_app_that_did_not_take_the_level_gets_its_slider_back()
    {
        Open();
        var game = _viewModel.Apps[0];

        game.Percent = 20;
        _mixer.Apps = [Game, Chat, System];
        _viewModel.RefreshMixer();

        Assert.Equal(100, game.Percent);
    }

    [Fact]
    public void A_slow_audio_service_does_not_hold_up_the_flyout()
    {
        _mixer.IsSlow = true;
        Open();

        Assert.True(_viewModel is { IsVisible: true, IsMixerOpen: true, IsMixerEmpty: false });
        Assert.Empty(_viewModel.Apps);

        // Asking again and again must not pile up.
        _viewModel.RefreshMixer();
        _viewModel.RefreshMixer();
        Assert.Equal(1, _mixer.Reads);

        _mixer.Answer();
        Assert.Equal(3, _viewModel.Apps.Count);
    }

    [Fact]
    public void A_read_from_before_a_change_does_not_undo_it()
    {
        Open();
        var game = _viewModel.Apps[0];
        _mixer.IsSlow = true;
        _viewModel.RefreshMixer();

        game.Percent = 40;
        _mixer.Answer();
        Assert.Equal(40, game.Percent);

        _viewModel.RefreshMixer();
        _mixer.Answer();
        Assert.Equal(40, game.Percent);
    }

    [Fact]
    public void Dragging_faster_than_the_device_sends_only_the_newest_level()
    {
        Open();
        _volume.IsSlow = true;

        foreach (var percent in new[] { 51, 60, 70, 80 })
        {
            _viewModel.Percent = percent;
            Assert.Equal(percent, _viewModel.Percent);
        }

        Assert.Equal([0.51], _volume.Levels);
        _volume.Answer();
        Assert.Equal([0.51, 0.80], _volume.Levels);
        Assert.Equal(80, _viewModel.Percent);

        _volume.Answer();
        Assert.Equal(80, _viewModel.Percent);
    }

    [Fact]
    public void A_volume_read_before_a_change_does_not_undo_it()
    {
        Open();
        _volume.IsSlow = true;
        _viewModel.Refresh();
        _viewModel.Refresh();

        _viewModel.ToggleMuteCommand.Execute(null);
        _volume.Answer();
        Assert.False(_viewModel.IsMuted);

        _volume.Answer();
        Assert.True(_viewModel.IsMuted);
    }

    [Fact]
    public void A_late_answer_does_not_fill_a_closed_mixer()
    {
        _mixer.IsSlow = true;
        Open();
        _viewModel.Hide();

        _mixer.Answer();

        Assert.Empty(_viewModel.Apps);
    }

    [Fact]
    public void Dragging_the_main_bar_sets_the_system_volume()
    {
        _viewModel.OnVolumeKeyHandled(_volume.State);
        _viewModel.Percent = 72;

        Assert.Equal(0.72, _volume.State!.Value.Level, 3);
        Assert.Equal(72, _viewModel.Percent);
    }

    [Fact]
    public void A_device_with_few_steps_shows_the_level_it_took()
    {
        _volume.Step = 0.1;
        _viewModel.OnVolumeKeyHandled(_volume.State);
        var changed = new List<string?>();
        _viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        _viewModel.Percent = 52;

        Assert.Equal(50, _viewModel.Percent);
        Assert.Contains(nameof(VolumeFlyoutViewModel.Percent), changed);
    }

    [Fact]
    public void The_tray_menu_opens_the_mixer_even_with_the_flyout_switched_off()
    {
        _settings.Update(s => s.VolumeFlyoutEnabled = false);

        _ = _viewModel.ToggleMixerFlyoutAsync();
        Assert.True(_viewModel is { IsVisible: true, IsMixerOpen: true });
        Assert.Equal(3, _viewModel.Apps.Count);

        // Closing the mixer changes a setting; that must not close the flyout.
        _viewModel.ToggleMixerCommand.Execute(null);
        Assert.True(_viewModel is { IsVisible: true, IsMixerOpen: false });

        _ = _viewModel.ToggleMixerFlyoutAsync();
        _ = _viewModel.ToggleMixerFlyoutAsync();
        Assert.False(_viewModel.IsVisible);
    }

    [Fact]
    public void Switching_the_flyout_off_while_it_shows_still_hides_it()
    {
        _viewModel.OnVolumeKeyHandled(_volume.State);
        _settings.Update(s => s.VolumeFlyoutEnabled = false);
        Assert.False(_viewModel.IsVisible);
    }

    [Fact]
    public void Without_a_playback_device_the_tray_menu_opens_nothing()
    {
        _volume.State = null;
        _ = _viewModel.ToggleMixerFlyoutAsync();
        Assert.False(_viewModel.IsVisible);
    }

    [Fact]
    public void Hiding_by_itself_lets_go_of_the_apps_too()
    {
        Open();
        var before = _mixer.Releases;
        _timer.Fire();
        Assert.False(_viewModel.IsVisible);
        Assert.True(_mixer.Releases > before);
    }
}
