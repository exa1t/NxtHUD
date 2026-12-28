using NxtHUD.Core.Flyouts;
using NxtHUD.Core.Settings;

namespace NxtHUD.Tests;

public class FullscreenRuleTests
{
    private const long Main = 1;
    private const long Second = 2;

    private static readonly StackedWindow Overlay = new(Main, CoversScreen: true, IsClickThrough: true, CanBeActivated: false, HasTitleBar: false, IsMaximized: false);
    private static readonly StackedWindow Game = new(Main, CoversScreen: true, IsClickThrough: false, CanBeActivated: true, HasTitleBar: false, IsMaximized: false);
    private static readonly StackedWindow Editor = new(Main, CoversScreen: false, IsClickThrough: false, CanBeActivated: true, HasTitleBar: true, IsMaximized: true);

    [Fact]
    public void An_overlay_alone_is_not_a_fullscreen_app()
    {
        Assert.True(FullscreenRule.IsOnlyOverlays([Overlay, Editor]));
        Assert.False(FullscreenRule.IsOnMain([Overlay, Editor], Main));
    }

    [Fact]
    public void A_game_under_an_overlay_still_counts()
    {
        Assert.False(FullscreenRule.IsOnlyOverlays([Overlay, Game]));
        Assert.False(FullscreenRule.IsOnlyOverlays([Game, Overlay]));
        Assert.True(FullscreenRule.IsOnMain([Overlay, Game], Main));
    }

    [Fact]
    public void Windows_is_believed_when_nothing_is_found()
    {
        Assert.False(FullscreenRule.IsOnlyOverlays([]));
        Assert.True(FullscreenRule.IsOnMain([Editor], Main));
    }

    [Fact]
    public void A_maximized_window_over_a_hidden_taskbar_is_not_fullscreen()
    {
        var maximized = Editor with { CoversScreen = true };

        Assert.True(FullscreenRule.IsOnlyOverlays([Overlay, maximized]));
        Assert.False(FullscreenRule.IsOnTop([maximized], Main));
    }

    [Fact]
    public void A_window_that_cannot_be_used_is_no_fullscreen_app() =>
        Assert.True(FullscreenRule.IsOnlyOverlays([Overlay, Game with { CanBeActivated = false }]));

    [Fact]
    public void A_game_on_one_display_leaves_the_other_alone()
    {
        StackedWindow[] windows = [Game, Editor with { Screen = Second }];
        Assert.True(FullscreenRule.IsOnMain(windows, Main));
        Assert.False(FullscreenRule.IsOnTop(windows, Second));

        windows = [Game with { Screen = Second }, Editor];
        Assert.False(FullscreenRule.IsOnMain(windows, Main));
        Assert.True(FullscreenRule.IsOnTop(windows, Second));
    }

    [Fact]
    public void A_film_on_the_second_display_counts_while_the_user_works_on_the_first() =>
        Assert.True(FullscreenRule.IsOnTop([Editor, Game with { Screen = Second }, Editor with { Screen = Second }], Second));

    [Fact]
    public void An_app_in_front_of_a_fullscreen_one_brings_the_taskbar_back() =>
        Assert.False(FullscreenRule.IsOnTop([Editor, Game], Main));

    [Fact]
    public void Menus_and_overlays_in_front_of_a_film_change_nothing()
    {
        var menu = Editor with { HasTitleBar = false, IsMaximized = false };
        Assert.True(FullscreenRule.IsOnTop([Overlay, menu, Game], Main));
    }

    [Fact]
    public void An_empty_display_has_no_fullscreen_app() => Assert.False(FullscreenRule.IsOnTop([Game], Second));

    [Theory]
    [InlineData(TaskbarDisplay.Main, true, false, true)]
    [InlineData(TaskbarDisplay.Main, false, true, false)]
    [InlineData(TaskbarDisplay.Others, true, true, false)]
    [InlineData(TaskbarDisplay.Others, false, true, true)]
    [InlineData(TaskbarDisplay.Others, true, false, true)] // The other display was unplugged.
    [InlineData(TaskbarDisplay.All, true, true, true)]
    [InlineData(TaskbarDisplay.All, false, true, true)]
    public void Panels_go_on_the_taskbars_the_user_picked(TaskbarDisplay choice, bool isMain, bool hasOthers, bool expected) =>
        Assert.Equal(expected, TaskbarSelection.Includes(choice, isMain, hasOthers));
}
