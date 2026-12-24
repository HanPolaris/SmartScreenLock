namespace SmartScreenLock.Core.Interfaces;

public record struct MonitorBounds(int X, int Y, int Width, int Height, string DeviceName, bool IsPrimary);

public interface IDisplayService
{
    event Action? Changed;
    IReadOnlyList<MonitorBounds> Enumerate();
    void Cover(nint handle, MonitorBounds bounds);
    void Raise(nint handle);
    void PreventActivation(nint handle);
}
