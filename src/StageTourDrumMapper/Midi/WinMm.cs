using System.Runtime.InteropServices;

namespace StageTourDrumMapper.Midi;

/// <summary>Classic Windows MIDI (WinMM) API. Used to read the kit and to write into the virtual port's feed side.</summary>
internal static class WinMm
{
    public const uint CALLBACK_FUNCTION = 0x30000;
    public const uint MIM_OPEN = 0x3C1, MIM_CLOSE = 0x3C2, MIM_DATA = 0x3C3;
    public const uint MMSYSERR_NOERROR = 0;

    public delegate void MidiInProc(IntPtr hMidiIn, uint wMsg, IntPtr dwInstance, IntPtr dwParam1, IntPtr dwParam2);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MIDIINCAPS
    {
        public ushort wMid, wPid;
        public uint vDriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname;
        public uint dwSupport;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MIDIOUTCAPS
    {
        public ushort wMid, wPid;
        public uint vDriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname;
        public ushort wTechnology, wVoices, wNotes, wChannelMask;
        public uint dwSupport;
    }

    [DllImport("winmm.dll")] static extern uint midiInGetNumDevs();
    [DllImport("winmm.dll")] static extern uint midiOutGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern uint midiInGetDevCapsW(UIntPtr uDeviceID, out MIDIINCAPS caps, uint cbMidiInCaps);
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern uint midiOutGetDevCapsW(UIntPtr uDeviceID, out MIDIOUTCAPS caps, uint cbMidiOutCaps);
    [DllImport("winmm.dll")] public static extern uint midiInOpen(out IntPtr hMidiIn, uint uDeviceID, MidiInProc dwCallback, IntPtr dwInstance, uint dwFlags);
    [DllImport("winmm.dll")] public static extern uint midiInStart(IntPtr hMidiIn);
    [DllImport("winmm.dll")] public static extern uint midiInStop(IntPtr hMidiIn);
    [DllImport("winmm.dll")] public static extern uint midiInReset(IntPtr hMidiIn);
    [DllImport("winmm.dll")] public static extern uint midiInClose(IntPtr hMidiIn);
    [DllImport("winmm.dll")] public static extern uint midiOutOpen(out IntPtr hMidiOut, uint uDeviceID, IntPtr dwCallback, IntPtr dwInstance, uint dwFlags);
    [DllImport("winmm.dll")] public static extern uint midiOutShortMsg(IntPtr hMidiOut, uint dwMsg);
    [DllImport("winmm.dll")] public static extern uint midiOutReset(IntPtr hMidiOut);
    [DllImport("winmm.dll")] public static extern uint midiOutClose(IntPtr hMidiOut);
    [DllImport("winmm.dll")] public static extern uint timeBeginPeriod(uint uPeriod);
    [DllImport("winmm.dll")] public static extern uint timeEndPeriod(uint uPeriod);

    public static List<string> InputNames()
    {
        var list = new List<string>();
        uint n = midiInGetNumDevs();
        for (uint i = 0; i < n; i++)
            list.Add(midiInGetDevCapsW((UIntPtr)i, out var caps, (uint)Marshal.SizeOf<MIDIINCAPS>()) == 0 ? caps.szPname : "");
        return list;
    }

    public static List<string> OutputNames()
    {
        var list = new List<string>();
        uint n = midiOutGetNumDevs();
        for (uint i = 0; i < n; i++)
            list.Add(midiOutGetDevCapsW((UIntPtr)i, out var caps, (uint)Marshal.SizeOf<MIDIOUTCAPS>()) == 0 ? caps.szPname : "");
        return list;
    }
}
