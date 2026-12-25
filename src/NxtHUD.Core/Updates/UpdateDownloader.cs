using System.Net.Http;
using System.Security.Cryptography;

namespace NxtHUD.Core.Updates;

/// <summary>
/// Downloads a release's installer and checks it against the release's published SHA-256
/// before anyone gets to run it.
/// </summary>
public sealed class UpdateDownloader
{
    /// <summary>Give up when nothing arrives for this long; a slow download may take as long as it needs.</summary>
    private static readonly TimeSpan DefaultStallTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Far above any real installer (about 60 MB); stops a wrong answer from filling the disk.</summary>
    private const long MaxBytes = 500L * 1024 * 1024;

    private readonly HttpClient _http;
    private readonly Uri _releases;
    private readonly string _directory;
    private readonly TimeSpan _stallTimeout;

    /// <param name="http">Must follow redirects: GitHub hands downloads to another host.</param>
    /// <param name="releaseDownloads">Where the releases' files are, such as "https://github.com/exa1t/NxtHUD/releases/download/".</param>
    /// <param name="directory">Where to keep the installer; created when needed.</param>
    /// <param name="stallTimeout">For tests; null means 30 seconds.</param>
    public UpdateDownloader(HttpClient http, Uri releaseDownloads, string directory, TimeSpan? stallTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(releaseDownloads);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        _http = http;
        _releases = releaseDownloads;
        _directory = directory;
        _stallTimeout = stallTimeout ?? DefaultStallTimeout;
    }

    /// <summary>The installer's file name for a version, such as "NxtHUD-Setup-1.9.0.exe".</summary>
    public static string FileNameFor(string version) => $"NxtHUD-Setup-{version}.exe";

    /// <summary>
    /// Downloads and checks the installer of <paramref name="version"/> and returns its path.
    /// Throws when it cannot be downloaded or is not the published file; nothing is left behind then.
    /// </summary>
    public async Task<string> DownloadAsync(string version, IProgress<int>? progress, CancellationToken cancellationToken)
    {
        // The version ends up in a path and an address, so take nothing but a plain version number.
        if (!Version.TryParse(version, out var parsed) || parsed.ToString() != version)
        {
            throw new ArgumentException($"\"{version}\" is not a version number.", nameof(version));
        }

        var name = FileNameFor(version);
        var expected = FindHash(await ReadTextAsync(new Uri(_releases, $"v{version}/SHA256SUMS.txt"), cancellationToken).ConfigureAwait(false), name)
            ?? throw new InvalidDataException($"The release lists no checksum for {name}.");

        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, name);
        var partial = path + ".partial";
        try
        {
            var actual = await DownloadFileAsync(new Uri(_releases, $"v{version}/{name}"), partial, progress, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"The downloaded {name} does not match its published checksum.");
            }

            File.Move(partial, path, overwrite: true);
            return path;
        }
        catch
        {
            TryDelete(partial);
            throw;
        }
    }

    /// <summary>Finds a file's hash in the usual "hash  name" list, or null.</summary>
    public static string? FindHash(string sums, string fileName)
    {
        ArgumentNullException.ThrowIfNull(sums);
        foreach (var line in sums.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split((char[]?)null, 2, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2
                && parts[0].Length == 64
                && parts[0].All(Uri.IsHexDigit)
                && string.Equals(parts[1].TrimStart('*'), fileName, StringComparison.OrdinalIgnoreCase))
            {
                return parts[0];
            }
        }

        return null;
    }

    private async Task<string> ReadTextAsync(Uri address, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_stallTimeout);
        try
        {
            return await _http.GetStringAsync(address, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("The download server did not answer in time.");
        }
    }

    /// <summary>Saves the file and returns its SHA-256 in hex.</summary>
    private async Task<string> DownloadFileAsync(Uri address, string path, IProgress<int>? progress, CancellationToken cancellationToken)
    {
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stall.CancelAfter(_stallTimeout);
        try
        {
            using var response = await _http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, stall.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            var total = response.Content.Headers.ContentLength;
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using var input = await response.Content.ReadAsStreamAsync(stall.Token).ConfigureAwait(false);
            await using var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);

            var buffer = new byte[128 * 1024];
            long received = 0;
            var reported = -1;
            int count;
            while ((count = await input.ReadAsync(buffer, stall.Token).ConfigureAwait(false)) > 0)
            {
                stall.CancelAfter(_stallTimeout);
                received += count;
                if (received > MaxBytes)
                {
                    throw new InvalidDataException("The download is far larger than an installer should be.");
                }

                hash.AppendData(buffer, 0, count);
                await output.WriteAsync(buffer.AsMemory(0, count), stall.Token).ConfigureAwait(false);

                if (total is > 0 && (int)Math.Min(100, received * 100 / total.Value) is var percent && percent != reported)
                {
                    reported = percent;
                    progress?.Report(percent);
                }
            }

            return Convert.ToHexString(hash.GetHashAndReset());
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("The download stopped arriving.");
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The next download overwrites it, and the app clears the folder after an update.
        }
    }
}
