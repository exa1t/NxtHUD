using CommunityToolkit.Mvvm.ComponentModel;

namespace NxtHUD.Core.ViewModels;

/// <summary>One line of the lists of busiest apps on the stats flyout. Empty lines stay, so that the flyout keeps its size.</summary>
public sealed class TopAppRow : ObservableObject
{
    private string _name = string.Empty;
    private string? _path;
    private string _value = string.Empty;

    public string Name
    {
        get => _name;
        private set => SetProperty(ref _name, value);
    }

    /// <summary>The app's program, for its icon.</summary>
    public string? Path
    {
        get => _path;
        private set => SetProperty(ref _path, value);
    }

    public string Value
    {
        get => _value;
        private set => SetProperty(ref _value, value);
    }

    internal void Show(string name, string? path, string value)
    {
        Name = name;
        Path = path;
        Value = value;
    }
}
