using System.Globalization;
using NxtHUD.Core.Localization;

namespace NxtHUD.Core.Devices;

/// <summary>Puts the time a battery will last into words, no more precise than an estimate can be.</summary>
public static class BatteryTimeText
{
    /// <summary>Such as "about 12 h left".</summary>
    public static string Left(TimeSpan left, Localizer localizer) =>
        string.Format(localizer.Culture, localizer.Get("BatteryTime_Left"), Format(left, localizer));

    /// <summary>Such as "about 5 days", "about 12 h", "about 2.5 h" or "about 40 min".</summary>
    public static string Format(TimeSpan left, Localizer localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        var hours = left.TotalHours;
        var (key, number) = hours switch
        {
            >= 48 => ("BatteryTime_Days", Math.Round(hours / 24, MidpointRounding.AwayFromZero)),
            >= 10 => ("BatteryTime_Hours", Math.Round(hours, MidpointRounding.AwayFromZero)),
            >= 0.95 => ("BatteryTime_Hours", Math.Round(hours * 2, MidpointRounding.AwayFromZero) / 2),
            _ => ("BatteryTime_Minutes", Math.Max(10, Math.Round(left.TotalMinutes / 10, MidpointRounding.AwayFromZero) * 10)),
        };
        return string.Format(localizer.Culture, localizer.Get(key), number.ToString("0.#", localizer.Culture));
    }
}
