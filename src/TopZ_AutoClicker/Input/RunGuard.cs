using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Threading;
using TopZ_AutoClicker.Core;
using static TopZ_AutoClicker.Native.NativeMethods;

namespace TopZ_AutoClicker.Input;

/// <summary>
/// Watches for the ways to stop a run while it is active:
/// the start/stop and emergency hotkeys, and the mouse in an outer screen corner.
///
/// Keys are read with a low-level keyboard hook instead of RegisterHotKey alone, because
/// RegisterHotKey misses the hotkey when the run itself holds Ctrl, Shift or Alt down
/// (the press then arrives as, say, Shift + Esc). The hook only looks at physical keys,
/// never at the input this app sends, and extra modifiers being down does not matter.
/// </summary>
public sealed class RunGuard : IDisposable
{
    private readonly LowLevelProc _keyboardProc;
    private readonly DispatcherTimer _cornerTimer;
    private IntPtr _keyboardHook;
    private KeyCombo _startStop = KeyCombo.None;
    private KeyCombo _emergency = KeyCombo.None;
    private uint _swallowKeyUp;
    private bool _active;

    /// <summary>Raised on the UI thread when the user asks to stop.</summary>
    public event Action<StopReason>? StopRequested;

    public RunGuard()
    {
        _keyboardProc = KeyboardHook;
        _cornerTimer = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(15) };
        _cornerTimer.Tick += (_, _) => CheckCorner();
    }

    public void Start(KeyCombo startStop, KeyCombo emergency, bool cornerStop)
    {
        Stop();
        _startStop = startStop;
        _emergency = emergency;
        _active = true;

        _keyboardHook = SetWindowsHookEx(WH_KEYBOARD_LL, _keyboardProc, GetModuleHandle(null), 0);
        if (_keyboardHook == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not start watching the stop hotkeys.");

        if (cornerStop) _cornerTimer.Start();
    }

    public void Stop()
    {
        _active = false;
        _cornerTimer.Stop();
        if (_keyboardHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_keyboardHook);
            _keyboardHook = IntPtr.Zero;
        }
    }

    private void CheckCorner()
    {
        if (!_active) return;
        var (x, y) = ScreenInfo.GetCursorPosition();
        if (ScreenInfo.IsInOuterCorner(x, y)) Request(StopReason.ScreenCorner);
    }

    private IntPtr KeyboardHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _active)
        {
            var data = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            var physical = (data.flags & LLKHF_INJECTED) == 0;
            var msg = wParam.ToInt32();

            if (physical && (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN))
            {
                StopReason? reason = Matches(_emergency, data.vkCode) ? StopReason.EmergencyHotkey
                                   : Matches(_startStop, data.vkCode) ? StopReason.User
                                   : null;
                if (reason is { } r)
                {
                    _swallowKeyUp = data.vkCode;
                    Request(r);
                    return (IntPtr)1; // the key press stops the run and goes nowhere else
                }
            }
            else if (physical && (msg == WM_KEYUP || msg == WM_SYSKEYUP) && data.vkCode == _swallowKeyUp)
            {
                _swallowKeyUp = 0;
                return (IntPtr)1;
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
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Send, () => StopRequested?.Invoke(reason));
    }

    public void Dispose() => Stop();
}
