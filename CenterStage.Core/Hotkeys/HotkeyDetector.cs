using Microsoft.Extensions.Logging;

namespace CenterStage.Core.Hotkeys;

/// <summary>Recognizes separate modifier taps within one monotonic timeout window.</summary>
public sealed class HotkeyDetector : IHotkeyDetector
{
    private readonly ILogger<HotkeyDetector>? _logger;
    private readonly TimeProvider _clock;
    private readonly object _gate = new();
    private readonly Queue<long> _presses = new(5);
    private readonly HashSet<int> _down = new(3);
    private readonly HashSet<int> _otherDown = new();
    private TimeSpan _timeout = TimeSpan.FromMilliseconds(500);
    private string _hotkey = "Shift";
    private int _pressCount = 3;
    private bool _interrupted, _disposed;
    private long _pressedAt;

    public HotkeyDetector(ILogger<HotkeyDetector>? logger = null, TimeProvider? clock = null)
    { _logger = logger; _clock = clock ?? TimeProvider.System; }

    public TimeSpan Timeout { get { lock (_gate) return _timeout; } }
    public event Action? HotkeyDetected;

    public void Configure(string hotkey, int presses, TimeSpan timeout)
    {
        if (hotkey is not ("Shift" or "Control" or "Alt")) throw new ArgumentOutOfRangeException(nameof(hotkey));
        if (presses is < 2 or > 3) throw new ArgumentOutOfRangeException(nameof(presses));
        if (timeout <= TimeSpan.Zero || timeout > TimeSpan.FromSeconds(2)) throw new ArgumentOutOfRangeException(nameof(timeout));
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _hotkey = hotkey;
            _pressCount = presses;
            _timeout = timeout;
            Reset();
        }
    }

    public void SetTimeout(TimeSpan timeout)
    {
        if (timeout <= TimeSpan.Zero || timeout > TimeSpan.FromSeconds(2))
            throw new ArgumentOutOfRangeException(nameof(timeout), "Timeout must be between 1ms and 2000ms");
        lock (_gate) { ObjectDisposedException.ThrowIf(_disposed, this); _timeout = timeout; Reset(); }
        _logger?.LogDebug("Hotkey timeout set to {Timeout}ms", timeout.TotalMilliseconds);
    }

    public void SetHotkey(string hotkey)
    {
        if (hotkey is not ("Shift" or "Control" or "Alt")) throw new ArgumentOutOfRangeException(nameof(hotkey));
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _hotkey = hotkey; Reset();
        }
        _logger?.LogDebug("Hotkey set to {Hotkey}", hotkey);
    }

    public void SetPressCount(int pressCount)
    {
        if (pressCount is < 2 or > 3) throw new ArgumentOutOfRangeException(nameof(pressCount));
        lock (_gate) { ObjectDisposedException.ThrowIf(_disposed, this); _pressCount = pressCount; Reset(); }
        _logger?.LogDebug("Hotkey press count set to {PressCount}", pressCount);
    }

    public void ProcessKeyEvent(int vkCode, IntPtr wParam, IntPtr lParam)
    {
        var message = wParam.ToInt64();
        var down = message is 0x100 or 0x104;
        var up = message is 0x101 or 0x105;
        if ((!down && !up) || vkCode is < 1 or > 254) return;
        Action? recognized = null;
        lock (_gate)
        {
            if (_disposed) return;
            if (!IsConfiguredKey(vkCode))
            {
                if (down) { _otherDown.Add(vkCode); _presses.Clear(); _interrupted = _down.Count != 0; }
                else _otherDown.Remove(vkCode);
                return;
            }
            var now = _clock.GetTimestamp();
            if (down)
            {
                if (!_down.Add(vkCode)) return; // Auto-repeat is not another tap.
                if (_down.Count == 1) _pressedAt = now;
                else { _interrupted = true; _presses.Clear(); } // Overlapping sides are a chord.
                if (_otherDown.Count != 0) { _interrupted = true; _presses.Clear(); }
                return;
            }
            if (!_down.Remove(vkCode) || _down.Count != 0) return;
            if (_interrupted || _clock.GetElapsedTime(_pressedAt, now) > _timeout)
            { _interrupted = false; _presses.Clear(); return; }
            while (_presses.TryPeek(out var oldest) && _clock.GetElapsedTime(oldest, now) > _timeout) _presses.Dequeue();
            _presses.Enqueue(now);
            if (_presses.Count >= _pressCount) { _presses.Clear(); recognized = HotkeyDetected; }
        }
        // Subscribers capture/queue promptly, outside the input-state lock. No raw-input diagnostics.
        if (recognized == null) return;
        foreach (Action handler in recognized.GetInvocationList())
        {
            lock (_gate) { if (_disposed) return; }
            try { handler(); }
            catch (Exception ex) { _logger?.LogError(ex, "Shortcut action subscriber failed"); }
        }
    }

    // Caller owns _gate. Configuration/start invalidates both completed and held partial gestures.
    private bool IsConfiguredKey(int key) => _hotkey switch
    {
        "Shift" => key is 0x10 or 0xA0 or 0xA1,
        "Control" => key is 0x11 or 0xA2 or 0xA3,
        "Alt" => key is 0x12 or 0xA4 or 0xA5,
        _ => false
    };
    private void Reset() { _presses.Clear(); _down.Clear(); _otherDown.Clear(); _interrupted = false; }

    public void Dispose()
    {
        lock (_gate) { if (_disposed) return; _disposed = true; Reset(); HotkeyDetected = null; }
    }
}
