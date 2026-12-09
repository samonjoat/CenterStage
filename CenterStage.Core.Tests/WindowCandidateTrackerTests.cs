using System.Drawing;
using CenterStage.Core.Monitoring;

namespace CenterStage.Core.Tests;

public sealed class WindowCandidateTrackerTests
{
    private static WindowCandidateTracker Create(params WindowObservation[] baseline)
    {
        var tracker = new WindowCandidateTracker(_ => new WindowWatchOptions());
        tracker.Initialize(new(true, baseline), 0, new HashSet<IntPtr>());
        return tracker;
    }
    private static WindowScan Scan(params WindowObservation[] windows) => new(true, windows);

    [Fact]
    public void HiddenStartupWindow_IsStillBaseline_WhenItBecomesEligible()
    {
        var window = WindowTestSource.Window(eligible: false);
        var tracker = Create(window);
        Assert.Empty(tracker.Observe(Scan(window with { Eligible = true }), 1000));
        Assert.False(tracker.HasPending);
    }

    [Fact]
    public void CenteredWindow_IsNotCenteredAgain_AfterHideShowOrCloaking()
    {
        var window = WindowTestSource.Window();
        var tracker = Create();
        Assert.Empty(tracker.Observe(Scan(window), 0));
        Assert.Single(tracker.Observe(Scan(window), 300));
        var reservation = Assert.IsType<CenteringReservation>(tracker.Reserve(window, 1, 300));
        tracker.Complete(reservation, true, true, 300);
        Assert.Empty(tracker.Observe(Scan(window with { Eligible = false }), 400));
        Assert.Empty(tracker.Observe(Scan(window), 900));
        Assert.False(tracker.HasPending);
    }

    [Fact]
    public void DestroyedBaselineHandle_CanHaveANewLifetime_EvenWithSameProcessAndThread()
    {
        var window = WindowTestSource.Window();
        var tracker = Create(window);
        tracker.Signal(new(window.Identity.Handle, WindowSignalKind.Destroyed));
        Assert.Empty(tracker.Observe(Scan(window), 500));
        Assert.Single(tracker.Observe(Scan(window), 800));
    }

    [Fact]
    public void ChangedProcessOrThread_IsANewIdentity_AndDoesNotInheritOldUserOwnership()
    {
        var window = WindowTestSource.Window();
        var tracker = Create(window);
        tracker.Signal(new(window.Identity.Handle, WindowSignalKind.MoveStarted, window.Identity.ThreadId));
        var replacement = WindowTestSource.Window(process: 11, thread: 21);
        Assert.Empty(tracker.Observe(Scan(replacement), 500));
        Assert.Single(tracker.Observe(Scan(replacement), 800));
    }

    [Fact]
    public void UnknownStartupIdentity_BecomingKnown_DoesNotMakeItNew()
    {
        var tracker = Create(WindowTestSource.Window(eligible: false, process: 0, thread: 0));
        Assert.Empty(tracker.Observe(Scan(WindowTestSource.Window()), 1000));
    }

    [Fact]
    public void LateInitialization_WaitsForEligibilityAndStableGeometry()
    {
        var tracker = Create();
        var window = WindowTestSource.Window(eligible: false, bounds: Rectangle.Empty);
        Assert.Empty(tracker.Observe(Scan(window), 0));
        window = WindowTestSource.Window();
        Assert.Empty(tracker.Observe(Scan(window), 3000));
        Assert.Single(tracker.Observe(Scan(window), 3100));
    }

    [Fact]
    public void WatchDeadline_StopsLateOrUnresponsiveCandidates()
    {
        var tracker = Create();
        tracker.Observe(Scan(WindowTestSource.Window(eligible: false)), 0);
        Assert.Empty(tracker.Observe(Scan(WindowTestSource.Window()), 5000));
        Assert.Empty(tracker.Observe(Scan(WindowTestSource.Window()), 6000));
        Assert.False(tracker.HasPending);
    }

