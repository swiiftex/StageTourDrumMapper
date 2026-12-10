using System.Collections.Concurrent;
using StageTourDrumMapper.Core;

namespace StageTourDrumMapper.Midi;

/// <summary>
/// Owns the MIDI output thread: takes kit messages, runs them through the mapping engine,
/// sends the results to the virtual port and schedules the matching note-offs.
/// </summary>
internal sealed class MidiRouter : IDisposable
{
    public const int NoteOffDelayMs = 20;

    readonly MappingEngine _engine;
    readonly FeedOutput _output;
    readonly ConcurrentQueue<(uint Msg, long Time)> _queue = new();
    readonly AutoResetEvent _signal = new(false);
    readonly Thread _thread;
    volatile bool _stop;

    // Pending auto note-offs, keyed by (channel << 7 | note). Only touched on the router thread.
    readonly Dictionary<int, long> _pendingOffs = new();

    /// <summary>When set, the next hit (note, channel 1-16, velocity) goes here instead of to the game. Called on the router thread.</summary>
    public volatile Action<int, int, int>? LearnHandler;

    /// <summary>Raised on the router thread after each hit is handled. Handlers must not block.</summary>
    public event Action<ProcessResult>? Processed;

    public MidiRouter(MappingEngine engine, FeedOutput output)
    {
        _engine = engine;
        _output = output;
        WinMm.timeBeginPeriod(1); // 1 ms timer resolution for accurate note-offs
        _thread = new Thread(Run) { IsBackground = true, Name = "MIDI router", Priority = ThreadPriority.Highest };
        _thread.Start();
    }

    /// <summary>Called from the kit input callback thread.</summary>
    public void Post(uint message, long timestampMs)
    {
        if (_stop) return;
        _queue.Enqueue((message, timestampMs));
        _signal.Set();
    }

    void Run()
    {
        while (!_stop)
        {
            while (_queue.TryDequeue(out var item)) Handle(item.Msg, item.Time);
            long now = MidiClock.NowMs;
            long nextDue = long.MaxValue;
            if (_pendingOffs.Count > 0)
            {
                List<int>? done = null;
                foreach (var (key, due) in _pendingOffs)
                {
                    if (due <= now)
                    {
                        _output.Send(NoteOff(key));
                        (done ??= new()).Add(key);
                    }
                    else nextDue = Math.Min(nextDue, due);
                }
                if (done != null) foreach (var k in done) _pendingOffs.Remove(k);
            }
            int wait = nextDue == long.MaxValue ? Timeout.Infinite : (int)Math.Max(1, nextDue - now);
            _signal.WaitOne(wait);
        }
        // Flush note-offs so nothing is left hanging.
        foreach (var key in _pendingOffs.Keys) _output.Send(NoteOff(key));
        _pendingOffs.Clear();
    }

    void Handle(uint msg, long time)
    {
        int kind = (int)(msg & 0xF0);
        int velocity = (int)((msg >> 16) & 0x7F);
        var learn = LearnHandler;
        if (learn != null && kind == 0x90 && velocity > 0)
        {
            learn((int)((msg >> 8) & 0x7F), (int)(msg & 0x0F) + 1, velocity);
            return;
        }

        ProcessResult r;
        try { r = _engine.Process(msg, time); }
        catch (Exception) { return; }

        foreach (var hit in r.Outputs)
        {
            int key = (hit.Channel << 7) | hit.Note;
            if (_pendingOffs.Remove(key)) _output.Send(hit.NoteOffMessage); // close the previous hit on this note first
            _output.Send(hit.NoteOnMessage);
            _pendingOffs[key] = MidiClock.NowMs + NoteOffDelayMs;
        }
        if (r.PassThrough) _output.Send(msg);

        if (r.IsHit)
        {
            try { Processed?.Invoke(r); } catch (Exception) { }
        }
    }

    static uint NoteOff(int key) => (uint)(0x80 | (key >> 7)) | (uint)((key & 0x7F) << 8);

    public void Dispose()
    {
        if (_stop) return;
        _stop = true;
        _signal.Set();
        _thread.Join(500);
        WinMm.timeEndPeriod(1);
        // _signal is deliberately not disposed: a late kit callback may still call Post.
    }
}
