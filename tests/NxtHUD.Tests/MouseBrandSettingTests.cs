using NxtHUD.Core.Settings;

namespace NxtHUD.Tests;

public class MouseBrandSettingTests
{
    [Fact]
    public void Automatic_is_the_default_and_unknown_values_fall_back_to_it()
    {
        Assert.Equal(MouseBrand.Automatic, new AppSettings().MouseBrand);

        var settings = new AppSettings { MouseBrand = (MouseBrand)42 };
        settings.Normalize();

        Assert.Equal(MouseBrand.Automatic, settings.MouseBrand);
    }
}
