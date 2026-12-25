using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The job pick page (uicharactercreateselectdialog) run by its own ActionScript with UICharacterCreateSelectDialog's
/// C++ side (needs MS2_DATA).</summary>
[DataFixture]
public class CharacterCreateSelectTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static PackSet Packs()
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
            tables = GameTables.Shared(packs, "en");
        }
        return packs;
    }

    static (UiHost, CharacterCreateSelectController) Load(int keepJob)
    {
        var c = new CharacterCreateSelectController { KeepJob = keepJob };
        c.Load(Packs(), "en");
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, c, new UiModel(tables));
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        Tick(h, 60);
        foreach (var e in rt.Errors) TestContext.WriteLine("  error: " + e);
        return (h, c);
    }

    static void Tick(UiHost h, int n) { for (int i = 0; i < n; i++) h.Player.Tick(); }

    [Test]
    [GameData]
    public void TheDisplayRowIsTheHighestEnabledFeature()
    {
        var c = new CharacterCreateSelectController();
        c.Load(Packs(), "en");
        if (LobbyFeatures.LocaleOf(Packs()) != "NA")
        {
            // the restored client's job page: twelve tabs, only the beginner tab
            // disabled, a random start among six jobs
            Assert.That(c.Jobs.Select(j => j.JobCode), Is.EqualTo(DataSets.Name == "cms2"
                ? new[] { 10, 20, 30, 40, 50, 60, 70, 80, 90, 110, 100, 1 } : new[] { 10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110, 1 }));
            Assert.That(c.Jobs.Where(j => !j.Enabled).Select(j => j.JobCode), Is.EqualTo(new[] { 1 }));
            Assert.That(c.RandomJobs, Is.EqualTo(new[] { 10, 20, 30, 40, 50, 80 }));
            Assert.That(c.SelectJob, Is.EqualTo(10));
        }
        else
        {
            // GMS2 (NA): the locale="NA" group wins over the one without a locale, and its Striker row is the highest: eleven
            // tabs, none disabled, the striker selected; its random list is spelt "frandomselectJobCode", so there is none
            Assert.That(LobbyFeatures.LocaleOf(Packs()), Is.EqualTo("NA"));
            Assert.That(c.Jobs.Select(j => j.JobCode), Is.EqualTo(new[] { 10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110 }));
            Assert.That(c.Jobs.Where(j => !j.Enabled), Is.Empty);
            Assert.That(c.RandomJobs, Is.Empty);
            Assert.That(c.SelectJob, Is.EqualTo(100));
        }
        Assert.That(c.Jobs.All(j => j.Movie.EndsWith(".usm") && j.Name.Length > 0 && j.Desc.Length > 0), Is.True);
    }

    [Test]
    [GameData]
    public void EveryJobTabHasItsNameAndDescription()
    {
        var c = new CharacterCreateSelectController();
        c.Load(Packs(), "en");
        Assert.That(c.Jobs, Is.Not.Empty);
        Assert.That(c.Jobs.Where(j => j.Name.Length == 0).Select(j => j.JobCode), Is.Empty, "tabs without a job name");
    }

    [Test]
    [GameData]
    public void TabChangeThenCreateSelectsTheJobAfterThePopdown()
    {
        var (h, c) = Load(30);
        Assert.That(c.ShownJob, Is.EqualTo(30));
        var content = h.Get(h.Entity, "m_content");
        Assert.That(Rt.ToString(h.Get(h.Get(h.Get(content, "m_jobInfo"), "m_name"), "text")), Is.EqualTo(c.Jobs[2].Name));
        // the knight tab: arrTab index 0, the first renderer of m_tab (more than six tabs: even indices on the top bar)
        var b = ((AsDisplayObject)h.Invoke(h.Get(content, "m_tab"), "getButtonAt", 0)).GetBounds(null);
        h.Player.Click(b.X + b.W / 2, b.Y + b.H / 2);
        Tick(h, 5);
        Assert.That(c.ShownJob, Is.EqualTo(10));
        int picked = 0;
        c.SelectCreateJob += j => picked = j;
        h.Invoke(content, "onClickCreate", (object)null);
        Tick(h, 120);
        Assert.That(picked, Is.EqualTo(10), "calls: " + string.Join(", ", h.Calls));
    }

    [Test]
    [GameData]
    public void PrevClosesWithoutAJob()
    {
        var (h, c) = Load(30);
        bool closed = false; int picked = 0;
        c.Closed += () => closed = true;
        c.SelectCreateJob += j => picked = j;
        h.Invoke(h.Entity, "onClickPrev", (object)null);
        Tick(h, 120);
        Assert.That(closed, Is.True);
        Assert.That(picked, Is.EqualTo(0));
    }

    static readonly Dictionary<int, int> JobCues = new()
    {
        [10] = 152, [20] = 156, [30] = 150, [40] = 153, [50] = 154, [60] = 151, [70] = 155, [80] = 149, [90] = 96, [100] = 122, [110] = 127,
    };

    /// <summary>JobData::Load reads characterBGM and characterVoice in either layout. Every job but the beginner has its music, and a
    /// cue of the bank; the KMS table has a line for each of them, the GMS2 one for the Soul Binder only.</summary>
    [Test]
    [GameData]
    public void EveryJobHasItsMusicAndTheLineOfItsTable()
    {
        var c = new CharacterCreateSelectController();
        c.Load(Packs(), "en");
        Assert.That(c.Jobs.Where(j => j.JobCode != 1).ToDictionary(j => j.JobCode, j => j.Bgm), Is.EqualTo(JobCues));
        bool kr = LobbyFeatures.LocaleOf(Packs()) != "NA";
        Assert.That(c.Jobs.Where(j => j.Voice.Length > 0).Select(j => j.JobCode), Is.EquivalentTo(kr ? JobCues.Keys.ToArray() : new[] { 110 }));
        var soundDir = Path.Combine(DataSets.Dir(), "Sound");
        if (!File.Exists(Path.Combine(soundDir, "MS2Sound.fev"))) Assert.Ignore("no sound bank");
        var lib = new Ms2.Audio.SoundLibrary(soundDir, DataSets.VoiceLanguage(soundDir));
        foreach (var j in c.Jobs)
        {
            if (j.Bgm != 0) Assert.That(lib.Fev.GetMusicCue(j.Bgm), Is.Not.Null, $"job {j.JobCode} cue {j.Bgm}");
            if (j.Voice.Length > 0) Assert.That(lib.ResolveEventClips(j.Voice)?.All(w => w != null), Is.True, $"job {j.JobCode} line {j.Voice}");
        }
    }

    /// <summary>FUN_140f2ffb0 on the load and on each tab, FUN_140f30110 on the back button and on Esc, once, and only after a music.</summary>
    [Test]
    [GameData]
    public void TheJobsSoundsAndTheMusicBack([Values] bool escape, [Values] bool music)
    {
        var heard = new List<string>();
        var c = new CharacterCreateSelectController { KeepJob = 30 };
        c.Load(Packs(), "en");
        for (int i = 0; i < c.Jobs.Count; i++) c.Jobs[i] = c.Jobs[i] with { Bgm = music ? c.Jobs[i].JobCode + 1000 : 0, Voice = c.Jobs[i].JobCode == 30 ? "" : "line" + c.Jobs[i].JobCode };
        c.PlayMusic += cue => heard.Add("music " + cue);
        c.PlayVoice += v => heard.Add("voice " + v);
        c.StopMusic += () => heard.Add("back");
        c.Closed += () => heard.Add("closed");
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, c, new UiModel(tables));
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        Tick(h, 60);
        c.OnCallback("onChangeTab", new object[] { 0, 10 });
        c.OnCallback("onChangeTab", new object[] { 1, 10 });     // the index's job is another one: nothing
        c.OnCallback("onChangeTab", new object[] { 1, 20 });
        if (escape) { Assert.That(c.EscapeKey(), Is.True); c.EscapeKey(); }
        else h.Invoke(h.Entity, "onClickPrev", (object)null);
        Tick(h, 120);
        var want = music
            ? new[] { "music 1030", "music 1010", "voice line10", "music 1020", "voice line20", "back", "closed" }
            : new[] { "voice line10", "voice line20", "closed" };
        Assert.That(heard, Is.EqualTo(want));
    }
}
