namespace CenterStage.Core.Monitoring;

public enum AutomaticCompletionOutcome { Completed, RetryScheduled, Exhausted }

public interface IWindowMonitor : IDisposable
{
    bool IsMonitoring { get; }
    string? DetectionError { get; }
    event Action? DetectionStateChanged;
    event EventHandler<List<IntPtr>>? NewWindowsDetected;
    void StartMonitoring();
    /// <summary>Stops future ticks without waiting on a callback that may itself request cancellation.</summary>
    void StopMonitoring();
    /// <summary>Drains stopped workers; when called from a callback it does not wait on itself.</summary>
    void WaitForIdle();
    CenteringReservation? TryReserve(IntPtr window);
    bool IsReservationCurrent(CenteringReservation reservation);
    bool IsReservationActive(CenteringReservation reservation);
    /// <summary>Nonblocking metadata invalidation for a manually handled window lifetime.</summary>
    void SuppressAutomatic(WindowIdentity identity);
    void Complete(CenteringReservation reservation, bool success, bool attempted);
    AutomaticCompletionOutcome CompleteAttempt(CenteringReservation reservation, bool success, bool attempted, bool retryable)
    {
        Complete(reservation, success, attempted);
        return success || !attempted ? AutomaticCompletionOutcome.Completed : AutomaticCompletionOutcome.Exhausted;
    }
}
