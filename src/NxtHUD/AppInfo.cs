using System.IO;
using System.Reflection;

namespace NxtHUD;

/// <summary>Names, paths and version of this app, in one place.</summary>
internal static class AppInfo
{
    public const string Name = "NxtHUD";

    /// <summary>Identifies this app for the single-instance check.</summary>
    /// <remarks>
    /// LEGACY INTERNAL ID: it still says "NxtFlyout", the app's old name, and must never change.
    /// The uninstaller (RunningMutex in installer\NxtHUD.iss) uses the same value to see whether
    /// the app is still running, and a running NxtFlyout and a new NxtHUD see each other as the
    /// same app instead of running side by side.
    /// </remarks>
    public const string InstanceId = "NxtFlyout-6f0e2c1a-9b7d-4c35-8e21-3d5a7b9c0f42";

    /// <summary>Passed on the command line when Windows starts the app at sign-in.</summary>
    public const string AutostartArgument = "--autostart";

    /// <summary>Passed when the app starts itself again: wait for the old copy to be gone.</summary>
    public const string RestartedArgument = "--restarted";

    public static string Version { get; } = ReadVersion();

    /// <summary>Redirects to the newest release's page; the update check reads the tag from it.</summary>
    public const string LatestReleaseUrl = "https://github.com/exa1t/NxtHUD/releases/latest";

    /// <summary>Releases' files are below this, as "v1.9.0/NxtHUD-Setup-1.9.0.exe".</summary>
    public const string ReleaseDownloadsUrl = "https://github.com/exa1t/NxtHUD/releases/download/";

    /// <summary>%AppData%\NxtHUD</summary>
    public static string DataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Name);

    public static string SettingsPath => Path.Combine(DataDirectory, "settings.json");

    public static string LogDirectory => Path.Combine(DataDirectory, "logs");

    public static string LogPath => Path.Combine(LogDirectory, "nxthud.log");

    /// <summary>The command line Windows should run at sign-in to start this app.</summary>
    public static string GetAutostartCommand()
    {
        var processPath = Environment.ProcessPath
            ?? throw new InvalidOperationException("The path of the running executable is unknown.");

        var command = $"\"{processPath}\"";

        // When launched as "dotnet NxtHUD.dll", the process is dotnet.exe and needs the dll as its argument.
        if (string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            var entryAssembly = Assembly.GetEntryAssembly()?.Location;
            if (!string.IsNullOrEmpty(entryAssembly))
            {
                command += $" \"{entryAssembly}\"";
            }
        }

        return $"{command} {AutostartArgument}";
    }

    private static string ReadVersion()
    {
        var version = typeof(AppInfo).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;

        if (string.IsNullOrEmpty(version))
        {
            return "0.0.0";
        }

        // Drop build metadata such as "+<commit hash>".
        var plus = version.IndexOf('+');
        return plus >= 0 ? version[..plus] : version;
    }
}
