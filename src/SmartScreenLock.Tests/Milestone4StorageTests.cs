using SmartScreenLock.Core.Models;
using SmartScreenLock.Core.Services;

namespace SmartScreenLock.Tests;

public sealed class Milestone4StorageTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory().FullName;

    [Fact]
    public void ExportPreservesRulesThemeAndLocalDefault()
    {
        var path = Path.Combine(_root, "export.json");
        ConfigService.Export(path, new()
        {
            General = new() { Theme = ThemeMode.Dark },
            ProfileTriggers = new()
            {
                EnableScheduleAutoSwitch = true, ScheduleRules = [new("22:00", "08:00", "home-idle")],
                EnableWifiAutoSwitch = true, WifiRules = [new("公司网络", "travel")]
            }
        });
        var result = ConfigService.ReadImport(path);
        Assert.Equal("office-privacy", result.ActiveProfileId);
        Assert.Equal(ThemeMode.Dark, result.General.Theme);
        Assert.Equal("公司网络", Assert.Single(result.ProfileTriggers.WifiRules).Ssid);
        Assert.True(Assert.Single(result.ProfileTriggers.ScheduleRules).Matches(TimeOnly.MinValue));
    }

    [Theory]
    [InlineData("\"schemaVersion\": 1", "\"schemaVersion\": 2")]
    [InlineData("\"idleScreenOffSeconds\": 600,", "")]
    [InlineData("\"wakeKey\":", "\"other\":")]
    [InlineData("\"enabled\": true", "\"enabled\": true, \"enabled\": false")]
    [InlineData("\"id\": \"travel\"", "\"id\": \"home-idle\"")]
    [InlineData("\"wifiRules\": []", "\"wifiRules\": [{\"ssid\":\"x\",\"profileId\":\"missing\"}]")]
    [InlineData("\"modifiers\": []", "\"modifiers\": null")]
    [InlineData("\"theme\": \"System\"", "\"theme\": \"unknown\"")]
    [InlineData("\"idleScreenOffSeconds\": 600", "\"idleScreenOffSeconds\": 1")]
    public void BadImportsLeaveLocalFileIntact(string original, string invalid)
    {
        File.WriteAllText(Path.Combine(_root, "portable.flag"), "");
        var store = new ConfigService(_root);
        store.Load();
        var path = Path.Combine(_root, "config.json");
        var before = File.ReadAllText(path);
        Assert.Contains(original, before);
        var file = Path.Combine(_root, "bad.json");
        File.WriteAllText(file, before.Replace(original, invalid));
        var ex = Record.Exception(() => ConfigService.ReadImport(file));
        Assert.True(ex is InvalidDataException or System.Text.Json.JsonException);
        Assert.Equal(before, File.ReadAllText(path));
    }

    [Fact]
    public void IncompleteImportIsRejected()
    {
        var path = Path.Combine(_root, "bad.json");
        File.WriteAllText(path, "{}");
        Assert.Throws<InvalidDataException>(() => ConfigService.ReadImport(path));
    }

    [Fact]
    public void HistorySurvivesRestartAndExportsOnlyFilteredEntries()
    {
        var log = new EventLogService(_root, 7, TimeProvider.System);
        log.Write("情景", "Wi-Fi", "办公");
        log.Write("其他", "Wi-Fi", "测试");
        var folder = Path.Combine(_root, "logs");
        File.WriteAllText(Path.Combine(folder, "other.jsonl"), "unrelated");
        File.AppendAllText(Directory.GetFiles(folder).Single(p => !p.EndsWith("other.jsonl")), "{");
        var history = new EventLogService(_root, 7, TimeProvider.System).ReadAll();
        Assert.Equal(2, history.Count);
        var rows = EventLogService.Filter(history, "情景", "wi-fi").ToArray();
        Assert.Equal("办公", Assert.Single(rows).Detail);
        var path = Path.Combine(_root, "export");
        EventLogService.Export(path + ".txt", rows);
        EventLogService.Export(path + ".json", rows);
        Assert.Contains("办公", File.ReadAllText(path + ".txt"));
        Assert.Equal(rows, System.Text.Json.JsonSerializer.Deserialize<LogEntry[]>(File.ReadAllText(path + ".json")));
        log.Clear();
        Assert.Empty(log.ReadAll());
        Assert.Empty(log.Recent);
        Assert.True(File.Exists(Path.Combine(folder, "other.jsonl")));
    }

    public void Dispose() => Directory.Delete(_root, true);
}
