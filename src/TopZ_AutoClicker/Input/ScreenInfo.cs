using System.Runtime.InteropServices;
using static TopZ_AutoClicker.Native.NativeMethods;

namespace TopZ_AutoClicker.Input;

/// <summary>
/// Screen geometry in physical pixels, across all monitors.
/// </summary>
public static class ScreenInfo
{
    /// <summary>How close (in pixels) the cursor must be to an outer corner to count as "in the corner".</summary>
    public const int CornerSize = 3;

    /// <summary>The cursor position, or null when Windows won't tell (for example on the lock screen).</summary>
    public static (int X, int Y)? TryGetCursorPosition() =>
        GetCursorPos(out var p) ? (p.X, p.Y) : null;

    /// <summary>Moves a point that is off all monitors onto the nearest monitor's edge.</summary>
    public static (int X, int Y) ClampToScreen(int x, int y)
    {
        if (IsOnScreen(x, y)) return (x, y);
        var monitor = MonitorFromPoint(new POINT(x, y), MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info)) return (x, y);
        var r = info.rcMonitor;
        return (Math.Clamp(x, r.Left, r.Right - 1), Math.Clamp(y, r.Top, r.Bottom - 1));
    }

    /// <summary>True when the point lies on any connected monitor.</summary>
    public static bool IsOnScreen(int x, int y) =>
        MonitorFromPoint(new POINT(x, y), MONITOR_DEFAULTTONULL) != IntPtr.Zero;

    /// <summary>
    /// True when the point is in an outer corner of the desktop: the corner of a monitor
    /// where the cursor cannot go further, so it is not a corner shared with another monitor.
    /// Moving the mouse into such a corner is the emergency stop gesture.
    /// </summary>
    public static bool IsInOuterCorner(int x, int y)
    {
        var monitor = MonitorFromPoint(new POINT(x, y), MONITOR_DEFAULTTONULL);
        if (monitor == IntPtr.Zero) return false;

        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info)) return false;
        var r = info.rcMonitor;

        int? outsideX = x <= r.Left + CornerSize - 1 ? r.Left - 1
                      : x >= r.Right - CornerSize ? r.Right
                      : null;
        int? outsideY = y <= r.Top + CornerSize - 1 ? r.Top - 1
                      : y >= r.Bottom - CornerSize ? r.Bottom
                      : null;
        if (outsideX is null || outsideY is null) return false;

        // Both edges must be outer edges: no other monitor directly beyond them.
        return !IsOnScreen(outsideX.Value, y)
            && !IsOnScreen(x, outsideY.Value)
            && !IsOnScreen(outsideX.Value, outsideY.Value);
    }
}
