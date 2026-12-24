namespace SmartScreenLock.Core.Interfaces;

public interface IStartupService
{
    bool IsElevated { get; }
    Task ConfigureAsync(bool enabled, bool elevated, bool wasElevated, CancellationToken ct);
    void RestartElevated();
}
