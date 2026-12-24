using CommunityToolkit.Mvvm.ComponentModel;
using SmartScreenLock.Core.Models;

namespace SmartScreenLock.App.ViewModels;

public sealed partial class PolicyEditor(PowerPolicy policy) : ObservableObject
{
    public PowerPolicy Policy { get; } = policy with { };
    [ObservableProperty] private string _idle = policy.IdleScreenOffSeconds.ToString();
    [ObservableProperty] private int _unit;
    public string LockMinutes { get; set; } = (policy.DelayedLockAfterScreenOffSeconds / 60m).ToString("G8");
    public string SleepMinutes { get; set; } = (policy.DelayedPowerActionAfterScreenOffSeconds / 60m).ToString("G8");
    public int ActionIndex
    {
        get => (int)Policy.PowerActionType;
        set => Policy.PowerActionType = (PowerActionType)value;
    }

    partial void OnUnitChanged(int value)
    {
        if (decimal.TryParse(Idle, out var time) && time is >= 0 and <= 14400)
            Idle = (value == 1 ? time / 60 : decimal.Round(time * 60)).ToString("G8");
    }

    private static int Seconds(string value, int factor)
    {
        if (!decimal.TryParse(value, out var time) || time <= 0 || time > int.MaxValue / factor) return 0;
        return (int)decimal.Round(time * factor);
    }

    public PowerPolicy Read() => Policy with
    {
        IdleScreenOffSeconds = Seconds(Idle, Unit == 1 ? 60 : 1),
        DelayedLockAfterScreenOffSeconds = Seconds(LockMinutes, 60),
        DelayedPowerActionAfterScreenOffSeconds = Seconds(SleepMinutes, 60)
    };
}
