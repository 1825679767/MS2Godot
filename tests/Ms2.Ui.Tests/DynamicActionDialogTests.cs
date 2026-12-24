using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>UIDynamicActionDialog (uidynamicactiondialog.cpp) on its movie uidynamicaction (needs MS2_DATA): the list
/// build FUN_14192c6b0 / FUN_14192ca70 / FUN_14192d100, the filters and the favorite toggle.</summary>
[DataFixture]
public class DynamicActionDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    const int Emotion = DynamicActionDialogController.DynamicActionMainType;

    sealed class Rig
    {
        public readonly EmotionList List = new();
        public readonly Dictionary<uint, SkillData> Skills = new();
        public readonly Dictionary<uint, string> Names = new();
        public readonly Dictionary<uint, string[]> Reserved = new();
        public readonly List<IOutPacket> Sent = new();
        public DynamicActionDialogController C;
        public int Builds;
        public KeyTable Keys = KeyTable.CreateEmpty();
        public readonly List<MessageBoxData> Boxes = new();

        public void Skill(uint id, int mainType = Emotion) => Skills[id] = new SkillData { Id = id, MainType = mainType, Icon = $"icon{id}.png" };
    }

    static void Data()
    {
        var d = DataSets.Dir();
        packs ??= TestData.Packs(d);
        src ??= TestData.Movies(packs);
        tables ??= GameTables.Shared(packs, "en");
    }

    static Rig Load(Action<Rig> setup, Action<DynamicActionDialogController> more = null)
    {
        Data();
        var r = new Rig();
        setup(r);
        var c = r.C = new DynamicActionDialogController(r.List)
        {
            Skill = id => r.Skills.TryGetValue(id, out var s) ? s : null,
            ActionName = id => r.Names.TryGetValue(id, out var n) ? n : "",
            Reserved = id => r.Reserved.TryGetValue(id, out var k) ? k : null,
            ActionKeyName = _ => "",
            Now = () => 1000,
            Send = r.Sent.Add,
            ShowBox = r.Boxes.Add,
        };
        more?.Invoke(c);
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, new UiModel(tables) { Keys = r.Keys });
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) p.Tick();
        return r;
    }

    static EmoteEntry E(int id, bool perm = false, long sort = 0, bool fav = false, ushort lv = 1) => new(id, lv, perm, 0, sort, fav);

    static List<uint> Ids(DynamicActionDialogController c) =>
        c.Actions.OfType<Dictionary<string, object>>().Select(a => (uint)a["id"]).ToList();

    static int Cells(DynamicActionDialogController c) => c.Actions.Count;

    static double ListLength(DynamicActionDialogController c)
    {
        var h = c.Host;
        return Rt.ToNumber(h.Get(h.Get(h.Child("m_list"), "dataProvider"), "length"));
    }

    [Test]
    [GameData]
    public void TheDefaultOrderIsPermanentFirstAndOnSortReversesIt()
    {
        // FUN_14192ca70 (Unk_EmotionGreater = the 0x141764410 body): permanent by id, then the others by sort time;
        // FUN_14192d100 (Unk_EmotionLess = the 0x141764570 body): the others by sort time descending, then permanent by id
        // descending
        var r = Load(r =>
        {
            foreach (uint id in new uint[] { 10, 11, 12, 13 }) r.Skill(id);
            r.List.Apply(new EmoteMessage.List(new[] { E(12, sort: 5), E(11, perm: true), E(13, sort: 3), E(10, perm: true) }), 0);
        });
        Assert.That(Ids(r.C), Is.EqualTo(new uint[] { 10, 11, 13, 12 }));
        Assert.That(ListLength(r.C), Is.EqualTo(DynamicActionDialogController.GridMinimum));     // the movie got the padded array
        r.C.OnCallback("onSort", new object[] { true });
        Assert.That(r.C.SortFlag, Is.True);
        Assert.That(Ids(r.C), Is.EqualTo(new uint[] { 12, 13, 11, 10 }));
    }

    /// <summary>The GMS2 client's list (@0x140d3f330): the order the emotions were learnt in, isLocked for a skill the skill system refuses
    /// now, asked anew at each list, rows of 5 with at least 15 cells.</summary>
    [Test]
    [GameData]
    public void TheGms2ListKeepsTheOrderLearntAndLocksWhatCannotBeUsed()
    {
        var refused = new HashSet<uint> { 11 };
        var r = Load(r =>
        {
            foreach (uint id in new uint[] { 10, 11, 12, 13 }) r.Skill(id);
            r.List.Apply(new EmoteMessage.List(new[] { E(12, sort: 5), E(11, perm: true), E(13, sort: 3), E(10, perm: true) }), 0);
        }, c => { c.IsGms2 = true; c.LockedNow = () => refused.Contains; });
        uint[] Locked() => r.C.Actions.OfType<Dictionary<string, object>>().Where(a => (int)a["isLocked"] == 1).Select(a => (uint)a["id"]).ToArray();
        Assert.That(Ids(r.C), Is.EqualTo(new uint[] { 12, 11, 13, 10 }));
        Assert.That(Locked(), Is.EqualTo(new uint[] { 11 }));
        Assert.That(Cells(r.C), Is.EqualTo(15));
        refused.Clear(); refused.Add(13);
        r.C.Refresh();
        Assert.That(Locked(), Is.EqualTo(new uint[] { 13 }));
        List<object> Padded(int n) { var l = new List<object>(new object[n]); DynamicActionDialogController.PadEntriesToGrid(l, true); return l; }
        Assert.That(new[] { 0, 15, 16, 20, 21 }.Select(n => Padded(n).Count), Is.EqualTo(new[] { 15, 15, 20, 20, 25 }));
    }

    [Test]
    [GameData]
    public void OnlyMainTypeFourteenWithSkillDataIsListed()
    {
        // FUN_14192c6b0: GetSkillData null or GetMainType() != 0xe is skipped
        var r = Load(r =>
        {
            r.Skill(1); r.Skill(2, mainType: 15);
            r.List.Apply(new EmoteMessage.List(new[] { E(1), E(2), E(3) }), 0);
        });
        Assert.That(Ids(r.C), Is.EqualTo(new uint[] { 1 }));
        Assert.That(r.C.ListedCount, Is.EqualTo(1));
        var row = (Dictionary<string, object>)r.C.Actions[0];
        Assert.That(row["iconPath"], Is.EqualTo("icon1.png"));
        Assert.That(row["isLocked"], Is.EqualTo(0));
        Assert.That(row["isNew"], Is.EqualTo(0));
    }

    [Test]
    [GameData]
    public void PaddingFillsTwentyFourThenWholeRowsOfSix()
    {
        // PadEntriesToGrid (@0x14192d960): max(ceil(n / 6.0f) * 6, 0x18)
        var r = Load(r =>
        {
            var entries = new List<EmoteEntry>();
            for (uint id = 1; id <= 25; id++) { r.Skill(id); entries.Add(E((int)id, sort: id)); }
            r.List.Apply(new EmoteMessage.List(entries), 0);
        });
        Assert.That(Ids(r.C), Has.Count.EqualTo(25));
        Assert.That(Cells(r.C), Is.EqualTo(30));
        Assert.That(r.C.Actions.Skip(25), Is.All.Null);
        var l = new List<object>();
        DynamicActionDialogController.PadEntriesToGrid(l);
        Assert.That(l, Has.Count.EqualTo(24));
    }

    [Test]
    [GameData]
    public void FavoriteSortKeepsOnlyFavorites()
    {
        var r = Load(r =>
        {
            r.Skill(1); r.Skill(2);
            r.List.Apply(new EmoteMessage.List(new[] { E(1, fav: true), E(2) }), 0);
        });
        Assert.That(Ids(r.C), Is.EqualTo(new uint[] { 1, 2 }));
        r.C.OnCallback("onFavoriteSort", new object[] { true });
        Assert.That(Ids(r.C), Is.EqualTo(new uint[] { 1 }));
        Assert.That(Cells(r.C), Is.EqualTo(24));
    }

    [Test]
    [GameData]
    public void OnSelectEmotionUsesTheSkillUnlessInCubeModeOrWithoutThePlayer()
    {
        // vfunc_28 onSelectEmotion (uidynamicactiondialog.cpp:311-318) -> UseAction (:449-457) -> MyPC::FUN_141525480(id, 0)
        var r = Load(r =>
        {
            r.Skill(1); r.Skill(2);
            r.List.Apply(new EmoteMessage.List(new[] { E(1), E(2) }), 0);
        });
        var used = new List<uint>();
        bool cube = false, player = true;
        r.C.UseSkill = used.Add;
        r.C.InCubeMode = () => cube;
        r.C.HasPlayer = () => player;
        r.C.OnCallback("onSelectEmotion", new object[] { 0u });
        Assert.That(used, Is.Empty, "id 0: nothing");
        r.C.OnCallback("onSelectEmotion", new object[] { 2u });
        Assert.That(used, Is.EqualTo(new uint[] { 2 }));
        r.C.OnCallback("onSelectEmotion", new object[] { 9u });
        Assert.That(used, Is.EqualTo(new uint[] { 2, 9 }), "UseAction does not check the list (the cast's own checks do)");
        cube = true;
        r.C.OnCallback("onSelectEmotion", new object[] { 1u });
        cube = false; player = false;
        r.C.OnCallback("onSelectEmotion", new object[] { 1u });
        Assert.That(used, Is.EqualTo(new uint[] { 2, 9 }));
        Assert.That(r.Sent, Is.Empty, "the dialog itself sends nothing");
    }

    [Test]
    [GameData]
    public void OnShiftRClickPreviewsTheActionNotUsesIt()
    {
        // vfunc_28 onShiftRClick (uidynamicactiondialog.cpp:336-343) -> PreviewAction (:473-481): PopUInt, 0 ignored, no
        // list or player check here (the preview dialog's FUN_140e93e70 has its own)
        var r = Load(r =>
        {
            r.Skill(1); r.Skill(2);
            r.List.Apply(new EmoteMessage.List(new[] { E(1), E(2) }), 0);
        });
        var previewed = new List<uint>();
        var used = new List<uint>();
        r.C.PreviewAction = previewed.Add;
        r.C.UseSkill = used.Add;
        r.C.OnCallback("onShiftRClick", new object[] { 0u });
        r.C.OnCallback("onShiftRClick", System.Array.Empty<object>());
        Assert.That(previewed, Is.Empty, "id 0 or no argument: nothing");
        r.C.OnCallback("onShiftRClick", new object[] { 2u });
        Assert.That(previewed, Is.EqualTo(new uint[] { 2 }));
        Assert.That(used, Is.Empty, "a preview casts nothing");
        Assert.That(r.Sent, Is.Empty);
    }

    [Test]
    [GameData]
    public void AShiftRightClickOnACellPreviewsItThroughTheMovie()
    {
        // the movie's OnRightClick sends onShiftRClick when the right click's shiftKey is set; the event carries the
        // keyboard state's Shift (GenerateMouseEvents, KeyboardState::GetKeyModifiers @0x14261ae30) through main.gfx's
        // right-button relay. The player used to leave shiftKey false, so no right click on a cell opened the preview.
        var r = Load(r =>
        {
            r.Skill(1); r.Skill(2);
            r.List.Apply(new EmoteMessage.List(new[] { E(1), E(2) }), 0);
        });
        var previewed = new List<uint>();
        r.C.PreviewAction = previewed.Add;
        var h = r.C.Host;
        var p = h.Player;
        var cell = h.Invoke(h.Child("m_list"), "getRendererAt", 0) as AsDisplayObject;
        Assert.That(cell, Is.Not.Null, "the list's first renderer");
        // the cell has doubleClickEnabled, so a second release at the same pixel within DoubleClickMs is a doubleClick
        // (sfr_as3_17.cpp:7140), not a click: the test clock moves past that window between the two clicks
        double now = 1000;
        p.Clock = () => now;
        var (x, y) = cell.LocalToGlobal(10, 10);
        p.MouseMove(x, y);
        p.MouseButton(true, Player.RightButton);
        p.MouseButton(false, Player.RightButton);
        Assert.That(previewed, Is.Empty, "a right click without Shift");
        now += Player.DoubleClickMs + 1;
        p.Key(16, 0, true, shift: true);
        p.MouseButton(true, Player.RightButton);
        p.MouseButton(false, Player.RightButton);
        p.Key(16, 0, false);
        Assert.That(previewed, Has.Count.EqualTo(1), "shift + right click: " + string.Join("; ", p.RT.Errors));
        Assert.That(previewed[0], Is.EqualTo(((Dictionary<string, object>)r.C.Actions[0])["id"]));
    }

    [Test]
    [GameData]
    public void OnFavoriteSetsTheEntrySendsModeFourAndRefreshesOnlyWhenFavoriteOnly()
    {
        // vfunc_28 onFavorite (uidynamicactiondialog.cpp:356-374)
        var r = Load(r =>
        {
            r.Skill(1); r.Skill(2);
            r.List.Apply(new EmoteMessage.List(new[] { E(1, lv: 3), E(2) }), 0);
        });
        r.C.OnCallback("onFavorite", new object[] { 9u, true });          // not listed: nothing
        r.C.OnCallback("onFavorite", new object[] { 0u, true });          // id 0: nothing
        Assert.That(r.Sent, Is.Empty);
        r.C.OnCallback("onFavorite", new object[] { 1u, true });
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { new EmoteFavoriteRequest(1, 3, true) }));
        Assert.That(r.List.All.First(e => e.Id == 1).Entry.Favorite, Is.True);       // set before any answer
        Assert.That(((Dictionary<string, object>)r.C.Actions[0])["isFavorite"], Is.False);   // m_1b1 off: no rebuild
        r.C.OnCallback("onFavoriteSort", new object[] { true });
        Assert.That(Ids(r.C), Is.EqualTo(new uint[] { 1 }));
        r.C.OnCallback("onFavorite", new object[] { 1u, false });
        Assert.That(r.Sent[^1], Is.EqualTo(new EmoteFavoriteRequest(1, 3, false)));
        Assert.That(Ids(r.C), Is.Empty);                                    // m_1b1 on: rebuilt
    }

    [Test]
    [GameData]
    public void SearchMatchesNameOrKeywordAndSlashMatchesNothing()
    {
        // FUN_14192ca70's search: "/" skips all; else the name (CStringW::Find) or a word of GetActionKeywords
        var r = Load(r =>
        {
            r.Skill(1); r.Skill(2); r.Skill(3);
            r.Names[1] = "abc"; r.Names[2] = "xyz"; r.Names[3] = "qqq";
            r.Reserved[2] = new[] { "/wave", "/hi" };
            r.List.Apply(new EmoteMessage.List(new[] { E(1, sort: 1), E(2, sort: 2), E(3, sort: 3) }), 0);
        });
        r.C.OnCallback("onSearch", new object[] { "b" });
        Assert.That(Ids(r.C), Is.EqualTo(new uint[] { 1 }));
        r.C.OnCallback("onSearch", new object[] { "av" });
        Assert.That(Ids(r.C), Is.EqualTo(new uint[] { 2 }));
        r.C.OnCallback("onSearch", new object[] { "/h" });
        Assert.That(Ids(r.C), Is.EqualTo(new uint[] { 2 }));
        r.C.OnCallback("onSearch", new object[] { "/" });
        Assert.That(Ids(r.C), Is.Empty);
        Assert.That(Cells(r.C), Is.EqualTo(24));
        r.C.OnCallback("onSearch", new object[] { "B" });                  // case-sensitive Find
        Assert.That(Ids(r.C), Is.Empty);
        r.C.OnCallback("onSearch", new object[] { "" });
        Assert.That(Ids(r.C), Has.Count.EqualTo(3));
        Assert.That(r.C.ActionKeywords(2), Is.EqualTo("/wave /hi"));
        Assert.That(r.C.ActionKeywords(1), Is.EqualTo(""));
    }

    [Test]
    [GameData]
    public void ASearchTextEqualWithoutCaseDoesNotRebuild()
    {
        // SetSearchText (@0x14192d790): CompareNoCase equal returns
        var r = Load(r =>
        {
            r.Skill(1); r.Names[1] = "abc";
            r.List.Apply(new EmoteMessage.List(new[] { E(1) }), 0);
        });
        r.C.SetSearchText("a");
        Assert.That(Ids(r.C), Is.EqualTo(new uint[] { 1 }));
        r.C.SetSearchText("A");
        Assert.That(r.C.SearchText, Is.EqualTo("a"));
        Assert.That(Ids(r.C), Is.EqualTo(new uint[] { 1 }));
    }

    [Test]
    [GameData]
    public void ALearnedEmotionRefreshesAndIsFocused()
    {
        // NotifyLearnEmotion -> FUN_14192c630 -> FUN_14192c6b0; a new one is focused (setFocusByEmotion)
        var r = Load(r =>
        {
            r.Skill(1); r.Skill(2);
            r.List.Apply(new EmoteMessage.List(new[] { E(1) }), 0);
        });
        Assert.That(r.C.FocusId, Is.EqualTo(0u));
        r.List.Apply(new EmoteMessage.Learn(E(2, sort: 9)), 0);
        Assert.That(Ids(r.C), Is.EqualTo(new uint[] { 1, 2 }));
        Assert.That(r.C.FocusId, Is.EqualTo(2u));
        Assert.That(((Dictionary<string, object>)r.C.Actions[1])["isNew"], Is.EqualTo(1));
        r.C.Close();                                                        // vfunc_67: ClearNew
        Assert.That(r.List.All.All(e => !e.IsNew), Is.True);
        Assert.That(r.C.ListedCount, Is.EqualTo(0));
    }

    [Test]
    [GameData]
    public void OpenedResetsTheFilters()
    {
        // vfunc_65 (@0x14192ad70): m_1b8 emptied, m_1b0 = m_1b1 = false
        var r = Load(r => { r.Skill(1); r.List.Apply(new EmoteMessage.List(new[] { E(1) }), 0); });
        r.C.OnCallback("onSort", new object[] { true });
        r.C.OnCallback("onFavoriteSort", new object[] { true });
        r.C.SetSearchText("x");
        r.C.Opened();
        Assert.That(r.C.SortFlag || r.C.FavoriteOnly, Is.False);
        Assert.That(r.C.SearchText, Is.Empty);
    }

    [Test]
    [GameData]
    public void DynamicActionRowsHaveSlashPrefixedReservedPaths()
    {
        // CDynamicActionData::Load (@0x140347180): each "|" part of "reserved" as "/part"; Find gives null for no row
        Data();
        string entry = packs.List("Xml").FirstOrDefault(n => n.StartsWith("string/", StringComparison.OrdinalIgnoreCase)
            && n.EndsWith("/kordynamicaction.xml", StringComparison.OrdinalIgnoreCase));
        if (entry == null) Assert.Ignore("no kordynamicaction.xml in this data");
        var ids = System.Xml.Linq.XDocument.Parse(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", entry)))
            .Root!.Elements("key").Select(e => (string)e.Attribute("skillID")).Where(v => uint.TryParse(v, out _))
            .Select(uint.Parse).Distinct().ToList();
        Assert.That(ids, Is.Not.Empty);
        int rows = 0, paths = 0;
        foreach (uint id in ids)
        {
            var reserved = tables.DynamicActionReserved(id);
            if (reserved == null) continue;
            rows++;
            paths += reserved.Count;
            Assert.That(reserved, Is.All.StartsWith("/"));
            Assert.That(reserved, Is.All.Not.EqualTo("/"));
            Assert.That(reserved, Is.All.Not.Contains("|"));
        }
        Assert.That(rows, Is.GreaterThan(0));
        Assert.That(paths, Is.GreaterThan(0));
        Assert.That(tables.DynamicActionReserved(0), Is.Null);
    }

    /// <summary>Three emotion (skill) ids with a name in the skill name table: the client names an action id through
    /// FUN_1418125b0, which reads table 4 for these, so a key can be bound to them.</summary>
    static uint[] EmotionActions(KeyTable keys)
    {
        var ids = Enumerable.Range(90200001, 1000).Select(i => (uint)i)
            .Where(i => keys.ActionName(i) != "" && tables.Skills.GetSkillData(i)?.MainType == Emotion).Take(3).ToArray();
        Assert.That(ids, Has.Length.EqualTo(3), "emotion ids with a skill name");
        return ids;
    }

    static int[] FreeKeys(KeyTable keys) =>
        Enumerable.Range(0x02, 0x80).Where(k => KeyTable.IsKeyRebindable(k) && keys.GetKeyAction(k) == 0).Take(3).ToArray();

    sealed class KeyRig
    {
        public Rig R;
        public uint A, B;
        public int Own, Free, Used;
        public KeyTable Keys => R.Keys;
    }

    /// <summary>The focused emotion A on its own key, another emotion B on a used key, both listed.</summary>
    static KeyRig LoadKeys(bool listB = true)
    {
        var k = new KeyRig();
        k.R = Load(r =>
        {
            r.Keys = new KeyTable(packs, "en");
            var ids = EmotionActions(r.Keys);
            var free = FreeKeys(r.Keys);
            k.A = ids[0]; k.B = ids[1];
            k.Own = free[0]; k.Free = free[1]; k.Used = free[2];
            Assert.That(r.Keys.SetKeyBindingAndSync(k.Own, 2, k.A, 0, 0), Is.True, "an emotion id binds (its name is in the skill name table)");
            Assert.That(r.Keys.SetKeyBindingAndSync(k.Used, 2, k.B, 0, 0), Is.True);
            r.Skill(k.A); r.Skill(k.B);
            r.List.Apply(new EmoteMessage.List(new[] { E((int)k.A, perm: true), E((int)k.B, perm: true) }), 0);
        });
        return k;
    }

    [Test]
    [GameData]
    public void FocusInFreesTheKeyAndTheNextFreeKeyIsBound()
    {
        // vfunc_28 onFocusIn (:319-331): FUN_14192df00(key, 0) unbinds the action's key; vfunc_13 (:231-257) binds the next
        // free key to it through SetKeyBindingAndSync(key, 2, action, 0, 0)
        var k = LoadKeys();
        Assert.That(k.R.C.CapturingKey, Is.False);
        k.R.C.OnCallback("onFocusIn", new object[] { k.A });
        Assert.That(k.Keys.GetKeyAction(k.Own), Is.EqualTo(0), "the focused action's key is taken off");
        Assert.That(k.R.C.CapturingKey, Is.True);
        Assert.That(k.R.C.OnKey(k.Free), Is.True);
        Assert.That(k.Keys.GetKeyAction(k.Free), Is.EqualTo((long)k.A));
        Assert.That(k.R.C.CapturingKey, Is.False, "m_178 is cleared once the key took");
        Assert.That(k.R.Boxes, Is.Empty);
    }

    [Test]
    [GameData]
    public void AFixedKeyShowsTheNoticeAndDropsTheBind()
    {
        // vfunc_13 :258-261: IsKeyRebindable false -> m_178.Clear and box 0x84c
        var k = LoadKeys();
        k.R.C.OnCallback("onFocusIn", new object[] { k.A });
        Assert.That(k.R.C.OnKey(0x1c), Is.True);
        Assert.That(k.R.Boxes.Single().Msg, Is.EqualTo(MessageBoxData.Common(0x84c)));
        Assert.That(k.R.C.CapturingKey, Is.False);
        Assert.That(k.R.C.OnKey(k.Free), Is.False, "nothing is being bound any more");
    }

    [Test]
    [GameData]
    public void EscapeWhileBindingIsLeftToTheWindowClose()
    {
        // vfunc_13 :214: UIDialog::vfunc_13 runs before the bind and closes the window on Escape (uidialog.cpp:848-851)
        var k = LoadKeys();
        k.R.C.OnCallback("onFocusIn", new object[] { k.A });
        Assert.That(k.R.C.OnKey(1), Is.False, "Escape goes on to the dialog close");
        Assert.That(k.R.Boxes, Is.Empty);
        Assert.That(k.R.C.CapturingKey, Is.True);
    }

    [Test]
    [GameData]
    public void AUsedKeyAsksAndOkTakesItWhileCancelGivesTheOldKeyBack()
    {
        // vfunc_13 :240-252 (box 0x84f with the other action's name), OnMessage :155-172
        var k = LoadKeys();
        k.R.C.OnCallback("onFocusIn", new object[] { k.A });
        Assert.That(k.R.C.OnKey(k.Used), Is.True);
        Assert.That(k.R.Boxes.Single().Type, Is.EqualTo(1), "box 0x84f asks (OK / cancel); the common strings are not loaded here");
        Assert.That(k.R.Boxes.Single().Listener, Is.SameAs(k.R.C));
        Assert.That(k.R.C.CapturingKey, Is.False, "the box is up: keys are not read (m_178.m_0)");
        Assert.That(k.R.C.OnKey(k.Free), Is.False);
        Assert.That(k.Keys.GetKeyAction(k.Used), Is.EqualTo((long)k.B), "nothing changed before the answer");
        k.R.C.OnMessageBox(null, 0, "");
        Assert.That(k.Keys.GetKeyAction(k.Used), Is.EqualTo((long)k.A), "OK: the used key goes to the focused action");

        var c = LoadKeys();
        c.R.C.OnCallback("onFocusIn", new object[] { c.A });
        c.R.C.OnKey(c.Used);
        c.R.C.OnMessageBox(null, 1, "");
        Assert.That(c.Keys.GetKeyAction(c.Used), Is.EqualTo((long)c.B), "cancel: the used key stays");
        Assert.That(c.Keys.GetKeyAction(c.Own), Is.EqualTo((long)c.A), "cancel: the focused action has its old key again");
    }

    [Test]
    [GameData]
    public void FocusOutDropsTheBindOnlyWhileNoBoxIsUp()
    {
        // vfunc_28 onFocusOut (:332-335): m_178.m_0 == 0 -> Clear
        var k = LoadKeys();
        k.R.C.OnCallback("onFocusIn", new object[] { k.A });
        k.R.C.OnCallback("onFocusOut", Array.Empty<object>());
        Assert.That(k.R.C.CapturingKey, Is.False);
        k.R.C.OnCallback("onFocusIn", new object[] { k.A });
        k.R.C.OnKey(k.Used);
        k.R.C.OnCallback("onFocusOut", Array.Empty<object>());
        k.R.C.OnMessageBox(null, 0, "");
        Assert.That(k.Keys.GetKeyAction(k.Used), Is.EqualTo((long)k.A), "the box answer still reached the bind");
        k.R.C.OnCallback("onFocusIn", new object[] { 0u });
        Assert.That(k.R.C.CapturingKey, Is.False, "an action id 0 is ignored");
    }

    [Test]
    [GameData]
    public void EnterKeyInSearchInputCommitsSearchAndShiftsFocus()
    {
        DataSets.IgnoreWhenKmsSlotHoldsGms2Data("the GMS2 uidynamicaction movie has no m_inputSearch box");
        // UIDynamicActionDialog::vfunc_13 @0x14192b520 (uidynamicactiondialog.cpp:210-226)
        var r = Load(r =>
        {
            r.Skill(1); r.Skill(2);
            r.Names[1] = "Dance"; r.Names[2] = "Wave";
            r.List.Apply(new EmoteMessage.List(new[] { E(1), E(2) }), 0);
        });
        r.C.Model.TopLayer = r.C.Host.Id;
        var input = r.C.Host.Child("m_inputSearch") ?? r.C.Host.FindNamed("m_inputSearch");
        if (input == null)
        {
            // GMS2 uidynamicaction predates the search box; EnterKey safely returns false (m_1a0 == 0 check)
            Assert.That(DataSets.Var, Is.EqualTo("MS2_GMS2_DATA"), "KMS uidynamicaction must have m_inputSearch");
            Assert.That(r.C.EnterKey(), Is.False);
            Assert.That(Ids(r.C), Is.EqualTo(new uint[] { 1, 2 }));
            return;
        }
        r.C.Host.Set(input, "text", "Wave");
        r.C.Host.Set(input, "focused", false);
        Assert.That(r.C.EnterKey(), Is.False, "unfocused input ignores Enter");
        Assert.That(Ids(r.C), Is.EqualTo(new uint[] { 1, 2 }));

        r.C.Host.Set(input, "focused", true);
        r.C.Model.TopLayer = "other";
        Assert.That(r.C.EnterKey(), Is.False, "non-top dialog ignores Enter");

        r.C.Model.TopLayer = r.C.Host.Id;
        Assert.That(r.C.EnterKey(), Is.True, "focused input on top dialog commits search");
        Assert.That(r.C.SearchText, Is.EqualTo("Wave"));
        Assert.That(Ids(r.C), Is.EqualTo(new uint[] { 2 }));
        Assert.That(Rt.ToBoolean(r.C.Host.Get(input, "focused")), Is.False, "input unfocused after Enter");
    }

    [Test]
    [GameData]
    public void HoverTooltipSetsKeywordsClearsPutonAndFormatsExpiryPeriod()
    {
        // UIDynamicActionDialog::vfunc_49 @0x14192bb30 (uidynamicactiondialog.cpp:270-303)
        Data();
        uint realSkill = tables.Skills.Skills.Values.First(s => s.MainType == Emotion && tables.DynamicActionReserved(s.Id) != null).Id;
        long futureExpire = 2_000_000_000L;
        long pastExpire = 500L;
        var r = Load(r =>
        {
            r.Skills[realSkill] = tables.Skills.GetSkillData(realSkill);
            r.Reserved[realSkill] = tables.DynamicActionReserved(realSkill).ToArray();
            r.List.Apply(new EmoteMessage.List(new[] { new EmoteEntry((int)realSkill, 1, false, futureExpire, 0, false) }), 0);
        });
        // Unlisted / unknown action returns null
        Assert.That(r.C.GetTooltip(new object[] { 999999999u }), Is.Null);
        r.C.HasPlayer = () => false;
        Assert.That(r.C.GetTooltip(new object[] { realSkill }), Is.Null, "no local player returns null");
        r.C.HasPlayer = () => true;

        var tip = r.C.GetTooltip(new object[] { realSkill });
        Assert.That(tip, Is.Not.Null);
        Assert.That(tip["tooltip"], Is.EqualTo("export_common_tooltip_kindsSkill"));
        Assert.That(tip["enablePuton"], Is.EqualTo(""));
        var stat = (Dictionary<string, object>)tip["statDescription"];
        Assert.That(stat["type"], Is.EqualTo(1));
        Assert.That(stat["level"], Is.EqualTo(""));
        Assert.That(stat["cooltime"], Is.EqualTo(r.C.ActionKeywords(realSkill)));
        Assert.That(tip.ContainsKey("skillPeriod"), Is.True);
        var tm = Ms2.Net.MsTime.LocalTm(futureExpire);
        Assert.That(tip["skillPeriod"], Is.EqualTo(Ms2.Quest.ClientFormat.Format(tables.Common(0xb8), tm.Year, tm.Month, tm.Day, tm.Hour, tm.Minute)));

        // Expired emotion uses 0xb9
        r.C.Now = () => futureExpire + 100;
        var tipExpired = r.C.GetTooltip(new object[] { realSkill });
        Assert.That(tipExpired["skillPeriod"], Is.EqualTo(Ms2.Quest.ClientFormat.Format(tables.Common(0xb9), tm.Year, tm.Month, tm.Day, tm.Hour, tm.Minute)));

        // Permanent (expire == 0) omits skillPeriod
        r.List.Apply(new EmoteMessage.List(new[] { new EmoteEntry((int)realSkill, 1, true, 0, 0, false) }), 0);
        r.C.Now = () => pastExpire;
        r.C.Refresh();
        var tipPerm = r.C.GetTooltip(new object[] { realSkill });
        Assert.That(tipPerm, Is.Not.Null);
        Assert.That(tipPerm.ContainsKey("skillPeriod"), Is.False);
    }
}
