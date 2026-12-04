using System.ComponentModel;
using System.Runtime.InteropServices;
using static TopZ_AutoClicker.Native.NativeMethods;

namespace TopZ_AutoClicker.Input;

/// <summary>
/// Lets the user pick a screen point by clicking anywhere.
/// Low-level hooks catch the click so it does not reach the program underneath.
/// Left-click picks, right-click or Esc cancels.
/// Must be used from a thread with a message loop (the WPF UI thread).
/// </summary>
public sealed class PositionPicker : IDisposable
{
    private const int VK_ESCAPE = 0x1B;

    // Keep the delegates alive while the hooks exist, or the garbage collector frees them.
    private readonly LowLevelProc _mouseProc;
    private readonly LowLevelProc _keyboardProc;
    private IntPtr _mouseHook;
    private IntPtr _keyboardHook;
    private int _swallowUpMessage;
    private (int X, int Y)? _result;
    private bool _finished;

    /// <summary>The cursor moved; physical screen pixels.</summary>
    public event Action<int, int>? Moved;

    /// <summary>Done: the picked point, or null when cancelled.</summary>
    public event Action<(int X, int Y)?>? Finished;

    public PositionPicker()
    {
        _mouseProc = MouseHook;
        _keyboardProc = KeyboardHook;
    }

    public void Start()
    {
        var module = GetModuleHandle(null);
        _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, module, 0);
        _keyboardHook = SetWindowsHookEx(WH_KEYBOARD_LL, _keyboardProc, module, 0);
        if (_mouseHook == IntPtr.Zero || _keyboardHook == IntPtr.Zero)
        {
            var error = Marshal.GetLastWin32Error();
            Dispose();
            throw new Win32Exception(error, "Could not start picking a position.");
        }
    }

    private IntPtr MouseHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && !_finished)
        {
            var data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
            var injected = (data.flags & LLMHF_INJECTED) != 0;
            var msg = wParam.ToInt32();

            if (!injected)
            {
                switch (msg)
                {
                    case WM_MOUSEMOVE:
                        Moved?.Invoke(data.pt.X, data.pt.Y);
                        break;
                    case WM_LBUTTONDOWN:
                        _result = (data.pt.X, data.pt.Y);
                        _swallowUpMessage = WM_LBUTTONUP;
                        return (IntPtr)1;
                    case WM_RBUTTONDOWN:
                        _result = null;
                        _swallowUpMessage = WM_RBUTTONUP;
                        return (IntPtr)1;
                }

                if (msg == _swallowUpMessage)
                {
                    // Finish on the button-up, so the program underneath never sees half a click.
                    Finish();
                    return (IntPtr)1;
                }
            }
        }
        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private IntPtr KeyboardHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && !_finished)
        {
            var msg = wParam.ToInt32();
            var data = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            if ((msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN) && data.vkCode == VK_ESCAPE && (data.flags & LLKHF_INJECTED) == 0)
            {
                _result = null;
                Finish();
                return (IntPtr)1;
            }
        }
        return CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
    }

    private void Finish()
    {
        _finished = true;
        var result = _result;
        // Leave the hook callback before removing the hooks.
        System.Windows.Application.Current.Dispatcher.BeginInvoke(() =>
        {
            Dispose();
            Finished?.Invoke(result);
        });
    }

    public void Dispose()
    {
        if (_mouseHook != IntPtr.Zero) { UnhookWindowsHookEx(_mouseHook); _mouseHook = IntPtr.Zero; }
        if (_keyboardHook != IntPtr.Zero) { UnhookWindowsHookEx(_keyboardHook); _keyboardHook = IntPtr.Zero; }
    }
}
