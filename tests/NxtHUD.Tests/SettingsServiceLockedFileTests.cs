using NxtHUD.Core.Settings;

namespace NxtHUD.Tests;

/// <summary>A settings file that another program has locked while the app starts.</summary>
public sealed class SettingsServiceLockedFileTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly SettingsService _service;

    public SettingsServiceLockedFileTests()
    {
        using (var before = new SettingsService(SettingsPath, TimeSpan.Zero))
        {
            before.Update(s => s.FlyoutTimeoutMs = 7000);
        }

        _service = new SettingsService(SettingsPath, TimeSpan.Zero);
    }

    private string SettingsPath => _temp.File("settings.json");

    public void Dispose()
    {
        _service.Dispose();
        _temp.Dispose();
    }

    private FileStream Lock() => new(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.None);

    private AppSettings OnDisk()
    {
        using var reader = new SettingsService(SettingsPath, TimeSpan.Zero);
        Assert.Equal(SettingsLoadResult.Loaded, reader.Load());
        return reader.Current;
    }

    [Fact]
    public void A_change_after_the_lock_is_gone_keeps_the_rest_of_the_file()
    {
        using (Lock())
        {
            Assert.Equal(SettingsLoadResult.Unreadable, _service.Load());
        }

        _service.Update(s => s.StartWithWindows = true);

        Assert.Equal(7000, _service.Current.FlyoutTimeoutMs);
        Assert.Equal(7000, OnDisk().FlyoutTimeoutMs);
        Assert.True(OnDisk().StartWithWindows);
    }

    [Fact]
    public void A_change_during_the_lock_is_applied_on_top_of_the_file_later()
    {
        using (Lock())
        {
            _service.Load();
            _service.Update(s => s.StartWithWindows = true);
            Assert.True(_service.Current.StartWithWindows);
            Assert.False(_service.RetryLoad());
        }

        Assert.True(_service.RetryLoad());

        Assert.Equal(7000, _service.Current.FlyoutTimeoutMs);
        Assert.Equal(7000, OnDisk().FlyoutTimeoutMs);
        Assert.True(OnDisk().StartWithWindows);
    }

    [Fact]
    public void Saving_never_replaces_a_file_that_was_not_read()
    {
        using (Lock())
        {
            _service.Load();
        }

        Assert.Throws<IOException>(_service.Save);
        Assert.Equal(7000, OnDisk().FlyoutTimeoutMs);
    }

    [Fact]
    public void Reading_the_file_later_announces_the_settings()
    {
        using (Lock())
        {
            _service.Load();
        }

        var announced = 0;
        _service.Changed += (_, e) => announced = e.Current.FlyoutTimeoutMs;
        _service.RetryLoad();

        Assert.Equal(7000, announced);
    }

    [Fact]
    public void A_short_lock_is_waited_out()
    {
        var file = Lock();
        using var release = new Timer(_ => file.Dispose(), null, 120, Timeout.Infinite);

        Assert.Equal(SettingsLoadResult.Loaded, _service.Load());
        Assert.Equal(7000, _service.Current.FlyoutTimeoutMs);
    }
}
