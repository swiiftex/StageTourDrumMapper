using StageTourDrumMapper.Core;

namespace StageTourDrumMapper.Tests;

public sealed class ProfileStoreTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "stdm-tests-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void SaveThenLoad_RoundTrips()
    {
        var s = new ProfileStore(_dir);
        var p = Profile.CreateDefault("My Kit");
        p.InputDeviceName = "TD-17";
        p.PassThroughUnmapped = true;
        p.Pad(PadId.Snare).Mappings.Add(new Mapping { InputNote = 40, InputChannel = 3, Threshold = 25 });
        p.Pad(PadId.Snare).MergeWindowMs = 35;
        s.Save(p);

        var l = s.Load("My Kit");
        Assert.NotNull(l);
        Assert.Equal("My Kit", l!.Name);
        Assert.Equal("TD-17", l.InputDeviceName);
        Assert.True(l.PassThroughUnmapped);
        Assert.Equal(35, l.Pad(PadId.Snare).MergeWindowMs);
        var m = Assert.Single(l.Pad(PadId.Snare).Mappings);
        Assert.Equal((40, 3, 25), (m.InputNote, m.InputChannel, m.Threshold));
    }

    [Fact]
    public void ListNames_ReturnsSaved()
    {
        var s = new ProfileStore(_dir);
        s.Save(Profile.CreateDefault("B"));
        s.Save(Profile.CreateDefault("A"));
        Assert.Equal(new[] { "A", "B" }, s.ListNames());
    }

    [Fact]
    public void Load_CorruptFile_ReturnsNull()
    {
        var s = new ProfileStore(_dir);
        s.Save(Profile.CreateDefault("Bad"));
        var path = Directory.GetFiles(Path.Combine(_dir, "profiles"), "*.json").Single();
        File.WriteAllText(path, "{ not json");
        Assert.Null(s.Load("Bad"));
        Assert.DoesNotContain("Bad", s.ListNames());
        Assert.Single(Directory.GetFiles(Path.Combine(_dir, "profiles"), "*.bad"));
    }

    [Fact]
    public void Load_MissingPads_AreFilledWithDefaults()
    {
        var s = new ProfileStore(_dir);
        Directory.CreateDirectory(Path.Combine(_dir, "profiles"));
        File.WriteAllText(Path.Combine(_dir, "profiles", "Partial.json"),
            """{ "Name": "Partial", "Pads": [ { "Id": "Snare", "OutputNote": 99, "OutputChannel": 10, "MergeWindowMs": 20, "Mappings": [] } ] }""");
        var p = s.Load("Partial")!;
        Assert.Equal(8, p.Pads.Count);
        Assert.Equal(99, p.Pad(PadId.Snare).OutputNote);
        Assert.Equal(36, p.Pad(PadId.Kick).OutputNote);
    }

    [Fact]
    public void Load_OutOfRangeValues_AreClamped()
    {
        var s = new ProfileStore(_dir);
        Directory.CreateDirectory(Path.Combine(_dir, "profiles"));
        File.WriteAllText(Path.Combine(_dir, "profiles", "Wild.json"),
            """{ "Name": "Wild", "Pads": [ { "Id": "Snare", "OutputNote": 300, "OutputChannel": 0, "MergeWindowMs": -5, "Mappings": [ { "InputNote": -1, "InputChannel": 40, "Threshold": 0 } ] } ] }""");
        var p = s.Load("Wild")!;
        var pad = p.Pad(PadId.Snare);
        Assert.Equal((127, 1, 0), (pad.OutputNote, pad.OutputChannel, pad.MergeWindowMs));
        var m = pad.Mappings.Single();
        Assert.Equal((0, 0, 1), (m.InputNote, m.InputChannel, m.Threshold));
    }

    [Fact]
    public void Save_SanitizesFileName()
    {
        var s = new ProfileStore(_dir);
        s.Save(Profile.CreateDefault("Kit: A/B?"));
        Assert.Contains("Kit: A/B?", s.ListNames());
        Assert.NotNull(s.Load("Kit: A/B?"));
    }

    [Fact]
    public void Save_NamesThatShareAFileName_DoNotOverwriteEachOther()
    {
        var s = new ProfileStore(_dir);
        s.Save(Profile.CreateDefault("A/B"));
        var other = Profile.CreateDefault("A_B");
        other.Pad(PadId.Kick).OutputNote = 99;
        s.Save(other);
        Assert.Equal(new[] { "A/B", "A_B" }, s.ListNames());
        Assert.Equal(36, s.Load("A/B")!.Pad(PadId.Kick).OutputNote);
        Assert.Equal(99, s.Load("A_B")!.Pad(PadId.Kick).OutputNote);
    }

    [Fact]
    public void Load_NullEntries_AreDropped()
    {
        var s = new ProfileStore(_dir);
        Directory.CreateDirectory(Path.Combine(_dir, "profiles"));
        File.WriteAllText(Path.Combine(_dir, "profiles", "Nulls.json"),
            """{ "Name": "Nulls", "Pads": [ null, { "Id": "Snare", "OutputNote": 38, "OutputChannel": 10, "MergeWindowMs": 20, "Mappings": [ null, { "InputNote": 40, "InputChannel": 0, "Threshold": 5 } ] } ] }""");
        var p = s.Load("Nulls")!;
        Assert.Equal(8, p.Pads.Count);
        Assert.Equal(40, Assert.Single(p.Pad(PadId.Snare).Mappings).InputNote);
    }

    [Fact]
    public void Rename_MovesFile()
    {
        var s = new ProfileStore(_dir);
        s.Save(Profile.CreateDefault("Old"));
        s.Rename("Old", "New");
        Assert.Equal(new[] { "New" }, s.ListNames());
        Assert.Equal("New", s.Load("New")!.Name);
    }

    [Fact]
    public void Delete_RemovesProfile()
    {
        var s = new ProfileStore(_dir);
        s.Save(Profile.CreateDefault("Gone"));
        s.Delete("Gone");
        Assert.Empty(s.ListNames());
    }

    [Fact]
    public void LastProfile_Persists()
    {
        new ProfileStore(_dir) { LastProfile = "Kit 2" }.ToString();
        Assert.Equal("Kit 2", new ProfileStore(_dir).LastProfile);
    }

    [Fact]
    public void Import_AssignsUniqueName()
    {
        var s = new ProfileStore(_dir);
        s.Save(Profile.CreateDefault("Kit"));
        var export = Path.Combine(_dir, "export.json");
        s.Export(s.Load("Kit")!, export);
        var imported = s.Import(export);
        Assert.Equal("Kit (2)", imported.Name);
        Assert.Equal(new[] { "Kit", "Kit (2)" }, s.ListNames());
    }

    [Fact]
    public void UniqueName_SkipsTakenNames()
    {
        var s = new ProfileStore(_dir);
        s.Save(Profile.CreateDefault("Kit"));
        s.Save(Profile.CreateDefault("Kit (2)"));
        Assert.Equal("Kit (3)", s.UniqueName("Kit"));
        Assert.Equal("Fresh", s.UniqueName("Fresh"));
    }
}
