using System.Threading.Channels;
using CenterStage.Core;
using CenterStage.WPF.Models;

namespace CenterStage.WPF.ViewModels;

internal delegate Task<List<TimelineDataPoint>> TimelineBuilder(CenteringStatistics snapshot, TimePeriod period,
    DateTimeOffset now, TimeZoneInfo zone, CancellationToken cancellation);

/// <summary>One worker and one replaceable pending snapshot; only the latest request may publish.</summary>
internal sealed class LatestTimelineRefresh : IDisposable
{
    private readonly object _requestGate = new();
    private readonly Channel<Request> _requests = Channel.CreateBounded<Request>(
        new BoundedChannelOptions(1) { SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest },
        itemDropped: request => request.Done.TrySetResult());
    private readonly TimeProvider _clock;
    private readonly TimelineBuilder _build;
    private readonly Func<Action, Task> _dispatch;
    private readonly Action<List<TimelineDataPoint>> _publish;
    private readonly Action<string?> _error;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _worker;
    private long _latest;
    private int _disposed;

    public LatestTimelineRefresh(TimeProvider clock, Func<Action, Task> dispatch,
        Action<List<TimelineDataPoint>> publish, Action<string?> error, TimelineBuilder? build = null)
    {
        _clock = clock; _dispatch = dispatch; _publish = publish; _error = error;
        _build = build ?? ((stats, period, now, zone, token) =>
            Task.Run(() => TimelineAggregation.Build(stats, period, now, zone, token), token));
        _worker = Task.Run(RunAsync);
    }

    /// <summary>The caller supplies an owned snapshot that it will not mutate.</summary>
    public Task Update(CenteringStatistics snapshot, TimePeriod period, bool immediate)
    {
        lock (_requestGate)
        {
            if (Volatile.Read(ref _disposed) != 0) return Task.CompletedTask;
            var request = new Request(Interlocked.Increment(ref _latest), snapshot, period, _clock.GetUtcNow(),
                _clock.LocalTimeZone, immediate, new(TaskCreationOptions.RunContinuationsAsynchronously));
            if (!_requests.Writer.TryWrite(request)) request.Done.TrySetResult();
            return request.Done.Task;
        }
    }

    public Task Completion => _worker;
    private bool Current(Request request) => Volatile.Read(ref _disposed) == 0 && request.Version == Volatile.Read(ref _latest);

    private async Task RunAsync()
    {
        var token = _stop.Token;
        var lastStart = 0L;
        var hasStarted = false;
        try
        {
            while (await _requests.Reader.WaitToReadAsync(token).ConfigureAwait(false))
            {
                if (!_requests.Reader.TryRead(out var request)) continue;
                try
                {
                    if (!Current(request)) continue;
                    var delay = request.Immediate || !hasStarted ? TimeSpan.Zero :
                        TimeSpan.FromSeconds(1) - _clock.GetElapsedTime(lastStart, _clock.GetTimestamp());
                    if (delay > TimeSpan.Zero)
                    {
                        using var wake = CancellationTokenSource.CreateLinkedTokenSource(token);
                        var timer = Task.Delay(delay, _clock, wake.Token);
                        var changed = _requests.Reader.WaitToReadAsync(wake.Token).AsTask();
                        var completed = await Task.WhenAny(timer, changed).ConfigureAwait(false);
                        wake.Cancel();
                        if (completed == changed) continue; // Replace delayed work with the newest snapshot/period.
                        await timer.ConfigureAwait(false);
                    }
                    if (!Current(request)) continue;
                    hasStarted = true;
                    lastStart = _clock.GetTimestamp();
                    var points = await _build(request.Snapshot, request.Period, request.Now, request.Zone, token).ConfigureAwait(false);
                    await _dispatch(() =>
                    {
                        if (!Current(request)) return;
                        _publish(points);
                        _error(null);
                    }).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
                catch (Exception)
                {
                    try
                    {
                        await _dispatch(() => { if (Current(request)) _error("The activity chart could not be refreshed. Select a period to retry."); })
                            .ConfigureAwait(false);
                    }
                    catch (Exception) { /* The UI dispatcher may already be shutting down. */ }
                }
                finally { request.Done.TrySetResult(); }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally { while (_requests.Reader.TryRead(out var pending)) pending.Done.TrySetResult(); }
    }

    public void Dispose()
    {
        lock (_requestGate)
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            _requests.Writer.TryComplete();
        }
        _stop.Cancel();
        // Dispose the source only after Cancel has returned and the worker has drained its captured token.
        _ = _worker.ContinueWith(_ => _stop.Dispose(), TaskScheduler.Default);
    }

    private sealed record Request(long Version, CenteringStatistics Snapshot, TimePeriod Period, DateTimeOffset Now,
        TimeZoneInfo Zone, bool Immediate, TaskCompletionSource Done);
}
