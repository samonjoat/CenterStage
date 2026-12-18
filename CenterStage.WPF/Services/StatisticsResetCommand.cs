namespace CenterStage.WPF.Services;

/// <summary>The application dispatcher accepts reset and drains the native/storage work before releasing its services.</summary>
internal sealed class StatisticsResetCommand(TaskScheduler? scheduler = null)
{
    private Task? _accepted;
    private bool _closing;

    public Task? Unacknowledged => _accepted;

    public Task Start(Action reset)
    {
        ObjectDisposedException.ThrowIf(_closing, this);
        if (_accepted is { IsCompleted: false }) return _accepted;
        return _accepted = Task.Factory.StartNew(reset, CancellationToken.None,
            TaskCreationOptions.DenyChildAttach, scheduler ?? TaskScheduler.Default);
    }

    public void Acknowledge(Task work)
    {
        if (ReferenceEquals(_accepted, work)) _accepted = null;
    }

    public string? Drain()
    {
        _closing = true;
        try { _accepted?.GetAwaiter().GetResult(); return null; }
        catch (Exception ex) { return ex.Message; }
    }
}
