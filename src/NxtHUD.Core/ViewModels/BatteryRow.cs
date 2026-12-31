namespace NxtHUD.Core.ViewModels;

/// <summary>One battery on the stats flyout.</summary>
/// <param name="Glyph">What kind of device it is.</param>
/// <param name="Name">Its name.</param>
/// <param name="Detail">How long it will last, or that it is charging; empty when neither is known.</param>
/// <param name="Value">Its level.</param>
public sealed record BatteryRow(string Glyph, string Name, string Detail, string Value);
