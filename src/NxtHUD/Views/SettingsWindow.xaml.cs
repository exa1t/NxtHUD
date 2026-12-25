using System.Windows;
using NxtHUD.Views.Pages;

namespace NxtHUD.Views;

/// <summary>The settings window: a Fluent navigation view with one page per area.</summary>
public partial class SettingsWindow : Wpf.Ui.Controls.FluentWindow
{
    private Type _page = typeof(GeneralPage);

    public SettingsWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    /// <summary>Opens the page with the version and the update button.</summary>
    public void ShowAbout()
    {
        _page = typeof(AboutPage);
        if (IsLoaded)
        {
            RootNavigation.Navigate(_page);
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        RootNavigation.Navigate(_page);
    }
}
