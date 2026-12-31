using CommunityToolkit.Mvvm.ComponentModel;
using NxtHUD.Core.Stats;

namespace NxtHUD.Core.ViewModels;

/// <summary>One graph on the stats flyout: a figure's name, its value and the last few minutes of it.</summary>
public sealed class StatsGraphRow(SystemStatsKinds kind) : ObservableObject
{
    private string _name = string.Empty;
    private string _detail = string.Empty;
    private string _value = string.Empty;
    private string _secondValue = string.Empty;
    private string _scale = string.Empty;
    private IReadOnlyList<StatsPoint> _points = [];
    private IReadOnlyList<StatsPoint> _secondPoints = [];

    public SystemStatsKinds Kind { get; } = kind;

    /// <summary>Whether two lines share the graph: download and upload, or read and write.</summary>
    public bool HasSecond => Kind is SystemStatsKinds.Network or SystemStatsKinds.Disk;

    public string Name
    {
        get => _name;
        internal set => SetProperty(ref _name, value);
    }

    /// <summary>More about the figure, such as "10.9 GB / 15.8 GB". Empty when there is nothing to add.</summary>
    public string Detail
    {
        get => _detail;
        internal set => SetProperty(ref _detail, value);
    }

    public string Value
    {
        get => _value;
        internal set => SetProperty(ref _value, value);
    }

    public string SecondValue
    {
        get => _secondValue;
        internal set => SetProperty(ref _secondValue, value);
    }

    /// <summary>The value at the top of the graph, for figures without a natural limit. Empty for percentages.</summary>
    public string Scale
    {
        get => _scale;
        internal set => SetProperty(ref _scale, value);
    }

    public IReadOnlyList<StatsPoint> Points
    {
        get => _points;
        internal set => SetProperty(ref _points, value);
    }

    public IReadOnlyList<StatsPoint> SecondPoints
    {
        get => _secondPoints;
        internal set => SetProperty(ref _secondPoints, value);
    }
}
