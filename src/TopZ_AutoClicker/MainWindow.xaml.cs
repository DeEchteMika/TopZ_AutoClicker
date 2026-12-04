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

    /// <summary>Started by the updater right after installing a new version.</summary>
    private static readonly bool LaunchedAfterUpdate =
        Environment.GetCommandLineArgs().Contains(UpdatedArgument, StringComparer.OrdinalIgnoreCase);

    private const string UpdatedArgument = "--updated";

    public MainWindow()
    {
        InitializeComponent();

        _vm = new MainViewModel(SettingsStore.Load());
        DataContext = _vm;

        _progressTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _progressTimer.Tick += (_, _) => _vm.SetProgress(_engine.Count, _engine.Elapsed);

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

        _vm.IsUpdating = true;
        var progress = new Progress<double>(p => _vm.UpdateBannerText = $"Downloading {update.Tag}… {p:P0}");
        try
        {
            await UpdateService.InstallAsync(update, exe, progress);
            _vm.UpdateBannerText = $"Installed {update.Tag}. Restarting…";
            SettingsStore.Save(_vm.Settings);
            Process.Start(new ProcessStartInfo(exe, UpdatedArgument) { UseShellExecute = false });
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

        var problem = Validate(_vm.Settings);
        if (problem is not null)
        {
            _vm.SetStatus(StatusKind.Warning, problem);
            return;
        }

        SettingsStore.Save(_vm.Settings);

        try
        {
            var fixedPoint = _vm.Action == ActionKind.Mouse && _vm.Position == PositionMode.Fixed
                ? (_vm.FixedX, _vm.FixedY)
                : ((int, int)?)null;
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
        _vm.SetStatus(StatusKind.Running, RunningText());
        _engine.Start(RunPlan.From(_vm.Settings));
        _progressTimer.Start();
    }

    private void OnRunStopped(StopReason reason, Exception? error)
    {
        _guard.Disarm();
        _programWatcher.Stop();
        _progressTimer.Stop();
        _vm.SetProgress(_engine.Count, _engine.Elapsed);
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
                $"Windows blocked releasing {_vm.Key} (an administrator program was in front). Press it once yourself to release it.");
        }
    }

    private string RunningText()
    {
        var stopKeys = $"{_vm.StartStopHotkey} or {_vm.EmergencyHotkey}";
        return _vm.CornerStopEnabled ? $"Running. Stop: {stopKeys}, or a screen corner." : $"Running. Stop: {stopKeys}.";
    }

    private string ActionNoun() => _vm.Action == ActionKind.Mouse ? "clicks" : "key presses";

    /// <summary>Returns what is wrong with the settings, or null when a run can start.</summary>
    private static string? Validate(AppSettings s)
    {
        if (s.Interval <= TimeSpan.Zero)
            return "Set an interval of at least 1 ms.";
        if (s.Repeat == RepeatMode.Count && s.RepeatCount < 1)
            return "Set the number of repeats to at least 1.";
        if (s.MaxRunEnabled && s.MaxRunTime <= TimeSpan.Zero)
            return "Set a maximum run time, or turn it off.";
        if (s.ProgramStopEnabled && (s.ProgramStopCount < 1 || s.ProgramStopSeconds < 1))
            return "Set the program safety stop to at least 1 program within at least 1 second, or turn it off.";
        if (s.StartStopHotkey.IsEmpty || s.EmergencyHotkey.IsEmpty)
            return "Set both the start/stop and the emergency stop hotkey.";
        if (s.StartStopHotkey.VirtualKey == s.EmergencyHotkey.VirtualKey)
            return "Use different keys for start/stop and emergency stop.";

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

    private void PickButton_Click(object sender, RoutedEventArgs e)
    {
        if (_picker is not null || _vm.IsRunning) return;

        _picker = new PositionPicker();
        _pickerHint = new PickerHintWindow();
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
            return;
        }

        Hide();
        _pickerHint.Show();
        if (ScreenInfo.TryGetCursorPosition() is { } cursor) _pickerHint.Follow(cursor.X, cursor.Y);
    }

    private void OnPickFinished((int X, int Y)? point)
    {
        _pickerHint?.Close();
        _pickerHint = null;
        _picker = null;

        Show();
        Activate();

        if (point is { } p)
        {
            _vm.FixedX = p.X;
            _vm.FixedY = p.Y;
            _vm.Position = PositionMode.Fixed;
            _vm.SetStatus(StatusKind.Idle, $"Position set to {p.X}, {p.Y}.");
        }
        else
        {
            _vm.SetStatus(StatusKind.Idle, "Picking cancelled.");
        }
    }

    // ---- Closing ------------------------------------------------------------------------------

    protected override void OnClosing(CancelEventArgs e)
    {
        _engine.StopAndWait(TimeSpan.FromSeconds(2));
        _picker?.Dispose();
        _pickerHint?.Close();
        _guard.Dispose();
        _programWatcher.Stop();
        _hotkeys?.Dispose();
        KeyCaptureBox.CapturingChanged -= OnCapturingChanged;

        if (Keyboard.FocusedElement is System.Windows.Controls.TextBox box)
            box.GetBindingExpression(System.Windows.Controls.TextBox.TextProperty)?.UpdateSource();
        SettingsStore.Save(_vm.Settings);

        base.OnClosing(e);
    }
}
