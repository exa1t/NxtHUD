using NxtHUD.Core.Audio;
using NxtHUD.Core.Settings;
using NxtHUD.Core.ViewModels;

namespace NxtHUD.Tests;

public sealed class AudioDeviceTests : IDisposable
{
    private sealed class FakeOutputs : IAudioDeviceService
    {
        public List<AudioDevice> Devices { get; set; } = new();

        public bool Refuses { get; set; }

        public int Reads { get; private set; }

        public List<string> Picked { get; } = new();

        public Action? Switched { get; set; }

        public Task<IReadOnlyList<AudioDevice>> GetDevicesAsync()
        {
            Reads++;
            return Task.FromResult<IReadOnlyList<AudioDevice>>(Devices.ToList());
        }

        public Task<bool> SetDefaultAsync(string id) => Task.FromResult(SetDefault(id));

        public bool SetDefault(string id)
        {
            Picked.Add(id);
            if (Refuses)
            {
                return false;
            }

            Devices = Devices.Select(device => device with { IsDefault = device.Id == id }).ToList();
            Switched?.Invoke();
            return true;
        }
    }

    private sealed class FakeMixer : IAudioMixerService
    {
        public List<AppVolume> Apps { get; set; } = new();

        public Task<IReadOnlyList<AppVolume>> GetAppsAsync() => Task.FromResult<IReadOnlyList<AppVolume>>(Apps.ToList());

        public void SetLevel(string id, double level)
        {
        }

        public void SetMuted(string id, bool muted)
        {
        }

        public void Release()
        {
        }
    }

    private static readonly AudioDevice Speakers = new("s", "Speakers", AudioDeviceKind.Speakers, true);
    private static readonly AudioDevice Headset = new("h", "Headset", AudioDeviceKind.Headset, false);

    private readonly FakeVolumeService _volume = new();
    private readonly FakeMixer _mixer = new();
    private readonly FakeOutputs _outputs = new() { Devices = [Speakers, Headset] };
    private readonly InMemorySettingsService _settings = new();
    private readonly VolumeFlyoutViewModel _viewModel;

    public AudioDeviceTests()
    {
        _settings.Update(s => s.VolumeFlyoutEnabled = true);
        _viewModel = new VolumeFlyoutViewModel(_volume, _settings, new FakeDelayTimer(), null, _mixer, _outputs);
    }

    public void Dispose() => _viewModel.Dispose();

    private void Open()
    {
        // Answers are then dealt with at once instead of on one of the test runner's threads.
        SynchronizationContext.SetSynchronizationContext(null);
        _viewModel.OnVolumeKeyHandled(_volume.State);
        _viewModel.ToggleMixerCommand.Execute(null);
    }

    private void Pick(string id) => _viewModel.Output!.Options.Single(option => option.Id == id).SelectCommand.Execute(null);

    [Fact]
    public void Devices_are_not_read_while_the_mixer_is_closed()
    {
        _viewModel.OnVolumeKeyHandled(_volume.State);
        _viewModel.RefreshMixer();

        Assert.Equal(0, _outputs.Reads);
        Assert.False(_viewModel.Output!.HasChoice);
    }

    [Fact]
    public void Opening_the_mixer_shows_where_sound_goes()
    {
        Open();

        Assert.True(_viewModel.Output!.HasChoice);
        Assert.False(_viewModel.Output!.IsListOpen);
        Assert.Equal("Speakers", _viewModel.Output!.Current?.Name);
        Assert.Equal(AudioDeviceOption.HeadsetGlyph, _viewModel.Output!.Options[1].Glyph);
    }

    [Fact]
    public void Picking_a_device_switches_to_it_and_folds_the_list()
    {
        Open();
        _outputs.Switched = () =>
        {
            _volume.State = new VolumeState(0.2, false);
            _mixer.Apps = [new AppVolume("game", "Game", null, 1.0, false, true)];
        };
        _viewModel.Output!.ToggleListCommand.Execute(null);
        Assert.True(_viewModel.Output!.IsListOpen);

        Pick("h");

        Assert.Equal(["h"], _outputs.Picked);
        Assert.Equal("Headset", _viewModel.Output!.Current?.Name);
        Assert.False(_viewModel.Output!.Options[0].IsDefault);
        Assert.False(_viewModel.Output!.IsListOpen);
        Assert.Equal(20, _viewModel.Percent);
        Assert.Equal("Game", Assert.Single(_viewModel.Apps).Name);
    }

    [Fact]
    public void Picking_the_device_in_use_only_folds_the_list()
    {
        Open();
        _viewModel.Output!.ToggleListCommand.Execute(null);

        Pick("s");

        Assert.Empty(_outputs.Picked);
        Assert.False(_viewModel.Output!.IsListOpen);
    }

    [Fact]
    public void A_refused_switch_leaves_everything_as_it_was()
    {
        Open();
        _viewModel.Output!.ToggleListCommand.Execute(null);
        _outputs.Refuses = true;

        Pick("h");

        Assert.Equal("Speakers", _viewModel.Output!.Current?.Name);
        Assert.True(_viewModel.Output!.IsListOpen);
    }

    [Fact]
    public void Unplugging_the_last_other_device_takes_the_choice_away()
    {
        Open();
        _viewModel.Output!.ToggleListCommand.Execute(null);
        var changed = new List<string?>();
        _viewModel.Output!.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        _outputs.Devices = [Speakers];
        _viewModel.RefreshMixer();

        Assert.False(_viewModel.Output!.HasChoice);
        Assert.False(_viewModel.Output!.IsListOpen);
        Assert.Contains(nameof(AudioDeviceChoice.HasChoice), changed);
    }

    [Fact]
    public void A_switch_made_elsewhere_shows_without_rebuilding_the_list()
    {
        Open();
        var before = _viewModel.Output!.Options[1];

        _outputs.SetDefault("h");
        _viewModel.RefreshMixer();

        Assert.Same(before, _viewModel.Output!.Options[1]);
        Assert.Same(before, _viewModel.Output!.Current);
    }

    [Fact]
    public void Closing_the_mixer_folds_the_list()
    {
        Open();
        _viewModel.Output!.ToggleListCommand.Execute(null);

        _viewModel.ToggleMixerCommand.Execute(null);
        _viewModel.ToggleMixerCommand.Execute(null);

        Assert.False(_viewModel.Output!.IsListOpen);
    }
}
