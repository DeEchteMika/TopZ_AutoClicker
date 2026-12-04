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

    public static (int X, int Y) GetCursorPosition()
    {
        GetCursorPos(out var p);
        return (p.X, p.Y);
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
