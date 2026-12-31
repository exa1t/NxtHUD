using NxtHUD.Core.Audio;
using NxtHUD.Core.Localization;
using NxtHUD.Core.Settings;
using NxtHUD.Core.ViewModels;

namespace NxtHUD.Tests;

public class OutputSwitchTests
{
    private sealed class FakeOutputs : IAudioDeviceService
    {
        public List<AudioDevice> Devices { get; set; } =
        [
            new("a", "Speakers", AudioDeviceKind.Speakers, true),
            new("b", "Monitor", AudioDeviceKind.Display, false),
            new("c", "Headphones", AudioDeviceKind.Headphones, false),
        ];

        public bool Refuses { get; set; }

        public TaskCompletionSource? Busy { get; set; }

        public async Task<IReadOnlyList<AudioDevice>> GetDevicesAsync()
        {
            if (Busy is not null)
            {
                await Busy.Task;
            }

            return Devices.ToList();
        }

        public Task<bool> SetDefaultAsync(string id)
        {
            if (!Refuses)
            {
                Devices = Devices.Select(device => device with { IsDefault = device.Id == id }).ToList();
            }

            return Task.FromResult(!Refuses);
        }
    }

    private readonly InMemorySettingsService _settings = new();
    private readonly FakeOutputs _outputs = new();
    private readonly FakeDelayTimer _timer = new();

    private OutputFlyoutViewModel Create() => new(_outputs, _settings, _timer, Localizer.Instance);

    [Fact]
    public async Task Each_press_goes_to_the_next_device_and_round_again()
    {
        using var flyout = Create();
        var seen = new List<string>();
        for (var i = 0; i < 4; i++)
        {
            await flyout.SwitchAsync();
            seen.Add(flyout.Text);
        }

        Assert.Equal(["Monitor", "Headphones", "Speakers", "Monitor"], seen);
        Assert.True(flyout.IsVisible);
        Assert.Equal(AudioDeviceOption.DisplayGlyph, flyout.Glyph);
    }

    [Fact]
    public async Task Skipped_devices_are_left_out()
    {
        _settings.Update(s => s.SkippedOutputDevices = "b");
        using var flyout = Create();

        await flyout.SwitchAsync();
        Assert.Equal("Headphones", flyout.Text);
        await flyout.SwitchAsync();
        Assert.Equal("Speakers", flyout.Text);
    }

    [Fact]
    public async Task From_a_skipped_device_it_goes_on_to_one_that_is_not()
    {
        _settings.Update(s => s.SkippedOutputDevices = "a");
        using var flyout = Create();

        await flyout.SwitchAsync();

        Assert.Equal("Monitor", flyout.Text);
    }

    [Fact]
    public async Task With_nothing_to_switch_to_it_shows_the_one_in_use()
    {
        _settings.Update(s => s.SkippedOutputDevices = "b;c");
        using var flyout = Create();

        await flyout.SwitchAsync();

        Assert.Equal("Speakers", flyout.Text);
        Assert.True(flyout.IsVisible);
    }

    [Fact]
    public async Task When_windows_refuses_it_does_not_claim_otherwise()
    {
        _outputs.Refuses = true;
        using var flyout = Create();

        await flyout.SwitchAsync();

        Assert.Equal("Speakers", flyout.Text);
    }

    [Fact]
    public async Task Without_any_device_it_says_so()
    {
        _outputs.Devices = [];
        using var flyout = Create();

        await flyout.SwitchAsync();

        Assert.Equal(Localizer.Instance.Get("Output_None"), flyout.Text);
    }

    [Fact]
    public async Task Pressing_twice_while_windows_is_busy_goes_two_further()
    {
        _outputs.Busy = new TaskCompletionSource();
        using var flyout = Create();

        var first = flyout.SwitchAsync();
        await flyout.SwitchAsync();
        _outputs.Busy.SetResult();
        await first;

        Assert.Equal("Headphones", flyout.Text);
    }

