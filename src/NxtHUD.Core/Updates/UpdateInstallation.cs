using CommunityToolkit.Mvvm.ComponentModel;

namespace NxtHUD.Core.Updates;

public enum UpdateInstallState
{
    Idle,
    Downloading,

    /// <summary>The installer is running and is about to close the app.</summary>
    Installing,
    Failed,
}

/// <summary>Takes an update from "available" to installed: download, check, run the installer.</summary>
/// <remarks>Members are used from the UI thread; the download itself does not block it.</remarks>
public sealed class UpdateInstallation : ObservableObject
{
    private readonly Func<string, IProgress<int>, Task<string>> _download;
    private readonly Func<string, Task> _runInstaller;
    private Task? _running;
    private UpdateInstallState _state;
    private int _percent;

    /// <param name="download">Downloads and checks a version's installer and returns its path.</param>
    /// <param name="runInstaller">
    /// Runs the installer and completes when it has ended. A successful one closes this app before
    /// that, so an installer that ends while the app is still here did not do its job.
    /// </param>
    public UpdateInstallation(Func<string, IProgress<int>, Task<string>> download, Func<string, Task> runInstaller)
    {
        ArgumentNullException.ThrowIfNull(download);
        ArgumentNullException.ThrowIfNull(runInstaller);
        _download = download;
        _runInstaller = runInstaller;
    }

    public UpdateInstallState State
    {
        get => _state;
        private set => SetProperty(ref _state, value);
    }

    /// <summary>How much of the installer has arrived, 0 to 100.</summary>
    public int Percent
    {
        get => _percent;
        private set => SetProperty(ref _percent, value);
    }

    public bool IsBusy => State is UpdateInstallState.Downloading or UpdateInstallState.Installing;

    /// <summary>Why the last try failed.</summary>
    public Exception? LastError { get; private set; }

    /// <summary>Installs <paramref name="version"/>; a second call while one is running joins it.</summary>
    public Task InstallAsync(string version)
    {
        if (_running is { IsCompleted: false } running)
        {
            return running;
        }

        _running = RunAsync(version);
        return _running;
    }

    private async Task RunAsync(string version)
    {
        LastError = null;
        Percent = 0;
        State = UpdateInstallState.Downloading;
        try
        {
            var progress = new Progress<int>(percent =>
            {
                // Reports are queued, so a late one can arrive after the download is done.
                if (State == UpdateInstallState.Downloading)
                {
                    Percent = Math.Max(Percent, percent);
                }
            });
            var installer = await _download(version, progress).ConfigureAwait(true);

            State = UpdateInstallState.Installing;
            await _runInstaller(installer).ConfigureAwait(true);
            LastError = new InvalidOperationException("The installer ended without updating the app.");
            State = UpdateInstallState.Failed;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LastError = ex;
            State = UpdateInstallState.Failed;
        }
    }
}
