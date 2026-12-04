using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace TopZ_AutoClicker.Core.Sequence;

/// <summary>
/// One step of a sequence. Steps are edited in the window (so they notify changes)
/// and saved in profiles as JSON with a "type" field.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(ClickStep), "click")]
[JsonDerivedType(typeof(MoveStep), "move")]
[JsonDerivedType(typeof(WaitStep), "wait")]
[JsonDerivedType(typeof(TypeTextStep), "type")]
[JsonDerivedType(typeof(KeyStep), "key")]
[JsonDerivedType(typeof(ScrollStep), "scroll")]
public abstract class Step : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Short name of the kind of step, shown in the list.</summary>
    [JsonIgnore]
    public string Kind => KindText;

    /// <summary>One line describing what the step does.</summary>
    [JsonIgnore]
    public string Summary => SummaryText;

    // Protected, so they are never written to profile files.
    protected abstract string KindText { get; }
    protected abstract string SummaryText { get; }

    // ---- Shown in the list only, never saved ----

    private int _number;
    [JsonIgnore]
    public int Number { get => _number; set => Set(ref _number, value, notifySummary: false); }

    private bool _isCurrent;
    /// <summary>True while a run is doing this step.</summary>
    [JsonIgnore]
    public bool IsCurrent { get => _isCurrent; set => Set(ref _isCurrent, value, notifySummary: false); }

    protected bool Set<T>(ref T field, T value, bool notifySummary = true, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        if (notifySummary) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Summary)));
        return true;
    }

    protected static string Ms(int ms) => ms switch
    {
        >= 3_600_000 when ms % 3_600_000 == 0 => $"{ms / 3_600_000} h",
        >= 60_000 when ms % 60_000 == 0 => $"{ms / 60_000} min",
        >= 1000 when ms % 1000 == 0 => $"{ms / 1000} s",
        >= 1000 => $"{ms / 1000.0:0.###} s",
        _ => $"{ms} ms",
    };
}

public sealed class ClickStep : Step
{
    private MouseButtonKind _button = MouseButtonKind.Left;
    private ClickKind _clickType = ClickKind.Single;
    private PositionMode _position = PositionMode.Fixed;
    private int _x, _y;

    public MouseButtonKind Button { get => _button; set => Set(ref _button, value); }
    public ClickKind ClickType { get => _clickType; set => Set(ref _clickType, value); }
    public PositionMode Position { get => _position; set => Set(ref _position, value); }
    public int X { get => _x; set => Set(ref _x, value); }
    public int Y { get => _y; set => Set(ref _y, value); }

    protected override string KindText => "Click";

    protected override string SummaryText
    {
        get
        {
            var what = $"{Button} {(ClickType == ClickKind.Double ? "double-click" : "click")}";
            return Position == PositionMode.Fixed ? $"{what} at {X}, {Y}" : $"{what} at the cursor";
        }
    }
}

public sealed class MoveStep : Step
{
    private int _x, _y;

    public int X { get => _x; set => Set(ref _x, value); }
    public int Y { get => _y; set => Set(ref _y, value); }

    protected override string KindText => "Move";
    protected override string SummaryText => $"Move the mouse to {X}, {Y}";
}

public sealed class WaitStep : Step
{
    private int _milliseconds = 500;

    public int Milliseconds { get => _milliseconds; set => Set(ref _milliseconds, value); }

    protected override string KindText => "Wait";
    protected override string SummaryText => $"Wait {Ms(Milliseconds)}";
}

public sealed class TypeTextStep : Step
{
    private string _text = "";
    private int _delayBetweenKeys;

    /// <summary>The text to type. A line break presses Enter, a tab presses Tab.</summary>
    public string Text { get => _text; set => Set(ref _text, value ?? ""); }

    /// <summary>Pause between characters, for programs that can't keep up (0 = as fast as possible).</summary>
    public int DelayBetweenKeys { get => _delayBetweenKeys; set => Set(ref _delayBetweenKeys, value); }

    protected override string KindText => "Type";

    protected override string SummaryText
    {
        get
        {
            var oneLine = Text.Replace("\r\n", "⏎").Replace('\n', '⏎').Replace('\t', '⇥');
            if (oneLine.Length > 40) oneLine = oneLine[..40] + "…";
            return oneLine.Length == 0 ? "Type text (empty)" : $"Type \"{oneLine}\"";
        }
    }
}

public sealed class KeyStep : Step
{
    private KeyCombo _key = new(0x0D); // Enter
    private int _holdMilliseconds;

    public KeyCombo Key { get => _key; set => Set(ref _key, value ?? KeyCombo.None); }

    /// <summary>How long to hold the key down (0 = a normal tap).</summary>
    public int HoldMilliseconds { get => _holdMilliseconds; set => Set(ref _holdMilliseconds, value); }

    protected override string KindText => "Key";

    protected override string SummaryText =>
        HoldMilliseconds > 0 ? $"Hold {Key} for {Ms(HoldMilliseconds)}" : $"Press {Key}";
}

public sealed class ScrollStep : Step
{
    private int _amount = 3;
    private bool _down = true;

    /// <summary>Number of wheel notches.</summary>
    public int Amount { get => _amount; set => Set(ref _amount, value); }

    public bool Down { get => _down; set => Set(ref _down, value); }

    protected override string KindText => "Scroll";
    protected override string SummaryText => $"Scroll {(Down ? "down" : "up")} {Amount} {(Amount == 1 ? "notch" : "notches")}";
}
