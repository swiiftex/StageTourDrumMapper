namespace StageTourDrumMapper.Midi;

/// <summary>WinMM output into the virtual port's feed side. Whatever is sent here comes out of "Stage Tour Drums".</summary>
internal sealed class FeedOutput : IDisposable
{
    IntPtr _handle;

    public bool IsOpen => _handle != IntPtr.Zero;

    public bool Open(string deviceName)
    {
        Close();
        int index = WinMm.OutputNames().IndexOf(deviceName);
        if (index < 0) return false;
        if (WinMm.midiOutOpen(out var h, (uint)index, IntPtr.Zero, IntPtr.Zero, 0) != WinMm.MMSYSERR_NOERROR) return false;
        _handle = h;
        return true;
    }

    public void Send(uint message)
    {
        var h = _handle;
        if (h != IntPtr.Zero) WinMm.midiOutShortMsg(h, message);
    }

    public void Close()
    {
        var h = _handle;
        if (h == IntPtr.Zero) return;
        _handle = IntPtr.Zero;
        WinMm.midiOutReset(h);
        WinMm.midiOutClose(h);
    }

    public void Dispose() => Close();
}