    [Fact]
    public void FailedNativeAttempts_RetryWithinBudget_ThenStopAtThree()
    {
        var tracker = Create();
        var window = WindowTestSource.Window();
        tracker.Observe(Scan(window), 0);
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var now = 300 + attempt * 150;
            Assert.Single(tracker.Observe(Scan(window), now));
            var reservation = Assert.IsType<CenteringReservation>(tracker.Reserve(window, 1, now));
            var expected = attempt < 2 ? AutomaticCompletionOutcome.RetryScheduled : AutomaticCompletionOutcome.Exhausted;
            Assert.Equal(expected, tracker.Complete(reservation, false, true, now));
        }
        Assert.Empty(tracker.Observe(Scan(window), 1000));
        Assert.False(tracker.HasPending);
    }

    [Fact]
    public void PermanentFailure_ExpiresImmediatelyWithoutRetrying()
    {
        var tracker = Create();
        var window = WindowTestSource.Window();
        tracker.Observe(Scan(window), 0);
        Assert.Single(tracker.Observe(Scan(window), 300));
        var reservation = Assert.IsType<CenteringReservation>(tracker.Reserve(window, 1, 300));
        Assert.Equal(AutomaticCompletionOutcome.Exhausted, tracker.Complete(reservation, false, true, 300, retryable: false));
        Assert.False(tracker.HasPending);
        Assert.Empty(tracker.Observe(Scan(window), 500));
    }

    [Fact]
    public void TransientFailure_PastNextRetryWatchDeadline_ReturnsExhausted()
    {
        var tracker = Create();
        var window = WindowTestSource.Window(eligible: false);
        tracker.Observe(Scan(window), 0);
        var eligible = WindowTestSource.Window();
        Assert.Empty(tracker.Observe(Scan(eligible), 4750));
        Assert.Single(tracker.Observe(Scan(eligible), 4860));
        var reservation = Assert.IsType<CenteringReservation>(tracker.Reserve(eligible, 1, 4860));
        Assert.Equal(AutomaticCompletionOutcome.Exhausted, tracker.Complete(reservation, false, true, 4860, retryable: true));
        Assert.False(tracker.HasPending);
    }

    [Fact]
    public void CancelledBeforeNativeMove_DoesNotConsumeTheNativeRetryBudget()
    {
        var tracker = Create();
        var window = WindowTestSource.Window();
        tracker.Observe(Scan(window), 0);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var now = 300 + attempt * 150;
            Assert.Single(tracker.Observe(Scan(window), now));
            var reservation = Assert.IsType<CenteringReservation>(tracker.Reserve(window, 1, now));
            tracker.Complete(reservation, false, false, now);
        }
        Assert.Single(tracker.Observe(Scan(window), 1200));
    }

    [Fact]
    public void MoveStartAndEndBetweenScans_PermanentlySuppressAutomaticMovement()
    {
        var tracker = Create();
        var window = WindowTestSource.Window();
        tracker.Observe(Scan(window), 0);
        tracker.Signal(new(window.Identity.Handle, WindowSignalKind.MoveStarted, window.Identity.ThreadId));
        tracker.Signal(new(window.Identity.Handle, WindowSignalKind.MoveEnded, window.Identity.ThreadId));
        Assert.Empty(tracker.Observe(Scan(window), 300));
        Assert.Empty(tracker.Observe(Scan(window), 1000));
    }

    [Fact]
    public void MoveBeforeFirstObservation_IsRemembered()
    {
        var tracker = Create();
        var window = WindowTestSource.Window();
        tracker.Signal(new(window.Identity.Handle, WindowSignalKind.MoveStarted, window.Identity.ThreadId));
        tracker.Observe(Scan(window), 0);
        Assert.Empty(tracker.Observe(Scan(window), 300));
    }

    [Fact]
    public void FinalSnapshotMovingFlag_SuppressesWithoutAnEvent()
    {
        var tracker = Create();
        var window = WindowTestSource.Window();
        tracker.Observe(Scan(window), 0);
        Assert.Single(tracker.Observe(Scan(window), 300));
        Assert.Null(tracker.Reserve(window with { IsMoving = true }, 1, 300));
        Assert.Empty(tracker.Observe(Scan(window), 500));
    }

    [Fact]
    public void GeometryChangeAtReservation_ReturnsToStabilityChecking()
    {
        var tracker = Create();
        var window = WindowTestSource.Window();
        tracker.Observe(Scan(window), 0);
        tracker.Observe(Scan(window), 300);
        var changed = window with { Bounds = new Rectangle(200, 100, 800, 600) };
        Assert.Null(tracker.Reserve(changed, 1, 300));
        Assert.Empty(tracker.Observe(Scan(changed), 350));
        Assert.Single(tracker.Observe(Scan(changed), 400));
    }

    [Fact]
    public void IncompleteScan_DoesNotRetireKnownLifetimes()
    {
        var window = WindowTestSource.Window();
        var tracker = Create(window);
        Assert.Empty(tracker.Observe(new(false, Array.Empty<WindowObservation>()), 100));
        Assert.Empty(tracker.Observe(Scan(window), 500));
    }

    [Fact]
    public void CreateDuringBaseline_IsNew_ButDuplicateCreateDoesNotResetACompletedWindow()
    {
        var window = WindowTestSource.Window();
        var tracker = new WindowCandidateTracker(_ => new WindowWatchOptions());
        tracker.Initialize(Scan(window), 0, new HashSet<IntPtr> { window.Identity.Handle });
        Assert.Single(tracker.Observe(Scan(window), 300));
        var reservation = Assert.IsType<CenteringReservation>(tracker.Reserve(window, 1, 300));
        tracker.Complete(reservation, true, true, 300);
        tracker.Signal(new(window.Identity.Handle, WindowSignalKind.Created));
        Assert.Empty(tracker.Observe(Scan(window), 500));
    }

    [Fact]
    public void OldReservation_CannotCompleteANewerAttempt()
    {
        var tracker = Create();
        var window = WindowTestSource.Window();
        tracker.Observe(Scan(window), 0);
        tracker.Observe(Scan(window), 300);
        var first = Assert.IsType<CenteringReservation>(tracker.Reserve(window, 1, 300));
        tracker.Complete(first, false, true, 300);
        tracker.Observe(Scan(window), 450);
        var second = Assert.IsType<CenteringReservation>(tracker.Reserve(window, 1, 450));
        tracker.Complete(first, true, true, 450);
        Assert.True(tracker.IsCurrent(second, window, 450));
    }

    [Fact]
    public void LostSignalReconciliation_SuppressesExistingAndNewPendingCandidates()
    {
        var tracker = Create();
        tracker.Observe(Scan(WindowTestSource.Window()), 0);
        tracker.SuppressPending();
        Assert.Empty(tracker.Observe(Scan(WindowTestSource.Window(), WindowTestSource.Window(2)), 300, suppressNew: true));
        Assert.Empty(tracker.Observe(Scan(WindowTestSource.Window(), WindowTestSource.Window(2)), 600));
    }
}
