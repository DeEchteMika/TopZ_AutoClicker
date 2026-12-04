using System.Text.Json.Serialization;
using System.Windows.Input;

namespace TopZ_AutoClicker.Core;

public enum ActionKind { Mouse, Keyboard }

public enum MouseButtonKind { Left, Right, Middle }

public enum ClickKind { Single, Double }

public enum KeyMode
{
    /// <summary>Press and release the key once per interval.</summary>
    Press,

    /// <summary>Hold the key down until the run stops, repeating key-down every interval like Windows auto-repeat.</summary>
    Hold,
}

public enum PositionMode { CurrentCursor, Fixed }

public enum RepeatMode { Count, UntilStopped }

public enum RunMode { Simple, Sequence }

/// <summary>
/// Everything the user can set in the main window. Saved as JSON between sessions.
/// </summary>
public sealed class AppSettings
{
    // Interval
    public int IntervalHours { get; set; }
    public int IntervalMinutes { get; set; }
    public int IntervalSeconds { get; set; }
    public int IntervalMilliseconds { get; set; } = 100;

    // Action
    public ActionKind Action { get; set; } = ActionKind.Mouse;
    public MouseButtonKind Button { get; set; } = MouseButtonKind.Left;
    public ClickKind ClickType { get; set; } = ClickKind.Single;
    public KeyCombo Key { get; set; } = new(KeyInterop.VirtualKeyFromKey(System.Windows.Input.Key.Space));
    public KeyMode KeyMode { get; set; } = KeyMode.Press;

    // Repeat
    public RepeatMode Repeat { get; set; } = RepeatMode.UntilStopped;
    public int RepeatCount { get; set; } = 10;

    // Position
    public PositionMode Position { get; set; } = PositionMode.CurrentCursor;
    public int FixedX { get; set; }
    public int FixedY { get; set; }

    // Hotkeys
    public KeyCombo StartStopHotkey { get; set; } = new(KeyInterop.VirtualKeyFromKey(System.Windows.Input.Key.F6));
    public KeyCombo EmergencyHotkey { get; set; } = new(KeyInterop.VirtualKeyFromKey(System.Windows.Input.Key.Escape));

    // Safety
    public bool CornerStopEnabled { get; set; } = true;
    public bool MaxRunEnabled { get; set; }
    public int MaxRunHours { get; set; }
    public int MaxRunMinutes { get; set; } = 10;
    public int MaxRunSeconds { get; set; }

    /// <summary>Stop when this many programs are opened within <see cref="ProgramStopSeconds"/> (runaway clicking).</summary>
    public bool ProgramStopEnabled { get; set; } = true;
    public int ProgramStopCount { get; set; } = 2;
    public int ProgramStopSeconds { get; set; } = 10;

    // Updates
    public bool CheckForUpdates { get; set; } = true;

    // Mode and sequence
    public RunMode Mode { get; set; } = RunMode.Simple;

    /// <summary>The profile that was open last time, reopened at startup.</summary>
    public string? LastProfilePath { get; set; }

    // Window size, once the user has resized it (null: the window fits its content)
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }

    [JsonIgnore]
    public TimeSpan Interval =>
        new TimeSpan(0, IntervalHours, IntervalMinutes, IntervalSeconds, IntervalMilliseconds);

    [JsonIgnore]
    public TimeSpan MaxRunTime =>
        new TimeSpan(MaxRunHours, MaxRunMinutes, MaxRunSeconds);
}
