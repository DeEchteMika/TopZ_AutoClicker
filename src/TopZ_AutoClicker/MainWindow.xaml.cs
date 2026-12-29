using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using TopZ_AutoClicker.Core;
using TopZ_AutoClicker.Core.Sequence;
using TopZ_AutoClicker.Input;
using TopZ_AutoClicker.UI;

namespace TopZ_AutoClicker;

public partial class MainWindow : Window
{
    private const int StartStopHotkeyId = 1;

    private readonly MainViewModel _vm;
    private readonly ClickEngine _engine = new();
    private readonly RunGuard _guard = new();
    private readonly ProgramLaunchWatcher _programWatcher = new();
    private IReadOnlyList<string> _openedPrograms = Array.Empty<string>();
    private readonly DispatcherTimer _progressTimer;
    private HotkeyManager? _hotkeys;
    private PositionPicker? _picker;
    private PickerHintWindow? _pickerHint;
    private UpdateInfo? _update;
    private bool _closingForUpdate;
    private TaskCompletionSource<(int X, int Y)?>? _pickResult;
    private int _sequenceStepCount;

    /// <summary>Started by the updater right after installing a new version.</summary>
    private static readonly bool LaunchedAfterUpdate =
        Environment.GetCommandLineArgs().Contains(UpdatedArgument, StringComparer.OrdinalIgnoreCase);

    private const string UpdatedArgument = "--updated";

    public MainWindow()
    {
        InitializeComponent();

        _vm = new MainViewModel(SettingsStore.Load());
        DataContext = _vm;
        // Set directly, not with a binding: a binding only gets its value after this constructor,
        // which is too late for opening the last profile below.
        SequenceEditor.DataContext = _vm.Sequence;

        SequenceEditor.PickPosition = PickPositionAsync;
        SequenceEditor.ReportStatus = (kind, text) => _vm.SetStatus(kind, text);
        if (_vm.Settings.LastProfilePath is { } last && File.Exists(last) && !SequenceEditor.OpenProfile(last, quiet: true))
            _vm.Settings.LastProfilePath = null; // don't try a broken file again next time
        ModeTabs.SelectedIndex = _vm.Mode == RunMode.Sequence ? 1 : 0;

        // Resizing: the window fits each tab until the user drags it to another size.
        // From then on it keeps that size and the step list grows and shrinks with it.
        DependencyPropertyDescriptor.FromProperty(SizeToContentProperty, typeof(Window))
            .AddValueChanged(this, (_, _) => { if (SizeToContent == SizeToContent.Manual) UseManualSize(); });
        RestoreWindowSize();

        _progressTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _progressTimer.Tick += (_, _) => UpdateProgress();

        _engine.Stopped += (reason, error) => Dispatcher.BeginInvoke(() => OnRunStopped(reason, error));
        _guard.StopRequested += reason => _engine.Stop(reason);
        _programWatcher.Tripped += names =>
        {
            _openedPrograms = names;
            _engine.Stop(StopReason.ProgramsOpened);
        };
        _vm.PropertyChanged += OnSettingChanged;
        KeyCaptureBox.CapturingChanged += OnCapturingChanged;

        SourceInitialized += (_, _) =>
        {
            var source = (HwndSource)PresentationSource.FromVisual(this);
            _hotkeys = new HotkeyManager(source);
            _hotkeys.Pressed += OnHotkey;
            RegisterStartStopHotkey();
            if (LaunchedAfterUpdate && !_hotkeys.IsRegistered(StartStopHotkeyId)) RetryHotkeyAfterUpdate();
            try
            {
                _guard.Install();
            }
            catch (Win32Exception ex)
            {
                _vm.SetStatus(StatusKind.Error, ex.Message);
            }
        };
    }