    [Fact]
    public void Without_a_current_device_the_first_is_next()
    {
        var devices = _outputs.Devices.Select(device => device with { IsDefault = false }).ToList();

        Assert.Equal("a", OutputFlyoutViewModel.Next(devices, string.Empty)?.Id);
        Assert.Null(OutputFlyoutViewModel.Next([], string.Empty));
    }

    [Fact]
    public void The_list_of_skipped_devices_can_be_changed_one_at_a_time()
    {
        var list = OutputFlyoutViewModel.SetSkipped(null, "{0.0.0}.{b}", true);
        list = OutputFlyoutViewModel.SetSkipped(list, "{0.0.0}.{a}", true);
        list = OutputFlyoutViewModel.SetSkipped(list, "{0.0.0}.{A}", true);
        Assert.Equal("{0.0.0}.{A};{0.0.0}.{b}", list);

        list = OutputFlyoutViewModel.SetSkipped(list, "{0.0.0}.{a}", false);
        Assert.Equal("{0.0.0}.{b}", list);
        Assert.Equal(string.Empty, OutputFlyoutViewModel.SetSkipped(list, "{0.0.0}.{b}", false));
    }

    [Fact]
    public async Task The_settings_list_the_devices_and_save_the_boxes()
    {
        _settings.Update(s => s.SkippedOutputDevices = "b");
        using var viewModel = new SettingsViewModel(_settings, new FakeStartupService(), "1.0", "settings.json");

        await viewModel.RefreshOutputDevicesAsync(_outputs);

        Assert.True(viewModel.HasOutputDevices);
        Assert.Equal([true, false, true], viewModel.OutputDevices.Select(device => device.IsIncluded));

        viewModel.OutputDevices[2].IsIncluded = false;
        Assert.Equal("b;c", _settings.Current.SkippedOutputDevices);
        viewModel.OutputDevices[1].IsIncluded = true;
        Assert.Equal("c", _settings.Current.SkippedOutputDevices);
    }

    [Fact]
    public void Shortcuts_read_and_save_their_own_keys()
    {
        using var viewModel = new SettingsViewModel(_settings, new FakeStartupService(), "1.0", "settings.json");

        viewModel.OutputShortcut.Keys = "ctrl+alt+o";
        viewModel.MicrophoneShortcut.Keys = "Ctrl+Alt+K";

        Assert.Equal("Ctrl+Alt+O", _settings.Current.OutputHotkey);
        Assert.Equal("Ctrl+Alt+K", _settings.Current.MicrophoneHotkey);
        Assert.Equal("Ctrl+Alt+O", viewModel.OutputShortcut.Keys);
        Assert.All(viewModel.Shortcuts, shortcut =>
        {
            Assert.DoesNotContain('[', shortcut.Title);
            Assert.DoesNotContain('[', shortcut.Description);
        });
    }
}

public class WidgetWheelTests
{
    private readonly InMemorySettingsService _settings = new();
    private readonly List<int> _steps = [];

    private TaskbarWidgetViewModel Create() => new(new FakeMediaService(), _settings, () => { }, null, _steps.Add);

    [Fact]
    public void A_notch_is_a_step()
    {
        using var widget = Create();

        widget.OnWheel(120);
        widget.OnWheel(-240);

        Assert.Equal([1, -2], _steps);
    }

    [Fact]
    public void Small_turns_add_up_and_turning_back_starts_afresh()
    {
        using var widget = Create();

        widget.OnWheel(50);
        widget.OnWheel(50);
        Assert.Empty(_steps);
        widget.OnWheel(50);
        Assert.Equal([1], _steps);

        widget.OnWheel(-100);
        Assert.Equal([1], _steps);
        widget.OnWheel(-20);
        Assert.Equal([1, -1], _steps);
    }

    [Fact]
    public void Switched_off_it_does_nothing()
    {
        _settings.Update(s => s.WidgetScrollsVolume = false);
        using var widget = Create();

        widget.OnWheel(120);

        Assert.Empty(_steps);
    }
}
