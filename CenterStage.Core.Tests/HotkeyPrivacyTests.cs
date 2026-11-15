using System.Collections.Concurrent;
using CenterStage.Core.Hotkeys;
using Microsoft.Extensions.Logging;

namespace CenterStage.Core.Tests;

public sealed class HotkeyPrivacyTests
{
    [Fact]
    public void UnrecognizedInput_DoesNotProduceDiagnosticEvents()
    {
        var logger = new RecordingLogger();
        using var detector = new HotkeyDetector(logger);

        foreach (var key in new[] { 0x41, 0x42, 0x31, 0x0D, 0xA0 })
        {
            detector.ProcessKeyEvent(key, new IntPtr(0x0100), IntPtr.Zero);
            detector.ProcessKeyEvent(key, new IntPtr(0x0101), IntPtr.Zero);
        }

        Assert.Empty(logger.Messages);
    }

    [Fact]
    public void RecognizedShortcut_CapturesSynchronously_WithoutInputDiagnostics()
    {
        var logger = new RecordingLogger();
        using var detector = new HotkeyDetector(logger);
        var calls = 0;
        var caller = Environment.CurrentManagedThreadId;
        var observed = 0;
        detector.HotkeyDetected += () => { calls++; observed = Environment.CurrentManagedThreadId; };

        for (var press = 0; press < 3; press++)
        {
            detector.ProcessKeyEvent(0xA0, new IntPtr(0x0100), IntPtr.Zero);
            detector.ProcessKeyEvent(0xA0, new IntPtr(0x0101), IntPtr.Zero);
        }

        Assert.Equal(1, calls);
        Assert.Equal(caller, observed);
        Assert.Empty(logger.Messages);
    }

    private sealed class RecordingLogger : ILogger<HotkeyDetector>
    {
        public ConcurrentQueue<string> Messages { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Enqueue(formatter(state, exception));
    }
}
