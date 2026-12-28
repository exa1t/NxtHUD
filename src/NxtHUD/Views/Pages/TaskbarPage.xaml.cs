using System.Windows.Controls;

namespace NxtHUD.Views.Pages;

public partial class TaskbarPage : Page
{
    public TaskbarPage()
    {
        InitializeComponent();
        DataContext = App.Current.Services.SettingsViewModel;
    }
}
