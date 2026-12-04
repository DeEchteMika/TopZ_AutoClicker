using System.Text.Json.Serialization;
using System.Windows.Input;

namespace TopZ_AutoClicker.Core;

/// <summary>
/// A key plus optional modifiers, stored as a Windows virtual-key code.
/// Used for hotkeys and for the keyboard action.
/// WPF's ModifierKeys values (Alt=1, Control=2, Shift=4, Windows=8) match the
/// MOD_* flags of RegisterHotKey, so they can be passed on directly.
/// </summary>
public sealed record KeyCombo(int VirtualKey, ModifierKeys Modifiers = ModifierKeys.None)
{
    public static readonly KeyCombo None = new(0);

    [JsonIgnore]
    public bool IsEmpty => VirtualKey == 0;

    [JsonIgnore]
    public Key Key => KeyInterop.KeyFromVirtualKey(VirtualKey);

    /// <summary>True when the key itself is Ctrl, Shift, Alt or Win.</summary>
    [JsonIgnore]
    public bool IsModifierOnly => IsModifierKey(Key);

    public static KeyCombo From(Key key, ModifierKeys modifiers) =>
        new(KeyInterop.VirtualKeyFromKey(key), IsModifierKey(key) ? ModifierKeys.None : modifiers);

    public static bool IsModifierKey(Key key) => key is
        Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or
        Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin;

    public override string ToString()
    {
        if (IsEmpty) return "(none)";

        var parts = new List<string>();
        if (Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(KeyName(Key));
        return string.Join(" + ", parts);
    }

    private static string KeyName(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => "Num " + (key - Key.NumPad0),
        Key.Return => "Enter",
        Key.Escape => "Esc",
        Key.Back => "Backspace",
        Key.Capital => "Caps Lock",
        Key.Next => "Page Down",
        Key.Prior => "Page Up",
        Key.Snapshot => "Print Screen",
        Key.LeftCtrl => "Left Ctrl",
        Key.RightCtrl => "Right Ctrl",
        Key.LeftShift => "Left Shift",
        Key.RightShift => "Right Shift",
        Key.LeftAlt => "Left Alt",
        Key.RightAlt => "Right Alt",
        Key.LWin => "Left Win",
        Key.RWin => "Right Win",
        Key.OemPlus => "=",
        Key.OemMinus => "-",
        Key.OemComma => ",",
        Key.OemPeriod => ".",
        Key.Multiply => "Num *",
        Key.Add => "Num +",
        Key.Subtract => "Num -",
        Key.Divide => "Num /",
        Key.Decimal => "Num .",
        _ => key.ToString(),
    };
}
