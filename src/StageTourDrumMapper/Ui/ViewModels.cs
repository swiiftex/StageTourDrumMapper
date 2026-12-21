using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using StageTourDrumMapper.Core;

namespace StageTourDrumMapper.Ui;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }
}

public sealed record ChannelChoice(int Value, string Label)
{
    public static readonly IReadOnlyList<ChannelChoice> InputChoices =
        new[] { new ChannelChoice(0, "Any ch") }.Concat(Enumerable.Range(1, 16).Select(i => new ChannelChoice(i, $"Ch {i}"))).ToList();

    public static readonly IReadOnlyList<ChannelChoice> OutputChoices =
        Enumerable.Range(1, 16).Select(i => new ChannelChoice(i, $"Ch {i}")).ToList();
}

/// <summary>One kit note → pad mapping row. Writes straight through to the model.</summary>
public sealed class MappingViewModel : Observable
{
    readonly PadViewModel _pad;
    public Mapping Model { get; }

    public MappingViewModel(PadViewModel pad, Mapping model)
    {
        _pad = pad;
        Model = model;
    }

    public int InputNote
    {
        get => Model.InputNote;
        set
        {
            value = Math.Clamp(value, 0, 127);
            if (Model.InputNote == value) return;
            Model.InputNote = value;
            Raise(); Raise(nameof(NoteLabel));
            _pad.Owner.OnModelChanged();
        }
    }

    public string NoteLabel => GmDrums.Name(Model.InputNote);

    public int InputChannel
    {
        get => Model.InputChannel;
        set
        {
            if (Model.InputChannel == value) return;
            Model.InputChannel = value;
            Raise();
            _pad.Owner.OnModelChanged();
        }
    }

    public int Threshold
    {
        get => Model.Threshold;
        set
        {
            value = Math.Clamp(value, 1, 127);
            if (Model.Threshold == value) return;
            Model.Threshold = value;
            Raise(); Raise(nameof(ThresholdFraction));
            _pad.Owner.OnModelChanged();
        }
    }

    public double ThresholdFraction => Model.Threshold / 127.0;

    int _lastVelocity;
    /// <summary>Velocity of the most recent hit on this note (for the live meter).</summary>
    public int LastVelocity { get => _lastVelocity; set { if (Set(ref _lastVelocity, value)) Raise(nameof(LastVelocityFraction)); } }
    public double LastVelocityFraction => _lastVelocity / 127.0;

    bool _lastPassed;
    public bool LastPassed { get => _lastPassed; set => Set(ref _lastPassed, value); }

    string _conflict = "";
    /// <summary>Non-empty when the same note also feeds another pad.</summary>
    public string Conflict { get => _conflict; set => Set(ref _conflict, value); }

    public bool Matches(int note, int channel) => Model.InputNote == note && (Model.InputChannel == 0 || Model.InputChannel == channel);
}

public sealed class PadViewModel : Observable
{
    public MainViewModel Owner { get; }
    public PadConfig Model { get; private set; }
    public PadId Id { get; }
    public ObservableCollection<MappingViewModel> Mappings { get; } = new();

    public PadViewModel(MainViewModel owner, PadConfig model)
    {
        Owner = owner;
        Id = model.Id;
        Model = model;
        Rebuild();
    }

    public void Attach(PadConfig model)
    {
        Model = model;
        Rebuild();
        Raise(nameof(OutputNote)); Raise(nameof(OutputChannel)); Raise(nameof(MergeWindowMs)); Raise(nameof(OutputNoteLabel));
    }

    void Rebuild()
    {
        Mappings.Clear();
        foreach (var m in Model.Mappings) Mappings.Add(new MappingViewModel(this, m));
        Raise(nameof(MappingCountText));
    }

    public string Name => PadInfo.DisplayName(Id);
    public string Lane => PadInfo.GameLane(Id);
    public string ControllerButtonText => "Controller: " + ControllerLayout.ButtonName(ControllerLayout.ButtonFor(Id));
    public string Title => $"{Name}  ·  {Lane}";
    public string MappingCountText => Mappings.Count switch { 0 => "not mapped", 1 => "1 note", var n => $"{n} notes" };

    public int OutputNote
    {
        get => Model.OutputNote;
        set
        {
            value = Math.Clamp(value, 0, 127);
            if (Model.OutputNote == value) return;
            Model.OutputNote = value;
            Raise(); Raise(nameof(OutputNoteLabel));
            Owner.OnModelChanged();
        }
    }

    public string OutputNoteLabel => GmDrums.Name(Model.OutputNote);

