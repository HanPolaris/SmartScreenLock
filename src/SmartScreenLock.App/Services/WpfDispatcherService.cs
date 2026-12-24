using System.Windows.Threading;
using SmartScreenLock.Core.Interfaces;

namespace SmartScreenLock.App.Services;

internal sealed class WpfDispatcherService(Dispatcher dispatcher) : IDispatcherService
{
    public void Post(Action action) => dispatcher.BeginInvoke(action, DispatcherPriority.Send);
}
