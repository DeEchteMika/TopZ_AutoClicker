using System.ComponentModel;
using System.Runtime.CompilerServices;
using TopZ_AutoClicker.Core;

namespace TopZ_AutoClicker.UI;

public enum StatusKind { Idle, Running, Stopped, Warning, Error }

/// <summary>
/// Binds the main window to <see cref="AppSettings"/> and shows the run status.
/// </summary>
public sealed class MainViewModel : INotifyPropertyChanged
{
    private readonly AppSettings _s;

    public MainViewModel(AppSettings settings)
    {
        _s = settings;
    }

    /// <summary>The sequence editor (Sequence tab).</summary>
    public SequenceViewModel Sequence { get; } = new();

    public RunMode Mode
    {
        get => _s.Mode;
        set
        {
            if (Set(_s.Mode, value, v => _s.Mode = v))
            {
                OnChanged(nameof(StartLabel));
                OnChanged(nameof(CountLabel));
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public AppSettings Settings => _s;

    public static MouseButtonKind[] Buttons { get; } = Enum.GetValues<MouseButtonKind>();
    public static ClickKind[] ClickTypes { get; } = Enum.GetValues<ClickKind>();

    public string Title => $"TopZ AutoClicker {AppInfo.VersionText}";

    // ---- Settings ---------------------------------------------------------------------

    public int IntervalHours { get => _s.IntervalHours; set => Set(_s.IntervalHours, value, v => _s.IntervalHours = v); }
    public int IntervalMinutes { get => _s.IntervalMinutes; set => Set(_s.IntervalMinutes, value, v => _s.IntervalMinutes = v); }
    public int IntervalSeconds { get => _s.IntervalSeconds; set => Set(_s.IntervalSeconds, value, v => _s.IntervalSeconds = v); }
    public int IntervalMilliseconds { get => _s.IntervalMilliseconds; set => Set(_s.IntervalMilliseconds, value, v => _s.IntervalMilliseconds = v); }

    public ActionKind Action { get => _s.Action; set => Set(_s.Action, value, v => _s.Action = v); }
    public MouseButtonKind Button { get => _s.Button; set => Set(_s.Button, value, v => _s.Button = v); }
    public ClickKind ClickType { get => _s.ClickType; set => Set(_s.ClickType, value, v => _s.ClickType = v); }
    public KeyCombo Key { get => _s.Key; set => Set(_s.Key, value, v => _s.Key = v); }
    public KeyMode KeyMode { get => _s.KeyMode; set => Set(_s.KeyMode, value, v => _s.KeyMode = v); }

    public RepeatMode Repeat { get => _s.Repeat; set => Set(_s.Repeat, value, v => _s.Repeat = v); }
    public int RepeatCount { get => _s.RepeatCount; set => Set(_s.RepeatCount, value, v => _s.RepeatCount = v); }

    public PositionMode Position { get => _s.Position; set => Set(_s.Position, value, v => _s.Position = v); }
    public int FixedX { get => _s.FixedX; set => Set(_s.FixedX, value, v => _s.FixedX = v); }
    public int FixedY { get => _s.FixedY; set => Set(_s.FixedY, value, v => _s.FixedY = v); }

    public KeyCombo StartStopHotkey
    {
        get => _s.StartStopHotkey;
        set
        {
            if (Set(_s.StartStopHotkey, value, v => _s.StartStopHotkey = v))
            {
                OnChanged(nameof(StartLabel));
                OnChanged(nameof(StopLabel));
            }
        }
    }

    public KeyCombo EmergencyHotkey { get => _s.EmergencyHotkey; set => Set(_s.EmergencyHotkey, value, v => _s.EmergencyHotkey = v); }

    public bool CornerStopEnabled { get => _s.CornerStopEnabled; set => Set(_s.CornerStopEnabled, value, v => _s.CornerStopEnabled = v); }
    public bool MaxRunEnabled { get => _s.MaxRunEnabled; set => Set(_s.MaxRunEnabled, value, v => _s.MaxRunEnabled = v); }
    public int MaxRunHours { get => _s.MaxRunHours; set => Set(_s.MaxRunHours, value, v => _s.MaxRunHours = v); }
    public int MaxRunMinutes { get => _s.MaxRunMinutes; set => Set(_s.MaxRunMinutes, value, v => _s.MaxRunMinutes = v); }
    public int MaxRunSeconds { get => _s.MaxRunSeconds; set => Set(_s.MaxRunSeconds, value, v => _s.MaxRunSeconds = v); }
    public bool ProgramStopEnabled { get => _s.ProgramStopEnabled; set => Set(_s.ProgramStopEnabled, value, v => _s.ProgramStopEnabled = v); }
    public int ProgramStopCount { get => _s.ProgramStopCount; set => Set(_s.ProgramStopCount, value, v => _s.ProgramStopCount = v); }
    public int ProgramStopSeconds { get => _s.ProgramStopSeconds; set => Set(_s.ProgramStopSeconds, value, v => _s.ProgramStopSeconds = v); }
    public bool CheckForUpdates { get => _s.CheckForUpdates; set => Set(_s.CheckForUpdates, value, v => _s.CheckForUpdates = v); }

    // ---- Updates ----------------------------------------------------------------------

    public string VersionText => AppInfo.VersionText;

    private string? _updateBannerText;
    /// <summary>Text of the bar at the top; null hides the bar.</summary>
    public string? UpdateBannerText
    {
        get => _updateBannerText;
        set
        {
            if (Set(_updateBannerText, value, v => _updateBannerText = v)) OnChanged(nameof(IsUpdateBannerVisible));
        }
    }

    public bool IsUpdateBannerVisible => UpdateBannerText is not null;

    private bool _isUpdating;
    public bool IsUpdating { get => _isUpdating; set => Set(_isUpdating, value, v => _isUpdating = v); }

    private bool _isCheckingUpdate;
    public bool IsCheckingUpdate { get => _isCheckingUpdate; set => Set(_isCheckingUpdate, value, v => _isCheckingUpdate = v); }

    // ---- Run status -------------------------------------------------------------------

    private bool _isRunning;
    public bool IsRunning
    {
        get => _isRunning;
        set => Set(_isRunning, value, v => _isRunning = v);
    }

    private string _statusText = "Ready";
    public string StatusText { get => _statusText; private set => Set(_statusText, value, v => _statusText = v); }

    private StatusKind _statusKind = StatusKind.Idle;
    public StatusKind StatusKind { get => _statusKind; private set => Set(_statusKind, value, v => _statusKind = v); }

    private string _countText = "0";
    public string CountText { get => _countText; private set => Set(_countText, value, v => _countText = v); }

    private string _elapsedText = "0:00:00";
    public string ElapsedText { get => _elapsedText; private set => Set(_elapsedText, value, v => _elapsedText = v); }

    public string StartLabel => Mode == RunMode.Sequence ? $"Start sequence ({StartStopHotkey})" : $"Start clicking ({StartStopHotkey})";

    public string CountLabel => Mode == RunMode.Sequence ? "Loops" : "Count";

    private string _stepText = "";
    /// <summary>"Step 3 / 7" while a sequence runs.</summary>
    public string StepText { get => _stepText; set => Set(_stepText, value, v => _stepText = v); }
    public string StopLabel => $"Stop ({StartStopHotkey})";

    public void SetStatus(StatusKind kind, string text)
    {
        StatusKind = kind;
        StatusText = text;
    }

    public void SetProgress(long count, TimeSpan elapsed)
    {
        CountText = count.ToString("N0");
        ElapsedText = $"{(int)elapsed.TotalHours}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
    }

    // ---- Helpers ----------------------------------------------------------------------

    private bool Set<T>(T current, T value, Action<T> assign, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(current, value)) return false;
        assign(value);
        OnChanged(name);
        return true;
    }

    private void OnChanged(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
