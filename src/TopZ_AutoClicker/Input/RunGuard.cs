using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Threading;
using TopZ_AutoClicker.Core;
using static TopZ_AutoClicker.Native.NativeMethods;

namespace TopZ_AutoClicker.Input;

/// <summary>
/// Watches for the ways to stop a run while it is active:
/// the start/stop and emergency hotkeys, and the mouse in a corner of any screen.
///
/// Keys are read with a low-level keyboard hook instead of RegisterHotKey alone, because
/// RegisterHotKey misses the hotkey when the run itself holds Ctrl, Shift or Alt down
/// (the press then arrives as, say, Shift + Esc). The hook only looks at physical keys,
/// never at the input this app sends, and extra modifiers being down does not matter.
///
/// The keyboard hook stays installed while the app runs (it is only armed during a run),
/// so it always knows which keys are physically down: holding a hotkey longer than the
/// keyboard repeat delay then counts as one press, and a key whose press it swallowed
/// has its repeats and release swallowed too, even after the run has stopped.
/// </summary>
public sealed class RunGuard : IDisposable
{
    private readonly LowLevelProc _keyboardProc;
    private readonly LowLevelProc _mouseProc;
    private readonly DispatcherTimer _cornerTimer;
    private readonly Dispatcher _dispatcher;
    private readonly HashSet<uint> _physicallyDown = new();
    private readonly HashSet<uint> _swallowing = new();
    private IntPtr _keyboardHook;
    private IntPtr _mouseHook;
    private KeyCombo _startStop = KeyCombo.None;
    private KeyCombo _emergency = KeyCombo.None;
    private bool _armed;
    private int _virtualX, _virtualY;
    private bool _followVirtualCursor;
    private List<RECT> _monitors = new();

    /// <summary>Raised on the UI thread when the user asks to stop.</summary>
    public event Action<StopReason>? StopRequested;

    public RunGuard()
    {
        _keyboardProc = KeyboardHook;
        _mouseProc = MouseHook;
        _dispatcher = Dispatcher.CurrentDispatcher;
        _cornerTimer = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(15) };
        _cornerTimer.Tick += (_, _) => CheckCursorCorner();
    }

    /// <summary>Installs the keyboard hook. Call once from the UI thread.</summary>
    public void Install()
    {
        if (_keyboardHook != IntPtr.Zero) return;
        _keyboardHook = SetWindowsHookEx(WH_KEYBOARD_LL, _keyboardProc, GetModuleHandle(null), 0);
        if (_keyboardHook == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not start watching the stop hotkeys.");
    }

    /// <summary>
    /// Starts watching for stops. Every physical mouse movement is checked along its whole path,
    /// so sliding quickly through a corner between two monitors also counts.
    /// With <paramref name="fixedPosition"/> the run moves the cursor back to that point every action,
    /// so the check follows the physical mouse movement instead of the cursor.
    /// </summary>
    public void Arm(KeyCombo startStop, KeyCombo emergency, bool cornerStop, (int X, int Y)? fixedPosition)
    {
        Install();
        Disarm();
        _startStop = startStop;
        _emergency = emergency;
        _armed = true;

        if (!cornerStop) return;
        _monitors = ScreenInfo.GetMonitorRects();
        _followVirtualCursor = fixedPosition is not null;
        if (fixedPosition is { } p) (_virtualX, _virtualY) = p;

        _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, GetModuleHandle(null), 0);
        if (_mouseHook == IntPtr.Zero)
        {
            var error = Marshal.GetLastWin32Error();
            Disarm();
            throw new Win32Exception(error, "Could not start watching the mouse for the corner stop.");
        }
        // Backup for the cursor ending up in a corner without a mouse movement event.
        if (!_followVirtualCursor) _cornerTimer.Start();
    }

    public void Disarm()
    {
        _armed = false;
        _cornerTimer.Stop();
        if (_mouseHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }
    }

    private void CheckCursorCorner()
    {
        if (!_armed) return;
        // No position (for example on the lock screen): don't guess.
        if (ScreenInfo.TryGetCursorPosition() is { } p && ScreenInfo.IsInCorner(p.X, p.Y, _monitors))
            Request(StopReason.ScreenCorner);
    }

    private IntPtr MouseHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _armed && wParam.ToInt32() == WM_MOUSEMOVE)
        {
            var data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
            // The hook runs before the cursor moves: the movement goes from the current
            // position to data.pt. Check the whole path, not only where it ends.
            if ((data.flags & LLMHF_INJECTED) == 0 && ScreenInfo.TryGetCursorPosition() is { } now)
            {
                bool hit;
                if (_followVirtualCursor)
                {
                    // Fixed position: add the physical movement up into a "virtual cursor"
                    // that does not jump back to the fixed position.
                    var (fromX, fromY) = (_virtualX, _virtualY);
                    (_virtualX, _virtualY) = ScreenInfo.ClampToScreen(
                        _virtualX + data.pt.X - now.X, _virtualY + data.pt.Y - now.Y);
                    hit = ScreenInfo.PathTouchesCorner(fromX, fromY, _virtualX, _virtualY, _monitors);
                }
                else
                {
                    hit = ScreenInfo.PathTouchesCorner(now.X, now.Y, data.pt.X, data.pt.Y, _monitors);
                }
                if (hit) Request(StopReason.ScreenCorner);
            }
        }
        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private IntPtr KeyboardHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var data = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            var msg = wParam.ToInt32();
            if ((data.flags & LLKHF_INJECTED) == 0)
            {
                var vk = data.vkCode;
                if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)
                {
                    // Repeats of a key whose press stopped a run go nowhere either.
                    if (_swallowing.Contains(vk)) return (IntPtr)1;

                    var isRepeat = !_physicallyDown.Add(vk);
                    if (_armed && !isRepeat)
                    {
                        StopReason? reason = Matches(_emergency, vk) ? StopReason.EmergencyHotkey
                                           : Matches(_startStop, vk) ? StopReason.User
                                           : null;
                        if (reason is { } r)
                        {
                            _swallowing.Add(vk);
                            Request(r);
                            return (IntPtr)1; // the key press stops the run and goes nowhere else
                        }
                    }
                }
                else if (msg == WM_KEYUP || msg == WM_SYSKEYUP)
                {
                    _physicallyDown.Remove(vk);
                    if (_swallowing.Remove(vk)) return (IntPtr)1;
                }
            }
        }
        return CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
    }

    /// <summary>The key matches and at least the hotkey's own modifiers are down.</summary>
    private static bool Matches(KeyCombo combo, uint vk)
    {
        if (combo.IsEmpty || combo.VirtualKey != vk) return false;
        var m = combo.Modifiers;
        return (!m.HasFlag(ModifierKeys.Control) || IsDown(0x11))
            && (!m.HasFlag(ModifierKeys.Shift) || IsDown(0x10))
            && (!m.HasFlag(ModifierKeys.Alt) || IsDown(0x12))
            && (!m.HasFlag(ModifierKeys.Windows) || IsDown(0x5B) || IsDown(0x5C));
    }

    private static bool IsDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    private void Request(StopReason reason)
    {
        // Leave the hook callback quickly; handle the stop right after.
        _dispatcher.BeginInvoke(DispatcherPriority.Send, () => StopRequested?.Invoke(reason));
    }

    public void Dispose()
    {
        Disarm();
        if (_keyboardHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_keyboardHook);
            _keyboardHook = IntPtr.Zero;
        }
    }
}
