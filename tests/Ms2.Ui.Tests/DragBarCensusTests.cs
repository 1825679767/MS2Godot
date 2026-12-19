using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Swf;
using Ms2.Swf.Abc;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Whole list of the dialogs whose client OnLoadComplete runs BindDragBar (UIDialog::BindDragBar @0x141925fa0): each movie is opened
/// on a bare controller, the bar is dragged and the window must follow it. A second test derives from the data the movies that have a
/// drag bar and do not bind it themselves (no AS3 setupDragBar) and fails for any that is neither tested here nor named in
/// <see cref="NotBound"/> with the reason. Needs MS2_DATA.
/// </summary>
[DataFixture]
public class DragBarCensusTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    // (drag bar child, name, controller): the bar is m_dragBar except where the client binds another (uiinvitementoringdialog.cpp:137/149)
    static readonly (string Bar, string Name, Func<UiController> Make)[] Dialogs =
    {
        ("m_dragBar", "AttendGift", () => new AttendGiftDialogController(Gift())),
        ("m_dragBar", "CashAttend", () => new CashAttendDialogController(new CashAttendState(new HeldEventContexts<CashAttendEvent>(e => 0), new AttendEvents(), new GameEventUserValues(() => 0), () => null, k => ""))),
        ("m_dragBar", "CollectItemGroupEvent", () => new CollectItemGroupEventDialogController(new CollectItemGroupBoard())),
        ("m_dragBar", "DtAttendPopup", () => new DtAttendPopupController(new DtAttendPopupState(new AttendEvents(), Gift(), new GameEventUserValues(() => 0), () => 0))),
        ("m_dragBar", "DungeonPopupReward", () => new DungeonPopupRewardController(new DungeonRewardEnv())),
        ("m_dragBar", "DungeonSearch", () => new DungeonSearchController(new PartyBook(), new DungeonRewardEnv())),
        ("m_dragBar", "DungeonSearchSelect", () => new DungeonSearchSelectController()),
        ("m_dragBar", "DungeonSearchSetting", () => new DungeonSearchSettingController()),
        ("m_dragBar", "ItemBillboard", () => new ItemBillboardDialogController()),
        ("m_dragBar", "TokenPocket", () => new TokenPocketController()),
        ("m_dragBar", "WatchAGame", () => new WatchAGameDialogController()),
        ("m_dragBar", "WorldChampionReward", () => new WorldChampionRewardDialogController()),
        // these two were missed by the first census (the controller never called BindDragBar)
        ("m_dragBar", "UgcPvpControl", () => new UgcPvpControlDialogController { Send = _ => true }),
        ("m_mentorDragBar", "InviteMentoringMentor", () => Mentoring(false)),
        ("m_menteeDragBar", "InviteMentoringMentee", () => Mentoring(true)),
        // already bound before this fix, kept as regression cases
        ("m_dragBar", "UgcPortal", () => new UgcPortalDialogController()),
        ("m_dragBar", "UgcCubeNotice", () => new UgcCubeNoticeDialogController()),
        ("m_dragBar", "MusicConcert", () => new MusicConcertDialogController()),
        // MapleSurvivalBuyBundle binds it too, but closes itself unless a bundle with both prices and an item is running: no bare window to drag
        ("m_dragBar", "MapleSurvivalSkin", () => new MapleSurvivalSkinDialogController(null)),
        ("m_dragBar", "ItemEventOpenBox", () => new ItemEventOpenBoxController()),
    };

    /// <summary>Movies with a drag bar and no AS3 setupDragBar that no client dialog class binds (BindDragBar has no caller for them), so there is nothing to drag.</summary>
    static readonly Dictionary<string, string> NotBound = new()
    {
        ["uicheckoutweb"] = "no client BindDragBar call (web checkout window, no dialog class binds the bar)",
        ["uitencentaas2"] = "no client BindDragBar call (Tencent anti-addiction notice, CN only)",
        ["uitencentcashcharge"] = "no client BindDragBar call (Tencent cash charge, CN only)",
        ["uimaplesurvivalbuybundle"] = "the controller calls setDragBar itself (MapleSurvivalBuyBundleDialogController) but the window closes itself unless a bundle with both prices and an item is running, so there is no bare window to drag",
        ["uisurvey"] = "UISurveyDialog calls BindDragBar but the movie has no m_dragBar child, so BindDragBar returns at once",
    };

    /// <summary>Movies dragged by a test of their own (a full window with its own env), not by the bare-controller cases above.</summary>
    static readonly Dictionary<string, string> TestedElsewhere = new()
    {
        ["uidungeonroom"] = "DungeonRoomDialogTests.TheDragBarMovesTheWindowKeepsItOnScreenAndSavesThePlace",
    };

    static AttendGiftState Gift() => new(new AttendEvents(), new GameEventUserValues(() => 0), () => 0, k => "");

    static InviteMentoringDialogController Mentoring(bool mentee)
    {
        var c = new InviteMentoringDialogController { ChatLine = (_, _) => { }, Send = _ => { }, FeatureEnabled = f => f == 0x3f, Event = new MentoringEventValue() };
        if (mentee) c.ShowMenteePage();
        return c;
    }

    /// <summary>A movie key without the Dialog suffix (uidungeonroomdialog = uidungeonroom).</summary>
    static string Key(string movie) => movie.ToLowerInvariant() is var m && m.EndsWith("dialog") ? m[..^6] : m;

    public static IEnumerable<string> Names => Dialogs.Select(d => d.Name);

    static void Init()
    {
        var d = DataSets.Dir();
        packs ??= new PackSet(d);
        src ??= new MovieSource(k => packs.FindByFileName("Resource/Gfx", k + ".gfx") is { } e ? packs.Read("Resource/Gfx", e) : null);
    }

    [GameData]
    [TestCaseSource(nameof(Names))]
    public void TheDragBarMovesTheWindow(string name)
    {
        Init();
        var t = tables ?? new GameTables(packs, "en");
        var (barName, _, make) = Dialogs.First(x => x.Name == name);
        var c = make();
        string movie = c.Movie;
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        var host = new UiHost(p, c, new UiModel(tables ??= t));
        host.Folder = new Memory();
        host.ClientStageW = 1920; host.ClientStageH = 1080;
        if (!host.Load()) Assert.Fail("movie does not load bare: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 60; i++) p.Tick();
        var bar = host.Child(barName) as AsDisplayObject ?? host.FindNamed(barName, (AsDisplayObject)host.Entity);   // a page clip holds the mentoring bars
        if (bar == null) Assert.Fail("no " + barName);
        double x0 = Rt.ToNumber(host.Get(host.Entity, "x")), y0 = Rt.ToNumber(host.Get(host.Entity, "y"));
        var b = bar.GetBounds(null);
        double sx = b.X + b.W * 0.5, sy = b.Y + b.H * 0.5;
        p.MouseMove(sx, sy); p.MouseButton(true); p.MouseMove(sx + 50, sy + 40); p.Tick(); p.MouseButton(false); p.Tick();
        double x1 = Rt.ToNumber(host.Get(host.Entity, "x")), y1 = Rt.ToNumber(host.Get(host.Entity, "y"));
        Assert.That(x1 - x0, Is.EqualTo(50).Within(1.0), movie + " x");
        Assert.That(y1 - y0, Is.EqualTo(40).Within(1.0), movie + " y");
    }

    /// <summary>Every ui movie that has a drag bar child (m_dragBar, m_mentorDragBar ...) and does not call setupDragBar itself needs the controller's
    /// BindDragBar: it is either dragged above or named in <see cref="NotBound"/>.</summary>
    [Test]
    [GameData]
    public void EveryMovieWithAnUnboundDragBarIsTestedOrNamed()
    {
        Init();
        var tested = Dialogs.Select(d => Key(d.Make().Movie)).ToHashSet();
        var derived = new List<string>();
        int movies = 0, withBar = 0, withSelf = 0;
        var barName = new System.Text.RegularExpressions.Regex("^m_(?!setup)\\w*dragBar$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var cache = new Dictionary<string, SwfMovie>();
        SwfMovie Full(string k)   // an import is a library movie; the layout needs its full parse
        {
            if (cache.TryGetValue(k, out var hit)) return hit;
            SwfMovie lib = null;
            try { if (packs.FindByFileName("Resource/Gfx", k + ".gfx") is { } e) lib = SwfMovie.Parse(packs.Read("Resource/Gfx", e)); }
            catch (FormatException) { }   // a pack-reader limitation
            return cache[k] = lib;
        }
        var placed = new System.Text.RegularExpressions.Regex("\"name\":\\s*\"m_(?!setup)\\w*dragBar\"", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        foreach (var e in packs.List("Resource/Gfx").Where(e => e.EndsWith(".gfx", StringComparison.OrdinalIgnoreCase)))
        {
            var name = Path.GetFileNameWithoutExtension(e);
            if (!name.StartsWith("ui", StringComparison.OrdinalIgnoreCase)) continue;
            SwfMovie m;
            try { m = SwfMovie.Parse(packs.Read("Resource/Gfx", e)); }
            catch (FormatException) { continue; }
            movies++;
            // the bar: the movie's own ABC names an m_*dragBar member, or the laid out movie (imported library symbols included) has a
            // child placed under that name (the dialogs that have no member for it)
            bool bar = placed.IsMatch(LayoutJson.Build(m, name, Full).ToJsonString());
            // self binding: a method calls setupDragBar and names a bar member (the shared Window class has its own call, with m_setupDragBar)
            bool self = false;
            foreach (var (_, raw) in m.AbcBlocks)
            {
                var abc = AbcFile.Parse(raw);
                if (abc.Strings.Any(x => barName.IsMatch(x))) bar = true;
                foreach (var mi in abc.Methods)
                {
                    if (mi.Body == null) continue;
                    bool calls = false, names = false;
                    foreach (var i in Disasm.Decode(mi.Body.Code))
                    {
                        if (CallOps.Contains(i.Op) && abc.Local(i.A) == "setupDragBar") calls = true;
                        else if (MnOps.Contains(i.Op) && barName.IsMatch(abc.Local(i.A))) names = true;
                        else if (i.Op == 0x2C && i.A > 0 && i.A < abc.Strings.Length && barName.IsMatch(abc.Strings[i.A])) names = true;   // m_context["m_dragBar"]
                    }
                    if (calls && names) { self = true; break; }
                }
            }
            if (bar) withBar++;
            if (self) withSelf++;
            if (bar && !self) derived.Add(name.ToLowerInvariant());
        }
        Assert.That(movies, Is.GreaterThan(100), "ui movies read");
        Assert.That(withBar, Is.GreaterThan(100), "movies with a drag bar");
        Assert.That(derived, Is.Not.Empty, $"movies with an unbound drag bar ({movies} ui movies, {withBar} with a bar, {withSelf} binding it in AS3)");
        TestContext.Out.WriteLine($"{movies} ui movies, {withBar} with a bar, {withSelf} binding it in AS3, unbound: {string.Join(", ", derived)}");
        var missing = derived.Where(n => !tested.Contains(Key(n)) && !TestedElsewhere.Keys.Contains(Key(n)) && !NotBound.Keys.Select(Key).Contains(Key(n))).ToList();
        Assert.That(missing, Is.Empty, "movies with a drag bar and no AS3 setupDragBar call that no test drags and no allow-list entry (NotBound, TestedElsewhere) names");
    }

    // callproperty, callproplex, callpropvoid, callsuper, callsupervoid
    static readonly HashSet<int> MnOps = new() { 0x5D, 0x5E, 0x60, 0x66, 0x68, 0x6A, 0x61, 0x4A };
    static readonly HashSet<int> CallOps = new() { 0x46, 0x4C, 0x4F, 0x45, 0x4E };

    sealed class Memory : ICharacterFolder
    {
        readonly Dictionary<string, string> files = new();
        public string Read(string file) => files.TryGetValue(file, out var t) ? t : null;
        public void Write(string file, string text) => files[file] = text;
    }
}
