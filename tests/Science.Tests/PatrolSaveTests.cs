using System;
using System.IO;
using StbcRevival.Science;
using Xunit;

public class PatrolSaveTests
{
    private static PatrolSaveData Sample() => new PatrolSaveData
    {
        Format = PatrolSaveData.CurrentFormat,
        ModVersion = "0.8.4",
        SavedUtc = "2026-11-27T20:00:00Z",
        ShipClass = "Defiant",
        Completed = 12,
        Failed = 3,
        Ledger = new Ledger { On = true }.ToWire(),
        Map = "Sector/Trench",
        System = "Venov",
        Station = "Starbase 47",
    };

    [Fact]
    public void RoundTrips()
    {
        var a = Sample();
        var b = PatrolSaveData.FromJson(a.ToJson());
        Assert.NotNull(b);
        Assert.Equal(a.Format, b.Format);
        Assert.Equal(a.ModVersion, b.ModVersion);
        Assert.Equal(a.SavedUtc, b.SavedUtc);
        Assert.Equal(a.ShipClass, b.ShipClass);
        Assert.Equal(a.Completed, b.Completed);
        Assert.Equal(a.Failed, b.Failed);
        Assert.Equal(a.Ledger, b.Ledger);
        Assert.Equal(a.Map, b.Map);
        Assert.Equal(a.System, b.System);
        Assert.Equal(a.Station, b.Station);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("{\"Format\":2,\"ShipClass\":\"Aegis\",\"Completed\":1,\"Failed\":0}")]
    [InlineData("{\"Format\":1,\"Completed\":1,\"Failed\":0}")]
    [InlineData("{\"Format\":1,\"ShipClass\":\"Aegis\",\"Completed\":-1,\"Failed\":0}")]
    public void FromJson_RejectsGarbage(string text)
    {
        Assert.Null(PatrolSaveData.FromJson(text));
    }

    [Theory]
    [InlineData(true, true, false, LeaveAsk.AskSave)]
    [InlineData(true, true, true, LeaveAsk.AskSave)]
    [InlineData(false, true, true, LeaveAsk.WarnEnds)]
    [InlineData(false, false, true, LeaveAsk.WarnEnds)]
    [InlineData(true, false, true, LeaveAsk.WarnEnds)]
    [InlineData(false, true, false, LeaveAsk.Normal)]
    [InlineData(false, false, false, LeaveAsk.Normal)]
    [InlineData(true, false, false, LeaveAsk.Normal)]
    public void Leave_Table(bool atStation, bool between, bool savedRun, LeaveAsk expected)
    {
        Assert.Equal(expected, PatrolSaveRules.Leave(atStation, between, savedRun));
    }

    [Fact]
    public void Launch_Table()
    {
        Assert.Equal(LaunchAsk.None, PatrolSaveRules.Launch(null, "Aegis"));
        Assert.Equal(LaunchAsk.Continue, PatrolSaveRules.Launch(Sample(), "Defiant"));
        Assert.Equal(LaunchAsk.ClassChanged, PatrolSaveRules.Launch(Sample(), "defiant"));
        Assert.Equal(LaunchAsk.ClassChanged, PatrolSaveRules.Launch(Sample(), "Aegis"));
    }

    private static string TempPath()
    {
        string dir = Path.Combine(Path.GetTempPath(), "patrolsave-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "stbc.revival.patrol.json");
    }

    [Fact]
    public void Store_WriteLoadDelete()
    {
        var store = new PatrolSaveStore(TempPath());
        store.Write(Sample());
        Assert.True(store.Exists);
        var back = store.Load(out string problem);
        Assert.Null(problem);
        Assert.NotNull(back);
        Assert.Equal(12, back.Completed);
        store.Delete();
        Assert.False(store.Exists);
        Assert.Null(store.Load(out problem));
        Assert.Null(problem);
    }

    [Fact]
    public void Store_BrokenFileSetAside()
    {
        string path = TempPath();
        File.WriteAllText(path + ".broken", "older");
        File.WriteAllText(path, "not json");
        var store = new PatrolSaveStore(path);
        Assert.Null(store.Load(out string problem));
        Assert.NotNull(problem);
        Assert.False(File.Exists(path));
        Assert.Equal("not json", File.ReadAllText(path + ".broken"));
    }

    [Fact]
    public void Store_WriteLeavesNoTemp()
    {
        string path = TempPath();
        var store = new PatrolSaveStore(path);
        store.Write(Sample());
        store.Write(Sample());
        Assert.False(File.Exists(path + ".tmp"));
        Assert.True(File.Exists(path));
    }
}
