using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TopZ_AutoClicker.Core;

namespace TopZ_AutoClicker.UI;

/// <summary>
/// A button that shows a key combination; click it and press keys to change it.
/// Click again or move focus away to cancel.
/// </summary>
public sealed class KeyCaptureBox : Button
{
    public static readonly DependencyProperty ComboProperty = DependencyProperty.Register(
        nameof(Combo), typeof(KeyCombo), typeof(KeyCaptureBox),
        new FrameworkPropertyMetadata(KeyCombo.None, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, _) => ((KeyCaptureBox)d).UpdateText()));

    public static readonly DependencyProperty AllowModifierOnlyProperty = DependencyProperty.Register(
        nameof(AllowModifierOnly), typeof(bool), typeof(KeyCaptureBox), new PropertyMetadata(false));

    /// <summary>Raised when any capture box starts (true) or stops (false) listening, so global hotkeys can step aside.</summary>
    public static event Action<bool>? CapturingChanged;

    private bool _capturing;
    private Key? _pendingModifier;
    private readonly HashSet<Key> _keysDown = new();

    public KeyCaptureBox()
    {
        UpdateText();
    }

    /// <summary>True while waiting for a key press.</summary>
    public bool IsCapturing => _capturing;

    public KeyCombo Combo
    {
        get => (KeyCombo)GetValue(ComboProperty);
        set => SetValue(ComboProperty, value);
    }

    /// <summary>Allow a lone Ctrl, Shift, Alt or Win as the key (for the keyboard action, not for hotkeys).</summary>
    public bool AllowModifierOnly
    {
        get => (bool)GetValue(AllowModifierOnlyProperty);
        set => SetValue(AllowModifierOnlyProperty, value);
    }

    protected override void OnClick()
    {
        base.OnClick();
        if (_capturing) EndCapture();
        else BeginCapture();
    }

    private void BeginCapture()
    {
        _capturing = true;
        _pendingModifier = null;
        _keysDown.Clear();
        Focus();
        UpdateText();
        CapturingChanged?.Invoke(true);
    }

    private void EndCapture()
    {
        if (!_capturing) return;
        _capturing = false;
        UpdateText();
        CapturingChanged?.Invoke(false);
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        EndCapture();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (!_capturing) { base.OnPreviewKeyDown(e); return; }
        e.Handled = true;

        var key = RealKey(e);
        _keysDown.Add(key);
        if (KeyCombo.IsModifierKey(key))
        {
            _pendingModifier = key;
            return;
        }

        Accept(KeyCombo.From(key, Keyboard.Modifiers));
    }

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        if (!_capturing) { base.OnPreviewKeyUp(e); return; }
        e.Handled = true;

        var key = RealKey(e);
        if (KeyCombo.IsModifierKey(key))
        {
            // A modifier pressed and released on its own.
            if (AllowModifierOnly && _pendingModifier == key) Accept(KeyCombo.From(key, ModifierKeys.None));
            _pendingModifier = null;
        }
        else if (!_keysDown.Contains(key))
        {
            // Some keys (like Print Screen) only arrive as key-up.
            Accept(KeyCombo.From(key, Keyboard.Modifiers));
        }
    }

    private void Accept(KeyCombo combo)
    {
        if (combo.IsEmpty) return;
        Combo = combo;
        EndCapture();
    }

    private static Key RealKey(KeyEventArgs e) => e.Key switch
    {
        Key.System => e.SystemKey,
        Key.ImeProcessed => e.ImeProcessedKey,
        Key.DeadCharProcessed => e.DeadCharProcessedKey,
        _ => e.Key,
    };

    private void UpdateText()
    {
        Content = _capturing ? "Press a key…" : Combo.ToString();
        ToolTip = _capturing ? "Press the key to use. Click again to cancel." : "Click to change";
    }
}
