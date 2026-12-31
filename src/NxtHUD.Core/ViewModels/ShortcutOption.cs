using CommunityToolkit.Mvvm.ComponentModel;
using NxtHUD.Core.Localization;

namespace NxtHUD.Core.ViewModels;

/// <summary>One shortcut in the settings: what it does and the keys for it.</summary>
public sealed class ShortcutOption : ObservableObject
{
    private readonly string _textKey;
    private readonly Func<string> _get;
    private readonly Action<string> _set;
    private bool _isTaken;

    /// <param name="textKey">Texts are stored under this with "_Title" and "_Description" after it.</param>
    /// <param name="glyph">Its icon.</param>
    /// <param name="get">Reads the keys from the settings.</param>
    /// <param name="set">Saves them.</param>
    internal ShortcutOption(string textKey, string glyph, Func<string> get, Action<string> set)
    {
        _textKey = textKey;
        Glyph = glyph;
        _get = get;
        _set = set;
    }

    public string Glyph { get; }

    public string Title => Localizer.Instance.Get(_textKey + "_Title");

    public string Description => Localizer.Instance.Get(_textKey + "_Description");

    /// <summary>Such as "Ctrl+Alt+M"; empty for none.</summary>
    public string Keys
    {
        get => _get();
        set => _set(value ?? string.Empty);
    }

    /// <summary>Whether something else already uses the keys, so that they do nothing here.</summary>
    public bool IsTaken
    {
        get => _isTaken;
        set => SetProperty(ref _isTaken, value);
    }

    /// <summary>Shows what the settings and the language say now.</summary>
    internal void Refresh() => OnPropertyChanged(string.Empty);
}
