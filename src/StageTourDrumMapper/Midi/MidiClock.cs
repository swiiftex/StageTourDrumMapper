using System.Diagnostics;

namespace StageTourDrumMapper.Midi;

/// <summary>Millisecond clock with sub-millisecond resolution (Environment.TickCount64 only ticks every ~15.6 ms).</summary>
internal static class MidiClock
{
    static readonly double MsPerTick = 1000.0 / Stopwatch.Frequency;

    public static long NowMs => (long)(Stopwatch.GetTimestamp() * MsPerTick);
}
