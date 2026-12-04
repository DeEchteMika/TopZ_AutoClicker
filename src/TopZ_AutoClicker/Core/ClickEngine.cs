using System.Diagnostics;
using TopZ_AutoClicker.Input;
using static TopZ_AutoClicker.Native.NativeMethods;

namespace TopZ_AutoClicker.Core;

public enum StopReason
{
    Finished,
    User,
    EmergencyHotkey,
    ScreenCorner,
    MaxRunTime,
    ProgramsOpened,
    Error,
}

/// <summary>A snapshot of the settings for one run, so changes in the window cannot affect a run in progress.</summary>
public sealed record RunPlan(
    ActionKind Action,
    MouseButtonKind Button,
    ClickKind ClickType,
    PositionMode Position,
    int FixedX,
    int FixedY,
    KeyCombo Key,
    KeyMode KeyMode,
    TimeSpan Interval,
    long? RepeatCount,
    TimeSpan? MaxRunTime)
{
    public static RunPlan From(AppSettings s) => new(
        s.Action, s.Button, s.ClickType, s.Position, s.FixedX, s.FixedY, s.Key, s.KeyMode,
        s.Interval,
        s.Repeat == RepeatMode.Count ? s.RepeatCount : null,
        s.MaxRunEnabled ? s.MaxRunTime : null);
}

/// <summary>
/// Runs the clicks or key presses on its own high-priority thread with precise timing.
/// Stop() returns immediately; the <see cref="Stopped"/> event follows once all input is released.
/// </summary>
public sealed class ClickEngine
{
    private readonly object _gate = new();
    private ManualResetEventSlim? _stopSignal;
    private StopReason? _requestedStop;
    private Thread? _thread;
    private long _count;
    private Stopwatch? _clock;

    /// <summary>Raised on the engine thread when a run has ended and all held input is released.</summary>
    public event Action<StopReason, Exception?>? Stopped;

    public bool IsRunning { get; private set; }

    /// <summary>Number of actions done in the current (or last) run.</summary>
    public long Count => Interlocked.Read(ref _count);

    public TimeSpan Elapsed => _clock?.Elapsed ?? TimeSpan.Zero;

    /// <summary>
    /// True when the last run held a key and Windows still reports it down after releasing.
    /// That happens when a program running as administrator is in front: Windows silently drops the release.
    /// </summary>
    public bool KeysLeftDown { get; private set; }

    public void Start(RunPlan plan)
    {
        lock (_gate)
        {
            if (IsRunning) return;
            IsRunning = true;
            KeysLeftDown = false;
            _requestedStop = null;
            _stopSignal = new ManualResetEventSlim(false);
            Interlocked.Exchange(ref _count, 0);
            _clock = Stopwatch.StartNew();

            var signal = _stopSignal;
            _thread = new Thread(() => Run(plan, signal))
            {
                IsBackground = true,
                Priority = ThreadPriority.AboveNormal,
                Name = "TopZ click engine",
            };
            _thread.Start();
        }
    }

    public void Stop(StopReason reason)
    {
        lock (_gate)
        {
            if (!IsRunning || _requestedStop is not null) return;
            _requestedStop = reason;
            _stopSignal?.Set();
        }
    }

    /// <summary>Stops and waits until held keys are released (used when the app closes).</summary>
    public void StopAndWait(TimeSpan timeout)
    {
        Thread? thread;
        lock (_gate) thread = _thread;
        Stop(StopReason.User);
        thread?.Join(timeout);
    }

    private void Run(RunPlan plan, ManualResetEventSlim stopSignal)
    {
        var reason = StopReason.Finished;
        Exception? error = null;
        var keyIsDown = false;

        timeBeginPeriod(1);
        try
        {
            var clock = _clock!;
            var interval = plan.Interval;
            var deadline = plan.MaxRunTime;
            var nextAt = TimeSpan.Zero;

            while (true)
            {
                if (stopSignal.IsSet) break;
                if (deadline is { } d && clock.Elapsed >= d) { reason = StopReason.MaxRunTime; break; }

                DoAction(plan, ref keyIsDown);
                var done = Interlocked.Increment(ref _count);

                if (plan.RepeatCount is { } n && done >= n) { reason = StopReason.Finished; break; }

                // Schedule on a fixed grid so the rate does not drift, but never "catch up"
                // with a burst of actions after a delay (for example when the PC was busy).
                nextAt += interval;
                var now = clock.Elapsed;
                if (now - nextAt > interval) nextAt = now;

                var waitUntil = deadline is { } dl && dl < nextAt ? dl : nextAt;
                if (!WaitUntil(clock, waitUntil, stopSignal)) break;
            }
        }
        catch (Exception ex)
        {
            reason = StopReason.Error;
            error = ex;
        }
        finally
        {
            if (keyIsDown)
            {
                try { InputSender.ReleaseKey(plan.Key); } catch { /* best effort on the way out */ }
                KeysLeftDown = InputSender.IsAnyDown(plan.Key);
            }
            timeEndPeriod(1);

            lock (_gate)
            {
                if (_requestedStop is { } requested && reason != StopReason.Error) reason = requested;
                IsRunning = false;
                _clock?.Stop();
            }
            stopSignal.Dispose();
        }

        Stopped?.Invoke(reason, error);
    }

    private static void DoAction(RunPlan plan, ref bool keyIsDown)
    {
        if (plan.Action == ActionKind.Mouse)
        {
            if (plan.Position == PositionMode.Fixed) InputSender.MoveTo(plan.FixedX, plan.FixedY);
            InputSender.Click(plan.Button, plan.ClickType);
        }
        else if (plan.KeyMode == KeyMode.Hold)
        {
            // First time: modifiers and key go down. After that: key-down again, like Windows auto-repeat.
            // Mark the key as down first, so it is released even if sending fails halfway.
            var first = !keyIsDown;
            keyIsDown = true;
            InputSender.HoldKeyDown(plan.Key, includeModifiers: first);
        }
        else
        {
            InputSender.PressKey(plan.Key);
        }
    }

    /// <summary>Waits until the clock reaches <paramref name="target"/>. Returns false when stopped first.</summary>
    private static bool WaitUntil(Stopwatch clock, TimeSpan target, ManualResetEventSlim stopSignal)
    {
        while (true)
        {
            var remaining = target - clock.Elapsed;
            if (remaining <= TimeSpan.Zero) return !stopSignal.IsSet;

            if (remaining > TimeSpan.FromMilliseconds(2))
            {
                // Sleep most of the time (wakes instantly on Stop), then spin the last ~1.5 ms for precision.
                // Sleep at most an hour per wait: very long intervals exceed what Wait() accepts.
                var sleep = remaining - TimeSpan.FromMilliseconds(1.5);
                if (sleep > TimeSpan.FromHours(1)) sleep = TimeSpan.FromHours(1);
                if (stopSignal.Wait(sleep)) return false;
            }
            else
            {
                if (stopSignal.IsSet) return false;
                Thread.SpinWait(50);
            }
        }
    }
}
