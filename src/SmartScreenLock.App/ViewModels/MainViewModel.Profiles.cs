using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmartScreenLock.Core.Interfaces;
using SmartScreenLock.Core.Models;
using SmartScreenLock.Core.Services;
using SmartScreenLock.Core.StateMachine;

namespace SmartScreenLock.App.ViewModels;

public sealed partial class MainViewModel
{
    private readonly IWifiSsidMonitor _wifi;
    private readonly TimeProvider _clock;
    private string _defaultId;
    private string? _manualId;
    private ProfileDecision? _decision;
    private bool _updatingChoices;

    [ObservableProperty] private string _sourceLabel = "";
    [ObservableProperty] private string _targetId = "";
    [ObservableProperty] private string _newName = "";
    [ObservableProperty] private string _ssid = "";
    [ObservableProperty] private string _startTime = "22:00";
    [ObservableProperty] private string _endTime = "08:00";
    [ObservableProperty] private WifiStatus _wifiStatus = new(null, "正在读取…");

    public Profile[] ProfileChoices => Config.Profiles;
    public string DefaultName => NameOf(_defaultId);
    public string ProfileId
    {
        get => Config.ActiveProfileId;
        set
        {
            if (!_updatingChoices && value != null && value != ProfileId) SelectManual(value);
        }
    }

    private string NameOf(string id) => Config.Profiles.First(p => p.Id == id).Name;
    public void SelectManual(string id)
    {
        if (!Config.Profiles.Any(p => p.Id == id)) return;
        _manualId = id;
        EvaluateProfile();
        OnPropertyChanged(nameof(ProfileId));
        Message = Coffee ? "咖啡模式结束后切换至 " + NameOf(id) : "手动覆盖 · " + NameOf(id);
    }

    [RelayCommand] private void UseTarget() => SelectManual(TargetId);
    [RelayCommand] private void ResumeAutomatic()
    {
        _manualId = null;
        EvaluateProfile();
        Message = Coffee ? "咖啡模式结束后恢复自动切换" : "已恢复自动切换";
    }

    private void WifiChanged(WifiStatus status)
    {
        WifiStatus = status;
        EvaluateProfile();
    }

    [RelayCommand] private void RefreshWifi() => _wifi.Refresh();
    [RelayCommand] private void UseWifi() => Ssid = WifiStatus.Ssid ?? "";

    private void EvaluateProfile()
    {
        // Never wake a sleeping or blanked display just to apply an environmental rule.
        if (_machine.State is not (PowerState.Active or PowerState.KeepAwake)) return;
        var next = ProfileScheduler.Evaluate(Config.ProfileTriggers, _defaultId, Coffee ? ProfileId : null,
            _manualId, WifiStatus.Ssid, TimeOnly.FromDateTime(_clock.GetLocalNow().DateTime));
        if (next == _decision && next.ProfileId == ProfileId) return;
        _decision = next;
        SourceLabel = next.Source switch
        {
            ProfileSource.Coffee => "咖啡模式", ProfileSource.Manual => "手动覆盖",
            ProfileSource.Wifi => "Wi-Fi 规则", ProfileSource.Schedule => "时间段规则", _ => "默认情景"
        };
        if (next.ProfileId != ProfileId)
        {
            _machine.Apply(Config with { ActiveProfileId = next.ProfileId });
            ResetEditors();
            OnPropertyChanged(nameof(Config));
            OnPropertyChanged(nameof(ProfileId));
            Message = SourceLabel + " · " + Config.ActiveProfile.Name;
        }
        _log.Write("情景", SourceLabel, Config.ActiveProfile.Name);
        OnPropertyChanged(nameof(Recent));
        Updated?.Invoke();
    }

    private void RefreshChoices()
    {
        _updatingChoices = true;
        var target = Config.Profiles.Any(p => p.Id == TargetId) ? TargetId : ProfileId;
        OnPropertyChanged(nameof(ProfileChoices));
        TargetId = target;
        OnPropertyChanged(nameof(TargetId));
        OnPropertyChanged(nameof(DefaultName));
        NotifyRules();
        _updatingChoices = false;
        Updated?.Invoke();
    }

    [RelayCommand] private void MakeDefault()
    {
        var old = _defaultId;
        _defaultId = TargetId;
        if (!Save(Config)) _defaultId = old;
        OnPropertyChanged(nameof(DefaultName));
    }

