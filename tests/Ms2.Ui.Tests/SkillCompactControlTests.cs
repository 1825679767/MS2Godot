using System.Xml.Linq;
using Maple2.PacketLib.Tools;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The compact skill control window (uiskillcompactcontrol) run by its own ActionScript with
/// UISkillCompactControlDialog's C++ side, the 0xD1 / 0x7B packets and CSkillCompactControlTable (the movie tests need
/// MS2_DATA).</summary>
[DataFixture]
public class SkillCompactControlTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static PackSet Packs()
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
        }
        return packs;
    }

    sealed class Rig
    {
        public UiHost H;
        public SkillCompactControlController C;
        public UiModel Model;
        public int Requests;
        public readonly List<IReadOnlyList<SkillMacroTab>> Saved = new(), Configs = new();
        public readonly List<bool> Capture = new();
        public readonly List<MessageBoxData> Boxes = new();
        public readonly List<KeyBinding> Bound = new();
    }

    /// <summary>A rank 1 archer (job group 50) who learnt the rank's level 1 skills, an empty key table, the window loaded.</summary>
    static Rig Load()
    {
        var w = new Rig();
        w.Model = new UiModel(GameTables.Shared(Packs(), "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(Packs(), f), HasLocalPlayer = true };
        w.Model.Keys = new KeyTable(Packs(), "en");
        w.Model.Keys.KeyBindingChanged += w.Bound.Add;
        var t = w.Model.Tables.Skills;
        var jobs = new JobSystem(t);
        jobs.Read(1, 50, t.Jobs.GetJobData(50).Skills.Select(r => new BookSkill((int)r.SkillId, 1, false, r.IsLearn, false)));
        w.C = new SkillCompactControlController { Jobs = jobs, ShowBox = w.Boxes.Add };
        w.C.SkillTooltip = (id, lv) => new AsTooltip { ["skillID"] = id, ["level"] = lv };
        w.C.RequestTabs += () => w.Requests++;
        w.C.Save += w.Saved.Add;
        w.C.ConfigsChanged += w.Configs.Add;
        w.C.HotKeyCapture += w.Capture.Add;
        var (rt, p) = src.Open(w.C.Movie, r => r.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        w.H = new UiHost(p, w.C, w.Model);
        Assert.That(w.H.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        foreach (var e in rt.Errors) TestContext.WriteLine("  error: " + e);
        return w;
    }

    [Test, GameData]
    public void AMovieThatGoesInAKeyCaptureTakesTheFlagOffTheOwnPc()
    {
        var w = Load();
        w.Capture.Clear();
        w.H.Unload();        // no close: the capture's state flag 0x80 would stay on the pc
        Assert.That(w.Capture.LastOrDefault(true), Is.False);
    }

    static SkillMacroPacket Tabs(params SkillMacroTab[] tabs) => SkillMacroPacket.Read(new ByteReader(SkillMacroPacket.Write(0, tabs)));

    static List<AsObject> Rows(UiHost h)
    {
        var dp = h.Get(h.Child("m_skillList"), "dataProvider");
        int n = (int)Rt.ToNumber(h.Get(dp, "length"));
        return Enumerable.Range(0, n).Select(i => (AsObject)h.Get(dp, i.ToString())).ToList();
    }

    static List<string> TabLabels(UiHost h)
    {
        var dp = h.Get(h.Child("m_buttonBar"), "dataProvider");
        int n = (int)Rt.ToNumber(h.Get(dp, "length"));
        return Enumerable.Range(0, n).Select(i => Rt.ToString(h.Get((AsObject)h.Get(dp, i.ToString()), "label"))).ToList();
    }

    // ---- packets ----------------------------------------------------------------------------------------------------

    [Test]
    public void TheMacroPacketReadsBothListModesAndRefusesATail()
    {
        var tab = new SkillMacroTab("a", 0xaae62, new[] { 3, -1, 2 });
        var p = SkillMacroPacket.Read(new ByteReader(SkillMacroPacket.Write(2, new[] { tab })));
        Assert.That(p.Mode, Is.EqualTo(2));
        Assert.That((p.Tabs[0].Name, p.Tabs[0].KeyAction), Is.EqualTo(("a", 0xaae62L)));
        Assert.That(p.Tabs[0].Skills, Is.EqualTo(new[] { 2, 3, -1 }), "a std::set of unsigned ids");
        var tail = SkillMacroPacket.Write(0, new[] { tab }).Append((byte)0).ToArray();
        Assert.That(() => SkillMacroPacket.Read(new ByteReader(tail)), Throws.Exception);
        Assert.That(SkillMacroPacket.Read(new ByteReader(new byte[] { 5, 1, 2 })).Tabs, Is.Empty, "another mode: left unread");
    }

    [Test]
    public void TheRequestAndSaveCarryTheirModes()
    {
        var w = new ByteWriter();
        new SkillMacroRequest().Write(w);
        Assert.That(w.Buffer.AsSpan(0, w.Length).ToArray(), Is.EqualTo(new byte[] { 0 }));
        var s = new ByteWriter();
        new SkillMacroSave(new[] { new SkillMacroTab("b", 0, new[] { 7 }) }).Write(s);
        var r = new ByteReader(s.Buffer.AsSpan(0, s.Length).ToArray());
        Assert.That(r.ReadByte(), Is.EqualTo(1));
        Assert.That(r.ReadInt(), Is.EqualTo(1));
        var t = SkillMacroTab.Read(r);
        Assert.That((t.Name, t.KeyAction, t.Skills.Single()), Is.EqualTo(("b", 0L, 7)));
    }

    // ---- table ------------------------------------------------------------------------------------------------------

    [Test]
    public void TheTableKeepsAvailableRowsPerJobAndReadsNothingWhenOff()
    {
        var x = XDocument.Parse("<ms2><job code=\"50\"><skill id=\"5\" repeatCount=\"2\"/><skill id=\"6\" feature=\"X\"/></job>"
            + "<job code=\"60\" baseSP=\"70\"><skill id=\"9\"/></job></ms2>");
        var t = new SkillCompactControlTable(x, e => (string)e.Attribute("feature") == null, true);
        Assert.That(t.GetJobSkills(50).Select(s => s.SkillId), Is.EqualTo(new[] { 5u }));
        Assert.That(t.GetSkill(5).RepeatCount, Is.EqualTo(2));
        Assert.That(t.GetSkill(6), Is.Null);
        Assert.That((t.GetBaseSP(50), t.GetBaseSP(60), t.GetBaseSP(1)), Is.EqualTo((50L, 70L, 50L)));
        Assert.That(t.GetJobSkills(1), Is.Null);
        var off = new SkillCompactControlTable(x, _ => true, false);
        Assert.That(off.GetJobSkills(50), Is.Null);
    }

    [Test]
    public void FixedKeysAreNotRebindable()
    {
        foreach (int k in new[] { 1, 0x1c, 0x82, 0x83, 0xa3, 0xa6 }) Assert.That(KeyTable.IsKeyRebindable(k), Is.False, k.ToString());
        foreach (int k in new[] { 0x10, 0x1e, 0xa2, 0xa7 }) Assert.That(KeyTable.IsKeyRebindable(k), Is.True, k.ToString());
    }

    // ---- the window ---------------------------------------------------------------------------------------------------

    [Test]
    [GameData]
    public void NoSavedTabsGiveOneTabOfEveryJobSkillLearntFirst()
    {
        var w = Load();
        Assert.That(w.Requests, Is.EqualTo(1), "SkillMacro mode 0 on load");
        Assert.That(w.C.OnCallback("onSelectAll", Array.Empty<object>()), Is.False);
        Assert.That(w.Configs, Is.Empty, "nothing taken before the tabs arrive");

        w.C.OnSkillMacro(Tabs());
        Assert.That(w.C.Loaded, Is.True);
        Assert.That(w.C.Tabs.Count, Is.EqualTo(1));
        Assert.That(w.C.Tabs[0].Name, Is.EqualTo(MessageBoxData.Common(0xc39)));
        Assert.That(TabLabels(w.H), Is.EqualTo(new[] { MessageBoxData.Common(0xc39) }));

        var table = w.Model.Tables.SkillCompactControl.GetJobSkills(50);
        Assert.That(table, Is.Not.Null.And.Not.Empty);
        var rows = Rows(w.H);
        TestContext.WriteLine(string.Join(", ", rows.Select(r => $"{w.H.Get(r, "skillID")}:{w.H.Get(r, "disable")}")));
        Assert.That(rows, Is.Not.Empty);
        var disable = rows.Select(r => (int)Rt.ToNumber(w.H.Get(r, "disable"))).ToList();
        Assert.That(disable, Is.Ordered, "learnt (0) rows before the rest (1)");
        var ids = rows.Select(r => (uint)Rt.ToNumber(w.H.Get(r, "skillID"))).ToList();
        Assert.That(ids.Where((_, i) => disable[i] == 0), Is.Ordered);
        Assert.That(ids.Where((_, i) => disable[i] == 1), Is.Ordered);
        Assert.That(ids.All(id => w.C.Tabs[0].Skills.Contains(id)), Is.True, "a new tab ticks every job skill");
        Assert.That(rows.All(r => (int)Rt.ToNumber(w.H.Get(r, "selected")) == 1), Is.True);
        Assert.That(Rt.ToString(w.H.Get(rows[0], "iconPath")), Is.EqualTo(w.Model.Tables.Skills.GetSkillData(ids[0]).Icon));
    }

    [Test]
    [GameData]
    public void SavedTabsAreShownAndTheCheckboxEditsTheCurrentOne()
    {
        var w = Load();
        uint first = w.Model.Tables.SkillCompactControl.GetJobSkills(50)[0].SkillId;
        w.C.OnSkillMacro(Tabs(new SkillMacroTab("one", 0xaae61, new[] { (int)first }), new SkillMacroTab("two", 0, Array.Empty<int>())));
        Assert.That(TabLabels(w.H), Is.EqualTo(new[] { "one", "two" }));
        Assert.That(w.C.CurrentTab, Is.EqualTo("one"));
        var sel = Rows(w.H).ToDictionary(r => (uint)Rt.ToNumber(w.H.Get(r, "skillID")), r => (int)Rt.ToNumber(w.H.Get(r, "selected")));
        Assert.That(sel.Count(kv => kv.Value == 1), Is.EqualTo(sel.ContainsKey(first) ? 1 : 0));

        w.C.OnCallback("onClickCompactControlCheckbox", new object[] { (int)first, false });
        Assert.That(w.C.FindTab("ONE").Skills, Is.Empty, "FindTab ignores case");
        Assert.That(w.Configs.Last().Single(t => t.Name == "one").Skills, Is.Empty);
        w.C.OnCallback("onChangeTab", new object[] { "two" });
        w.C.OnCallback("onClickCompactControlCheckbox", new object[] { (int)first, true });
        Assert.That(w.C.FindTab("two").Skills, Is.EqualTo(new[] { first }));

        // the tab key actions: a held one is kept, a free tab takes the first unused
        Assert.That(w.C.GetTabKeyId("one"), Is.EqualTo(0xaae61));
        Assert.That(w.C.GetTabKeyId("two"), Is.EqualTo(0xaae62));
        Assert.That(w.C.GetTabKeyId("none"), Is.EqualTo(0));

        w.C.OnCallback("onSelectAll", Array.Empty<object>());
        Assert.That(w.C.FindTab("two").Skills, Is.EqualTo(w.C.GetJobSkills().OrderBy(x => x)));
        w.C.OnCallback("onRemoveTab", new object[] { "two" });
        Assert.That(w.C.Tabs.Select(t => t.Name), Is.EqualTo(new[] { "one" }));

        w.C.Close();
        Assert.That(w.Capture.Last(), Is.False);
        var saved = w.Saved.Single();
        Assert.That(saved.Select(t => (t.Name, t.KeyAction)), Is.EqualTo(new[] { ("one", 0xaae61L) }));
        Assert.That(w.C.Loaded, Is.False);
    }

    [Test]
    [GameData]
    public void AddAndRenameRefuseAUsedNameAndStopAtThreeTabs()
    {
        var w = Load();
        w.C.OnSkillMacro(Tabs(new SkillMacroTab("one", 0, Array.Empty<int>())));
        w.C.OnCallback("onAddTab", Array.Empty<object>());
        var add = w.Boxes.Single();
        Assert.That(add.Type, Is.EqualTo(10));
        add.ClickedTag = "0,";
        Assert.That(add.Callback(0, add), Is.False, "no name keeps the box");
        add.ClickedTag = "0,ONE";
        Assert.That(add.Callback(0, add), Is.False, "a used name keeps the box");
        Assert.That(add.Callback(1, add), Is.True, "cancel closes it");
        add.ClickedTag = "0,two";
        Assert.That(add.Callback(0, add), Is.True);
        Assert.That(w.C.Tabs.Select(t => t.Name), Is.EqualTo(new[] { "one", "two" }));
        Assert.That(w.C.CurrentTab, Is.EqualTo("two"));
        Assert.That(TabLabels(w.H), Is.EqualTo(new[] { "one", "two" }));
        add.ClickedTag = "0,three";
        Assert.That(add.Callback(0, add), Is.True);
        w.Boxes.Clear();
        w.C.OnCallback("onAddTab", Array.Empty<object>());
        Assert.That(w.Boxes, Is.Empty, "three tabs: no box");
        add.ClickedTag = "0,four";
        Assert.That(add.Callback(0, add), Is.False);
        Assert.That(w.C.Tabs.Count, Is.EqualTo(3));

        w.C.OnCallback("onRenameTab", new object[] { "two" });
        var ren = w.Boxes.Single();
        ren.ClickedTag = "0,three";
        Assert.That(ren.Callback(0, ren), Is.False);
        ren.ClickedTag = "0,zwei";
        Assert.That(ren.Callback(0, ren), Is.True);
        Assert.That(w.C.Tabs.Select(t => t.Name), Is.EqualTo(new[] { "one", "zwei", "three" }));
        Assert.That(TabLabels(w.H), Does.Contain("zwei"));
    }

    [Test]
    [GameData]
    public void TheHotKeyFieldBindsAFreeKeyToTheTabAction()
    {
        var w = Load();
        w.C.OnSkillMacro(Tabs(new SkillMacroTab("one", 0, Array.Empty<int>())));
        Assert.That(w.C.CapturingKey, Is.False);
        Assert.That(w.C.OnKey(0x10), Is.False, "no capture before the field takes focus");
        w.C.OnCallback("onHotKeyFocusIn", Array.Empty<object>());
        Assert.That(w.Capture.Last(), Is.True);
        Assert.That(w.C.CapturingKey, Is.True);

        Assert.That(w.C.OnKey(1), Is.True, "a fixed key");
        Assert.That(w.Boxes.Single().Msg, Is.EqualTo(MessageBoxData.Common(0x84c)));
        Assert.That(w.C.CapturingKey, Is.False, "the edit is dropped");

        w.C.OnCallback("onHotKeyFocusIn", Array.Empty<object>());
        int free = Enumerable.Range(0x02, 0x80).First(k => KeyTable.IsKeyRebindable(k) && w.Model.Keys.GetKeyAction(k) == 0);
        Assert.That(w.C.OnKey(free), Is.True);
        Assert.That(w.Model.Keys.GetKeyAction(free), Is.EqualTo(0xaae61));
        Assert.That(w.C.Tabs[0].KeyAction, Is.EqualTo(0xaae61));
        Assert.That(w.Bound.Any(b => b.Key == free), Is.True, "synced to the server");
        Assert.That(w.C.CapturingKey, Is.False);
        Assert.That(Rt.ToString(w.H.Get(w.H.Child("m_hotKey"), "label")), Is.EqualTo(w.Model.Keys.GetKeyName(free)));

        // reset: the tab's skills cleared and its key unbound
        w.C.OnCallback("onResetHotKey", Array.Empty<object>());
        Assert.That(w.Model.Keys.GetKeyAction(free), Is.EqualTo(0));
        Assert.That(w.C.Tabs[0].KeyAction, Is.EqualTo(0));
        Assert.That(w.C.Tabs[0].Skills, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheTooltipIsTheSkillAtItsBookLevel()
    {
        var w = Load();
        uint id = w.Model.Tables.SkillCompactControl.GetJobSkills(50)[0].SkillId;
        var tip = w.C.GetTooltip(new object[] { "compactSkill", id });
        Assert.That(tip["skillID"], Is.EqualTo(id));
        Assert.That(tip["level"], Is.EqualTo(w.C.Jobs.FindSkill(id)?.Level ?? 1));
        Assert.That(w.C.GetTooltip(new object[] { "other", id }), Is.Null);
    }

    [Test]
    [GameData]
    public void AKeyBoundToTheOpenActionOpensTheWindowAndNoDefaultKeyDoes()
    {
        // keytable.cpp:881: action 400031 toggles 0x4ef6; defaultkey.xml binds no key to it
        var keys = new KeyTable(Packs(), "en");
        Assert.That(keys.KeysOfAction(SkillCompactControlController.OpenKeyAction), Is.Empty);
        int free = Enumerable.Range(0x02, 0x80).First(k => KeyTable.IsKeyRebindable(k) && keys.GetKeyAction(k) == 0);
        Assert.That(SkillCompactControlController.OpensWithKey(keys, free), Is.False);
        Assert.That(keys.SetKeyBindingAndSync(free, 0, SkillCompactControlController.OpenKeyAction, 0, 0), Is.True);
        Assert.That(SkillCompactControlController.OpensWithKey(keys, free), Is.True);
        Assert.That(SkillCompactControlController.OpensWithKey(keys, free + 1), Is.False);
    }

    /// <summary>vfunc_13 @0x140f9e700's pad side (DAT_143acbd08): a shoulder key held alone is kept and taken when let go, a
    /// shoulder with a d-pad or face button is refused, any other combine key is taken, a shoulder bound to an m_1e0 action
    /// is dropped, a keyboard key drops the kept one.</summary>
    [Test]
    [GameData]
    public void PadShoulderKeysAreTakenWhenLetGoAndTheirCombosByTheTable()
    {
        const int L1 = GamePadKeys.L1, R1 = GamePadKeys.R1;
        var w = Load();
        w.C.OnSkillMacro(Tabs(new SkillMacroTab("one", 0, Array.Empty<int>()), new SkillMacroTab("two", 0, Array.Empty<int>())));
        w.C.KeySet = 2;
        Assert.That(w.C.OnPadKeys(L1, L1), Is.False, "no capture before the field takes focus");
        Assert.That(w.C.HeldPrefix, Is.EqualTo(0));
        w.C.OnCallback("onHotKeyFocusIn", Array.Empty<object>());

        // held alone (the shoulder's own key active or none): kept, nothing taken
        Assert.That(w.C.OnPadKeys(L1, 0), Is.False);
        Assert.That(w.C.OnPadKeys(L1, L1), Is.False);
        Assert.That(w.C.HeldPrefix, Is.EqualTo(L1));
        // a shoulder with a d-pad button: refused, the kept key dropped, the capture still on
        int refused = KeyTable.MakeCombineKey(L1, GamePadKeys.DpadUp, 0xf0);
        Assert.That(w.C.OnPadKeys(L1, refused), Is.False);
        Assert.That(w.C.HeldPrefix, Is.EqualTo(0));
        Assert.That(w.C.OnPadKeys(0, 0), Is.False, "nothing kept, nothing held");
        Assert.That(w.C.CapturingKey, Is.True);
        Assert.That(w.Boxes, Is.Empty);

        // held, then let go: the shoulder key itself is bound
        Assert.That(w.C.OnPadKeys(L1, 0), Is.False);
        Assert.That(w.C.OnPadKeys(0, 0), Is.True);
        Assert.That(w.Model.Keys.GetKeyAction(L1), Is.EqualTo(0xaae61));
        Assert.That(w.C.CapturingKey, Is.False);
        Assert.That(w.C.HeldPrefix, Is.EqualTo(0));

        // a shoulder with Start: the combine key is bound to the second tab
        w.C.OnCallback("onChangeTab", new object[] { "two" });
        w.C.OnCallback("onHotKeyFocusIn", Array.Empty<object>());
        int combo = KeyTable.MakeCombineKey(R1, GamePadKeys.Start, 0xf0);
        Assert.That(w.Model.Keys.GetKeyName(combo), Is.Not.Empty, "the table holds the combine key");
        Assert.That(w.C.OnPadKeys(R1, combo), Is.True);
        Assert.That(w.Model.Keys.GetKeyAction(combo), Is.EqualTo(0xaae62));

        // a shoulder bound to an m_1e0 action: dropped when let go
        w.Model.Keys.SetBinding(R1, 2, 0xc3502, 0, 2);
        w.C.OnCallback("onHotKeyFocusIn", Array.Empty<object>());
        Assert.That(w.C.OnPadKeys(R1, 0), Is.False);
        Assert.That(w.C.OnPadKeys(0, 0), Is.False);
        Assert.That(w.C.HeldPrefix, Is.EqualTo(0));
        Assert.That(w.C.CapturingKey, Is.True);
        Assert.That(w.Model.Keys.GetKeyAction(R1), Is.EqualTo(0xc3502));

        // a keyboard key drops a kept shoulder key (and is the other key set's: box 0x855)
        Assert.That(w.C.OnPadKeys(L1, 0), Is.False);
        Assert.That(w.C.HeldPrefix, Is.EqualTo(L1));
        w.C.OnKey(0x10);
        Assert.That(w.C.HeldPrefix, Is.EqualTo(0));
        Assert.That(w.Boxes.Last().Msg, Is.EqualTo(MessageBoxData.Common(0x855)));
    }

    /// <summary>CKeyTable::FUN_1414319f0 (key set 2 with the pad option on): ShowHotKey displays the pad binding and
    /// onHotKeyFocusIn unbinds the pad binding while leaving the keyboard binding intact (uiskillcompactcontroldialog.cpp:389-394).</summary>
    [Test]
    [GameData]
    public void WithGamepadKeySetShowHotKeyAndFocusInUseTheGamepadBindingOnly()
    {
        const int KeyboardKey = 0x1e;   // A
        const int PadKey = GamePadKeys.South;
        var w = Load();
        w.Model.Keys.SetBinding(KeyboardKey, 2, SkillCompactControlController.FirstTabKeyAction, 0, 0);
        w.Model.Keys.SetBinding(PadKey, 2, SkillCompactControlController.FirstTabKeyAction, 0, 2);
        w.C.KeySet = 2;
        w.C.OnSkillMacro(Tabs(new SkillMacroTab("a", SkillCompactControlController.FirstTabKeyAction, new[] { 1 })));

        string shown = Rt.ToString(w.H.Get(w.H.Child("m_hotKey"), "label"));
        Assert.That(shown, Is.EqualTo(w.Model.Keys.GetKeyName(PadKey)), "ShowHotKey shows the gamepad binding");

        w.C.OnCallback("onHotKeyFocusIn", Array.Empty<object>());
        Assert.That(w.Model.Keys.GetKeyAction(PadKey), Is.EqualTo(0L), "onHotKeyFocusIn unbinds the gamepad key");
        Assert.That(w.Model.Keys.GetKeyAction(KeyboardKey), Is.EqualTo(SkillCompactControlController.FirstTabKeyAction),
            "onHotKeyFocusIn leaves the keyboard binding intact");
    }

    /// <summary>A held shoulder prefix is cleared on field focus loss (onHotKeyFocusOut, uiskillcompactcontroldialog.cpp:399-408),
    /// onResetHotKey, and window focus loss (ClearHeldPrefix), so re-focusing never binds a stale shoulder button.</summary>
    [Test]
    [GameData]
    public void HeldPrefixIsClearedOnFieldFocusLossResetAndWindowFocusLoss()
    {
        const int L1 = GamePadKeys.L1;
        var w = Load();
        w.C.KeySet = 2;
        w.C.OnSkillMacro(Tabs(new SkillMacroTab("a", 0, new[] { 1 })));

        // Hold L1, lose field focus, re-focus, and poll with no buttons held: L1 must not bind
        w.C.OnCallback("onHotKeyFocusIn", Array.Empty<object>());
        Assert.That(w.C.OnPadKeys(L1, 0), Is.False);
        Assert.That(w.C.HeldPrefix, Is.EqualTo(L1));
        w.C.OnCallback("onHotKeyFocusOut", Array.Empty<object>());
        Assert.That(w.C.HeldPrefix, Is.EqualTo(0), "onHotKeyFocusOut clears heldPrefix");
        w.C.OnCallback("onHotKeyFocusIn", Array.Empty<object>());
        Assert.That(w.C.OnPadKeys(0, 0), Is.False);
        Assert.That(w.Model.Keys.GetKeyAction(L1), Is.EqualTo(0L), "stale L1 must not bind after re-focus");

        // ClearHeldPrefix (OS window focus loss) drops HeldPrefix
        Assert.That(w.C.OnPadKeys(L1, 0), Is.False);
        Assert.That(w.C.HeldPrefix, Is.EqualTo(L1));
        w.C.ClearHeldPrefix();
        Assert.That(w.C.HeldPrefix, Is.EqualTo(0), "ClearHeldPrefix clears heldPrefix");
        Assert.That(w.C.OnPadKeys(0, 0), Is.False);
        Assert.That(w.Model.Keys.GetKeyAction(L1), Is.EqualTo(0L));

        // onResetHotKey drops HeldPrefix
        Assert.That(w.C.OnPadKeys(L1, 0), Is.False);
        Assert.That(w.C.HeldPrefix, Is.EqualTo(L1));
        w.C.OnCallback("onResetHotKey", Array.Empty<object>());
        Assert.That(w.C.HeldPrefix, Is.EqualTo(0), "onResetHotKey clears heldPrefix");
    }

    /// <summary>FindActiveComboPrefixKey(0) and FindActiveKey(0) over the pad (IsKeyDownGated with the shoulder rule), and
    /// FUN_141430cb0's list.</summary>
    [Test]
    [GameData]
    public void ThePadsActiveKeyFollowsTheClientsGatedTest()
    {
        const int L1 = GamePadKeys.L1, L2 = GamePadKeys.L2, R1 = GamePadKeys.R1;
        var keys = new KeyTable(Packs(), "en");
        var held = new HashSet<int>();
        Func<int, bool> down = held.Contains;
        Assert.That(KeyTable.FindActiveComboPrefixKey(down), Is.EqualTo(0));
        Assert.That(keys.FindActivePadKey(down), Is.EqualTo(0));

        held.Add(GamePadKeys.South);
        Assert.That(keys.FindActivePadKey(down), Is.EqualTo(GamePadKeys.South));
        held.Add(L2);
        held.Add(R1);
        Assert.That(KeyTable.FindActiveComboPrefixKey(down), Is.EqualTo(L2), "the first held of 0x96..0x99");
        Assert.That(keys.FindActivePadKey(down), Is.EqualTo(KeyTable.MakeCombineKey(R1, GamePadKeys.South, 0xf0)), "the highest combine key");
        held.Remove(GamePadKeys.South);
        Assert.That(keys.FindActivePadKey(down), Is.EqualTo(0), "an unbound shoulder is not down by itself");
        keys.SetBinding(L2, 2, 0x7a121, 0, 2);
        Assert.That(keys.FindActivePadKey(down), Is.EqualTo(L2), "the first held shoulder, bound");
        keys.SetBinding(L2, 2, 0xc3501, 0, 2);
        Assert.That(keys.FindActivePadKey(down), Is.EqualTo(0), "bound to an m_1e0 action");
        keys.SetBinding(R1, 2, 0x7a122, 0, 2);
        Assert.That(keys.FindActivePadKey(down), Is.EqualTo(0), "only the first held shoulder counts");

        Assert.That(KeyTable.IsShoulderPadCombo(KeyTable.MakeCombineKey(L1, GamePadKeys.DpadLeft, 0xf0)), Is.True);
        Assert.That(KeyTable.IsShoulderPadCombo(KeyTable.MakeCombineKey(GamePadKeys.R2, GamePadKeys.East, 0xf0)), Is.True);
        Assert.That(KeyTable.IsShoulderPadCombo(KeyTable.MakeCombineKey(L1, GamePadKeys.Start, 0xf0)), Is.False);
        Assert.That(KeyTable.IsShoulderPadCombo(KeyTable.MakeCombineKey(L1, 0xa3, 0xf1)), Is.False);
        Assert.That(KeyTable.IsShoulderPadCombo(GamePadKeys.DpadLeft), Is.False);
        for (int k = 0; k <= 0x20; k++)
            if (GamePadKeys.KeyOfButton(k) is var key and not 0) Assert.That(GamePadKeys.ButtonOfKey(key), Is.EqualTo(k));
    }

    /// <summary>UISkillCompactControlDialog::FUN_140fa2180 (uiskillcompactcontroldialog.cpp:824-827) calls FUN_140d01340
    /// (ASTextFieldEx::SetVerticalAlign, astextfieldex.cpp:16-65) on m_hotKey.textField: "top" (1) for keys &gt; 0x91 and
    /// "center" (2) otherwise.</summary>
    [Test]
    [GameData]
    public void ShowHotKeySetsVerticalAlignTopForKeysAbove0x91ElseCenter()
    {
        var w = Load();
        w.Model.Keys.SetBinding(0x1e, 2, SkillCompactControlController.FirstTabKeyAction, 0, 0);
        w.Model.Keys.SetBinding(GamePadKeys.South, 2, SkillCompactControlController.FirstTabKeyAction, 0, 2);

        w.C.KeySet = 0;
        w.C.OnSkillMacro(Tabs(new SkillMacroTab("a", SkillCompactControlController.FirstTabKeyAction, new[] { 1 })));
        var tf = w.H.Get(w.H.Child("m_hotKey"), "textField") as Ms2.Avm2.Flash.AsTextField;
        Assert.That(tf, Is.Not.Null, "m_hotKey exposes textField");
        Assert.That(tf.VerticalAlign, Is.EqualTo("center"), "keyboard key <= 0x91 aligns center");

        w.C.KeySet = 2;
        w.C.OnSkillMacro(Tabs(new SkillMacroTab("a", SkillCompactControlController.FirstTabKeyAction, new[] { 1 })));
        Assert.That(tf.VerticalAlign, Is.EqualTo("top"), "gamepad key > 0x91 aligns top");

        // a wheel key (port extension, ids 0xb3..0xb8 past 0x91) is a text name: center, like the keyboard keys
        w.C.KeySet = 0;
        w.Model.Keys.SetBinding(0x1e, 2, 0, 0, 0);
        w.Model.Keys.SetBinding(Ms2.Formats.Options.WheelKeys.FirstId, 2, SkillCompactControlController.FirstTabKeyAction, 0, 0);
        w.C.OnSkillMacro(Tabs(new SkillMacroTab("a", SkillCompactControlController.FirstTabKeyAction, new[] { 1 })));
        Assert.That(w.H.Get(w.H.Child("m_hotKey"), "label"), Is.EqualTo("Ctrl+Wheel Up"), "the hot key field shows the wheel key's full name");
        Assert.That(tf.VerticalAlign, Is.EqualTo("center"), "a wheel key > 0x91 aligns center");
    }
}
