namespace StageTourDrumMapper.Core;

/// <summary>Buttons of the virtual Xbox controller, as bit flags.</summary>
[Flags]
public enum PadButtons : ushort
{
    None = 0,
    Up = 1 << 0,
    Down = 1 << 1,
    Left = 1 << 2,
    Right = 1 << 3,
    Start = 1 << 4,
    Back = 1 << 5,
    LeftShoulder = 1 << 6,
    RightShoulder = 1 << 7,
    A = 1 << 8,
    B = 1 << 9,
    X = 1 << 10,
    Y = 1 << 11,
}

public static class ControllerLayout
{
    /// <summary>
    /// The button an Xbox 360 Rock Band drum kit sends for each pad: green A, red B, yellow Y, blue X, kick LB.
    /// Cymbals use the button of their colour.
    /// </summary>
    public static PadButtons ButtonFor(PadId id) => id switch
    {
        PadId.Kick => PadButtons.LeftShoulder,
        PadId.Snare => PadButtons.B,
        PadId.HiHat or PadId.Tom1 => PadButtons.Y,
        PadId.Tom2 or PadId.Ride => PadButtons.X,
        PadId.FloorTom or PadId.Crash => PadButtons.A,
        _ => PadButtons.None,
    };

    public static string ButtonName(PadButtons b) => b switch
    {
        PadButtons.LeftShoulder => "LB",
        PadButtons.RightShoulder => "RB",
        _ => b.ToString(),
    };

    // Virtual-key codes of the keyboard buttons.
    public const int VkBack = 0x08, VkReturn = 0x0D, VkEscape = 0x1B,
        VkLeft = 0x25, VkUp = 0x26, VkRight = 0x27, VkDown = 0x28;

    /// <summary>
    /// The keyboard buttons: Enter Start, A S D F G the five frets (green red yellow blue orange),
    /// Backspace or Esc Select (Back), the arrow keys the D-pad.
    /// </summary>
    public static PadButtons ButtonForKey(int vk) => vk switch
    {
        VkReturn => PadButtons.Start,
        'A' => PadButtons.A,
        'S' => PadButtons.B,
        'D' => PadButtons.Y,
        'F' => PadButtons.X,
        'G' => PadButtons.LeftShoulder,
        VkBack or VkEscape => PadButtons.Back,
        VkUp => PadButtons.Up,
        VkDown => PadButtons.Down,
        VkLeft => PadButtons.Left,
        VkRight => PadButtons.Right,
        _ => PadButtons.None,
    };
}

/// <summary>
/// Turns drum hits into button presses a game polling once a frame can see: each hit holds its button
/// for <see cref="PressMs"/>, then the button stays up at least <see cref="GapMs"/> before the next press.
/// Hits that arrive sooner wait their turn (up to <see cref="MaxQueued"/> per button). Not thread-safe.
/// </summary>
public sealed class ButtonPulser
{
    public const int PressMs = 30;
    public const int GapMs = 20;
    public const int MaxQueued = 4;
    const int Bits = 16;

    readonly long[] _releaseAt = new long[Bits];
    readonly long[] _readyAt = new long[Bits];
    readonly int[] _queued = new int[Bits];

    /// <summary>The buttons currently held down by hits.</summary>
    public PadButtons Held { get; private set; }

    public void Hit(PadButtons buttons, long now)
    {
        for (int i = 0; i < Bits; i++)
        {
            var bit = (PadButtons)(1 << i);
            if ((buttons & bit) == 0) continue;
            if ((Held & bit) == 0 && now >= _readyAt[i]) Press(i, now);
            else _queued[i] = Math.Min(_queued[i] + 1, MaxQueued);
        }
    }

    /// <summary>Releases and re-presses buttons that are due. Returns when it next needs a call, or long.MaxValue.</summary>
    public long Tick(long now)
    {
        long next = long.MaxValue;
        for (int i = 0; i < Bits; i++)
        {
            var bit = (PadButtons)(1 << i);
            if ((Held & bit) != 0 && now >= _releaseAt[i])
            {
                Held &= ~bit;
                _readyAt[i] = now + GapMs;
            }
            if ((Held & bit) == 0 && _queued[i] > 0 && now >= _readyAt[i])
            {
                _queued[i]--;
                Press(i, now);
            }
            if ((Held & bit) != 0) next = Math.Min(next, _releaseAt[i]);
            else if (_queued[i] > 0) next = Math.Min(next, _readyAt[i]);
        }
        return next;
    }

    public void Clear()
    {
        Held = PadButtons.None;
        Array.Clear(_releaseAt);
        Array.Clear(_readyAt);
        Array.Clear(_queued);
    }

    void Press(int i, long now)
    {
        Held |= (PadButtons)(1 << i);
        _releaseAt[i] = now + PressMs;
    }
}
