using System.Windows.Controls;

namespace NxtHUD.Views.Pages;

public partial class BatteryPage : Page
{
    public BatteryPage()
    {
        InitializeComponent();
        DataContext = App.Current.Services.SettingsViewModel;
    }
}
