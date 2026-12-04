using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TopZ_AutoClicker.UI;

/// <summary>
/// Attached property that limits a TextBox to digits (typing and pasting),
/// selects all text on focus and puts back the last valid number when left empty.
/// </summary>
public static class NumericInput
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(NumericInput), new PropertyMetadata(false, OnChanged));

    public static bool GetIsEnabled(DependencyObject d) => (bool)d.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject d, bool value) => d.SetValue(IsEnabledProperty, value);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox box || e.NewValue is not true) return;

        box.PreviewTextInput += (_, args) => args.Handled = !args.Text.All(char.IsAsciiDigit);
        box.GotKeyboardFocus += (_, _) => box.SelectAll();
        box.PreviewMouseLeftButtonDown += (_, args) =>
        {
            if (box.IsKeyboardFocusWithin) return;
            box.Focus();
            args.Handled = true; // keep the select-all from GotKeyboardFocus
        };
        box.LostKeyboardFocus += (_, _) =>
        {
            // Empty or invalid text: show the value that is still stored.
            box.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();
        };
        DataObject.AddPastingHandler(box, (_, args) =>
        {
            if (args.DataObject.GetData(typeof(string)) is not string text || !text.All(char.IsAsciiDigit))
                args.CancelCommand();
        });
    }
}
