using System.Diagnostics;
using System.IO;
using System.Net.Http;
using Microsoft.Win32;
using NxtHUD.Core.Updates;

namespace NxtHUD.Services;

/// <summary>
/// The Windows side of updating: whether this copy can be updated in place, and downloading and
/// running the installer.
/// </summary>
internal sealed class UpdateSetup : IDisposable
{
    /// <summary>Where the installer registers itself: AppId in installer\NxtHUD.iss plus Inno Setup's "_is1".</summary>
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{B6A1F2C4-7D3E-4A59-9C1B-2E8F5D6A7B90}_is1";

    private static readonly string DownloadDirectory = Path.Combine(Path.GetTempPath(), "NxtHUD-update");

    private readonly HttpClient _http;
    private readonly UpdateDownloader _downloader;
    private readonly Func<bool> _startsWithWindows;

    public UpdateSetup(Func<bool> startsWithWindows)
    {
        _startsWithWindows = startsWithWindows;

        // No overall timeout: the downloader gives up when nothing arrives, not when it is slow.
        _http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"{AppInfo.Name}/{AppInfo.Version}");
        _downloader = new UpdateDownloader(_http, new Uri(AppInfo.ReleaseDownloadsUrl), DownloadDirectory);
    }

    /// <summary>
    /// True when this copy was put here by the installer. A portable copy has to be replaced by
    /// hand: running the installer would only add a second NxtHUD next to it.
    /// </summary>
    public static bool IsInstalled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(UninstallKey);
            return key?.GetValue("InstallLocation") is string { Length: > 0 } location
                && string.Equals(Normalize(location), Normalize(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
        {
            Log.Error("Looking up the installation failed.", ex);
            return false;
        }
    }

    public Task<string> DownloadAsync(string version, IProgress<int> progress) =>
        _downloader.DownloadAsync(version, progress, CancellationToken.None);

    /// <summary>
    /// Runs the installer with nothing but its progress window. It closes this app, replaces it and
    /// starts it again; the task completes only if it ends without getting that far.
    /// </summary>
    public async Task RunAsync(string installer)
    {
        // Setup would otherwise go by the choice made when NxtHUD was first installed, and bring back
        // a start-with-Windows entry the user has switched off in the app since.
        var autostart = _startsWithWindows() ? "autostart" : "!autostart";
        var start = new ProcessStartInfo(installer) { UseShellExecute = false };
        start.ArgumentList.Add("/SILENT");
        start.ArgumentList.Add("/SUPPRESSMSGBOXES");
        start.ArgumentList.Add("/NORESTART");
        start.ArgumentList.Add("/MERGETASKS=" + autostart);

        using var process = Process.Start(start) ?? throw new InvalidOperationException("The installer did not start.");
        await process.WaitForExitAsync().ConfigureAwait(false);
        Log.Info($"The installer ended with code {process.ExitCode} while NxtHUD was still running.");
    }

    /// <summary>Whether this start is the first one after updating to the version that is running.</summary>
    public static bool JustUpdated() => File.Exists(Path.Combine(DownloadDirectory, UpdateDownloader.FileNameFor(AppInfo.Version)));

    /// <summary>Removes the downloaded installer once it has done its work.</summary>
    public static void CleanUp()
    {
        try
        {
            if (Directory.Exists(DownloadDirectory))
            {
                Directory.Delete(DownloadDirectory, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Setup may still be finishing; the next start tries again.
            Log.Info($"Removing the downloaded installer failed: {ex.Message}");
        }
    }

    public void Dispose() => _http.Dispose();

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
