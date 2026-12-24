using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using SmartScreenLock.Core.Interfaces;
using SmartScreenLock.Core.Models;
using SmartScreenLock.Core.Services;

namespace SmartScreenLock.App.ViewModels;

public sealed partial class MainViewModel
{
    private readonly IStartupService _startup;
    public LogsViewModel Logs { get; }
    public event Action<ThemeMode>? ThemeChanged;
    public event Action? Restarting;
    public string DirectoryPath => _store.DirectoryPath;
    public string ModeLabel => _store.Portable ? "便携模式" : "标准模式";
    public bool CanElevate => !_startup.IsElevated;
    public bool AutoStart => Config.General.AutoStartOnBoot;
    public bool AdminStart => Config.General.RunAsAdmin;
    public int ThemeIndex
    {
        get => (int)Config.General.Theme;
        set
        {
            if (value == ThemeIndex || value is < 0 or > 2) return;
            TrySettings(() =>
            {
                SaveGeneral(Config.General with { Theme = (ThemeMode)value });
                ThemeChanged?.Invoke(Config.General.Theme);
            });
            OnPropertyChanged();
        }
    }

    private void SaveGeneral(GeneralSettings next)
    {
        _store.Save(Config with { ActiveProfileId = _defaultId, General = next });
        Config.General = next;
        Message = "常规设置已保存";
    }

    [RelayCommand]
    private async Task ToggleStartupAsync(string option, CancellationToken ct)
    {
        bool admin = option == "admin" && !AdminStart;
        bool enabled = option == "admin" || !AutoStart;
        try
        {
            await _startup.ConfigureAsync(enabled, admin, AdminStart, ct);
            SaveGeneral(Config.General with { AutoStartOnBoot = enabled, RunAsAdmin = admin });
            _log.Write("设置", "开机自启", !enabled ? "关闭" : admin ? "管理员计划任务" : "普通权限");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or UnauthorizedAccessException
            or IOException or System.Security.SecurityException or InvalidDataException)
        {
            SettingsError(ex);
        }
        finally
        {
            OnPropertyChanged(nameof(AutoStart));
            OnPropertyChanged(nameof(AdminStart));
        }
    }

    [RelayCommand] private void RestartElevated() => TrySettings(() =>
    {
        _startup.RestartElevated();
        Restarting?.Invoke();
    });

    [RelayCommand] private void OpenFolder() => TrySettings(() =>
    {
        using var explorer = Process.Start(new ProcessStartInfo(DirectoryPath) { UseShellExecute = true });
    });

    public void ExportConfig(string file) => TrySettings(() =>
    {
        ConfigService.Export(file, Config with { ActiveProfileId = _defaultId });
        Message = "配置已导出";
    });

    public void ImportConfig(string file) => TrySettings(() =>
    {
        var next = ConfigService.ReadImport(file);
        if (Coffee && !next.Profiles.Any(p => p.Id == ProfileId))
            throw new InvalidOperationException("导入的配置未包含当前情景，请先关闭咖啡模式");
        var keys = next.Hotkeys;
        if (CheckHotkeys(keys.QuickScreenOff, keys.WakeKey, keys.SecondaryMonitorToggle) is string error)
            throw new InvalidDataException(error);
        // Startup is a local OS setting, never grant it via imported data.
        next.General = next.General with { AutoStartOnBoot = AutoStart, RunAsAdmin = AdminStart };
        var previous = (_defaultId, _manualId);
        (_defaultId, _manualId) = (next.ActiveProfileId, null);
        if (!Save(Coffee ? next with { ActiveProfileId = ProfileId } : next))
        {
            (_defaultId, _manualId) = previous;
            return;
        }
        _log.RetentionDays = next.General.LogRetentionDays;
        NotifyRules();
        OnPropertyChanged(nameof(DefaultName));
        OnPropertyChanged(nameof(ThemeIndex));
        ThemeChanged?.Invoke(next.General.Theme);
        if (WifiEnabled) _wifi.Refresh();
        _log.Write("设置", "导入", "已校验并应用配置");
        Message = "配置已导入，保留本机自启设置";
    });

    private void TrySettings(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
            or JsonException or Win32Exception or InvalidOperationException or ArgumentException)
        {
            SettingsError(ex);
        }
    }

    private void SettingsError(Exception ex)
    {
        Message = ex is Win32Exception { NativeErrorCode: 1223 } ? "已取消权限请求" :
            "操作失败 · " + (ex is JsonException ? "请检查 JSON 格式和字段类型" : ex.Message);
        _log.Write("异常", "常规设置", ex.Message);
    }

    public void ClearLogs()
    {
        TrySettings(_log.Clear);
        OnPropertyChanged(nameof(Recent));
    }

    public void ExportLogs(string path) => TrySettings(() =>
    {
        EventLogService.Export(path, Logs.Rows);
        Message = $"已导出 {Logs.Rows.Length} 条日志";
    });
}
