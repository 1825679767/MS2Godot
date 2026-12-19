using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Whole list of the dialogs whose client OnLoadComplete runs BindDragBar("m_dragBar") (UIDialog::BindDragBar @0x141925fa0): each movie is opened
/// on a bare controller, the bar is dragged and the window must follow it. Needs MS2_DATA.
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

    static readonly (string Name, Func<UiController> Make)[] Dialogs =
    {
        ("AttendGift", () => new AttendGiftDialogController(Gift())),
        ("CashAttend", () => new CashAttendDialogController(new CashAttendState(new HeldEventContexts<CashAttendEvent>(e => 0), new AttendEvents(), new GameEventUserValues(() => 0), () => null, k => ""))),
        ("CollectItemGroupEvent", () => new CollectItemGroupEventDialogController(new CollectItemGroupBoard())),
        ("DtAttendPopup", () => new DtAttendPopupController(new DtAttendPopupState(new AttendEvents(), Gift(), new GameEventUserValues(() => 0), () => 0))),
        ("DungeonPopupReward", () => new DungeonPopupRewardController(new DungeonRewardEnv())),
        ("DungeonSearch", () => new DungeonSearchController(new PartyBook(), new DungeonRewardEnv())),
        ("DungeonSearchSelect", () => new DungeonSearchSelectController()),
        ("DungeonSearchSetting", () => new DungeonSearchSettingController()),
        ("ItemBillboard", () => new ItemBillboardDialogController()),
        // UISurveyDialog also binds it, but uisurveydialog has no m_dragBar child (BindDragBar returns at once): nothing to drag
        ("TokenPocket", () => new TokenPocketController()),
        ("WatchAGame", () => new WatchAGameDialogController()),
        ("WorldChampionReward", () => new WorldChampionRewardDialogController()),
    };

    static AttendGiftState Gift() => new(new AttendEvents(), new GameEventUserValues(() => 0), () => 0, k => "");

    public static IEnumerable<string> Names => Dialogs.Select(d => d.Name);

    [GameData]
    [TestCaseSource(nameof(Names))]
    public void TheDragBarMovesTheWindow(string name)
    {
        var d = DataSets.Dir();
        packs ??= new PackSet(d);
        src ??= new MovieSource(k => packs.FindByFileName("Resource/Gfx", k + ".gfx") is { } e ? packs.Read("Resource/Gfx", e) : null);
        var t = tables ?? new GameTables(packs, "en");
        var c = Dialogs.First(x => x.Name == name).Make();
        string movie = c.Movie;
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        var host = new UiHost(p, c, new UiModel(tables ??= t));
        host.Folder = new Memory();
        host.ClientStageW = 1920; host.ClientStageH = 1080;
        if (!host.Load()) Assert.Fail("movie does not load bare: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 60; i++) p.Tick();
        var bar = host.Child("m_dragBar") as AsDisplayObject;
        if (bar == null) Assert.Fail("no m_dragBar");
        double x0 = Rt.ToNumber(host.Get(host.Entity, "x")), y0 = Rt.ToNumber(host.Get(host.Entity, "y"));
        var b = bar.GetBounds(null);
        double sx = b.X + b.W * 0.5, sy = b.Y + b.H * 0.5;
        p.MouseMove(sx, sy); p.MouseButton(true); p.MouseMove(sx + 50, sy + 40); p.Tick(); p.MouseButton(false); p.Tick();
        double x1 = Rt.ToNumber(host.Get(host.Entity, "x")), y1 = Rt.ToNumber(host.Get(host.Entity, "y"));
        Assert.That(x1 - x0, Is.EqualTo(50).Within(1.0), movie + " x");
        Assert.That(y1 - y0, Is.EqualTo(40).Within(1.0), movie + " y");
    }

    sealed class Memory : ICharacterFolder
    {
        readonly Dictionary<string, string> files = new();
        public string Read(string file) => files.TryGetValue(file, out var t) ? t : null;
        public void Write(string file, string text) => files[file] = text;
    }
}
