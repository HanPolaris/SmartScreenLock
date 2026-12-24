using System.Diagnostics;
using SmartScreenLock.Core.Interfaces;

namespace SmartScreenLock.Platform.Exemptions;

public sealed class ProcessMonitor(TimeProvider clock) : IProcessMonitor
{
    private readonly object _gate = new();
    private long? _last;
    private string[] _names = [];

    public IReadOnlyList<string> GetRunningProcesses()
    {
        lock (_gate)
        {
            if (_last is long last && clock.GetElapsedTime(last).TotalSeconds < 5) return _names;
            var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var process in Process.GetProcesses())
            {
                using (process)
                {
                    try { if (process.Id > 4) names.Add(process.ProcessName + ".exe"); }
                    catch (System.ComponentModel.Win32Exception) { continue; } // Protected process.
                    catch (InvalidOperationException) { continue; } // Exited during enumeration.
                }
            }
            _last = clock.GetTimestamp();
            return _names = [.. names];
        }
    }
}
