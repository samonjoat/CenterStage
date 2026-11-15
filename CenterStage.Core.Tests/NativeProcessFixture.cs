using System.Diagnostics;
using System.Reflection;

namespace CenterStage.Core.Tests;

internal sealed class NativeProcessFixture : IDisposable
{
    private readonly Process _process;
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Task<string> _errors;
    private readonly Task _events;
    private readonly int _processId;
    public IntPtr Handle { get; private set; }
    public int ProcessId => _processId;
    private NativeProcessFixture(string mode)
    {
        var file = typeof(NativeProcessFixture).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "CenterStageNativeHostPath").Value!;
        _process = Process.Start(new ProcessStartInfo(file)
        {
            UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList = { "CenterStage.Tests." + Guid.NewGuid().ToString("N"), mode }
        })!;
        _processId = _process.Id;
        _errors = _process.StandardError.ReadToEndAsync();
        _events = ReadEvents();
    }
    public static async Task<NativeProcessFixture> Start(string mode, CancellationToken cancellation)
    {
        var fixture = new NativeProcessFixture(mode);
        try { await fixture._ready.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellation); return fixture; }
        catch { fixture.Dispose(); throw; }
    }
    private async Task ReadEvents()
    {
        while (await _process.StandardOutput.ReadLineAsync() is { } line)
        {
            var parts = line.Split('|');
            if (parts is ["ready", var handle, var process] && int.Parse(process) == _processId)
            { Handle = new IntPtr(long.Parse(handle)); _ready.TrySetResult(); }
        }
        if (!_ready.Task.IsCompleted) _ready.TrySetException(new InvalidOperationException("Native fixture exited: " + await _errors));
    }
    public void Dispose()
    {
        try
        {
            if (!_process.HasExited)
            {
                _process.StandardInput.WriteLine("quit"); _process.StandardInput.Flush(); _process.StandardInput.Close();
                if (!_process.WaitForExit(5000))
                {
                    _process.Kill(entireProcessTree: true); // Only the process created by this fixture.
                    if (!_process.WaitForExit(5000)) throw new TimeoutException("Owned native process did not exit.");
                }
            }
            _events.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        }
        finally { _process.Dispose(); }
    }
}
