using StageTourDrumMapper.Core;

namespace StageTourDrumMapper.Tests;

public class MappingEngineTests
{
    // Short MIDI message packing: status | data1 << 8 | data2 << 16
    static uint NoteOn(int note, int vel, int channel = 10) => (uint)((0x90 | (channel - 1)) | (note << 8) | (vel << 16));
    static uint NoteOff(int note, int channel = 10) => (uint)((0x80 | (channel - 1)) | (note << 8));
    static uint Cc(int cc, int val, int channel = 10) => (uint)((0xB0 | (channel - 1)) | (cc << 8) | (val << 16));

    static Profile ProfileWith(params (PadId pad, int note, int threshold)[] maps)
    {
        var p = Profile.CreateDefault("test");
        foreach (var (pad, note, threshold) in maps)
            p.Pad(pad).Mappings.Add(new Mapping { InputNote = note, Threshold = threshold });
        return p;
    }

    [Fact]
    public void DefaultProfile_HasEightPadsWithGmNotes()
    {
        var p = Profile.CreateDefault("x");
        Assert.Equal(8, p.Pads.Count);
        var expected = new Dictionary<PadId, int>
        {
            [PadId.Kick] = 36, [PadId.Snare] = 38, [PadId.HiHat] = 42, [PadId.Tom1] = 48,
            [PadId.Tom2] = 45, [PadId.FloorTom] = 41, [PadId.Ride] = 51, [PadId.Crash] = 49,
        };
        foreach (var (id, note) in expected)
        {
            Assert.Equal(note, p.Pad(id).OutputNote);
            Assert.Equal(10, p.Pad(id).OutputChannel);
            Assert.Equal(20, p.Pad(id).MergeWindowMs);
            Assert.Empty(p.Pad(id).Mappings);
        }
    }

    [Fact]
    public void MappedNote_AboveThreshold_SendsPadNoteWithInputVelocity()
    {
        var p = ProfileWith((PadId.Snare, 40, 10));
        p.Pad(PadId.Snare).OutputNote = 70;
        p.Pad(PadId.Snare).OutputChannel = 2;
        var r = new MappingEngine(p).Process(NoteOn(40, 87, channel: 5), 1000);
        Assert.True(r.IsHit);
        var o = Assert.Single(r.Outputs);
        Assert.Equal(new OutputHit(PadId.Snare, 70, 1, 87), o);
        Assert.Equal(MappingOutcome.Sent, Assert.Single(r.Results).Outcome);
    }

    [Fact]
    public void BelowThreshold_NotSent()
    {
        var r = new MappingEngine(ProfileWith((PadId.Snare, 38, 30))).Process(NoteOn(38, 29), 0);
        Assert.Empty(r.Outputs);
        Assert.Equal(MappingOutcome.BelowThreshold, Assert.Single(r.Results).Outcome);
    }

    [Fact]
    public void VelocityEqualToThreshold_Sent()
    {
        var r = new MappingEngine(ProfileWith((PadId.Snare, 38, 30))).Process(NoteOn(38, 30), 0);
        Assert.Single(r.Outputs);
    }

    [Fact]
    public void TwoNotesOnePad_WithinMergeWindow_SendsOnce()
    {
        var e = new MappingEngine(ProfileWith((PadId.Snare, 38, 1), (PadId.Snare, 40, 1)));
        Assert.Single(e.Process(NoteOn(38, 100), 1000).Outputs);
        var second = e.Process(NoteOn(40, 90), 1019);
        Assert.Empty(second.Outputs);
        Assert.Equal(MappingOutcome.Merged, Assert.Single(second.Results).Outcome);
    }

    [Fact]
    public void MergeWindowZero_SendsBoth()
    {
        var p = ProfileWith((PadId.Snare, 38, 1), (PadId.Snare, 40, 1));
        p.Pad(PadId.Snare).MergeWindowMs = 0;
        var e = new MappingEngine(p);
        Assert.Single(e.Process(NoteOn(38, 100), 1000).Outputs);
        Assert.Single(e.Process(NoteOn(40, 90), 1000).Outputs);
    }

    [Fact]
    public void AfterMergeWindow_SendsAgain()
    {
        var e = new MappingEngine(ProfileWith((PadId.Snare, 38, 1)));
        Assert.Single(e.Process(NoteOn(38, 100), 1000).Outputs);
        Assert.Single(e.Process(NoteOn(38, 100), 1020).Outputs);
    }

    [Fact]
    public void MergeWindow_IsPerPad()
    {
        var e = new MappingEngine(ProfileWith((PadId.Snare, 38, 1), (PadId.Kick, 36, 1)));
        Assert.Single(e.Process(NoteOn(38, 100), 1000).Outputs);
        Assert.Single(e.Process(NoteOn(36, 100), 1001).Outputs);
    }

