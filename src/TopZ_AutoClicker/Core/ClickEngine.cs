using System.Diagnostics;
using TopZ_AutoClicker.Core.Sequence;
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
    TimeSpan? MaxRunTime,
    IReadOnlyList<Step>? Steps = null)
{
    /// <summary>Simple mode: one action every interval.</summary>
    public static RunPlan From(AppSettings s) => new(
        s.Action, s.Button, s.ClickType, s.Position, s.FixedX, s.FixedY, s.Key, s.KeyMode,
        s.Interval,
        s.Repeat == RepeatMode.Count ? s.RepeatCount : null,
        s.MaxRunEnabled ? s.MaxRunTime : null);

    /// <summary>Sequence mode: the steps in order, repeated. <paramref name="steps"/> must be a snapshot.</summary>
    public static RunPlan ForSequence(IReadOnlyList<Step> steps, long? repeatCount, TimeSpan? maxRunTime) => new(
        ActionKind.Mouse, MouseButtonKind.Left, ClickKind.Single, PositionMode.CurrentCursor, 0, 0,
        KeyCombo.None, KeyMode.Press, TimeSpan.Zero, repeatCount, maxRunTime, steps);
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
    private int _currentStep = -1;
    private Stopwatch? _clock;

    /// <summary>Raised on the engine thread when a run has ended and all held input is released.</summary>
    public event Action<StopReason, Exception?>? Stopped;

    public bool IsRunning { get; private set; }

    /// <summary>Simple mode: actions done. Sequence mode: loops completed.</summary>
    public long Count => Interlocked.Read(ref _count);

    /// <summary>Sequence mode: index of the step being done, or -1.</summary>
    public int CurrentStep => Volatile.Read(ref _currentStep);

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
            Volatile.Write(ref _currentStep, -1);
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
        KeyCombo? held = null; // a key this run is holding down right now

        timeBeginPeriod(1);
        try
        {
            reason = plan.Steps is { } steps
                ? RunSequence(plan, steps, stopSignal, ref held)
                : RunSimple(plan, stopSignal, ref held);
        }
        catch (Exception ex)
        {
            reason = StopReason.Error;
            error = ex;
        }
        finally
        {
            if (held is { } key)
            {
                try { InputSender.ReleaseKey(key); } catch { /* best effort on the way out */ }
                KeysLeftDown = InputSender.IsAnyDown(key);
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

    // ---- Simple mode ----------------------------------------------------------------------

    private StopReason RunSimple(RunPlan plan, ManualResetEventSlim stopSignal, ref KeyCombo? held)
    {
        var clock = _clock!;
        var interval = plan.Interval;
        var deadline = plan.MaxRunTime;
        var nextAt = TimeSpan.Zero;

        while (true)
        {
            if (stopSignal.IsSet) return StopReason.Finished;
            if (deadline is { } d && clock.Elapsed >= d) return StopReason.MaxRunTime;

            DoSimpleAction(plan, ref held);
            var done = Interlocked.Increment(ref _count);

            if (plan.RepeatCount is { } n && done >= n) return StopReason.Finished;

            // Schedule on a fixed grid so the rate does not drift, but never "catch up"
            // with a burst of actions after a delay (for example when the PC was busy).
            nextAt += interval;
            var now = clock.Elapsed;
            if (now - nextAt > interval) nextAt = now;

            var waitUntil = deadline is { } dl && dl < nextAt ? dl : nextAt;
            if (!WaitUntil(clock, waitUntil, stopSignal)) return StopReason.Finished;
        }
    }

    private static void DoSimpleAction(RunPlan plan, ref KeyCombo? held)
    {
        if (plan.Action == ActionKind.Mouse)
        {
            if (plan.Position == PositionMode.Fixed) InputSender.MoveTo(plan.FixedX, plan.FixedY);
            InputSender.Click(plan.Button, plan.ClickType);
        }
        else if (plan.KeyMode == KeyMode.Hold)
        {
            // First time: modifiers and key go down. After that: key-down again, like Windows auto-repeat.
            // Mark the key as held first, so it is released even if sending fails halfway.
            var first = held is null;
            held = plan.Key;
            InputSender.HoldKeyDown(plan.Key, includeModifiers: first);
        }
        else
        {
            InputSender.PressKey(plan.Key);
        }
    }

    // ---- Sequence mode ----------------------------------------------------------------------

    private StopReason RunSequence(RunPlan plan, IReadOnlyList<Step> steps, ManualResetEventSlim stopSignal, ref KeyCombo? held)
    {
        var clock = _clock!;
        var deadline = plan.MaxRunTime;

        while (true)
        {
            var loopStart = clock.Elapsed;
            for (var i = 0; i < steps.Count; i++)
            {
                if (stopSignal.IsSet) return StopReason.Finished;
                if (deadline is { } d && clock.Elapsed >= d) return StopReason.MaxRunTime;

                Volatile.Write(ref _currentStep, i);
                if (!DoStep(steps[i], clock, deadline, stopSignal, ref held))
                    return stopSignal.IsSet ? StopReason.Finished : StopReason.MaxRunTime;
            }

            var loops = Interlocked.Increment(ref _count);
            if (plan.RepeatCount is { } n && loops >= n) return StopReason.Finished;

            // At least 1 ms per loop, so a sequence without waits doesn't run flat out.
            if (!WaitFor(clock, loopStart + TimeSpan.FromMilliseconds(1) - clock.Elapsed, deadline, stopSignal))
                return stopSignal.IsSet ? StopReason.Finished : StopReason.MaxRunTime;
        }
    }

    /// <summary>Does one step. Returns false when the run was stopped or hit its time limit during the step.</summary>
    private static bool DoStep(Step step, Stopwatch clock, TimeSpan? deadline, ManualResetEventSlim stop, ref KeyCombo? held)
    {
        switch (step)
        {
            case ClickStep click:
                if (click.Position == PositionMode.Fixed) InputSender.MoveTo(click.X, click.Y);
                InputSender.Click(click.Button, click.ClickType);
                return true;

            case MoveStep move:
                InputSender.MoveTo(move.X, move.Y);
                return true;

            case WaitStep wait:
                return WaitFor(clock, TimeSpan.FromMilliseconds(wait.Milliseconds), deadline, stop);

            case TypeTextStep type:
                foreach (var c in InputSender.SplitForTyping(type.Text))
                {
                    if (stop.IsSet) return false;
                    InputSender.TypeChar(c);
                    if (type.DelayBetweenKeys > 0 &&
                        !WaitFor(clock, TimeSpan.FromMilliseconds(type.DelayBetweenKeys), deadline, stop))
                        return false;
                }
                return true;

            case KeyStep key when key.HoldMilliseconds > 0:
                held = key.Key;
                InputSender.HoldKeyDown(key.Key, includeModifiers: true);
                var completed = WaitFor(clock, TimeSpan.FromMilliseconds(key.HoldMilliseconds), deadline, stop);
                InputSender.ReleaseKey(key.Key);
                held = null;
                return completed;

            case KeyStep key:
                InputSender.PressKey(key.Key);
                return true;

            case ScrollStep scroll:
                InputSender.Scroll(scroll.Amount, scroll.Down);
                return true;

            default:
                return true;
        }
    }

    /// <summary>Waits for a duration, but not past the run's time limit. False when stopped or the limit was reached.</summary>
    private static bool WaitFor(Stopwatch clock, TimeSpan duration, TimeSpan? deadline, ManualResetEventSlim stop)
    {
        var target = clock.Elapsed + (duration > TimeSpan.Zero ? duration : TimeSpan.Zero);
        var limited = deadline is { } d && d < target;
        if (limited) target = deadline!.Value;
        return WaitUntil(clock, target, stop) && !limited;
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
