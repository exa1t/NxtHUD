using NxtHUD.Core.Flyouts;
using Xunit;

namespace NxtHUD.Tests;

public class FullscreenRuleTests
{
    private static readonly ScreenCoveringWindow Overlay = new(IsClickThrough: true, CanBeActivated: false, IsMaximized: false);
    private static readonly ScreenCoveringWindow Game = new(IsClickThrough: false, CanBeActivated: true, IsMaximized: false);

    [Fact]
    public void AnOverlayAloneIsNotAFullscreenApp() => Assert.True(FullscreenRule.IsOnlyOverlays([Overlay]));

    [Fact]
    public void AGameUnderAnOverlayStillCounts()
    {
        Assert.False(FullscreenRule.IsOnlyOverlays([Overlay, Game]));
        Assert.False(FullscreenRule.IsOnlyOverlays([Game, Overlay]));
    }

    [Fact]
    public void AFullscreenAppCounts() => Assert.False(FullscreenRule.IsOnlyOverlays([Game]));

    [Fact]
    public void WindowsIsBelievedWhenNothingIsFound() => Assert.False(FullscreenRule.IsOnlyOverlays([]));

    [Fact]
    public void AMaximizedWindowUnderAnOverlayIsNotFullscreen() =>
        Assert.True(FullscreenRule.IsOnlyOverlays([Overlay, Game with { IsMaximized = true }]));

    [Fact]
    public void AWindowThatCannotBeUsedIsNoFullscreenApp() =>
        Assert.True(FullscreenRule.IsOnlyOverlays([Overlay, Game with { CanBeActivated = false }]));

    [Fact]
    public void AClickThroughWindowIsAnOverlayEvenIfItCouldBeActivated() =>
        Assert.True(FullscreenRule.IsOnlyOverlays([Overlay with { CanBeActivated = true }]));
}
