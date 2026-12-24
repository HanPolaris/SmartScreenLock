using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace SmartScreenLock.Core.Services;

public sealed record LogEntry(DateTimeOffset Time, string Type, string Source, string Detail);

public sealed class EventLogService(string root, int retentionDays, TimeProvider clock)
{
    private readonly string _directory = Path.Combine(root, "logs");
    private readonly Queue<LogEntry> _recent = new();
    private DateOnly? _lastCleanup;

    public int RetentionDays { get; set; } = retentionDays;
    public event Action<LogEntry?>? Changed;
    public IEnumerable<LogEntry> Recent => _recent.Reverse().Take(5);

    private IEnumerable<string> LogFiles() => !Directory.Exists(_directory) ? [] :
        Directory.EnumerateFiles(_directory, "*.jsonl").Where(path =>
            DateOnly.TryParseExact(Path.GetFileNameWithoutExtension(path), "yyyy-MM-dd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out _));

    public IReadOnlyList<LogEntry> ReadAll()
    {
        var entries = new List<LogEntry>();
        foreach (var file in LogFiles().Order(StringComparer.Ordinal))
        {
            foreach (var line in File.ReadLines(file))
            {
                try
                {
                    if (JsonSerializer.Deserialize<LogEntry>(line) is { Type: not null, Source: not null, Detail: not null } entry)
                        entries.Add(entry);
                }
                catch (JsonException ex) { Trace.TraceWarning($"跳过不完整的日志行 · {ex.Message}"); }
            }
        }
        entries.Reverse();
        return entries;
    }

    public static IEnumerable<LogEntry> Filter(IEnumerable<LogEntry> entries, string? type, string keyword) =>
        entries.Where(e => (type == null || e.Type == type) && (keyword.Length == 0 ||
            e.Type.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
            e.Source.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
            e.Detail.Contains(keyword, StringComparison.OrdinalIgnoreCase)));

    public static void Export(string path, IReadOnlyList<LogEntry> entries)
    {
        if (Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase))
            File.WriteAllText(path, JsonSerializer.Serialize(entries, new JsonSerializerOptions { WriteIndented = true }));
        else File.WriteAllLines(path, entries.Select(e => $"[{e.Time:yyyy-MM-dd HH:mm:ss}] [{e.Type}] {e.Source} · {e.Detail}"));
    }

    public void Clear()
    {
        foreach (var file in LogFiles()) File.Delete(file);
        _recent.Clear();
        Changed?.Invoke(null);
    }
    public string? WriteError { get; private set; }

    public void Write(string type, string source, string detail)
    {
        var entry = new LogEntry(clock.GetLocalNow(), type, source, detail);
        if (_recent.Count == 500) _recent.Dequeue();
        _recent.Enqueue(entry);
        try
        {
            var day = DateOnly.FromDateTime(entry.Time.Date);
            Directory.CreateDirectory(_directory);
            File.AppendAllText(Path.Combine(_directory, day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".jsonl"),
                JsonSerializer.Serialize(entry) + Environment.NewLine);
            if (_lastCleanup != day)
            {
                foreach (var path in Directory.EnumerateFiles(_directory, "*.jsonl"))
                    if (DateOnly.TryParseExact(Path.GetFileNameWithoutExtension(path), "yyyy-MM-dd",
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) &&
                        day.DayNumber - date.DayNumber >= RetentionDays)
                        File.Delete(path);
                _lastCleanup = day;
            }
            WriteError = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            WriteError = ex.Message;
            Trace.TraceError(ex.ToString());
        }
        Changed?.Invoke(entry);
    }
}
