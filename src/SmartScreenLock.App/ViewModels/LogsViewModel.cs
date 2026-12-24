using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using SmartScreenLock.Core.Interfaces;
using SmartScreenLock.Core.Services;

namespace SmartScreenLock.App.ViewModels;

public sealed partial class LogsViewModel(EventLogService log, IDispatcherService dispatcher) : ObservableObject
{
    private const string All = "全部类型";
    private IReadOnlyList<LogEntry> _history = [];
    private bool _active;
    [ObservableProperty] private string[] _types = [All];
    [ObservableProperty] private string? _selectedType = All;
    [ObservableProperty] private string _keyword = "";
    [ObservableProperty] private LogEntry[] _rows = [];
    [ObservableProperty] private string _error = "";

    public void Start()
    {
        if (_active) return;
        _active = true;
        log.Changed += OnLogChanged;
        Reload();
    }

    public void Stop()
    {
        _active = false;
        log.Changed -= OnLogChanged;
        _history = [];
        Rows = [];
    }

    private void OnLogChanged(LogEntry? entry) => dispatcher.Post(() =>
    {
        if (!_active) return;
        if (entry == null || _history.Count > 0 && _history[0].Time.Date != entry.Time.Date)
        {
            Reload();
            return;
        }
        _history = [entry, .. _history];
        if (!Types.Contains(entry.Type))
        {
            var selected = SelectedType;
            Types = [.. Types, entry.Type];
            SelectedType = selected;
        }
        Filter();
    });

    private void Reload()
    {
        if (!_active) return;
        try
        {
            _history = log.ReadAll();
            var selected = SelectedType;
            Types = [All, .. _history.Select(e => e.Type).Distinct().Order()];
            SelectedType = selected != null && Types.Contains(selected) ? selected : All;
            Error = "";
            Filter();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error = "无法读取日志 · " + ex.Message;
        }
    }

    partial void OnKeywordChanged(string value) => Filter();
    partial void OnSelectedTypeChanged(string? value) => Filter();

    private void Filter() =>
        Rows = EventLogService.Filter(_history, SelectedType == All ? null : SelectedType, Keyword.Trim()).ToArray();
}
