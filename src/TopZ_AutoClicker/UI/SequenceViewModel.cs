using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using TopZ_AutoClicker.Core;
using TopZ_AutoClicker.Core.Sequence;

namespace TopZ_AutoClicker.UI;

/// <summary>
/// The sequence being edited: its steps, repeat setting and the profile file it belongs to.
/// </summary>
public sealed class SequenceViewModel : INotifyPropertyChanged
{
    public SequenceViewModel()
    {
        Steps.CollectionChanged += OnStepsChanged;
        RefreshProfileNames();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<Step> Steps { get; } = new();

    public ObservableCollection<string> ProfileNames { get; } = new();

    public static MouseButtonKind[] Buttons { get; } = Enum.GetValues<MouseButtonKind>();
    public static ClickKind[] ClickTypes { get; } = Enum.GetValues<ClickKind>();

    private Step? _selectedStep;
    public Step? SelectedStep
    {
        get => _selectedStep;
        set
        {
            if (Set(ref _selectedStep, value)) OnChanged(nameof(HasSelection));
        }
    }

    public bool HasSelection => SelectedStep is not null;

    private RepeatMode _repeat = RepeatMode.Count;
    public RepeatMode Repeat
    {
        get => _repeat;
        set { if (Set(ref _repeat, value)) MarkDirty(); }
    }

    private int _repeatCount = 1;
    public int RepeatCount
    {
        get => _repeatCount;
        set { if (Set(ref _repeatCount, value)) MarkDirty(); }
    }

    // ---- Profile file ---------------------------------------------------------------------

    private string? _profilePath;
    /// <summary>The file this sequence was opened from or saved to; null for a new, unsaved sequence.</summary>
    public string? ProfilePath
    {
        get => _profilePath;
        private set
        {
            if (Set(ref _profilePath, value))
            {
                OnChanged(nameof(ProfileName));
                OnChanged(nameof(ProfileTitle));
                OnChanged(nameof(IsInProfilesFolder));
            }
        }
    }

    public string? ProfileName => ProfilePath is null ? null : Path.GetFileNameWithoutExtension(ProfilePath);

    /// <summary>True when the file lives in the profiles folder (so it shows in the list and can be deleted there).</summary>
    public bool IsInProfilesFolder =>
        ProfilePath is not null &&
        string.Equals(Path.GetExtension(ProfilePath), ProfileStore.Extension, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(Path.GetDirectoryName(Path.GetFullPath(ProfilePath)), Path.GetFullPath(ProfileStore.FolderPath), StringComparison.OrdinalIgnoreCase);

    private bool _isDirty;
    /// <summary>True when there are changes that are not saved yet.</summary>
    public bool IsDirty
    {
        get => _isDirty;
        private set { if (Set(ref _isDirty, value)) OnChanged(nameof(ProfileTitle)); }
    }

    public string ProfileTitle => (ProfileName ?? "New sequence") + (IsDirty ? " *" : "");

    public void RefreshProfileNames()
    {
        var names = ProfileStore.ListNames();
        ProfileNames.Clear();
        foreach (var n in names) ProfileNames.Add(n);
    }

    public void NewSequence()
    {
        ReplaceSteps(Array.Empty<Step>());
        _repeat = RepeatMode.Count;
        _repeatCount = 1;
        OnChanged(nameof(Repeat));
        OnChanged(nameof(RepeatCount));
        ProfilePath = null;
        IsDirty = false;
    }

    public void LoadFrom(Profile profile, string path)
    {
        ReplaceSteps(profile.Steps);
        _repeat = profile.Repeat;
        _repeatCount = profile.RepeatCount;
        OnChanged(nameof(Repeat));
        OnChanged(nameof(RepeatCount));
        ProfilePath = path;
        IsDirty = false;
        SelectedStep = Steps.FirstOrDefault();
    }

    public Profile ToProfile() => new()
    {
        Repeat = Repeat,
        RepeatCount = RepeatCount,
        Steps = Steps.ToList(),
    };

    public void MarkSaved(string path)
    {
        ProfilePath = path;
        IsDirty = false;
    }

    // ---- Editing steps --------------------------------------------------------------------

    /// <summary>Adds a step after the selected one (or at the end) and selects it.</summary>
    public void AddStep(Step step)
    {
        var index = SelectedStep is null ? Steps.Count : Steps.IndexOf(SelectedStep) + 1;
        Steps.Insert(index, step);
        SelectedStep = step;
    }

    public void RemoveSelected()
    {
        if (SelectedStep is not { } step) return;
        var index = Steps.IndexOf(step);
        Steps.RemoveAt(index);
        SelectedStep = Steps.Count == 0 ? null : Steps[Math.Min(index, Steps.Count - 1)];
    }

    public void MoveSelected(int delta)
    {
        if (SelectedStep is not { } step) return;
        var from = Steps.IndexOf(step);
        var to = from + delta;
        if (to < 0 || to >= Steps.Count) return;
        Steps.Move(from, to);
        SelectedStep = step;
    }

    public void DuplicateSelected()
    {
        if (SelectedStep is not { } step) return;
        AddStep(ProfileStore.CloneSteps(new[] { step })[0]);
    }

    /// <summary>Highlights the step a run is doing (-1 for none).</summary>
    public void SetCurrentStep(int index)
    {
        for (var i = 0; i < Steps.Count; i++) Steps[i].IsCurrent = i == index;
    }

    private void ReplaceSteps(IEnumerable<Step> steps)
    {
        SelectedStep = null;
        Steps.Clear();
        foreach (var s in steps) Steps.Add(s);
    }

    private void OnStepsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
            foreach (Step s in e.OldItems) s.PropertyChanged -= OnStepPropertyChanged;
        if (e.NewItems is not null)
            foreach (Step s in e.NewItems) s.PropertyChanged += OnStepPropertyChanged;
        if (e.Action == NotifyCollectionChangedAction.Reset)
            foreach (var s in Steps) { s.PropertyChanged -= OnStepPropertyChanged; s.PropertyChanged += OnStepPropertyChanged; }

        for (var i = 0; i < Steps.Count; i++) Steps[i].Number = i + 1;
        MarkDirty();
        OnChanged(nameof(StepCountText));
    }

    private void OnStepPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Step.Number) or nameof(Step.IsCurrent) or nameof(Step.Summary)) return;
        MarkDirty();
    }

    public string StepCountText => Steps.Count == 1 ? "1 step" : $"{Steps.Count} steps";

    private void MarkDirty() => IsDirty = true;

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnChanged(name);
        return true;
    }

    private void OnChanged(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
