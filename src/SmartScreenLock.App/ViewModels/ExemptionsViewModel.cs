using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmartScreenLock.Core.Interfaces;
using SmartScreenLock.Core.Models;

namespace SmartScreenLock.App.ViewModels;

public sealed partial class ProcessChoice(string name) : ObservableObject
{
    public string Name { get; } = name;
    [ObservableProperty] private bool _selected;
    [ObservableProperty] private int _level;
}

public sealed partial class ExemptionsViewModel(IProcessMonitor monitor) : ObservableObject
{
    [ObservableProperty] private ExemptionConfig _draft = new();
    [ObservableProperty] private string _networkLimit = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(VisibleProcesses))] private string _search = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(VisibleProcesses))] private ProcessChoice[] _processes = [];
    public IEnumerable<ProcessChoice> VisibleProcesses =>
        Processes.Where(p => p.Name.Contains(Search.Trim(), StringComparison.OrdinalIgnoreCase));

    public void Reset(ExemptionConfig config)
    {
        Draft = config with { };
        NetworkLimit = config.HighNetworkThresholdKBps.ToString();
        Search = "";
        Processes = config.ProcessWhitelist.Select(rule => new ProcessChoice(rule.ProcessName)
        {
            Selected = true, Level = rule.Level == ExemptionLevel.BlockSleepOnly ? 1 : 0
        }).ToArray();
    }

    [RelayCommand]
    private void LoadProcesses()
    {
        var selected = Processes.Where(p => p.Selected).ToArray();
        var names = selected.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Processes = [.. selected, .. monitor.GetRunningProcesses().Where(names.Add).Select(n => new ProcessChoice(n))];
    }

    public ExemptionConfig Read() => Draft with
    {
        HighNetworkThresholdKBps = int.TryParse(NetworkLimit, out var value) ? value : 0,
        ProcessWhitelist = Processes.Where(p => p.Selected).Select(p => new ProcessRule(p.Name,
            p.Level == 1 ? ExemptionLevel.BlockSleepOnly : ExemptionLevel.BlockScreenOff)).ToArray()
    };
}
