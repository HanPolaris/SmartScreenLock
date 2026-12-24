using SmartScreenLock.Core.Models;

namespace SmartScreenLock.Core.Interfaces;

public interface IExemptionEvaluator
{
    Task<ExemptionEvaluationResult> EvaluateAsync(ExemptionConfig config, CancellationToken ct);
}

public interface IProcessMonitor
{
    IReadOnlyList<string> GetRunningProcesses();
}
