using SmartScreenLock.Core.Services;
using SmartScreenLock.Core.Models;

namespace SmartScreenLock.Tests;

public class StorageTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory().FullName;

    [Fact]
    public void PortableSettingsRoundTripAndRejectInvalidOverwrite()
    {
        File.WriteAllText(Path.Combine(_root, "portable.flag"), "");
        var store = new ConfigService(_root);
        Assert.Equal(_root, store.DirectoryPath);
        var config = store.Load();
        Assert.Equal(3, config.Profiles.Length);
        config.ActiveProfileId = "home-idle";
        config.ActiveProfile.AcPolicy.IdleScreenOffSeconds = 15;
        store.Save(config);
        config.ActiveProfile.AcPolicy.IdleScreenOffSeconds = 0;
        Assert.Throws<InvalidDataException>(() => store.Save(config));
        Assert.Equal(15, store.Load().ActiveProfile.AcPolicy.IdleScreenOffSeconds);
        Assert.False(File.Exists(Path.Combine(_root, "config.json.tmp")));
    }

    [Fact]
    public void StandardDirectoryDoesNotUseExecutableFolder()
    {
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "SmartScreenLock"), new ConfigService(_root).DirectoryPath);
    }

    [Fact]
    public void LegacyProfileLoadsWithoutChangingAudioAndSavesM3Settings()
    {
        File.WriteAllText(Path.Combine(_root, "portable.flag"), "");
        File.WriteAllText(Path.Combine(_root, "config.json"), """
            {"activeProfileId":"old","profiles":[{"id":"old","name":"旧情景","acPolicy":{},"dcPolicy":{}}],
             "bluetoothLock":{"enabled":true},"customProperty":7}
            """);
        var store = new ConfigService(_root);
        var config = store.Load();
        Assert.False(config.ActiveProfile.PrivacyActions.MuteOnScreenOff);
        config.ActiveProfile.PrivacyActions.PauseMediaOnScreenOff = true;
        config.ActiveProfile.Exemptions.ProcessWhitelist = [new("batch.exe", ExemptionLevel.BlockSleepOnly)];
        var multi = new MultiMonitorConfig { SecondaryMonitorDeviceNames = [@"\\.\DISPLAY2"] };
        store.Save(config with { MultiMonitor = multi });
        var loaded = store.Load();
        Assert.True(loaded.BluetoothLock.Enabled);
        Assert.True(loaded.ActiveProfile.PrivacyActions.PauseMediaOnScreenOff);
        Assert.Equal(multi.SecondaryMonitorDeviceNames, loaded.MultiMonitor.SecondaryMonitorDeviceNames);
        Assert.Equal(config.ActiveProfile.Exemptions.ProcessWhitelist, loaded.ActiveProfile.Exemptions.ProcessWhitelist);
        Assert.Equal(7, loaded.Extra!["customProperty"].GetInt32());
    }

    [Fact]
    public void InvalidExemptionThresholdCannotOverwriteSettings()
    {
        File.WriteAllText(Path.Combine(_root, "portable.flag"), "");
        var store = new ConfigService(_root);
        var config = store.Load();
        config.ActiveProfile.Exemptions.HighNetworkThresholdKBps = 0;
        Assert.Throws<InvalidDataException>(() => store.Save(config));
        Assert.Equal(500, store.Load().ActiveProfile.Exemptions.HighNetworkThresholdKBps);
    }

    private sealed class Clock : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public DateTimeOffset Now = new(2026, 5, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public void LogsRollAtMidnightAndDeleteOnlyExpiredDays()
    {
        var clock = new Clock();
        var log = new EventLogService(_root, 7, clock);
        for (int i = 0; i < 8; i++)
        {
            log.Write("test", "clock", i.ToString());
            clock.Now = clock.Now.AddDays(1);
        }
        Assert.Null(log.WriteError);
        Assert.Equal(7, Directory.GetFiles(Path.Combine(_root, "logs")).Length);
        Assert.False(File.Exists(Path.Combine(_root, "logs", "2026-05-01.jsonl")));
        Assert.Equal(["7", "6", "5", "4", "3"], log.Recent.Select(x => x.Detail));
    }

    public void Dispose() => Directory.Delete(_root, true);
}
