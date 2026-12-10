namespace StageTourDrumMapper.Core;

/// <summary>General MIDI percussion names, to label notes the way most e-kits send them.</summary>
public static class GmDrums
{
    static readonly Dictionary<int, string> Names = new()
    {
        [22] = "Hi-Hat Closed Edge (Roland)", [26] = "Hi-Hat Open Edge (Roland)",
        [35] = "Acoustic Bass Drum", [36] = "Bass Drum", [37] = "Side Stick", [38] = "Snare",
        [39] = "Hand Clap", [40] = "Snare Rim", [41] = "Low Floor Tom", [42] = "Closed Hi-Hat",
        [43] = "High Floor Tom", [44] = "Pedal Hi-Hat", [45] = "Low Tom", [46] = "Open Hi-Hat",
        [47] = "Low-Mid Tom", [48] = "Hi-Mid Tom", [49] = "Crash 1", [50] = "High Tom",
        [51] = "Ride", [52] = "China", [53] = "Ride Bell", [54] = "Tambourine",
        [55] = "Splash", [56] = "Cowbell", [57] = "Crash 2", [58] = "Vibraslap",
        [59] = "Ride 2 / Ride Edge", [60] = "Hi Bongo", [61] = "Low Bongo", [62] = "Mute Hi Conga",
        [63] = "Open Hi Conga", [64] = "Low Conga", [65] = "High Timbale", [66] = "Low Timbale",
        [67] = "High Agogo", [68] = "Low Agogo", [69] = "Cabasa", [70] = "Maracas",
        [71] = "Short Whistle", [72] = "Long Whistle", [73] = "Short Guiro", [74] = "Long Guiro",
        [75] = "Claves", [76] = "Hi Wood Block", [77] = "Low Wood Block", [78] = "Mute Cuica",
        [79] = "Open Cuica", [80] = "Mute Triangle", [81] = "Open Triangle",
    };

    public static string Name(int note) => Names.TryGetValue(note, out var n) ? n : "";

    /// <summary>e.g. "38 · Snare" or just "93".</summary>
    public static string Label(int note)
    {
        var n = Name(note);
        return n.Length == 0 ? note.ToString() : $"{note} · {n}";
    }
}
