using StageTourDrumMapper.Core;
using Xunit;

namespace StageTourDrumMapper.Tests;

public class ControllerTests
{
    [Theory]
    [InlineData(PadId.Kick, PadButtons.LeftShoulder)]
    [InlineData(PadId.Snare, PadButtons.B)]
    [InlineData(PadId.HiHat, PadButtons.Y)]
    [InlineData(PadId.Tom1, PadButtons.Y)]
    [InlineData(PadId.Tom2, PadButtons.X)]
    [InlineData(PadId.Ride, PadButtons.X)]
    [InlineData(PadId.FloorTom, PadButtons.A)]
    [InlineData(PadId.Crash, PadButtons.A)]
    public void Pads_UseRockBandKitButtons(PadId pad, PadButtons expected) =>
        Assert.Equal(expected, ControllerLayout.ButtonFor(pad));

    [Theory]
    [InlineData(0x0D, PadButtons.Start)]
    [InlineData('A', PadButtons.A)]
    [InlineData('S', PadButtons.B)]
    [InlineData('D', PadButtons.Y)]
    [InlineData('F', PadButtons.X)]
    [InlineData('G', PadButtons.LeftShoulder)]
    [InlineData(0x08, PadButtons.Back)]
    [InlineData(0x1B, PadButtons.Back)]
    [InlineData(0x26, PadButtons.Up)]
    [InlineData(0x28, PadButtons.Down)]
    [InlineData(0x25, PadButtons.Left)]
    [InlineData(0x27, PadButtons.Right)]
    [InlineData('H', PadButtons.None)]
    public void Keys_MapToButtons(int vk, PadButtons expected) =>
        Assert.Equal(expected, ControllerLayout.ButtonForKey(vk));

    [Fact]
    public void Hit_HoldsButtonThenReleases()
    {
        var p = new ButtonPulser();
        p.Hit(PadButtons.B, 1000);
        Assert.Equal(PadButtons.B, p.Held);
        Assert.Equal(1000 + ButtonPulser.PressMs, p.Tick(1010));
        Assert.Equal(PadButtons.B, p.Held);
        Assert.Equal(long.MaxValue, p.Tick(1000 + ButtonPulser.PressMs));
        Assert.Equal(PadButtons.None, p.Held);
    }

    [Fact]
    public void FastRepeat_IsQueuedWithAGap()
    {
        var p = new ButtonPulser();
        p.Hit(PadButtons.B, 0);
        p.Hit(PadButtons.B, 10); // while still held
        long next = p.Tick(ButtonPulser.PressMs);
        Assert.Equal(PadButtons.None, p.Held); // released
        Assert.Equal(ButtonPulser.PressMs + ButtonPulser.GapMs, next);
        p.Tick(next - 1);
        Assert.Equal(PadButtons.None, p.Held); // still in the gap
        p.Tick(next);
        Assert.Equal(PadButtons.B, p.Held); // second hit pressed
    }

    [Fact]
    public void HitDuringGap_WaitsForGap()
    {
        var p = new ButtonPulser();
        p.Hit(PadButtons.A, 0);
        p.Tick(ButtonPulser.PressMs);
        p.Hit(PadButtons.A, ButtonPulser.PressMs + 5);
        Assert.Equal(PadButtons.None, p.Held);
        p.Tick(ButtonPulser.PressMs + ButtonPulser.GapMs);
        Assert.Equal(PadButtons.A, p.Held);
    }

    [Fact]
    public void DifferentButtons_AreIndependent()
    {
        var p = new ButtonPulser();
        p.Hit(PadButtons.A, 0);
        p.Hit(PadButtons.LeftShoulder, 5);
        Assert.Equal(PadButtons.A | PadButtons.LeftShoulder, p.Held);
        p.Tick(ButtonPulser.PressMs);
        Assert.Equal(PadButtons.LeftShoulder, p.Held);
    }

    [Fact]
    public void Queue_IsCapped()
    {
        var p = new ButtonPulser();
        for (int i = 0; i < 20; i++) p.Hit(PadButtons.X, i);
        int presses = 0;
        bool wasHeld = true;
        for (long t = 0; t < 2000; t++)
        {
            p.Tick(t);
            bool held = (p.Held & PadButtons.X) != 0;
            if (held && !wasHeld) presses++;
            wasHeld = held;
        }
        Assert.Equal(ButtonPulser.MaxQueued, presses);
    }

    [Fact]
    public void Profile_ControllerSettings_SurviveClone()
    {
        var p = Profile.CreateDefault("x");
        p.ControllerOutput = true;
        p.KeyboardButtons = true;
        var c = p.Clone();
        Assert.True(c.ControllerOutput);
        Assert.True(c.KeyboardButtons);
    }
}
