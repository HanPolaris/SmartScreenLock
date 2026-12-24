namespace SmartScreenLock.Core.Services;

// Weight the two boundary samples by elapsed time rather than assuming perfectly spaced ticks.
public sealed class LoadWindow
{
    private readonly Queue<(double Seconds, double Value)> _samples = [];
    private double _duration, _sum;

    public double? Add(double seconds, double value)
    {
        if (seconds <= 0 || seconds > 30)
        {
            _samples.Clear();
            _duration = _sum = 0;
            return null;
        }
        _samples.Enqueue((seconds, value));
        _duration += seconds;
        _sum += seconds * value;
        if (_duration < 30) return null;
        while (_duration - _samples.Peek().Seconds >= 30)
        {
            var old = _samples.Dequeue();
            _duration -= old.Seconds;
            _sum -= old.Seconds * old.Value;
        }
        return (_sum - (_duration - 30) * _samples.Peek().Value) / 30;
    }
}