    [RelayCommand] private void EditProfile(string operation)
    {
        var selected = Config.Profiles.First(p => p.Id == TargetId);
        var name = NewName.Trim();
        var id = Guid.NewGuid().ToString("N");
        var profiles = Config.Profiles;
        switch (operation)
        {
            case "new":
                profiles = [.. profiles, new(id, name, new(), new())];
                break;
            case "copy":
                profiles = [.. profiles, selected with { Id = id, Name = name }];
                break;
            case "rename":
                id = TargetId;
                profiles = profiles.Select(p => p.Id == id ? p with { Name = name } : p).ToArray();
                break;
            default: return;
        }
        if (!Save(Config with { Profiles = profiles })) return;
        TargetId = id;
        NewName = "";
    }

    [RelayCommand] private void DeleteProfile()
    {
        if (TargetId == ProfileId || TargetId == _defaultId || TargetId == _manualId)
        {
            Message = "请先改用其他情景并更换默认情景，再删除此项";
            return;
        }
        if (Config.ProfileTriggers.WifiRules.Any(r => r.ProfileId == TargetId) ||
            Config.ProfileTriggers.ScheduleRules.Any(r => r.ProfileId == TargetId))
        {
            Message = "请先移除引用该情景的规则";
            return;
        }
        Save(Config with { Profiles = Config.Profiles.Where(p => p.Id != TargetId).ToArray() });
    }

    public bool WifiEnabled
    {
        get => Config.ProfileTriggers.EnableWifiAutoSwitch;
        set
        {
            if (value == WifiEnabled) return;
            SaveRules(Config.ProfileTriggers with { EnableWifiAutoSwitch = value });
            if (WifiEnabled) _wifi.Refresh();
        }
    }

    public bool ScheduleEnabled
    {
        get => Config.ProfileTriggers.EnableScheduleAutoSwitch;
        set { if (value != ScheduleEnabled) SaveRules(Config.ProfileTriggers with { EnableScheduleAutoSwitch = value }); }
    }

    public sealed record RuleRow(string Label, object Rule);
    public IEnumerable<RuleRow> WifiRows => Config.ProfileTriggers.WifiRules
        .Select(r => new RuleRow($"{r.Ssid}   →   {NameOf(r.ProfileId)}", r));
    public IEnumerable<RuleRow> ScheduleRows => Config.ProfileTriggers.ScheduleRules
        .Select(r => new RuleRow($"{r.StartTime} – {r.EndTime}   →   {NameOf(r.ProfileId)}", r));

    [RelayCommand] private void AddWifi() => SaveRules(Config.ProfileTriggers with
        { WifiRules = [.. Config.ProfileTriggers.WifiRules, new(Ssid, TargetId)] });
    [RelayCommand] private void AddSchedule()
    {
        var rule = new ScheduleRule(StartTime.Trim(), EndTime.Trim(), TargetId);
        if (Config.ProfileTriggers.ScheduleRules.Any(r => r.StartTime == rule.StartTime && r.EndTime == rule.EndTime))
        {
            Message = "该时段已存在，请先移除旧规则";
            return;
        }
        SaveRules(Config.ProfileTriggers with { ScheduleRules = [.. Config.ProfileTriggers.ScheduleRules, rule] });
    }
    [RelayCommand] private void RemoveRule(object rule)
    {
        var rules = Config.ProfileTriggers;
        SaveRules(rules with
        {
            WifiRules = rules.WifiRules.Where(r => !ReferenceEquals(r, rule)).ToArray(),
            ScheduleRules = rules.ScheduleRules.Where(r => !ReferenceEquals(r, rule)).ToArray()
        });
    }

    private void SaveRules(ProfileTriggers rules)
    {
        try
        {
            _store.Save(Config with { ActiveProfileId = _defaultId, ProfileTriggers = rules });
            Config.ProfileTriggers = rules;
            Message = "情景规则已保存";
            EvaluateProfile();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Message = ex.Message;
        }
        NotifyRules();
    }

    private void NotifyRules()
    {
        OnPropertyChanged(nameof(WifiRows));
        OnPropertyChanged(nameof(ScheduleRows));
        OnPropertyChanged(nameof(WifiEnabled));
        OnPropertyChanged(nameof(ScheduleEnabled));
    }
}
