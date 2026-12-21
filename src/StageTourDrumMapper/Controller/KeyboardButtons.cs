using System.Diagnostics;
using System.Runtime.InteropServices;
using StageTourDrumMapper.Core;

namespace StageTourDrumMapper.Controller;

/// <summary>
/// Watches the keyboard system-wide (so it works while a game has focus) and reports which controller buttons
/// the keyboard buttons hold. Keys still reach the game. Ignored while this app's own window is in front,
/// so typing in it presses nothing. Must be started on a thread with a message loop (the UI thread).
/// </summary>
internal sealed class KeyboardButtons : IDisposable
{
    const int WH_KEYBOARD_LL = 13;
    const int WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105;

    delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr dwExtraInfo; }

    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string? name);

    readonly HookProc _proc; // kept alive for as long as the hook is installed
    readonly HashSet<int> _down = new();
    readonly uint _ownPid = (uint)Environment.ProcessId;
    IntPtr _hook;
    PadButtons _buttons;

    /// <summary>Raised on the UI thread with the buttons now held. Handlers must be quick.</summary>
    public event Action<PadButtons>? Changed;

    public KeyboardButtons() => _proc = OnKey;

    public bool IsRunning => _hook != IntPtr.Zero;

    public bool Start()
    {
        if (_hook != IntPtr.Zero) return true;
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
        return _hook != IntPtr.Zero;
    }

    public void Stop()
    {
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        _down.Clear();
        Update();
    }

    IntPtr OnKey(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            try
            {
                var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                int vk = (int)info.vkCode;
                if (ControllerLayout.ButtonForKey(vk) != PadButtons.None)
                {
                    int msg = (int)wParam;
                    if (msg is WM_KEYDOWN or WM_SYSKEYDOWN)
                    {
                        if (!OwnWindowInFront()) _down.Add(vk);
                    }
                    else if (msg is WM_KEYUP or WM_SYSKEYUP) _down.Remove(vk);
                    Update();
                }
            }
            catch (Exception) { }
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    bool OwnWindowInFront()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
        return pid == _ownPid;
    }

    void Update()
    {
        var b = PadButtons.None;
        foreach (int vk in _down) b |= ControllerLayout.ButtonForKey(vk);
        if (b == _buttons) return;
        _buttons = b;
        try { Changed?.Invoke(b); } catch (Exception) { }
    }

    public void Dispose() => Stop();
}
