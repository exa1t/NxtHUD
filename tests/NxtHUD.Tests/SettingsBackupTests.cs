using NxtHUD.Core.Settings;
using NxtHUD.Core.ViewModels;

namespace NxtHUD.Tests;

public sealed class SettingsBackupTests : IDisposable
{
    private readonly TempDirectory _folder = new();
    private readonly InMemorySettingsService _settings = new();
    private readonly SettingsViewModel _viewModel;

    public SettingsBackupTests() => _viewModel = new SettingsViewModel(_settings, new FakeStartupService(), "1.0", "settings.json");

    public void Dispose()
    {
        _viewModel.Dispose();
        _folder.Dispose();
    }

    [Fact]
    public void Settings_come_back_as_they_were_saved()
    {
        var path = _folder.File("backup.json");
        _settings.Update(s =>
        {
            s.Theme = AppTheme.Dark;
            s.StatsHotkey = "Ctrl+Alt+S";
            s.HiddenBluetoothDevices = "A4C139DF8C50";
            s.PinnedMediaSessionId = "Spotify.exe";
        });
        var saved = _settings.Current;

        _viewModel.SaveBackup(path);
        Assert.True(_viewModel.HasBackupMessage);
        _settings.Replace(new AppSettings());
        _viewModel.RestoreBackup(path);

        Assert.Equal(saved, _settings.Current);
        Assert.Contains("backup.json", _viewModel.BackupMessage, StringComparison.Ordinal);
        Assert.False(_viewModel.HasError);
    }

    [Fact]
    public void What_belongs_to_this_pc_stays()
    {
        var path = _folder.File("backup.json");
        File.WriteAllText(path, SettingsService.Export(new AppSettings { StartWithWindows = false, LastAnnouncedUpdate = "1.0.0", CompactLayout = true }));
        _settings.Update(s =>
        {
            s.StartWithWindows = true;
            s.LastAnnouncedUpdate = "9.0.0";
        });

        _viewModel.RestoreBackup(path);

        Assert.True(_settings.Current.CompactLayout);
        Assert.True(_settings.Current.StartWithWindows);
        Assert.Equal("9.0.0", _settings.Current.LastAnnouncedUpdate);
    }

    [Theory]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{\"name\": \"some other app\", \"theme\": \"Light\"}")]
    [InlineData("{\"schemaVersion\": \"x\"}")]
    [InlineData("{\"schemaVersion\": 3, \"flyoutTimeoutMs\": {}}")]
    public void A_file_that_is_not_settings_changes_nothing(string text)
    {
        var path = _folder.File("other.json");
        File.WriteAllText(path, text);
        _settings.Update(s => s.Theme = AppTheme.Dark);
        var before = _settings.Current;

        _viewModel.RestoreBackup(path);

        Assert.Same(before, _settings.Current);
        Assert.True(_viewModel.HasError);
        Assert.Equal(NxtHUD.Core.Localization.Localizer.Instance.Get("Backup_Failed"), _viewModel.ErrorTitle);
        Assert.False(_viewModel.HasBackupMessage);
    }

    [Fact]
    public void Values_out_of_range_are_put_right()
    {
        var restored = SettingsService.Import("{\"schemaVersion\": 3, \"statsIntervalMs\": 1, \"theme\": \"Purple\", \"outputHotkey\": \"what\"}")!;

        Assert.Equal(AppSettings.MinStatsIntervalMs, restored.StatsIntervalMs);
        Assert.Equal(AppTheme.System, restored.Theme);
        Assert.Equal(string.Empty, restored.OutputHotkey);
    }

    [Fact]
    public void Files_that_are_missing_or_huge_are_an_error_and_nothing_more()
    {
        _viewModel.RestoreBackup(_folder.File("missing.json"));
        Assert.True(_viewModel.HasError);

        var huge = _folder.File("huge.json");
        File.WriteAllBytes(huge, new byte[2 * 1024 * 1024]);
        _viewModel.RestoreBackup(huge);
        Assert.True(_viewModel.HasError);

        _viewModel.SaveBackup(Path.Combine(_folder.Path, "no such folder", "x.json"));
        Assert.True(_viewModel.HasError);
        Assert.False(_viewModel.HasBackupMessage);
    }
}
