using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace NxtHUD.Core.ViewModels;

/// <summary>One choice in the media flyout's row of players: a player, or "Auto".</summary>
public sealed class MediaPlayerOption : ObservableObject
{
    private string _name;
    private bool _isSelected;

    /// <param name="appId">The player's app id, or null for "Auto" (follow the one Windows picks).</param>
    /// <param name="name">What the user reads.</param>
    /// <param name="isSelected">Whether it is the current choice.</param>
    /// <param name="select">Called with <paramref name="appId"/> when the user picks it.</param>
    public MediaPlayerOption(string? appId, string name, bool isSelected, Action<string?> select)
    {
        ArgumentNullException.ThrowIfNull(select);
        AppId = appId;
        _name = name;
        _isSelected = isSelected;
        SelectCommand = new RelayCommand(() => select(appId));
    }

    public string? AppId { get; }

    public string Name
    {
        get => _name;
        internal set => SetProperty(ref _name, value);
    }

    public bool IsSelected
    {
        get => _isSelected;
        internal set => SetProperty(ref _isSelected, value);
    }

    public IRelayCommand SelectCommand { get; }
}