    // ---- Updates --------------------------------------------------------------------------

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (Environment.ProcessPath is { } exe) UpdateService.CleanUpOldVersion(exe);
        if (LaunchedAfterUpdate) _vm.SetStatus(StatusKind.Idle, $"Updated to {AppInfo.VersionText}. Your settings are kept.");
        if (_vm.CheckForUpdates) await CheckForUpdateAsync(userAsked: false);
    }

    private async void CheckNow_Click(object sender, RoutedEventArgs e) => await CheckForUpdateAsync(userAsked: true);

    private async Task CheckForUpdateAsync(bool userAsked)
    {
        if (_vm.IsCheckingUpdate || _vm.IsUpdating) return;
        _vm.IsCheckingUpdate = true;
        try
        {
            _update = await UpdateService.CheckAsync(AppInfo.Version);
            _vm.UpdateBannerText = _update is null ? null : $"TopZ AutoClicker {_update.Tag} is available. You have {AppInfo.VersionText}.";
            if (userAsked)
            {
                _vm.SetStatus(StatusKind.Idle, _update is null
                    ? $"You have the latest version ({AppInfo.VersionText})."
                    : $"{_update.Tag} is available: click Update now at the top.");
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException
                                       or KeyNotFoundException or InvalidOperationException)
        {
            // A failed check at startup stays quiet (offline, GitHub busy); only report it when asked.
            if (userAsked) _vm.SetStatus(StatusKind.Warning, "Couldn't check for updates. Are you online?");
        }
        finally
        {
            _vm.IsCheckingUpdate = false;
        }
    }

    private async void UpdateNow_Click(object sender, RoutedEventArgs e)
    {
        if (_update is not { } update || _vm.IsUpdating) return;
        if (_vm.IsRunning)
        {
            _vm.SetStatus(StatusKind.Warning, "Stop the run first, then update.");
            return;
        }

        var exe = Environment.ProcessPath;
        if (exe is null)
        {
            OpenInBrowser(update.PageUrl);
            return;
        }

        // Ask about unsaved sequence changes now: once the update is installed the app restarts.
        if (!SequenceEditor.ConfirmDiscardChanges()) return;

        _vm.IsUpdating = true;
        // Created here, so progress reports come back to this (UI) thread.
        var progress = new Progress<double>(p => _vm.UpdateBannerText = p < 1
            ? $"Downloading {update.Tag}… {p:P0}"
            : $"Checking and installing {update.Tag}…");
        try
        {
            // Everything that touches the new .exe runs in the background: Windows scans a new
            // program file when it is written and when it starts, which can take several seconds,
            // and the window must keep responding meanwhile.
            await Task.Run(() => UpdateService.InstallAsync(update, exe, progress));

            _vm.UpdateBannerText = $"Starting {update.Tag}…";
            _vm.Settings.LastProfilePath = _vm.Sequence.ProfilePath;
            SaveWindowSize();
            SettingsStore.Save(_vm.Settings);
            try
            {
                await Task.Run(() => Process.Start(new ProcessStartInfo(exe, UpdatedArgument) { UseShellExecute = false }));
            }
            catch (Win32Exception)
            {
                _vm.UpdateBannerText = null;
                _vm.SetStatus(StatusKind.Warning, $"{update.Tag} is installed, but couldn't be started. Close this window and start TopZ AutoClicker again.");
                return;
            }
            _closingForUpdate = true;
            Application.Current.Shutdown();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            _vm.UpdateBannerText = $"TopZ AutoClicker {update.Tag} is available. You have {AppInfo.VersionText}.";
            _vm.SetStatus(StatusKind.Warning,
                "Couldn't replace the program file here (no permission?). The release page is open: download the new version from there.");
            OpenInBrowser(update.PageUrl);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or InvalidDataException)
        {
            _vm.UpdateBannerText = $"TopZ AutoClicker {update.Tag} is available. You have {AppInfo.VersionText}.";
            _vm.SetStatus(StatusKind.Error, "Update failed: " + ex.Message);
        }
        finally
        {
            _vm.IsUpdating = false;
        }
    }

    private void WhatsNew_Click(object sender, RoutedEventArgs e) =>
        OpenInBrowser(_update?.PageUrl ?? AppInfo.RepositoryUrl + "/releases/latest");

    private void DismissUpdate_Click(object sender, RoutedEventArgs e) => _vm.UpdateBannerText = null;

    private static void OpenInBrowser(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Win32Exception) { /* no browser: nothing more we can do */ }
    }

    /// <summary>The previous version may still be closing and holding the hotkey: try again for a few seconds.</summary>
    private void RetryHotkeyAfterUpdate()
    {
        var tries = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) =>
        {
            tries++;
            RegisterStartStopHotkey();
            if (_hotkeys?.IsRegistered(StartStopHotkeyId) == true || tries >= 10) timer.Stop();
        };
        timer.Start();
    }

    // ---- Start / stop ------------------------------------------------------------------

    private void StartButton_Click(object sender, RoutedEventArgs e) => StartRun();

    private void StopButton_Click(object sender, RoutedEventArgs e) => _engine.Stop(StopReason.User);

    private void OnHotkey(int id)
    {
        if (id != StartStopHotkeyId || _picker is not null) return;
        if (_vm.IsRunning) _engine.Stop(StopReason.User);
        else StartRun();
    }

    private void StartRun()
    {
        if (_vm.IsRunning || _picker is not null || _vm.IsUpdating) return;

        // Commit a number that is still being typed.
        if (Keyboard.FocusedElement is System.Windows.Controls.TextBox box)
            box.GetBindingExpression(System.Windows.Controls.TextBox.TextProperty)?.UpdateSource();

        var sequence = _vm.Mode == RunMode.Sequence;
        var problem = Validate(_vm.Settings) ?? (sequence ? ValidateSequence() : ValidateSimple(_vm.Settings));
        if (problem is not null)
        {
            _vm.SetStatus(StatusKind.Warning, problem);
            return;
        }

        SettingsStore.Save(_vm.Settings);

        RunPlan plan;
        (int, int)? fixedPoint;
        if (sequence)
        {
            var seq = _vm.Sequence;
            var steps = ProfileStore.CloneSteps(seq.Steps);
            _sequenceStepCount = steps.Count;
            plan = RunPlan.ForSequence(steps, seq.Repeat == RepeatMode.Count ? seq.RepeatCount : null,
                _vm.MaxRunEnabled ? _vm.Settings.MaxRunTime : null);

            // Steps that move the cursor make it jump around, so the corner stop follows the
            // physical mouse movement instead, starting from where the cursor is now.
            var movesCursor = steps.Any(st => st is MoveStep || st is ClickStep { Position: PositionMode.Fixed });
            fixedPoint = movesCursor ? ScreenInfo.TryGetCursorPosition() : null;
        }
        else
        {
            plan = RunPlan.From(_vm.Settings);
            fixedPoint = _vm.Action == ActionKind.Mouse && _vm.Position == PositionMode.Fixed
                ? (_vm.FixedX, _vm.FixedY)
                : null;
        }

        try
        {
            _guard.Arm(_vm.StartStopHotkey, _vm.EmergencyHotkey, _vm.CornerStopEnabled, fixedPoint);
        }
        catch (Win32Exception ex)
        {
            _vm.SetStatus(StatusKind.Error, ex.Message);
            return;
        }

        if (_vm.ProgramStopEnabled)
            _programWatcher.Start(_vm.ProgramStopCount, TimeSpan.FromSeconds(_vm.ProgramStopSeconds));

        // No keyboard focus anywhere in this window, so keys sent by the run cannot change settings.
        Keyboard.ClearFocus();

        _vm.IsRunning = true;
        _vm.SetProgress(0, TimeSpan.Zero);
        _vm.StepText = "";
        _vm.SetStatus(StatusKind.Running, RunningText());
        _engine.Start(plan);
        _progressTimer.Start();
    }

    private void UpdateProgress()
    {
        _vm.SetProgress(_engine.Count, _engine.Elapsed);
        if (_vm.Mode != RunMode.Sequence) return;
        var step = _engine.CurrentStep;
        _vm.StepText = step >= 0 ? $"Step {step + 1} / {_sequenceStepCount}" : "";
        _vm.Sequence.SetCurrentStep(step);
    }

    private void OnRunStopped(StopReason reason, Exception? error)
    {
        _guard.Disarm();
        _programWatcher.Stop();
        _progressTimer.Stop();
        _vm.SetProgress(_engine.Count, _engine.Elapsed);
        _vm.StepText = "";
        _vm.Sequence.SetCurrentStep(-1);
        _vm.IsRunning = false;

        var count = _engine.Count.ToString("N0");
        switch (reason)
        {
            case StopReason.Finished:
                _vm.SetStatus(StatusKind.Stopped, $"Done: {count} {ActionNoun()}.");
                break;
            case StopReason.User:
                _vm.SetStatus(StatusKind.Stopped, "Stopped.");
                break;
            case StopReason.EmergencyHotkey:
                _vm.SetStatus(StatusKind.Warning, $"Emergency stop ({_vm.EmergencyHotkey}). All keys and buttons released.");
                break;
            case StopReason.ScreenCorner:
                _vm.SetStatus(StatusKind.Warning, "Emergency stop: mouse in a screen corner.");
                break;
            case StopReason.MaxRunTime:
                _vm.SetStatus(StatusKind.Stopped, "Stopped: maximum run time reached.");
                break;
            case StopReason.ProgramsOpened:
                var opened = string.Join(", ", _openedPrograms.Distinct(StringComparer.OrdinalIgnoreCase));
                _vm.SetStatus(StatusKind.Warning,
                    $"Safety stop: {_openedPrograms.Count} {(_openedPrograms.Count == 1 ? "program" : "programs")} opened within {_vm.ProgramStopSeconds} s ({opened}).");
                break;
            case StopReason.Error:
                _vm.SetStatus(StatusKind.Error, "Stopped: " + (error?.Message ?? "unknown error."));
                break;
        }

        if (_engine.KeysLeftDown)
        {
            _vm.SetStatus(StatusKind.Warning,
                "Windows blocked releasing a held key (an administrator program was in front). Press that key once yourself to release it.");
        }
    }

    private string RunningText()
    {
        var stopKeys = $"{_vm.StartStopHotkey} or {_vm.EmergencyHotkey}";
        var what = _vm.Mode == RunMode.Sequence ? $"Running \"{_vm.Sequence.ProfileName ?? "New sequence"}\"" : "Running";
        return _vm.CornerStopEnabled ? $"{what}. Stop: {stopKeys}, or a screen corner." : $"{what}. Stop: {stopKeys}.";
    }

    private string ActionNoun() =>
        _vm.Mode == RunMode.Sequence ? (_engine.Count == 1 ? "loop" : "loops")
        : _vm.Action == ActionKind.Mouse ? "clicks" : "key presses";

    /// <summary>Checks that apply to both modes. Returns what is wrong, or null.</summary>
    private static string? Validate(AppSettings s)
    {
        if (s.MaxRunEnabled && s.MaxRunTime <= TimeSpan.Zero)
            return "Set a maximum run time, or turn it off.";
        if (s.ProgramStopEnabled && (s.ProgramStopCount < 1 || s.ProgramStopSeconds < 1))
            return "Set the program safety stop to at least 1 program within at least 1 second, or turn it off.";
        if (s.StartStopHotkey.IsEmpty || s.EmergencyHotkey.IsEmpty)
            return "Set both the start/stop and the emergency stop hotkey.";
        if (s.StartStopHotkey.VirtualKey == s.EmergencyHotkey.VirtualKey)
            return "Use different keys for start/stop and emergency stop.";
        return null;
    }

    /// <summary>Checks for the Simple tab. Returns what is wrong, or null.</summary>
    private static string? ValidateSimple(AppSettings s)
    {
        if (s.Interval <= TimeSpan.Zero)
            return "Set an interval of at least 1 ms.";
        if (s.Repeat == RepeatMode.Count && s.RepeatCount < 1)
            return "Set the number of repeats to at least 1.";

        if (s.Action == ActionKind.Keyboard)
        {
            if (s.Key.IsEmpty)
                return "Choose the key to press.";
            if (s.Key.VirtualKey == s.StartStopHotkey.VirtualKey || s.Key.VirtualKey == s.EmergencyHotkey.VirtualKey)
                return "The key to press can't be one of the hotkeys: it would stop the run itself.";
        }
        else if (s.Position == PositionMode.Fixed)
        {
            if (!ScreenInfo.IsOnScreen(s.FixedX, s.FixedY))
                return $"Position {s.FixedX}, {s.FixedY} is not on any screen. Pick it again.";
            if (s.CornerStopEnabled && ScreenInfo.IsInCorner(s.FixedX, s.FixedY))
                return "That position is in a screen corner, which is the emergency stop. Pick a spot a few pixels away.";
        }

        return null;
    }

    /// <summary>Checks for the Sequence tab. Returns what is wrong (naming the step), or null.</summary>
    private string? ValidateSequence()
    {
        var seq = _vm.Sequence;
        var s = _vm.Settings;
        if (seq.Steps.Count == 0)
            return "The sequence has no steps yet. Add some on the Sequence tab.";
        if (seq.Repeat == RepeatMode.Count && seq.RepeatCount < 1)
            return "Set the number of runs to at least 1.";

        bool IsHotkey(int vk) => vk == s.StartStopHotkey.VirtualKey || vk == s.EmergencyHotkey.VirtualKey;
        foreach (var step in seq.Steps)
        {
            var at = $"Step {step.Number}: ";
            switch (step)
            {
                case ClickStep { Position: PositionMode.Fixed } c when !ScreenInfo.IsOnScreen(c.X, c.Y):
                    return at + $"position {c.X}, {c.Y} is not on any screen. Pick it again.";
                case ClickStep { Position: PositionMode.Fixed } c when s.CornerStopEnabled && ScreenInfo.IsInCorner(c.X, c.Y):
                    return at + "the position is in a screen corner, which is the emergency stop. Pick a spot a few pixels away.";
                case MoveStep m when !ScreenInfo.IsOnScreen(m.X, m.Y):
                    return at + $"position {m.X}, {m.Y} is not on any screen. Pick it again.";
                case MoveStep m when s.CornerStopEnabled && ScreenInfo.IsInCorner(m.X, m.Y):
                    return at + "the position is in a screen corner, which is the emergency stop. Pick a spot a few pixels away.";
                case KeyStep k when k.Key.IsEmpty:
                    return at + "choose the key to press.";
                case KeyStep k when IsHotkey(k.Key.VirtualKey):
                    return at + $"{k.Key} is one of your hotkeys, so it would stop the run itself.";
                case TypeTextStep t when t.Text.Length == 0:
                    return at + "the text to type is empty.";
                case TypeTextStep t when (t.Text.Contains('\n') && IsHotkey(0x0D)) || (t.Text.Contains('\t') && IsHotkey(0x09)):
                    return at + "the text has a line break or tab, and Enter or Tab is one of your hotkeys.";
                case ScrollStep sc when sc.Amount < 1:
                    return at + "scroll at least 1 notch.";
            }
        }
        return null;
    }

    // ---- Window size ----------------------------------------------------------------------

    private void RestoreWindowSize()
    {
        if (_vm.Settings.WindowWidth is not { } width || _vm.Settings.WindowHeight is not { } height) return;

        var area = SystemParameters.WorkArea;
        SizeToContent = SizeToContent.Manual;
        Width = Math.Clamp(width, MinWidth, Math.Max(MinWidth, area.Width));
        Height = Math.Clamp(height, MinHeight, Math.Max(MinHeight, area.Height));
        if (_vm.Settings.WindowMaximized) WindowState = WindowState.Maximized;
    }

    /// <summary>The user chose a size: let the sequence editor fill the window instead of its fixed height.</summary>
    private void UseManualSize()
    {
        SequenceEditor.Height = double.NaN;
        SequenceEditor.MinHeight = 300;
    }

    private void SaveWindowSize()
    {
        if (SizeToContent != SizeToContent.Manual) return; // never resized: keep fitting the content
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
        if (bounds.IsEmpty) return;
        _vm.Settings.WindowWidth = bounds.Width;
        _vm.Settings.WindowHeight = bounds.Height;
        _vm.Settings.WindowMaximized = WindowState == WindowState.Maximized;
    }

    // ---- Tabs -------------------------------------------------------------------------------

    private void ModeTabs_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        // SelectionChanged also bubbles up from lists and combo boxes inside the tabs.
        if (!ReferenceEquals(e.OriginalSource, ModeTabs)) return;
        // Simple and Sequence choose what Start runs; Settings keeps the last one.
        if (ModeTabs.SelectedIndex == 0) _vm.Mode = RunMode.Simple;
        else if (ModeTabs.SelectedIndex == 1) _vm.Mode = RunMode.Sequence;
    }

    // ---- Hotkeys ---------------------------------------------------------------------------

    private void RegisterStartStopHotkey()
    {
        if (_hotkeys is null) return;
        if (_hotkeys.Register(StartStopHotkeyId, _vm.StartStopHotkey))
        {
            if (!_vm.IsRunning && _vm.StatusKind == StatusKind.Warning && _vm.StatusText.Contains("in use"))
                _vm.SetStatus(StatusKind.Idle, "Ready");
        }
        else if (!_vm.StartStopHotkey.IsEmpty)
        {
            _vm.SetStatus(StatusKind.Warning, $"{_vm.StartStopHotkey} is in use by another program. Choose another start/stop key.");
        }
    }

    private void OnCapturingChanged(bool capturing)
    {
        // Step aside while a key is being chosen, so the current hotkey can be pressed and picked up.
        if (capturing) _hotkeys?.Unregister(StartStopHotkeyId);
        else RegisterStartStopHotkey();
    }

    private void OnSettingChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.StartStopHotkey)) RegisterStartStopHotkey();
    }

    // ---- Position picker --------------------------------------------------------------------

    private async void PickButton_Click(object sender, RoutedEventArgs e)
    {
        if (await PickPositionAsync() is { } p)
        {
            _vm.FixedX = p.X;
            _vm.FixedY = p.Y;
            _vm.Position = PositionMode.Fixed;
        }
    }

    /// <summary>
    /// Hides the window and lets the user click a spot on screen.
    /// Returns the point in physical pixels, or null when cancelled.
    /// </summary>
    private Task<(int X, int Y)?> PickPositionAsync()
    {
        if (_picker is not null || _vm.IsRunning) return Task.FromResult<(int X, int Y)?>(null);

        _picker = new PositionPicker();
        _pickerHint = new PickerHintWindow();
        _pickResult = new TaskCompletionSource<(int X, int Y)?>();
        _picker.Moved += (x, y) => _pickerHint?.Follow(x, y);
        _picker.Finished += OnPickFinished;

        try
        {
            _picker.Start();
        }
        catch (Win32Exception ex)
        {
            _picker = null;
            _pickerHint = null;
            _vm.SetStatus(StatusKind.Error, ex.Message);
            return Task.FromResult<(int X, int Y)?>(null);
        }

        Hide();
        _pickerHint.Show();
        if (ScreenInfo.TryGetCursorPosition() is { } cursor) _pickerHint.Follow(cursor.X, cursor.Y);
        return _pickResult.Task;
    }

    private void OnPickFinished((int X, int Y)? point)
    {
        _pickerHint?.Close();
        _pickerHint = null;
        _picker = null;

        Show();
        Activate();

        _vm.SetStatus(StatusKind.Idle, point is { } p ? $"Position set to {p.X}, {p.Y}." : "Picking cancelled.");
        var result = _pickResult;
        _pickResult = null;
        result?.TrySetResult(point);
    }

    // ---- Closing ------------------------------------------------------------------------------

    protected override void OnClosing(CancelEventArgs e)
    {
        // Stop a run first, so the question about unsaved changes can always be asked.
        _engine.StopAndWait(TimeSpan.FromSeconds(2));
        if (!_closingForUpdate && !SequenceEditor.ConfirmDiscardChanges())
        {
            e.Cancel = true;
            return;
        }

        _picker?.Dispose();
        _pickerHint?.Close();
        _guard.Dispose();
        _programWatcher.Stop();
        _hotkeys?.Dispose();
        KeyCaptureBox.CapturingChanged -= OnCapturingChanged;

        if (Keyboard.FocusedElement is System.Windows.Controls.TextBox box)
            box.GetBindingExpression(System.Windows.Controls.TextBox.TextProperty)?.UpdateSource();
        _vm.Settings.LastProfilePath = _vm.Sequence.ProfilePath;
        SaveWindowSize();
        SettingsStore.Save(_vm.Settings);

        base.OnClosing(e);
    }
}
