using System.Runtime.InteropServices;
using static TopZ_AutoClicker.Native.NativeMethods;

namespace TopZ_AutoClicker.Input;

/// <summary>
/// Screen geometry in physical pixels, across all monitors.
/// </summary>
public static class ScreenInfo
{
    /// <summary>How close (in pixels) the cursor must be to a screen corner to count as "in the corner".</summary>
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

    /// <summary>The rectangles of all connected monitors.</summary>
    internal static List<RECT> GetMonitorRects()
    {
        var rects = new List<RECT>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr _, IntPtr _, ref RECT r, IntPtr _) =>
        {
            rects.Add(r);
            return true;
        }, IntPtr.Zero);
        return rects;
    }

    /// <summary>
    /// True when the point is within <see cref="CornerSize"/> pixels of a corner of any monitor,
    /// including corners where two monitors meet. Moving the mouse into a corner is the emergency stop gesture.
    /// </summary>
    public static bool IsInCorner(int x, int y) => IsInCorner(x, y, GetMonitorRects());

    internal static bool IsInCorner(int x, int y, IReadOnlyList<RECT> monitors)
    {
        foreach (var r in monitors)
        {
            if (x < r.Left || x >= r.Right || y < r.Top || y >= r.Bottom) continue;
            var nearX = x < r.Left + CornerSize || x >= r.Right - CornerSize;
            var nearY = y < r.Top + CornerSize || y >= r.Bottom - CornerSize;
            if (nearX && nearY) return true;
        }
        return false;
    }

    /// <summary>
    /// True when a mouse movement from (x0, y0) to (x1, y1) passes through a corner.
    /// Checks the whole path, so a fast movement that slides through a corner between
    /// two monitors still counts.
    /// </summary>
    public static bool PathTouchesCorner(int x0, int y0, int x1, int y1) =>
        PathTouchesCorner(x0, y0, x1, y1, GetMonitorRects());

    internal static bool PathTouchesCorner(int x0, int y0, int x1, int y1, IReadOnlyList<RECT> monitors)
    {
        var steps = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));
        if (steps == 0) return IsInCorner(x1, y1, monitors);
        steps = Math.Min(steps, 20000);
        for (var i = 0; i <= steps; i++)
        {
            var x = x0 + (int)Math.Round((x1 - x0) * (double)i / steps);
            var y = y0 + (int)Math.Round((y1 - y0) * (double)i / steps);
            if (IsInCorner(x, y, monitors)) return true;
        }
        return false;
    }
}
