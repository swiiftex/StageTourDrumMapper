namespace StageTourDrumMapper.Midi;

/// <summary>Reads short MIDI messages from the drum kit's input device.</summary>
internal sealed class KitInput : IDisposable
{
    const uint MIM_ERROR = 0x3C5;

    readonly WinMm.MidiInProc _callback; // kept alive for the lifetime of the handle
    IntPtr _handle;
    volatile bool _broken;

    /// <summary>Raised on the WinMM callback thread: (message, <see cref="MidiClock.NowMs"/>).</summary>
    public event Action<uint, long>? ShortMessage;

    public string? OpenDevice { get; private set; }

    /// <summary>The device closed or errored on its own (e.g. a quick unplug/replug); it needs reopening.</summary>
    public bool IsBroken => _broken && _handle != IntPtr.Zero;

    public KitInput() => _callback = OnMidi;

    public bool Open(string deviceName)
    {
        Close();
        int index = WinMm.InputNames().IndexOf(deviceName);
        if (index < 0) return false;
        if (WinMm.midiInOpen(out var h, (uint)index, _callback, IntPtr.Zero, WinMm.CALLBACK_FUNCTION) != WinMm.MMSYSERR_NOERROR)
            return false;
        if (WinMm.midiInStart(h) != WinMm.MMSYSERR_NOERROR)
        {
            WinMm.midiInClose(h);
            return false;
        }
        _broken = false;
        _handle = h;
        OpenDevice = deviceName;
        return true;
    }

    public void Close()
    {
        var h = _handle;
        if (h == IntPtr.Zero) return;
        _handle = IntPtr.Zero;
        OpenDevice = null;
        WinMm.midiInStop(h);
        WinMm.midiInReset(h);
        WinMm.midiInClose(h);
        _broken = false;
    }

    void OnMidi(IntPtr h, uint msg, IntPtr instance, IntPtr p1, IntPtr p2)
    {
        if (msg == WinMm.MIM_CLOSE || msg == MIM_ERROR)
        {
            if (h == _handle) _broken = true;
            return;
        }
        if (msg != WinMm.MIM_DATA) return;
        uint data = (uint)(p1.ToInt64() & 0xFFFFFF);
        if ((data & 0xFF) >= 0xF8) return; // ignore clock / active sensing / real-time
        ShortMessage?.Invoke(data, MidiClock.NowMs);
    }

    public void Dispose() => Close();
}
