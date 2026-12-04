using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using static TopZ_AutoClicker.Native.NativeMethods;

namespace TopZ_AutoClicker.UI;

/// <summary>
/// Small always-on-top label that follows the cursor while picking a position,
/// showing the coordinates under it. It never takes focus or clicks.
/// </summary>
public sealed class PickerHintWindow : Window
{
    private readonly TextBlock _coords;
    private IntPtr _hwnd;

    public PickerHintWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Left = -10000;
        Top = -10000;

        _coords = new TextBlock { FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
        var hint = new TextBlock
        {
            Text = "Left-click to pick  ·  Right-click or Esc to cancel",
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromRgb(0xC9, 0xD1, 0xD9)),
            Margin = new Thickness(0, 2, 0, 0),
        };

        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xEE, 0x16, 0x1B, 0x22)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x2F, 0x81, 0xF7)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 6, 10, 7),
            Child = new StackPanel { Children = { _coords, hint } },
        };

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            var style = GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64();
            style |= WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            SetWindowLongPtr(_hwnd, GWL_EXSTYLE, new IntPtr(style));
        };
    }

    /// <summary>Shows the coordinates and moves next to the cursor (physical pixels), staying on screen.</summary>
    public void Follow(int x, int y)
    {
        _coords.Text = $"X {x}   Y {y}";
        if (_hwnd == IntPtr.Zero || !GetWindowRect(_hwnd, out var r)) return;

        int width = r.Right - r.Left, height = r.Bottom - r.Top;
        var monitor = MonitorFromPoint(new POINT(x, y), MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(monitor, ref info);
        var screen = info.rcMonitor;

        int left = x + 18, top = y + 22;
        if (left + width > screen.Right) left = x - 18 - width;
        if (top + height > screen.Bottom) top = y - 12 - height;

        SetWindowPos(_hwnd, IntPtr.Zero, left, top, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }
}
