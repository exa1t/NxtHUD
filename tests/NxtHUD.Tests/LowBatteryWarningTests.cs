using NxtHUD.Core.Devices;
using NxtHUD.Core.Localization;
using NxtHUD.Core.ViewModels;

namespace NxtHUD.Tests;

/// <summary>Warnings held back by a fullscreen app, and several devices running low together.</summary>
public class LowBatteryWarningTests
{
    private static readonly BluetoothBatteryDevice Headphones = new("A4C139DF8C50", "Headphones", 10, BluetoothDeviceKind.Headphones);
    private static readonly BluetoothBatteryDevice Keyboard = new("E5190CCDF16D", "Keyboard", 12, BluetoothDeviceKind.Keyboard);

    private readonly FakeMouseBatterySource _mouse = new();
    private readonly FakeBluetoothBatterySource _bluetooth = new();
    private readonly InMemorySettingsService _settings = new();
    private readonly FakeDelayTimer _hideTimer = new();
    private readonly FakeDelayTimer _retryTimer = new();
    private readonly Localizer _localizer = new();
    private bool _fullscreen;

    public LowBatteryWarningTests() => _localizer.SetLanguage("en");

    private MouseBatteryFlyoutViewModel Create() =>
        new(_mouse, _settings, _hideTimer, _localizer, () => _fullscreen, _bluetooth, _retryTimer);

    [Fact]
    public void A_warning_during_a_game_is_shown_once_the_game_ends()
    {
        using var flyout = Create();
        _fullscreen = true;
        _mouse.Report(19);
        Assert.False(flyout.IsVisible);

        _retryTimer.Fire();
        Assert.False(flyout.IsVisible);

        _mouse.Report(17);
        _fullscreen = false;
        _retryTimer.Fire();

        Assert.True(flyout.IsVisible);
        Assert.Equal("Mouse battery low: 17%", flyout.Text);
        Assert.False(_retryTimer.IsRunning);
    }

    [Fact]
    public void A_held_back_warning_is_shown_only_once()
    {
        using var flyout = Create();
        _fullscreen = true;
        _mouse.Report(19);
        _fullscreen = false;
        _retryTimer.Fire();
        flyout.Hide();

        _mouse.Report(15);

        Assert.False(flyout.IsVisible);
    }

    [Fact]
    public void A_held_back_warning_is_dropped_when_the_mouse_was_charged_meanwhile()
    {
        using var flyout = Create();
        _fullscreen = true;
        _mouse.Report(19);
        _mouse.Report(80);
        _fullscreen = false;
        _retryTimer.Fire();

        Assert.False(flyout.IsVisible);
        Assert.False(_retryTimer.IsRunning);
    }

    [Fact]
    public void A_held_back_warning_waits_while_the_mouse_charges()
    {
        using var flyout = Create();
        _fullscreen = true;
        _mouse.Report(15);
        _mouse.Report(15, charging: true);
        _fullscreen = false;
        _retryTimer.Fire();
        Assert.False(flyout.IsVisible);

        _mouse.Report(16);
        Assert.True(flyout.IsVisible);
    }

    [Fact]
    public void Switching_the_warning_off_drops_a_held_back_one()
    {
        using var flyout = Create();
        _fullscreen = true;
        _mouse.Report(15);
        _settings.Update(s => s.MouseLowBatteryAlert = false);
        _fullscreen = false;
        _retryTimer.Fire();

        Assert.False(flyout.IsVisible);
        Assert.False(_retryTimer.IsRunning);
    }

    [Fact]
    public void Devices_that_run_low_together_are_both_named()
    {
        using var flyout = Create();

        _bluetooth.Report(Headphones, Keyboard);

        Assert.Equal("Headphones battery low: 10%\nKeyboard battery low: 12%", flyout.Text);
    }

    [Fact]
    public void A_second_warning_joins_the_one_on_screen()
    {
        using var flyout = Create();
        _bluetooth.Report(Headphones);

        _mouse.Report(15);

        Assert.Equal("Headphones battery low: 10%\nMouse battery low: 15%", flyout.Text);
    }

    [Fact]
    public void A_later_warning_does_not_repeat_an_earlier_one()
    {
        using var flyout = Create();
        _bluetooth.Report(Headphones);
        _hideTimer.Fire();

        _mouse.Report(15);

        Assert.Equal("Mouse battery low: 15%", flyout.Text);
    }
}
