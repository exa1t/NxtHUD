using System.Net;
using System.Security.Cryptography;
using System.Text;
using NxtHUD.Core.Updates;
using NxtHUD.Core.ViewModels;

namespace NxtHUD.Tests;

public sealed class UpdateDownloaderTests : IDisposable
{
    private static readonly byte[] Installer = Encoding.ASCII.GetBytes(new string('x', 300_000));
    private static readonly string GoodSums = $"{Convert.ToHexString(SHA256.HashData(Installer)).ToLowerInvariant()}  NxtHUD-Setup-1.9.0.exe\n{new string('0', 64)}  NxtHUD-1.9.0-portable-x64.zip\n";

    private readonly TempDirectory _temp = new();
    private readonly FakeServer _server = new();

    public void Dispose()
    {
        _server.Dispose();
        _temp.Dispose();
    }

    private UpdateDownloader Create(TimeSpan? stall = null) =>
        new(new HttpClient(_server), new Uri("https://example.test/download/"), _temp.File("updates"), stall);

    [Fact]
    public async Task Downloads_the_installer_and_checks_it()
    {
        _server.Files["/download/v1.9.0/SHA256SUMS.txt"] = () => new StringContent(GoodSums);
        _server.Files["/download/v1.9.0/NxtHUD-Setup-1.9.0.exe"] = () => new ByteArrayContent(Installer);
        var progress = new RecordingProgress();

        var path = await Create().DownloadAsync("1.9.0", progress, CancellationToken.None);

        Assert.Equal(_temp.File(Path.Combine("updates", "NxtHUD-Setup-1.9.0.exe")), path);
        Assert.Equal(Installer, await File.ReadAllBytesAsync(path));
        Assert.Equal(100, progress.Values[^1]);
        Assert.Equal(progress.Values.Order(), progress.Values);
        Assert.Single(Directory.GetFiles(_temp.File("updates")));
    }

    [Fact]
    public async Task A_file_that_does_not_match_is_thrown_away()
    {
        _server.Files["/download/v1.9.0/SHA256SUMS.txt"] = () => new StringContent(GoodSums);
        _server.Files["/download/v1.9.0/NxtHUD-Setup-1.9.0.exe"] = () => new ByteArrayContent([1, 2, 3]);

        await Assert.ThrowsAsync<InvalidDataException>(() => Create().DownloadAsync("1.9.0", null, CancellationToken.None));

        Assert.Empty(Directory.GetFiles(_temp.File("updates")));
    }

    [Fact]
    public async Task Without_a_published_checksum_nothing_is_downloaded()
    {
        _server.Files["/download/v1.9.0/SHA256SUMS.txt"] = () => new StringContent("nothing useful");

        await Assert.ThrowsAsync<InvalidDataException>(() => Create().DownloadAsync("1.9.0", null, CancellationToken.None));

        Assert.Equal(1, _server.Requests);
    }

    [Fact]
    public async Task A_missing_release_fails()
    {
        await Assert.ThrowsAsync<HttpRequestException>(() => Create().DownloadAsync("1.9.0", null, CancellationToken.None));
    }

    [Fact]
    public async Task A_download_that_stops_arriving_times_out()
    {
        _server.Files["/download/v1.9.0/SHA256SUMS.txt"] = () => new StringContent(GoodSums);
        _server.Files["/download/v1.9.0/NxtHUD-Setup-1.9.0.exe"] = () => new StreamContent(new StalledStream());

        await Assert.ThrowsAsync<TimeoutException>(
            () => Create(TimeSpan.FromMilliseconds(200)).DownloadAsync("1.9.0", null, CancellationToken.None));

        Assert.Empty(Directory.GetFiles(_temp.File("updates")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("latest")]
    [InlineData("1.9.0/../../evil")]
    [InlineData("1.9.0 ")]
    [InlineData("01.9.0")]
    public async Task Only_a_plain_version_is_accepted(string version)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Create().DownloadAsync(version, null, CancellationToken.None));
        Assert.Equal(0, _server.Requests);
    }

    [Fact]
    public void Finds_the_hash_of_the_right_file()
    {
        var hash = new string('a', 64);
        Assert.Equal(hash, UpdateDownloader.FindHash($"{new string('b', 64)}  other.exe\r\n{hash} *Setup.exe\r\n", "setup.exe"));
        Assert.Null(UpdateDownloader.FindHash($"{hash}  not-Setup.exe", "Setup.exe"));
        Assert.Null(UpdateDownloader.FindHash("abc  Setup.exe", "Setup.exe"));
    }

