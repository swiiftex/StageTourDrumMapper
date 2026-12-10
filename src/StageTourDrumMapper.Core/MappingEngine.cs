namespace StageTourDrumMapper.Core;

/// <summary>A note to send to the game. Channel is 0-15 (wire format).</summary>
public readonly record struct OutputHit(PadId Pad, byte Note, byte Channel, byte Velocity)
{
    public uint NoteOnMessage => (uint)(0x90 | Channel | (Note << 8) | (Velocity << 16));
    public uint NoteOffMessage => (uint)(0x80 | Channel | (Note << 8));
}

public enum MappingOutcome { Sent, BelowThreshold, Merged }

public readonly record struct MappingResult(PadId Pad, Mapping Mapping, MappingOutcome Outcome);

public sealed class ProcessResult
{
    /// <summary>True for a note-on with velocity &gt; 0.</summary>
    public bool IsHit { get; init; }
    public int Note { get; init; }
    /// <summary>1-16.</summary>
    public int Channel { get; init; }
    public int Velocity { get; init; }
    public List<MappingResult> Results { get; } = new();
    public List<OutputHit> Outputs { get; } = new();
    /// <summary>The raw message should be forwarded unchanged.</summary>
    public bool PassThrough { get; init; }
}

/// <summary>
/// Turns kit MIDI messages into game pad hits. <see cref="Process"/> runs on the MIDI thread;
/// <see cref="Update"/> may be called from any thread and swaps in a new immutable lookup.
/// </summary>
public sealed class MappingEngine
{
    sealed record Entry(PadId Pad, Mapping Mapping, int Channel, int OutNote, int OutChannel, int MergeWindowMs);

    sealed class Compiled
    {
        public readonly Entry[][] ByNote = new Entry[128][];
        public bool PassThrough;
    }

    volatile Compiled _compiled = new();
    readonly long[] _lastSent = new long[PadInfo.All.Length];
    readonly bool[] _everSent = new bool[PadInfo.All.Length];
    readonly object _gate = new();

    public MappingEngine(Profile profile) => Update(profile);

    public void Update(Profile profile)
    {
        var c = new Compiled { PassThrough = profile.PassThroughUnmapped };
        var lists = new List<Entry>[128];
        foreach (var pad in profile.Pads)
        foreach (var m in pad.Mappings)
        {
            if (m.InputNote is < 0 or > 127) continue;
            (lists[m.InputNote] ??= new()).Add(new Entry(pad.Id, m.Clone(), m.InputChannel,
                Math.Clamp(pad.OutputNote, 0, 127), Math.Clamp(pad.OutputChannel, 1, 16) - 1, Math.Max(0, pad.MergeWindowMs)));
        }
        for (int i = 0; i < 128; i++) c.ByNote[i] = lists[i]?.ToArray() ?? Array.Empty<Entry>();
        _compiled = c;
    }

    public ProcessResult Process(uint msg, long timestampMs)
    {
        var c = _compiled;
        int status = (int)(msg & 0xFF);
        int kind = status & 0xF0;
        int channel = (status & 0x0F) + 1;
        int note = (int)((msg >> 8) & 0x7F);
        int velocity = (int)((msg >> 16) & 0x7F);

        if (kind != 0x90 || velocity == 0)
        {
            // Note-offs (including note-on vel 0) for mapped notes are swallowed: the app makes its own.
            bool isNoteOff = kind == 0x80 || kind == 0x90;
            bool mapped = false;
            if (isNoteOff)
                foreach (var e in c.ByNote[note])
                    if (e.Channel == 0 || e.Channel == channel) { mapped = true; break; }
            return new ProcessResult { Note = note, Channel = channel, Velocity = velocity, PassThrough = c.PassThrough && !mapped && status >= 0x80 };
        }

        var entries = c.ByNote[note];
        var result = new ProcessResult { IsHit = true, Note = note, Channel = channel, Velocity = velocity, PassThrough = false };
        bool anyChannelMatch = false;
        lock (_gate)
        {
            foreach (var e in entries)
            {
                if (e.Channel != 0 && e.Channel != channel) continue;
                anyChannelMatch = true;
                if (velocity < e.Mapping.Threshold)
                {
                    result.Results.Add(new MappingResult(e.Pad, e.Mapping, MappingOutcome.BelowThreshold));
                    continue;
                }
                int pi = (int)e.Pad;
                if (e.MergeWindowMs > 0 && _everSent[pi] && timestampMs - _lastSent[pi] < e.MergeWindowMs)
                {
                    result.Results.Add(new MappingResult(e.Pad, e.Mapping, MappingOutcome.Merged));
                    continue;
                }
                _everSent[pi] = true;
                _lastSent[pi] = timestampMs;
                result.Results.Add(new MappingResult(e.Pad, e.Mapping, MappingOutcome.Sent));
                result.Outputs.Add(new OutputHit(e.Pad, (byte)e.OutNote, (byte)e.OutChannel, (byte)velocity));
            }
        }
        if (!anyChannelMatch && c.PassThrough)
            return new ProcessResult { IsHit = true, Note = note, Channel = channel, Velocity = velocity, PassThrough = true };
        return result;
    }
}
