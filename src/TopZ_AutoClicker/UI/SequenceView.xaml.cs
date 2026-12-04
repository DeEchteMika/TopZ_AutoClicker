using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using TopZ_AutoClicker.Core;
using TopZ_AutoClicker.Core.Sequence;

namespace TopZ_AutoClicker.UI;

/// <summary>
/// Sequence editor: the step list, the editor for the selected step and the profile buttons.
/// </summary>
public partial class SequenceView : UserControl
{
    private bool _syncingCombo;

    public SequenceView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is SequenceViewModel old) old.PropertyChanged -= OnViewModelChanged;
            if (e.NewValue is SequenceViewModel vm) vm.PropertyChanged += OnViewModelChanged;
            SyncCombo();
        };
        PreviewKeyDown += OnPreviewKeyDown;
    }

    /// <summary>Lets the user click a spot on screen; supplied by the main window.</summary>
    public Func<Task<(int X, int Y)?>>? PickPosition { get; set; }

    /// <summary>Shows a message in the status bar; supplied by the main window.</summary>
    public Action<StatusKind, string>? ReportStatus { get; set; }

    private SequenceViewModel Vm => (SequenceViewModel)DataContext;

    // ---- Steps ------------------------------------------------------------------------------

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var menu = AddButton.ContextMenu!;
        menu.PlacementTarget = AddButton;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void AddKind_Click(object sender, RoutedEventArgs e)
    {
        Step step = ((FrameworkElement)sender).Tag switch
        {
            "click" => new ClickStep(),
            "move" => new MoveStep(),
            "wait" => new WaitStep(),
            "type" => new TypeTextStep(),
            "key" => new KeyStep(),
            _ => new ScrollStep(),
        };
        Vm.AddStep(step);
        StepList.ScrollIntoView(step);
    }

    private void Duplicate_Click(object sender, RoutedEventArgs e) => Vm.DuplicateSelected();
    private void Up_Click(object sender, RoutedEventArgs e) => Vm.MoveSelected(-1);
    private void Down_Click(object sender, RoutedEventArgs e) => Vm.MoveSelected(+1);
    private void DeleteStep_Click(object sender, RoutedEventArgs e) => Vm.RemoveSelected();

    private void StepList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        switch (e.Key)
        {
            case Key.Delete:
                Vm.RemoveSelected();
                break;
            case Key.Up when ctrl:
                Vm.MoveSelected(-1);
                break;
            case Key.Down when ctrl:
                Vm.MoveSelected(+1);
                break;
            case Key.D when ctrl:
                Vm.DuplicateSelected();
                break;
            default:
                return;
        }
        e.Handled = true;
        if (Vm.SelectedStep is { } s)
        {
            StepList.ScrollIntoView(s);
            (StepList.ItemContainerGenerator.ContainerFromItem(s) as ListBoxItem)?.Focus();
        }
    }

    private async void PickPosition_Click(object sender, RoutedEventArgs e)
    {
        if (PickPosition is null || ((FrameworkElement)sender).DataContext is not Step step) return;
        if (await PickPosition() is not { } p) return;

        switch (step)
        {
            case ClickStep click:
                click.X = p.X;
                click.Y = p.Y;
                click.Position = PositionMode.Fixed;
                break;
            case MoveStep move:
                move.X = p.X;
                move.Y = p.Y;
                break;
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        // A key box that is listening gets Ctrl+S as a key to record, not as Save.
        if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control && Keyboard.FocusedElement is not KeyCaptureBox { IsCapturing: true })
        {
            e.Handled = true;
            Save();
        }
    }

    // ---- Profiles -----------------------------------------------------------------------------

    /// <summary>Opens a profile file (used at startup for the last profile). Returns false when it couldn't.</summary>
    public bool OpenProfile(string path, bool quiet = false)
    {
        try
        {
            Vm.LoadFrom(ProfileStore.Load(path), path);
            if (!quiet) ReportStatus?.Invoke(StatusKind.Idle, $"Opened profile \"{Vm.ProfileName}\".");
            return true;
        }
        catch (ProfileException ex)
        {
            ReportStatus?.Invoke(StatusKind.Warning, ex.Message);
            return false;
        }
    }

    /// <summary>
    /// When there are unsaved changes, asks whether to save them.
    /// Returns false when the user cancels (the current sequence then stays open).
    /// </summary>
    public bool ConfirmDiscardChanges()
    {
        if (!Vm.IsDirty || (Vm.Steps.Count == 0 && Vm.ProfilePath is null)) return true;

        var answer = MessageBox.Show(Window.GetWindow(this)!,
            $"Save the changes to \"{Vm.ProfileName ?? "New sequence"}\"?",
            "TopZ AutoClicker", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return answer switch
        {
            MessageBoxResult.Yes => Save(),
            MessageBoxResult.No => true,
            _ => false,
        };
    }

    private void New_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmDiscardChanges()) return;
        Vm.NewSequence();
        ReportStatus?.Invoke(StatusKind.Idle, "New sequence.");
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmDiscardChanges()) return;
        Directory.CreateDirectory(ProfileStore.FolderPath);
        var dialog = new OpenFileDialog
        {
            Title = "Open profile",
            Filter = "TopZ AutoClicker profile (*.json)|*.json|All files (*.*)|*.*",
            InitialDirectory = ProfileStore.FolderPath,
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) OpenProfile(dialog.FileName);
    }

    private void Save_Click(object sender, RoutedEventArgs e) => Save();

    private void SaveAs_Click(object sender, RoutedEventArgs e) => SaveAs();

    /// <summary>Saves to the current file, or asks for one. Returns false when not saved.</summary>
    private bool Save() => Vm.ProfilePath is { } path ? SaveTo(path) : SaveAs();

    private bool SaveAs()
    {
        Directory.CreateDirectory(ProfileStore.FolderPath);
        var dialog = new SaveFileDialog
        {
            Title = "Save profile",
            Filter = "TopZ AutoClicker profile (*.json)|*.json",
            DefaultExt = ProfileStore.Extension,
            AddExtension = true,
            InitialDirectory = Vm.ProfilePath is { } p ? Path.GetDirectoryName(p) : ProfileStore.FolderPath,
            FileName = Vm.ProfileName ?? "My sequence",
        };
        return dialog.ShowDialog(Window.GetWindow(this)) == true && SaveTo(dialog.FileName);
    }

    private bool SaveTo(string path)
    {
        try
        {
            ProfileStore.Save(Vm.ToProfile(), path);
            Vm.MarkSaved(path);
            Vm.RefreshProfileNames();
            SyncCombo();
            ReportStatus?.Invoke(StatusKind.Idle, $"Saved profile \"{Vm.ProfileName}\".");
            return true;
        }
        catch (ProfileException ex)
        {
            ReportStatus?.Invoke(StatusKind.Error, ex.Message);
            return false;
        }
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (Vm.ProfilePath is not { } path || !Vm.IsInProfilesFolder) return;
        var answer = MessageBox.Show(Window.GetWindow(this)!,
            $"Delete the profile \"{Vm.ProfileName}\"? This can't be undone.",
            "TopZ AutoClicker", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        try
        {
            var name = Vm.ProfileName;
            File.Delete(path);
            Vm.NewSequence();
            Vm.RefreshProfileNames();
            SyncCombo();
            ReportStatus?.Invoke(StatusKind.Idle, $"Deleted profile \"{name}\".");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ReportStatus?.Invoke(StatusKind.Error, "Couldn't delete the profile: " + ex.Message);
        }
    }

    private void ShowFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(ProfileStore.FolderPath);
        Process.Start(new ProcessStartInfo(ProfileStore.FolderPath) { UseShellExecute = true });
    }

    private void ProfileCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingCombo || ProfileCombo.SelectedItem is not string name || name == Vm.ProfileName && Vm.IsInProfilesFolder) return;

        if (ConfirmDiscardChanges()) OpenProfile(ProfileStore.PathFor(name));
        SyncCombo(); // back to the open profile if cancelled or it failed
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SequenceViewModel.ProfilePath)) SyncCombo();
    }

    /// <summary>Shows the open profile in the list (or nothing for a new sequence or a file elsewhere).</summary>
    private void SyncCombo()
    {
        if (DataContext is not SequenceViewModel vm) return;
        _syncingCombo = true;
        ProfileCombo.SelectedItem = vm.IsInProfilesFolder ? vm.ProfileNames.FirstOrDefault(n => n == vm.ProfileName) : null;
        _syncingCombo = false;
    }
}
