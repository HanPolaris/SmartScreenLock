namespace SmartScreenLock.Core.Interfaces;

public interface IDispatcherService
{
    void Post(Action action);
}
