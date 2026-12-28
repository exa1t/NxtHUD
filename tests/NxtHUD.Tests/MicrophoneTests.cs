using NxtHUD.Core.Audio;
using NxtHUD.Core.Input;
using NxtHUD.Core.Localization;
using NxtHUD.Core.Settings;
using NxtHUD.Core.ViewModels;

namespace NxtHUD.Tests;

public sealed class MicrophoneTests : IDisposable
{
    private sealed class FakeMicrophone : IMicrophoneService
    {
        /// <summary>Null for no microphone.</summary>
        public bool? Muted { get; set; } = false;

        public TaskCompletionSource<bool?>? SlowRead { get; set; }

        public Task<bool?> GetMutedAsync() => SlowRead?.Task ?? Task.FromResult(Muted);

        public Task<bool?> ToggleMutedAsync() => Task.FromResult(Muted = !Muted);
    }

    private readonly FakeMicrophone _microphone = new();
    private readonly InMemorySettingsService _settings = new();
    private readonly MicrophoneFlyoutViewModel _viewModel;

    public MicrophoneTests()
    {
        var localizer = new Localizer();
        localizer.SetLanguage("en");
        _viewModel = new MicrophoneFlyoutViewModel(_microphone, _settings, new FakeDelayTimer(), localizer);
    }

    public void Dispose() => _viewModel.Dispose();

    [Fact]
    public async Task The_shortcut_says_what_it_did()
    {
        await _viewModel.ToggleAsync(showFlyout: true);
        Assert.True(_viewModel is { IsVisible: true, IsMuted: true, Text: "Microphone is muted", Glyph: MicrophoneFlyoutViewModel.MutedGlyph });

        await _viewModel.ToggleAsync(showFlyout: true);
        Assert.True(_viewModel is { IsVisible: true, IsMuted: false, Text: "Microphone is on", Glyph: MicrophoneFlyoutViewModel.OnGlyph });
    }

    [Fact]
    public void A_button_mutes_without_the_flyout()
    {
        _viewModel.ToggleCommand.Execute(null);

        Assert.True(_viewModel is { IsVisible: false, IsMuted: true });
    }

    [Fact]
    public async Task Without_a_microphone_it_does_not_claim_to_be_muted()
    {
        _microphone.Muted = null;

        await _viewModel.ToggleAsync(showFlyout: true);

        Assert.True(_viewModel is { IsVisible: true, IsAvailable: false, IsMuted: false, Text: "No microphone found" });
    }

    [Fact]
    public async Task Muting_it_elsewhere_shows()
    {
        _microphone.Muted = true;
        await _viewModel.RefreshAsync();
        Assert.True(_viewModel.IsMuted);
    }

    [Fact]
    public async Task A_read_from_before_the_shortcut_does_not_undo_it()
    {
        _microphone.SlowRead = new TaskCompletionSource<bool?>();
        var reading = _viewModel.RefreshAsync();

        await _viewModel.ToggleAsync(showFlyout: false);
        _microphone.SlowRead.SetResult(false);
        await reading;

        Assert.True(_viewModel.IsMuted);
    }

    [Fact]
    public async Task The_taskbar_shows_a_muted_microphone_even_with_the_stats_off()
    {
        _settings.Update(s => (s.TaskbarStatsEnabled, s.ShowMutedMicrophone) = (false, true));
        using var stats = new TaskbarStatsViewModel(_settings, new FakeStatsSource(), () => { }, microphone: _viewModel);
        Assert.False(stats.IsVisible);

        await _viewModel.ToggleAsync(showFlyout: false);
        Assert.True(stats is { IsVisible: true, IsMicrophoneMuted: true, Line1: "" });

        stats.ToggleMicrophoneCommand!.Execute(null);
        Assert.True(stats is { IsVisible: false, IsMicrophoneMuted: false });
    }

    [Fact]
    public async Task The_taskbar_icon_is_off_until_asked_for()
    {
        _settings.Update(s => s.TaskbarStatsEnabled = true);
        using var stats = new TaskbarStatsViewModel(_settings, new FakeStatsSource(), () => { }, microphone: _viewModel);

        await _viewModel.ToggleAsync(showFlyout: false);
        Assert.True(stats is { IsVisible: true, IsMicrophoneMuted: false });

        _settings.Update(s => s.ShowMutedMicrophone = true);
        Assert.True(stats.IsMicrophoneMuted);

        _settings.Update(s => s.TaskbarStatsEnabled = false);
        Assert.True(stats.IsVisible);
    }

    [Theory]
    [InlineData("Ctrl+Alt+M", "Ctrl+Alt+M")]
    [InlineData(" alt + ctrl+m ", "Ctrl+Alt+M")]
    [InlineData("F9", "F9")]
    [InlineData("Shift+F13", "Shift+F13")]
    [InlineData("Win+Num0", "Win+Num0")]
    [InlineData("Pause", "Pause")]
    public void Shortcuts_survive_being_written_down(string text, string expected) =>
        Assert.Equal(expected, Hotkey.Parse(text)?.ToString());

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("M")] // Could no longer be typed.
    [InlineData("Shift+M")]
    [InlineData("Ctrl")]
    [InlineData("Ctrl+M+N")]
    [InlineData("Ctrl+Banana")]
    public void What_cannot_be_a_shortcut_is_none(string? text) => Assert.Null(Hotkey.Parse(text));

    [Fact]
    public void A_broken_shortcut_in_the_settings_file_is_dropped()
    {
        var settings = new AppSettings { MicrophoneHotkey = "Shift+M" };
        settings.Normalize();
        Assert.Equal(string.Empty, settings.MicrophoneHotkey);
    }

    [Fact]
    public void Keys_are_the_ones_windows_means()
    {
        Assert.Equal(new Hotkey(HotkeyModifiers.Ctrl | HotkeyModifiers.Alt, 0x4D), Hotkey.Parse("Ctrl+Alt+M"));
        Assert.Equal(new Hotkey(HotkeyModifiers.None, 0x78), Hotkey.Parse("F9"));
        Assert.Equal(new Hotkey(HotkeyModifiers.Win, 0x69), Hotkey.Parse("Win+Num9"));
    }
}