    public int OutputChannel
    {
        get => Model.OutputChannel;
        set
        {
            if (Model.OutputChannel == value) return;
            Model.OutputChannel = Math.Clamp(value, 1, 16);
            Raise();
            Owner.OnModelChanged();
        }
    }

    public int MergeWindowMs
    {
        get => Model.MergeWindowMs;
        set
        {
            value = Math.Clamp(value, 0, 1000);
            if (Model.MergeWindowMs == value) return;
            Model.MergeWindowMs = value;
            Raise();
            Owner.OnModelChanged();
        }
    }

    /// <summary>Adds a mapping unless this pad already has that note on that channel. Returns the row.</summary>
    public MappingViewModel AddMapping(int note, int channel, int threshold = 1)
    {
        var existing = Mappings.FirstOrDefault(m => m.InputNote == note && (m.InputChannel == 0 || m.InputChannel == channel));
        if (existing != null) return existing;
        var model = new Mapping { InputNote = note, InputChannel = 0, Threshold = threshold };
        Model.Mappings.Add(model);
        var vm = new MappingViewModel(this, model);
        Mappings.Add(vm);
        Raise(nameof(MappingCountText));
        Owner.OnModelChanged();
        return vm;
    }

    public void RemoveMapping(MappingViewModel vm)
    {
        Model.Mappings.Remove(vm.Model);
        Mappings.Remove(vm);
        Raise(nameof(MappingCountText));
        Owner.OnModelChanged();
    }

    public void ClearMappings()
    {
        Model.Mappings.Clear();
        Mappings.Clear();
        Raise(nameof(MappingCountText));
    }
}

public sealed class MonitorEntry
{
    public required string Text { get; init; }
    public required string Kind { get; init; } // sent | below | merged | unmapped | learn
}

public sealed class MainViewModel : Observable
{
    public Profile Profile { get; private set; }
    public ObservableCollection<PadViewModel> Pads { get; } = new();
    public ObservableCollection<MonitorEntry> Monitor { get; } = new();

    /// <summary>Raised whenever the profile changes (engine refresh + autosave).</summary>
    public event Action? Changed;

    public MainViewModel(Profile profile)
    {
        Profile = profile;
        foreach (var p in profile.Pads) Pads.Add(new PadViewModel(this, p));
        RefreshConflicts();
    }

    public void Load(Profile profile)
    {
        Profile = profile;
        foreach (var vm in Pads) vm.Attach(profile.Pad(vm.Id));
        Raise(nameof(PassThroughUnmapped));
        Raise(nameof(ControllerOutput));
        Raise(nameof(KeyboardButtons));
        RefreshConflicts();
    }

    public PadViewModel Pad(PadId id) => Pads.First(p => p.Id == id);

    PadViewModel? _selectedPad;
    public PadViewModel? SelectedPad { get => _selectedPad; set => Set(ref _selectedPad, value); }

    public bool PassThroughUnmapped
    {
        get => Profile.PassThroughUnmapped;
        set
        {
            if (Profile.PassThroughUnmapped == value) return;
            Profile.PassThroughUnmapped = value;
            Raise();
            OnModelChanged();
        }
    }

    public bool ControllerOutput
    {
        get => Profile.ControllerOutput;
        set
        {
            if (Profile.ControllerOutput == value) return;
            Profile.ControllerOutput = value;
            Raise();
            OnModelChanged();
        }
    }

    public bool KeyboardButtons
    {
        get => Profile.KeyboardButtons;
        set
        {
            if (Profile.KeyboardButtons == value) return;
            Profile.KeyboardButtons = value;
            Raise();
            OnModelChanged();
        }
    }

    public void OnModelChanged()
    {
        RefreshConflicts();
        Changed?.Invoke();
    }

    void RefreshConflicts()
    {
        foreach (var pad in Pads)
        foreach (var m in pad.Mappings)
        {
            var others = Pads.Where(p => p != pad && p.Mappings.Any(o => o.InputNote == m.InputNote &&
                                     (o.InputChannel == 0 || m.InputChannel == 0 || o.InputChannel == m.InputChannel)))
                             .Select(p => p.Name).ToList();
            m.Conflict = others.Count == 0 ? "" : "Also on " + string.Join(", ", others);
        }
    }

    public void AddMonitor(string text, string kind)
    {
        Monitor.Insert(0, new MonitorEntry { Text = text, Kind = kind });
        while (Monitor.Count > 12) Monitor.RemoveAt(Monitor.Count - 1);
    }
}
