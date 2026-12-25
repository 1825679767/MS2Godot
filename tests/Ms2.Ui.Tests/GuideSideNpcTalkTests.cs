using System.Numerics;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Wire;
using Ms2.Ui.Guide;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The guide's side NPC talk (CGuideActionSideNpcTalk, guideaction.cpp:1363-1393) and the world hooks every guide action of the
/// game files calls (table/guide*.xml on MS2_DATA and MS2_GMS2_DATA):
/// each hook an action's Start calls must be given by the live session's guide world (LiveGuideWorld, game/net/LiveSession.Guide.cs)
/// or be listed in <see cref="StillOpen"/> with its cause; every SideNpcTalk action shows its script through the side popup movie
/// (UISidePopupTalk::AddPopup @0x140e88010); the Royal Rumble notice (event 60001150) opens on the dungeon's enter state before the quest.
/// </summary>
[DataFixture]
public class GuideSideNpcTalkTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();
    static GuideTable guides { get => guidesBySet.Value; set => guidesBySet.Value = value; }
    static readonly PerDataSet<GuideTable> guidesBySet = new();

    static void Data()
    {
        if (packs != null) return;
        packs = TestData.Packs(DataSets.Dir());
        src = TestData.Movies(packs);
        tables = GameTables.Shared(packs, "en");
        guides = GuideTable.Load(packs);
    }

    /// <summary>Hooks whose GuideWorld body does the work through a member the live world gives: the effects
    /// (<see cref="GuideWorld.Effects"/>), the cinematic (<see cref="GuideWorld.Cinematic"/>) and the dialog registry.</summary>
    static readonly HashSet<string> BaseGives = new() { "PlayEffect", "StopEffect", "SetSubScene", "StartCinematicSkip", "StopCinematicSkip" };

    /// <summary>The action hooks the live world does not give yet, each with what it needs (none left).</summary>
    static readonly Dictionary<string, string> StillOpen = new();

    sealed class HookWorld : GuideWorld
    {
        public readonly HashSet<string> Hooks = new();
        public readonly List<GuideSideTalk> Talks = new();
        void H(string name) => Hooks.Add(name);
        public override void OpenDialog(int id) => H("OpenDialog");
        public override void OpenDialog(string name) => H("OpenDialog");
        public override void SetMinimapMaximized(bool on) => H("SetMinimapMaximized");
        public override int PlayEffect(string path, Vector3 translate, Vector3 eulerRadians, float scale) { H("PlayEffect"); return 1; }
        public override void StopEffect(int handle) => H("StopEffect");
        public override void SetInventoryTutorial(int mode) => H("SetInventoryTutorial");
        public override void SetUseOpenAnim(int n) => H("SetUseOpenAnim");
        public override void CameraInterpolation(float time) => H("CameraInterpolation");
        public override void QueueCameraSteps(IReadOnlyList<int> cameraIds) => H("QueueCameraSteps");
        public override void SetSubScene(int id) => H("SetSubScene");
        public override bool StartCinematicSkip(Action onSkip) { H("StartCinematicSkip"); return true; }
        public override void StopCinematicSkip() => H("StopCinematicSkip");
        public override void SmartRecommend(int code) => H("SmartRecommend");
        public override void SetMenuEnable(int menuId, int enable) => H("SetMenuEnable");
        public override void ShowSideNpcTalk(GuideSideTalk talk) { H("ShowSideNpcTalk"); Talks.Add(talk); }
        public override void Send(IOutPacket packet) => H("Send");
    }

    static IEnumerable<XElement> Actions() => guides.Events.Trees().SelectMany(ev => ev.Descendants("action"));

    [Test]
    [GameData]
    public void EveryGuideActionHookIsGivenByTheLiveWorldOrListed()
    {
        Data();
        var source = GuideConditionReadSweepTests.LiveGuideSource();
        if (source == null) Assert.Ignore("game/net/LiveSession.Guide.cs not found above the test directory");
        var gives = GuideConditionReadSweepTests.LiveGives(source);
        int at = source.IndexOf("sealed class LiveGuideWorld", StringComparison.Ordinal);
        foreach (Match m in Regex.Matches(source[at..], @"protected override [^=({;]*?(\w+)\s*\(")) gives.Add(m.Groups[1].Value);
        if (gives.Contains("OpenClosedDialog")) gives.Add("OpenDialog");
        gives.UnionWith(BaseGives);
        var typeCount = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var hookCount = new SortedDictionary<string, int>();
        var unknown = new List<string>();
        var threw = new UnreadFiles();   // an action that throws calls no hook after it
        foreach (var e in Actions())
        {
            string type = (string)e.Attribute("type") ?? "";
            typeCount[type] = typeCount.GetValueOrDefault(type) + 1;
            GuideAction a;
            try { a = GuideAction.Create(e); }
            catch (GuideLoadException) { unknown.Add(type); continue; }
            var w = new HookWorld();
            try { a.Start(new GuideManager(w)); } catch (Exception x) { threw.Add(type, x); }
            foreach (var h in w.Hooks) hookCount[h] = hookCount.GetValueOrDefault(h) + 1;
        }
        TestContext.Progress.WriteLine($"guide action entries ({DataSets.Name}): {typeCount.Values.Sum()}; "
            + string.Join(", ", typeCount.Select(kv => $"{kv.Key} {kv.Value}")));
        foreach (var (h, n) in hookCount)
            TestContext.Progress.WriteLine($"  hook {h}: {n} entries, {(gives.Contains(h) ? "given" : StillOpen.ContainsKey(h) ? "STILL-OPEN" : "NOT GIVEN")}");
        Assert.Multiple(() =>
        {
            Assert.That(unknown, Is.Empty, "action types GuideAction.Create does not know");
            threw.Check();
            Assert.That(typeCount.GetValueOrDefault("SideNpcTalk"), Is.GreaterThan(0), "the data carries side NPC talks");
            Assert.That(hookCount.Keys.Where(h => !gives.Contains(h) && !StillOpen.ContainsKey(h)), Is.Empty,
                "hooks the game files' actions call that the live world does not give and StillOpen does not list");
            Assert.That(StillOpen.Keys.Where(gives.Contains), Is.Empty, "StillOpen lists a hook the live world now gives");
        });
    }

    [Test]
    [GameData]
    public void EverySideNpcTalkActionShowsItsScriptThroughThePopupMovie()
    {
        Data();
        var c = new SidePopupTalkController
        {
            ScriptText = tables.SidePopupScript,
            ReplaceObjectAndValueWords = t => tables.ReplaceObjectAndValueWords(t, "Player"),
            RandomIndex = _ => 0,
        };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, new UiModel(tables));
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) p.Tick();

        int n = 0;
        var failures = new List<string>();
        var illusts = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        int voiced = 0;
        foreach (var e in Actions().Where(e => string.Equals((string)e.Attribute("type"), "SideNpcTalk", StringComparison.OrdinalIgnoreCase)))
        {
            n++;
            var w = new HookWorld();
            GuideAction.Create(e).Start(new GuideManager(w));
            int script = int.TryParse((string)e.Attribute("scriptID"), out int s) ? s : 0;
            string illust = (string)e.Attribute("illust") ?? "";
            string usm = (string)e.Attribute("usm") ?? "", voice = (string)e.Attribute("voice") ?? "", sound = (string)e.Attribute("sound") ?? "";
            string where = $"{e.Ancestors("event").FirstOrDefault()?.Attribute("id")?.Value} script {script}";
            if (w.Talks.Count != 1) { failures.Add($"{where}: {w.Talks.Count} talks"); continue; }
            var t = w.Talks[0];
            int duration = int.TryParse((string)e.Attribute("duration"), out int d) ? d : 3000;
            if (!t.ScriptIds.SequenceEqual(new[] { script }) || t.Illust != illust || t.Duration != duration)
                failures.Add($"{where}: talk {string.Join(",", t.ScriptIds)} {t.Illust} {t.Duration}");
            c.ShowPopup(SidePopupTalkController.GuideParam(t));
            p.Tick();
            var m = c.LastPopup;
            string msg = m?["msg"] as string ?? "";
            if (string.IsNullOrEmpty(tables.SidePopupScript(script))) failures.Add($"{where}: no stringSidePopupScript text");
            else if (msg.Length == 0 || msg.Contains("$npcName", StringComparison.Ordinal)) failures.Add($"{where}: msg \"{msg}\"");
            // AddPopup's members (@0x140e88010): movie = usm, voice = voice, sound = sound
            if (!Equals(m?["illust"], illust) || !Equals(m?["duration"], duration) || !Equals(m?["type"], t.Kind)
                || !Equals(m?["movie"], usm) || !Equals(m?["voice"], voice) || !Equals(m?["sound"], sound))
                failures.Add($"{where}: addPopup {m?["type"]} {m?["illust"]} {m?["duration"]} movie \"{m?["movie"]}\" voice \"{m?["voice"]}\" sound \"{m?["sound"]}\", wants \"{usm}\" \"{voice}\" \"{sound}\"");
            if (voice.Length > 0) voiced++;
            illusts.Add(illust);
        }
        TestContext.Progress.WriteLine($"side NPC talk actions ({DataSets.Name}): {n}, with a voice {voiced}, illusts {illusts.Count}: {string.Join(", ", illusts)}");
        Assert.That(n, Is.GreaterThan(0));
        Assert.That(failures, Is.Empty);
        Assert.That(rt.Errors, Is.Empty);
    }

    sealed class MenuWorld(GameMenuController menu, GamePadMenuController pad) : GuideWorld
    {
        public int Calls;
        public int LastEnable = -1;
        public override void SetMenuEnable(int menuId, int enable) { Calls++; LastEnable = enable; GameMenuLimitAction.Apply(menu, pad, menuId, enable); }
    }

    /// <summary>
    /// Every GameMenuLimit action of the game files (CGuideActionGameMenuLimit, guideaction.cpp:1282-1315): vfunc_2 reads menuID and
    /// enabled (0 when absent), vfunc_3 runs SetMenuEnable(menuID, enabled) on the game menu (UIGameMenuDialog::SetMenuEnable
    /// @0x141939770: setMenuEnable on the built top entry's drop-down, the state kept in m_enabled) and on the gamepad menu
    /// (UIGamePadMenuDialog::SetMenuEnable @0x140c1ba90: kept in m_enable while its button is not built). Each entry's state lands
    /// in both menus, the built drop-down's item follows it, and so does the item the next RefreshMenu builds.
    /// </summary>
    [Test]
    [GameData]
    public void EveryGameMenuLimitActionSetsTheGameMenuAndThePadMenu()
    {
        Data();
        var model = new UiModel(tables) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f) };
        var table = GameMenuTable.Load(packs, model.IsFeatureEnabled);
        var c = new GameMenuController { Table = table };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, c, model);
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        var pad = new GamePadMenuController { Table = table };
        var w = new MenuWorld(c, pad);

        int n = 0, shown = 0, rebuilt = 0;
        var failures = new List<string>();
        var states = new SortedDictionary<string, int>();
        var ids = new SortedSet<int>();
        foreach (var e in Actions().Where(e => string.Equals((string)e.Attribute("type"), "GameMenuLimit", StringComparison.OrdinalIgnoreCase)))
        {
            n++;
            string where = $"event {e.Ancestors("event").FirstOrDefault()?.Attribute("id")?.Value}";
            string raw = (string)e.Attribute("enabled") ?? "";
            states[raw] = states.GetValueOrDefault(raw) + 1;
            int rawInt = int.TryParse(raw, out int ri) ? ri : 0;
            int id = int.Parse((string)e.Attribute("menuID") ?? "0");
            bool on = rawInt != 0;
            if (ids.Add(id) && ChildItem(id) is { } first && Equals(Rt.ToNumber(h.Get(first, "enabled")), 0.0))
                failures.Add($"{where}: drop-down item {id} is disabled before any guide action");
            int calls = w.Calls;
            GuideAction.Create(e).Start(new GuideManager(w));
            if (w.Calls != calls + 1) { failures.Add($"{where}: SetMenuEnable not called"); continue; }
            if (w.LastEnable != rawInt) failures.Add($"{where}: the hook got {w.LastEnable}, the client passes the raw {rawInt}");
            if (c.IsMenuEnabled(id) != on) failures.Add($"{where}: game menu {id} kept {c.IsMenuEnabled(id)}, wants {on}");
            if (pad.IsMenuEnabled(id) != on) failures.Add($"{where}: pad menu {id} kept {pad.IsMenuEnabled(id)}, wants {on}");
            if (ChildItem(id) is { } item) { shown++; if (!Equals(Rt.ToNumber(h.Get(item, "enabled")), on ? 1.0 : 0.0)) failures.Add($"{where}: drop-down item {id} enabled {h.Get(item, "enabled")}"); }
        }
        // the next RefreshMenu (field load, MarkDirty) builds the entries again with the kept m_enabled (FUN_14193a7b0's "enabled")
        c.MarkDirty(); c.Update();
        foreach (int id in ids)
            if (ChildItem(id) is { } item) { rebuilt++; if (!Equals(Rt.ToNumber(h.Get(item, "enabled")), c.IsMenuEnabled(id) ? 1.0 : 0.0)) failures.Add($"rebuilt drop-down item {id} enabled {h.Get(item, "enabled")}"); }

        object ChildItem(int id)
        {
            if (table.Find(id) is not { } def || table.Find(table.FindTopId(id)) is not { } top) return null;
            var entry = h.Invoke(h.Child("m_menus"), "getChildByName", top.Name);
            if (Rt.IsNullish(entry)) return null;
            var dp = h.Get(h.Invoke(entry, "getChildByName", "m_button"), "dataProvider");
            if (Rt.IsNullish(dp)) return null;
            for (int i = 0, k = (int)Rt.ToNumber(h.Get(dp, "length")); i < k; i++)
                if (h.Invoke(dp, "requestItemAt", i) is { } it && Rt.ToString(h.Get(it, "name")).StartsWith(def.Name, StringComparison.Ordinal)) return it;
            return null;
        }
        TestContext.Progress.WriteLine($"GameMenuLimit actions ({DataSets.Name}): {n}; enabled {string.Join(", ", states.Select(kv => $"\"{kv.Key}\" {kv.Value}"))}; "
            + $"menu ids {string.Join(",", ids.Select(i => $"0x{i:x}" + (table.Find(i) is { } d ? $"({d.Name})" : "(no entry)")))}; drop-down items checked {shown}, after the rebuild {rebuilt}");
        Assert.That(n, Is.GreaterThan(0));
        Assert.That(failures, Is.Empty);
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>The side popup over an open Maple Guide: UISidePopupTalk's ctor sets its layer m_2c = 0x1a (uisidepopuptalk_1.cpp:63,
    /// DEPTH_LAYER_POPUP_DIALOG), UILearningQuestDialog's (uilearningquestdialog.cpp:111-123) keeps UIDialog's 0x19 (uidialog.cpp:202,
    /// DEPTH_LAYER_DIALOG); each movie goes into its layer's sprite (CommonDepth.addLayer), so the popup is drawn over the dialog.
    /// The HUD sorts its dialogs by the same layer (DialogLayerOrder over Player.HostLayer, set from LoadLayer).</summary>
    [Test]
    public void TheSidePopupIsInTheLayerAboveTheMapleGuideDialog()
    {
        var side = new SidePopupTalkController();
        var guide = new LearningQuestController();
        static bool HostLayerSet(UiController u) => u.IsDialogEntity || u.MovieGroup == UiController.MainGroup;
        Assert.Multiple(() =>
        {
            Assert.That(side.LoadLayer, Is.EqualTo(0x1a).And.EqualTo(CommonDepth.PopupDialog));
            Assert.That(guide.LoadLayer, Is.EqualTo(0x19).And.EqualTo(CommonDepth.Dialog));
            Assert.That(HostLayerSet(side) && HostLayerSet(guide), Is.True, "both movies are placed by their layer");
        });
    }

    sealed class RumbleWorld(int enterState, bool active) : GuideWorld
    {
        public override int DungeonEnterState(int dungeonId) => dungeonId == 24096001 ? enterState : -1;
        public override bool IsQuestActive(int questId) => active && questId == 60001150;
    }

    [Test]
    [GameData]
    public void TheRoyalRumbleNoticeOpensOnTheDungeonBeforeTheQuest()
    {
        Data();
        var ev = guides.Events.Trees().FirstOrDefault(e => (string)e.Attribute("id") == "60001150");
        if (ev == null) Assert.Ignore($"{DataSets.Name}: no guide event 60001150");
        int Open(GuideWorld w) => ev.Element("open")!.Elements("condition").Select(c => GuideCondition.Create(c))
            .All(c => c.Check(new GuideManager(w)) != 0) ? 1 : 0;
        int Close(GuideWorld w) => ev.Element("close")!.Elements("condition").Select(c => GuideCondition.Create(c))
            .Any(c => c.Check(new GuideManager(w)) != 0) ? 1 : 0;
        Assert.Multiple(() =>
        {
            Assert.That(Open(new RumbleWorld(0, false)), Is.EqualTo(1), "enterable dungeon, quest not taken: opens");
            Assert.That(Open(new RumbleWorld(1, false)), Is.EqualTo(1), "enter state 1 counts too");
            Assert.That(Open(new RumbleWorld(-1, false)), Is.EqualTo(0), "the dungeon's state unknown: stays shut");
            Assert.That(Open(new RumbleWorld(0, true)), Is.EqualTo(0), "the quest in progress: stays shut");
            Assert.That(Close(new RumbleWorld(0, true)), Is.EqualTo(1), "the quest in progress closes it");
        });
        var w = new HookWorld();
        foreach (var a in ev.Element("openAction")!.Elements("action")) GuideAction.Create(a).Start(new GuideManager(w));
        Assert.That(w.Talks, Has.Count.EqualTo(1));
        var p = SidePopupTalkController.GuideParam(w.Talks[0]);
        Assert.That((p.Kind, p.Icon, p.Duration, p.Name, p.Text), Is.EqualTo((0, "nagi_normal", 10000, "", "")));
        Assert.That(p.Scripts, Is.EqualTo(new[] { 60001150 }));
        Assert.That(tables.ReplaceObjectAndValueWords(tables.SidePopupScript(60001150), "Player"), Does.Contain("!").And.Not.Contain("$"));
    }
}
