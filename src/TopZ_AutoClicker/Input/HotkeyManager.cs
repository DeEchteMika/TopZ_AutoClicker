using System.Windows.Interop;
using TopZ_AutoClicker.Core;
using static TopZ_AutoClicker.Native.NativeMethods;

namespace TopZ_AutoClicker.Input;

/// <summary>
/// System-wide hotkeys through RegisterHotKey, delivered to a WPF window.
/// </summary>
public sealed class HotkeyManager : IDisposable
{
    private readonly HwndSource _source;
    private readonly Dictionary<int, KeyCombo> _registered = new();

    public event Action<int>? Pressed;

    public HotkeyManager(HwndSource source)
    {
        _source = source;
        _source.AddHook(WndProc);
    }

    public bool IsRegistered(int id) => _registered.ContainsKey(id);

    /// <summary>Registers (or re-registers) a hotkey. Returns false when another program already uses it.</summary>
    public bool Register(int id, KeyCombo combo)
    {
        Unregister(id);
        if (combo.IsEmpty) return false;

        var modifiers = (uint)combo.Modifiers | MOD_NOREPEAT;
        if (!RegisterHotKey(_source.Handle, id, modifiers, (uint)combo.VirtualKey)) return false;

        _registered[id] = combo;
        return true;
    }

    public void Unregister(int id)
    {
        if (_registered.Remove(id)) UnregisterHotKey(_source.Handle, id);
    }

    public void UnregisterAll()
    {
        foreach (var id in _registered.Keys.ToList()) Unregister(id);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && _registered.ContainsKey(wParam.ToInt32()))
        {
            handled = true;
            Pressed?.Invoke(wParam.ToInt32());
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        UnregisterAll();
        _source.RemoveHook(WndProc);
    }
}
