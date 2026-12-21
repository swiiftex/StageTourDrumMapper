namespace StageTourDrumMapper.Core;

/// <summary>The game's drum pads (Stage Tour: 4 pads + kick, plus Pro Drums cymbals).</summary>
public enum PadId { Kick, Snare, HiHat, Tom1, Tom2, FloorTom, Ride, Crash }

public static class PadInfo
{
    public static readonly PadId[] All = Enum.GetValues<PadId>();

    /// <summary>Order used by the "Setup all" walk-through.</summary>
    public static readonly PadId[] SetupOrder =
        { PadId.Kick, PadId.Snare, PadId.HiHat, PadId.Tom1, PadId.Tom2, PadId.FloorTom, PadId.Ride, PadId.Crash };

    public static string DisplayName(PadId id) => id switch
    {
        PadId.Kick => "Kick",
        PadId.Snare => "Snare",
        PadId.HiHat => "Hi-Hat",
        PadId.Tom1 => "Tom 1",
        PadId.Tom2 => "Tom 2",
        PadId.FloorTom => "Floor Tom",
        PadId.Ride => "Ride",
        PadId.Crash => "Crash",
        _ => id.ToString(),
    };

    /// <summary>The Stage Tour lane colour each pad corresponds to.</summary>
    public static string GameLane(PadId id) => id switch
    {
        PadId.Kick => "kick",
        PadId.Snare => "red pad",
        PadId.HiHat => "yellow cymbal",
        PadId.Tom1 => "yellow pad",
        PadId.Tom2 => "blue pad",
        PadId.FloorTom => "green pad",
        PadId.Ride => "blue cymbal",
        PadId.Crash => "green cymbal",
        _ => "",
    };

    public static bool IsCymbal(PadId id) => id is PadId.HiHat or PadId.Ride or PadId.Crash;

    public static int DefaultNote(PadId id) => id switch
    {
        PadId.Kick => 36,
        PadId.Snare => 38,
        PadId.HiHat => 42,
        PadId.Tom1 => 48,
        PadId.Tom2 => 45,
        PadId.FloorTom => 41,
        PadId.Ride => 51,
        PadId.Crash => 49,
        _ => 38,
    };
}

/// <summary>One kit note feeding a game pad.</summary>
public sealed class Mapping
{
    public int InputNote { get; set; }
    /// <summary>0 = any channel, otherwise 1-16.</summary>
    public int InputChannel { get; set; }
    /// <summary>Minimum velocity (1-127) for a hit to count.</summary>
    public int Threshold { get; set; } = 1;

    public Mapping Clone() => new() { InputNote = InputNote, InputChannel = InputChannel, Threshold = Threshold };

    internal void Normalize()
    {
        InputNote = Math.Clamp(InputNote, 0, 127);
        if (InputChannel is < 0 or > 16) InputChannel = 0; // invalid channel → any
        Threshold = Math.Clamp(Threshold, 1, 127);
    }
}

public sealed class PadConfig
{
    public const int DefaultMergeWindowMs = 20;

    public PadId Id { get; set; }
    public int OutputNote { get; set; }
    /// <summary>1-16.</summary>
    public int OutputChannel { get; set; } = 10;
    /// <summary>Further hits on this pad within this many ms of the last sent hit are merged into it. 0 = off.</summary>
    public int MergeWindowMs { get; set; } = DefaultMergeWindowMs;
    public List<Mapping> Mappings { get; set; } = new();

    public static PadConfig CreateDefault(PadId id) => new() { Id = id, OutputNote = PadInfo.DefaultNote(id) };

    public PadConfig Clone() => new()
    {
        Id = Id, OutputNote = OutputNote, OutputChannel = OutputChannel, MergeWindowMs = MergeWindowMs,
        Mappings = Mappings.Select(m => m.Clone()).ToList(),
    };

    internal void Normalize()
    {
        OutputNote = Math.Clamp(OutputNote, 0, 127);
        OutputChannel = Math.Clamp(OutputChannel, 1, 16);
        MergeWindowMs = Math.Clamp(MergeWindowMs, 0, 1000);
        Mappings = (Mappings ?? new()).Where(m => m != null).ToList();
        foreach (var m in Mappings) m.Normalize();
    }
}

public sealed class Profile
{
    public string Name { get; set; } = "Default";
    /// <summary>Name of the kit's MIDI input device, remembered between runs.</summary>
    public string? InputDeviceName { get; set; }
    /// <summary>Forward messages that no mapping handles (unmapped notes, CC, etc.) unchanged.</summary>
    public bool PassThroughUnmapped { get; set; }
    /// <summary>Also play the pads on a virtual Xbox controller (needs the ViGEmBus driver), for games such as Rock Band.</summary>
    public bool ControllerOutput { get; set; }
    /// <summary>With the controller: Enter, A S D F G, Backspace/Esc and the arrows press its Start, frets, Back and D-pad.</summary>
    public bool KeyboardButtons { get; set; }
    public List<PadConfig> Pads { get; set; } = new();

    public static Profile CreateDefault(string name) => new()
    {
        Name = name,
        Pads = PadInfo.All.Select(PadConfig.CreateDefault).ToList(),
    };

    public PadConfig Pad(PadId id) => Pads.First(p => p.Id == id);

    public Profile Clone() => new()
    {
        Name = Name, InputDeviceName = InputDeviceName, PassThroughUnmapped = PassThroughUnmapped,
        ControllerOutput = ControllerOutput, KeyboardButtons = KeyboardButtons,
        Pads = Pads.Select(p => p.Clone()).ToList(),
    };

    /// <summary>Clamp values into range, drop null/duplicate pads and add any missing ones.</summary>
    public void Normalize()
    {
        Name = string.IsNullOrWhiteSpace(Name) ? "Default" : Name.Trim();
        Pads ??= new();
        Pads = Pads.Where(p => p != null && Enum.IsDefined(p.Id)).GroupBy(p => p.Id).Select(g => g.First()).ToList();
        foreach (var id in PadInfo.All)
            if (Pads.All(p => p.Id != id)) Pads.Add(PadConfig.CreateDefault(id));
        Pads = Pads.OrderBy(p => p.Id).ToList();
        foreach (var p in Pads) p.Normalize();
    }
}