    private sealed class RecordingProgress : IProgress<int>
    {
        public List<int> Values { get; } = new();

        public void Report(int value) => Values.Add(value);
    }

    private sealed class FakeServer : HttpMessageHandler
    {
        public Dictionary<string, Func<HttpContent>> Files { get; } = new();

        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            return Task.FromResult(Files.TryGetValue(request.RequestUri!.AbsolutePath, out var content)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = content() }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    /// <summary>A connection that is open but never delivers anything.</summary>
    private sealed class StalledStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

public class UpdateInstallationTests
{
    private sealed class FixedRelease(string tag) : IReleaseSource
    {
        public Task<string> GetLatestTagAsync(CancellationToken cancellationToken) => Task.FromResult(tag);
    }

    [Fact]
    public async Task Downloads_then_runs_the_installer()
    {
        var download = new TaskCompletionSource<string>();
        var setup = new TaskCompletionSource();
        string? ran = null;
        var installation = new UpdateInstallation((_, _) => download.Task, path => { ran = path; return setup.Task; });

        var running = installation.InstallAsync("1.9.0");
        Assert.Equal(UpdateInstallState.Downloading, installation.State);
        Assert.Same(running, installation.InstallAsync("1.9.0"));

        download.SetResult("setup.exe");
        await WaitFor(() => installation.State == UpdateInstallState.Installing);
        Assert.Equal("setup.exe", ran);
        Assert.True(installation.IsBusy);

        // Setup ended and the app is still here, so it was not updated.
        setup.SetResult();
        await running;
        Assert.Equal(UpdateInstallState.Failed, installation.State);
        Assert.NotNull(installation.LastError);
    }

    [Fact]
    public async Task A_failed_download_runs_nothing_and_can_be_retried()
    {
        var tries = 0;
        var ran = 0;
        var installation = new UpdateInstallation(
            (_, _) => ++tries == 1 ? Task.FromException<string>(new InvalidDataException("bad")) : Task.FromResult("setup.exe"),
            _ => { ran++; return Task.CompletedTask; });

        await installation.InstallAsync("1.9.0");
        Assert.Equal(UpdateInstallState.Failed, installation.State);
        Assert.Equal(0, ran);

        await installation.InstallAsync("1.9.0");
        Assert.Equal(1, ran);
    }

    [Fact]
    public async Task Settings_offer_to_install_when_the_app_can()
    {
        var download = new TaskCompletionSource<string>();
        string? version = null;
        var checker = new UpdateChecker(new FixedRelease("v9.0.0"), "1.9.0");
        var installation = new UpdateInstallation((v, _) => { version = v; return download.Task; }, _ => Task.CompletedTask);
        using var viewModel = new SettingsViewModel(
            new InMemorySettingsService(), new FakeStartupService(), "1.9.0", "", checker, null, installation);

        Assert.False(viewModel.CanInstallUpdate);
        Assert.False(viewModel.InstallUpdateCommand.CanExecute(null));

        await viewModel.CheckForUpdatesNowCommand.ExecuteAsync(null);
        Assert.True(viewModel.CanInstallUpdate);
        Assert.False(viewModel.MustDownloadUpdate);

        viewModel.InstallUpdateCommand.Execute(null);
        Assert.Equal("9.0.0", version);
        Assert.True(viewModel.IsInstallingUpdate);
        Assert.Contains("9.0.0", viewModel.UpdateStatusText);
        Assert.Contains("0%", viewModel.UpdateStatusText);
        Assert.False(viewModel.InstallUpdateCommand.CanExecute(null));
        Assert.False(viewModel.CheckForUpdatesNowCommand.CanExecute(null));

        download.SetException(new HttpRequestException("offline"));
        await WaitFor(() => installation.State == UpdateInstallState.Failed);
        Assert.True(viewModel.InstallUpdateCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_portable_copy_only_offers_the_download()
    {
        var checker = new UpdateChecker(new FixedRelease("v9.0.0"), "1.9.0");
        using var viewModel = new SettingsViewModel(new InMemorySettingsService(), new FakeStartupService(), "1.9.0", "", checker);

        await viewModel.CheckForUpdatesNowCommand.ExecuteAsync(null);

        Assert.False(viewModel.CanInstallUpdate);
        Assert.True(viewModel.MustDownloadUpdate);
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }
}
