using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace NxtHUD.Views.Pages;

public partial class GeneralPage : Page
{
    public GeneralPage()
    {
        InitializeComponent();
        DataContext = App.Current.Services.SettingsViewModel;
    }

    private const string FileFilter = "NxtHUD (*.json)|*.json";

    private void OnSaveBackupClick(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = FileFilter, FileName = "NxtHUD settings.json", AddExtension = true };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
        {
            App.Current.Services.SettingsViewModel.SaveBackup(dialog.FileName);
        }
    }

    private void OnRestoreBackupClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = FileFilter };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
        {
            App.Current.Services.SettingsViewModel.RestoreBackup(dialog.FileName);
        }
    }
}