    [Fact]
    public void SameNoteOnTwoPads_FiresBoth()
    {
        var r = new MappingEngine(ProfileWith((PadId.Snare, 38, 1), (PadId.Tom1, 38, 1))).Process(NoteOn(38, 64), 0);
        Assert.Equal(2, r.Outputs.Count);
        Assert.Contains(r.Outputs, o => o.Pad == PadId.Snare);
        Assert.Contains(r.Outputs, o => o.Pad == PadId.Tom1);
    }

    [Fact]
    public void ChannelPinnedMapping_IgnoresOtherChannels()
    {
        var p = Profile.CreateDefault("t");
        p.Pad(PadId.Kick).Mappings.Add(new Mapping { InputNote = 36, InputChannel = 3, Threshold = 1 });
        var e = new MappingEngine(p);
        Assert.Empty(e.Process(NoteOn(36, 100, channel: 4), 0).Outputs);
        Assert.Single(e.Process(NoteOn(36, 100, channel: 3), 100).Outputs);
    }

    [Fact]
    public void NoteOnVelocityZero_IsIgnored()
    {
        var r = new MappingEngine(ProfileWith((PadId.Snare, 38, 1))).Process(NoteOn(38, 0), 0);
        Assert.False(r.IsHit);
        Assert.Empty(r.Outputs);
        Assert.False(r.PassThrough);
    }

    [Fact]
    public void NoteOff_IsIgnored()
    {
        var p = ProfileWith((PadId.Snare, 38, 1));
        p.PassThroughUnmapped = true;
        var r = new MappingEngine(p).Process(NoteOff(38), 0);
        Assert.False(r.IsHit);
        Assert.Empty(r.Outputs);
        Assert.False(r.PassThrough);
    }

    [Fact]
    public void Unmapped_PassThroughOff_Dropped()
    {
        var r = new MappingEngine(ProfileWith((PadId.Snare, 38, 1))).Process(NoteOn(50, 100), 0);
        Assert.True(r.IsHit);
        Assert.Empty(r.Outputs);
        Assert.Empty(r.Results);
        Assert.False(r.PassThrough);
    }

    [Fact]
    public void Unmapped_PassThroughOn_PassesThrough()
    {
        var p = ProfileWith((PadId.Snare, 38, 1));
        p.PassThroughUnmapped = true;
        var r = new MappingEngine(p).Process(NoteOn(50, 100), 0);
        Assert.True(r.PassThrough);
        Assert.Empty(r.Outputs);
    }

    [Fact]
    public void UnmappedNoteOff_PassThroughOn_PassesThrough()
    {
        var p = ProfileWith((PadId.Snare, 38, 1));
        p.PassThroughUnmapped = true;
        Assert.True(new MappingEngine(p).Process(NoteOff(50), 0).PassThrough);
    }

    [Fact]
    public void NoteOffOnUnmappedChannel_PassThroughOn_PassesThrough()
    {
        // Note 36 is only mapped on channel 3; on channel 4 its note-on passes through, so its note-off must too.
        var p = Profile.CreateDefault("t");
        p.PassThroughUnmapped = true;
        p.Pad(PadId.Kick).Mappings.Add(new Mapping { InputNote = 36, InputChannel = 3, Threshold = 1 });
        var e = new MappingEngine(p);
        Assert.True(e.Process(NoteOn(36, 100, channel: 4), 0).PassThrough);
        Assert.True(e.Process(NoteOff(36, channel: 4), 10).PassThrough);
        Assert.False(e.Process(NoteOff(36, channel: 3), 20).PassThrough);
    }

    [Fact]
    public void ControlChange_PassThroughOn_PassesThrough()
    {
        var p = Profile.CreateDefault("t");
        p.PassThroughUnmapped = true;
        Assert.True(new MappingEngine(p).Process(Cc(4, 90), 0).PassThrough);
        p.PassThroughUnmapped = false;
        Assert.False(new MappingEngine(p).Process(Cc(4, 90), 0).PassThrough);
    }

    [Fact]
    public void Update_TakesEffect()
    {
        var e = new MappingEngine(Profile.CreateDefault("t"));
        Assert.Empty(e.Process(NoteOn(38, 100), 0).Outputs);
        e.Update(ProfileWith((PadId.Snare, 38, 1)));
        Assert.Single(e.Process(NoteOn(38, 100), 100).Outputs);
    }

    [Fact]
    public void Update_DoesNotShareStateWithCallerProfile()
    {
        var p = ProfileWith((PadId.Snare, 38, 1));
        var e = new MappingEngine(p);
        p.Pad(PadId.Snare).Mappings.Clear();
        Assert.Single(e.Process(NoteOn(38, 100), 0).Outputs);
    }

    [Fact]
    public void Clone_IsDeep()
    {
        var p = ProfileWith((PadId.Snare, 38, 5));
        var c = p.Clone();
        c.Pad(PadId.Snare).Mappings[0].Threshold = 99;
        Assert.Equal(5, p.Pad(PadId.Snare).Mappings[0].Threshold);
    }
}
