using SmartScreenLock.Core.Models;

namespace SmartScreenLock.Core.Services;

public readonly record struct KeyGesture(int Key, TriggerType Trigger, int Mask)
{
    public static KeyGesture From(HotkeyBinding binding, Func<string, int> resolve)
    {
        var mask = binding.Modifiers.Aggregate(0, (bits, mod) => bits | (1 << (int)mod));
        return new(resolve(binding.Key), binding.TriggerType, mask);
    }

    public string? Validate()
    {
        if (Key is <= 0 or >= 255 || (Trigger == TriggerType.Combination) != (Mask != 0))
            return "请重新录制有效按键";
        if ((Mask & 8) != 0 && Key == 0x4c ||
            Mask == 8 && Key is 0x44 or 0x45 or 0x52 or 0x09 or 0x49 or 0x58 or 0x20 ||
            (Mask & 2) != 0 && Key is 9 or 0x73 or 0x1b ||
            (Mask & 1) != 0 && Key == 0x1b || (Mask & 3) == 3 && Key == 0x2e)
            return "该组合为系统保留快捷键";
        return null;
    }

    public bool ConflictsWith(KeyGesture other) => Key == other.Key && Mask == other.Mask;
}

public enum InputAction { Pass, Block, BlockSilent, ToggleSecondary, QuickOff, Wake, Hint, Escape }

public sealed class HotkeyMatcher
{
    private readonly bool[] _held = new bool[256];
    private int _lastUp = -1;
    private long _releasedAt;
    private int _lastDown = -1;
    private long? _escapeStart;
    private long _enteredAt;
    private int _misses;
    public bool Intercepting { get; private set; }
    public KeyGesture? Secondary { get; set; }
    public bool SecondaryEnabled { get; set; }
    public KeyGesture Quick { get; set; }
    public KeyGesture? Wake { get; set; }

    public void Reset(bool intercept, long now)
    {
        Array.Clear(_held);
        _lastDown = _lastUp = -1;
        _escapeStart = null;
        _enteredAt = now;
        Intercepting = intercept;
        _misses = 0;
    }

    private int Modifiers =>
        (_held[0xA2] || _held[0xA3] || _held[17] ? 1 : 0) |
        (_held[0xA4] || _held[0xA5] || _held[18] ? 2 : 0) |
        (_held[0xA0] || _held[0xA1] || _held[16] ? 4 : 0) |
        (_held[0x5B] || _held[0x5C] ? 8 : 0);

    public bool EscapeDue(long now) => Intercepting && _escapeStart is long start && now - start >= 3000;

    public InputAction Mouse(long now) => !Intercepting ? InputAction.Pass
        : Wake is null && now - _enteredAt >= 500 ? InputAction.Wake : InputAction.Block;

    public InputAction Key(int vk, bool down, long now)
    {
        var fallback = Intercepting ? InputAction.Block : InputAction.Pass;
        if ((uint)vk >= _held.Length) return fallback;
        if (!down)
        {
            var escape = vk == 27 && EscapeDue(now);
            if (vk == 27) _escapeStart = null;
            if (Intercepting && !_held[vk]) return InputAction.Pass;
            _lastUp = _held[vk] && _lastDown == vk ? vk : -1;
            _releasedAt = now;
            _held[vk] = false;
            return escape ? InputAction.Escape : fallback;
        }
        if (_held[vk])
        {
            if (Intercepting && vk == 27 && EscapeDue(now)) return InputAction.Escape;
            return Intercepting ? InputAction.BlockSilent : InputAction.Pass;
        }
        var modifiers = Modifiers;
        _held[vk] = true;
        if (Intercepting && vk == 27) _escapeStart = now;
        var doubleTap = _lastUp == vk && now - _releasedAt <= 350;
        _lastDown = vk;
        _lastUp = -1;
        if (Intercepting && now - _enteredAt < 500)
        {
            _lastDown = -1;
            return vk == 27 ? InputAction.BlockSilent : fallback;
        }
        if (!Intercepting && SecondaryEnabled && Secondary is { } secondary &&
            vk == secondary.Key && modifiers == secondary.Mask &&
            (secondary.Trigger != TriggerType.DoubleTap || doubleTap))
        {
            _lastDown = -1;
            return InputAction.ToggleSecondary;
        }
        var target = Intercepting ? Wake : Quick;
        if (target is null) return InputAction.Wake;
        var gesture = target.Value;
        if (vk == gesture.Key && modifiers == gesture.Mask &&
            (gesture.Trigger != TriggerType.DoubleTap || doubleTap))
        {
            _lastDown = -1;
            return Intercepting ? InputAction.Wake : InputAction.QuickOff;
        }
        if (Intercepting && vk == 27) return InputAction.BlockSilent;
        if (Intercepting && ++_misses % 3 == 0) return InputAction.Hint;
        return fallback;
    }
}
