using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

[DataFixture]
public class PlayInstrumentDialogTests
{
    static readonly PerDataSet<(PackSet, MovieSource)> dataBySet = new();

    static (PackSet, MovieSource) Data(string set)
    {
        if (dataBySet.Value.Item1 == null)
        {
            var p = TestData.Packs(DataSets.Dir());
            dataBySet.Value = (p, TestData.Movies(p));
        }
        return dataBySet.Value;
    }

    static IEnumerable<TestCaseData> Sets()
    {
        yield return DataSets.Name != "gms2" ? new TestCaseData("restore").SetName("Restore") : new TestCaseData("gms2").SetName("Gms2");
    }

    const long InstrumentUid = 900, ScoreUidA = 901, ScoreUidB = 902;
    const int InstrumentId = 1;

    sealed class Rig
    {
        public UiHost Host;
        public PlayInstrumentDialogController C;
        public InstrumentManager M;
        public readonly List<IOutPacket> Sent = new();
        public readonly List<string> Boxes = new();
        public readonly List<MessageBoxData> CloseBoxes = new();
        public readonly Dictionary<long, Item> Items = new();
        public object Child(string n, object parent = null) => Host.Child(n, parent);
        public string Text(object o) => Rt.ToString(Host.Get(o, "text"));
        public void Settle() { for (int i = 0; i < 60; i++) Host.Player.Tick(); }
        public byte[] Bytes(IOutPacket p) { var w = new Maple2.PacketLib.Tools.ByteWriter(); p.Write(w); return w.ToArray(); }
        public List<byte> Modes() { var l = new List<byte>(); foreach (var p in Sent) l.Add(Bytes(p)[0]); return l; }
        public readonly List<int> InventoryTabs = new();
        public int Now = 1000;
    }

    sealed class MemoryFolder : ICharacterFolder
    {
        public readonly Dictionary<string, string> Files = new();
        public string Read(string file) => Files.TryGetValue(file, out var t) ? t : null;
        public void Write(string file, string text) => Files[file] = text;
    }

    /// <summary>The movie's drag sends the bag slot's binding name; the rig's bag holds item uid u at "InventoryDialog.u".</summary>
    static string Slot(long uid) => "InventoryDialog." + uid;

    static Item ItemOf(int type, long uid, int uses = 5)
    {
        var d = new ItemData { Id = (int)uid, Type = type };
        var it = Item.Create(d, 1);
        it.Uid = uid;
        it.Record = new EquipItem { Id = d.Id, Uid = uid, RemainUses = uses };
        return it;
    }

    static Rig Open(string set, int slotCount = 3, string defaultOctave = "o5", bool percussion = false, bool inventoryClosed = false,
                    MemoryFolder folder = null, PlayInstrumentDialogController.KeptState kept = null, bool instrumentSet = true)
    {
        var (packs, src) = Data(set);
        var r = new Rig();
        var table = InstrumentTable.Of(
            new[] { new InstrumentTable.Instrument(InstrumentId, 7, 0, slotCount) },
            new[] { new InstrumentTable.Category(7, 40, percussion ? 38 : 0, defaultOctave) });
        r.Items[InstrumentUid] = ItemOf(1, InstrumentUid);
        r.Items[ScoreUidA] = ItemOf(0xc, ScoreUidA);
        r.Items[ScoreUidB] = ItemOf(0xc, ScoreUidB);
        r.M = new InstrumentManager
        {
            Send = r.Sent.Add,
            Box = r.Boxes.Add,
            LocalObjectId = () => 5,
            FindItem = u => r.Items.TryGetValue(u, out var i) ? i : null,
            CategoryOfInstrument = table.CategoryOfInstrument,
        };
        if (instrumentSet) r.M.SetInstrument(InstrumentId, InstrumentUid);
        r.M.EnterPcState();
        r.C = new PlayInstrumentDialogController
        {
            Manager = r.M,
            Table = table,
            FindItem = r.M.FindItem,
            ShowCloseBox = r.CloseBoxes.Add,
            SlotItemUid = key => key.StartsWith("InventoryDialog.") && long.TryParse(key["InventoryDialog.".Length..], out long u) && r.Items.ContainsKey(u) ? u : 0,
            InventoryClosed = () => inventoryClosed,
            OpenInventoryAtTab = r.InventoryTabs.Add,
            Tick = () => r.Now,
        };
        if (kept != null) r.C.Kept = kept;
        var model = new UiModel(new GameTables(packs, "en")) { HasLocalPlayer = true };
        var (rt, p) = src.Open(r.C.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1600; p.StageH = 1200;
        r.Host = new UiHost(p, r.C, model) { Folder = folder };
        Assert.That(r.Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        return r;
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void The_page_it_was_closed_on_is_kept_in_the_characters_file(string set)
    {
        var folder = new MemoryFolder();
        var r = Open(set, folder: folder);
        Assert.That(r.C.SelectedTabIndex, Is.EqualTo(0), "no file: the keyboard");
        r.Host.Set(r.Child("m_tab"), "selectedIndex", 1);
        r.C.OnCallback("onSelectTab", new object[] { 1 });
        r.C.SaveTransform();
        Assert.That(folder.Files, Has.Count.EqualTo(1));
        Assert.That(folder.Files.Values.Single(), Does.Contain("Histroy").And.Contain("lastRadioIndex=\"1\""));

        var again = Open(set, folder: folder);
        Assert.That((again.C.SelectedTabIndex, again.C.Mode), Is.EqualTo((1, 1)));
        again.C.SaveTransform();
        Assert.That(folder.Files.Values.Single(), Does.Contain("lastRadioIndex=\"1\""), "opening keeps it");
        Assert.That(Open(set, folder: new MemoryFolder()).C.SelectedTabIndex, Is.EqualTo(0), "another character has their own");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void An_imported_page_is_not_overwritten_by_the_open_dialog(string set)
    {
        var folder = new MemoryFolder();
        var r = Open(set, folder: folder);
        r.C.SaveTransform();
        string file = folder.Files.Keys.Single();
        folder.Files[file] = folder.Files[file].Replace("lastRadioIndex=\"0\"", "lastRadioIndex=\"1\"");
        r.C.ReloadAfterImport();
        r.C.SaveTransform();
        Assert.That(folder.Files[file], Does.Contain("lastRadioIndex=\"1\""), "the page of the replaced file");
        r.Host.Set(r.Child("m_tab"), "selectedIndex", 1);
        r.C.SaveTransform();
        r.Host.Set(r.Child("m_tab"), "selectedIndex", 0);
        r.C.SaveTransform();
        Assert.That(folder.Files[file], Does.Contain("lastRadioIndex=\"0\""), "the player's own pick after it");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void Loads_with_the_octave_and_the_slot_count_of_the_instrument(string set)
    {
        var r = Open(set, slotCount: 2, defaultOctave: "o5");
        Assert.That(r.C.IsClosed, Is.False);
        Assert.That(r.C.Octave, Is.EqualTo(4), "m_nOctave is 4 from the constructor; the category's defaultOctave text is the market preview's");
        Assert.That(r.C.SlotCount, Is.EqualTo(2));
        Assert.That(r.C.TabIndex, Is.EqualTo(0));
        Assert.That(r.M.Ensemble, Is.True, "the keyboard tab is the ensemble mode");
    }

    /// <summary>OnLoadComplete (@0x14100a470) reads the manager's instrument: the slot count and the bag's score tab come only from one set
    /// before the load (SetInstrument @0x140d07130 stores it, then opens the dialog).</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void The_load_takes_the_score_slots_and_the_bag_from_the_set_instrument(string set)
    {
        var r = Open(set, slotCount: 3, inventoryClosed: true);
        Assert.That(r.C.SlotCount, Is.EqualTo(3));
        Assert.That(r.InventoryTabs, Is.EqualTo(new[] { 7 }));
        Assert.That(Open(set, slotCount: 3).InventoryTabs, Is.Empty, "an open bag is left alone");
        var none = Open(set, slotCount: 3, inventoryClosed: true, instrumentSet: false);
        Assert.That((none.C.SlotCount, none.InventoryTabs.Count), Is.EqualTo((1, 0)), "no instrument yet: the load stops before both");
    }

    /// <summary>m_nOctave is set by the constructor only (uiplayinstrumentdialog.cpp:398); the unload (vfunc_26 @0x14100ac50) leaves it.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void The_octave_is_kept_over_a_close(string set)
    {
        var kept = new PlayInstrumentDialogController.KeptState();
        var r = Open(set, kept: kept);
        r.C.OnCallback("OnOctave", new object[] { 2 });
        Assert.That(r.C.Octave, Is.EqualTo(6));
        r.C.Close();
        var again = Open(set, kept: kept);
        Assert.That(again.C.Octave, Is.EqualTo(6));
        Assert.That(again.C.NoteOf(1), Is.EqualTo(6 * 12 + 11 + 1));
        Assert.That((again.C.SlotCount, again.C.Mode), Is.EqualTo((3, r.C.Mode)), "only the octave is kept");
    }

    /// <summary>CheckPlayState @0x140d0b030 (a new party leader): SetMode(GetMode()), so a playing solo score keeps its stop button and
    /// time, and an idle ensemble page changes its button with the leader.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void A_new_party_leader_takes_the_dialogs_own_mode_again(string set)
    {
        var r = Open(set);
        r.C.OnCallback("OnSelectTab", new object[] { 1 });
        r.C.OnCallback("OnItemDragEnd", new object[] { 1, Slot(ScoreUidA), null });
        r.C.OnCallback("onPlayNote", Array.Empty<object>());
        r.M.OnPacket(new InstrumentMessage.ScoreStart(0, 0, 5, default, 100, 40, 0, false, ""));
        Assert.That(r.C.Mode, Is.EqualTo(3));
        int sent = r.Sent.Count;
        Assert.That(r.M.CheckPlayState(), Is.True);
        Assert.That((r.C.Mode, r.M.Performing, r.Sent.Count), Is.EqualTo((3, true, sent)));
        object scorePage = r.Child("m_playScorePage");
        bool Visible(string n) => Rt.ToBoolean(r.Host.Get(r.Child(n, scorePage), "visible"));
        Assert.That((Visible("m_stop"), Visible("m_play"), Visible("m_timeText")), Is.EqualTo((true, false, true)));

        var e = Open(set);
        bool leader = false;
        e.C.IsPartyLeader = () => leader;
        e.C.OnCallback("OnSelectTab", new object[] { 1 });
        e.C.OnCallback("onNoteRadioSelectChange", new object[] { 1 });
        string Label() => Rt.ToString(e.Host.Get(e.Child("m_play", e.Child("m_playScorePage")), "label"));
        string ready = Label();
        leader = true;
        Assert.That(e.M.CheckPlayState(), Is.True);
        Assert.That(e.C.Mode, Is.EqualTo(1));
        Assert.That(Label(), Is.Not.EqualTo(ready).And.Not.Empty);
        e.C.Close();
        Assert.DoesNotThrow(() => e.M.CheckPlayState(), "a closed dialog no longer listens");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void A_key_press_starts_the_solo_then_sends_the_note_and_release_sends_velocity_zero(string set)
    {
        var r = Open(set);
        Assert.That(r.C.OnCallback("OnKeyPress", new object[] { 3 }), Is.True);
        Assert.That(r.Modes(), Is.EqualTo(new List<byte> { 0, 1 }));
        int note = 4 * 12 + 11 + 3;
        Assert.That(r.Sent[1], Is.EqualTo(PlayInstrumentRequest.Note(InstrumentManager.NoteMessage(0, note, 100))));
        Assert.That(r.M.PcSub, Is.EqualTo(InstrumentManager.StateNotes));
        Assert.That(r.C.OnCallback("OnKeyUp", new object[] { 3 }), Is.True);
        Assert.That(r.Sent[2], Is.EqualTo(PlayInstrumentRequest.Note(InstrumentManager.NoteOffMessage(0, note, 0))));
        Assert.That(InstrumentManager.NoteOffMessage(0, note, 0), Is.EqualTo(0x80 | (note << 8)), "a release is a note off, not a note on of velocity 0");
        r.C.OnCallback("OnKeyPress", new object[] { 4 });
        Assert.That(r.Modes(), Is.EqualTo(new List<byte> { 0, 1, 1, 1 }), "only the first note sends the start");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void A_percussion_instrument_plays_its_own_note_and_sends_no_release(string set)
    {
        var r = Open(set, percussion: true);
        var snd = new Sound();
        r.M.Sound = snd;
        r.C.OnCallback("OnKeyPress", new object[] { 2 });
        Assert.That(r.Sent[1], Is.EqualTo(PlayInstrumentRequest.Note(0x99 | (38 << 8) | (100 << 16))), "a drum part plays on slot 9 and the note carries that channel");
        Assert.That(snd.Notes, Is.EqualTo(new[] { (9, 0x99 | (38 << 8) | (100 << 16)) }));
        int before = r.Sent.Count;
        r.C.OnCallback("OnKeyUp", new object[] { 2 });
        Assert.That(r.Sent, Has.Count.EqualTo(before));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void The_octave_stays_inside_1_to_7(string set)
    {
        var r = Open(set, defaultOctave: "o6");
        for (int i = 0; i < 4; i++) r.C.OnCallback("OnOctave", new object[] { 1 });
        Assert.That(r.C.Octave, Is.EqualTo(7));
        for (int i = 0; i < 9; i++) r.C.OnCallback("OnOctave", new object[] { -1 });
        Assert.That(r.C.Octave, Is.EqualTo(1));
        Assert.That(r.C.NoteOf(1), Is.EqualTo(1 * 12 + 11 + 1));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void The_score_tab_leaves_the_keyboard_mode_and_fills_a_slot(string set)
    {
        var r = Open(set);
        r.C.OnCallback("OnSelectTab", new object[] { 1 });
        Assert.That(r.M.Ensemble, Is.False);
        Assert.That(r.C.Mode, Is.EqualTo(1));
        r.C.OnCallback("OnItemDragEnd", new object[] { 1, Slot(ScoreUidA), null });
        Assert.That(r.C.Scores[0]?.Uid, Is.EqualTo(ScoreUidA));
        r.C.OnCallback("OnItemDragEnd", new object[] { 2, Slot(ScoreUidA), null });
        Assert.That(r.C.Scores[0], Is.Null, "the same score moves to the new slot");
        Assert.That(r.C.Scores[1]?.Uid, Is.EqualTo(ScoreUidA));
        Assert.DoesNotThrow(() => r.C.OnCallback("OnItemDragEnd", new object[] { 3, "InventoryDialog.99", null }), "a binding with no item is ignored");
        Assert.That(r.C.Scores[1]?.Uid, Is.EqualTo(ScoreUidA));
        r.C.OnCallback("onClearSlot", new object[] { 2 });
        Assert.That(r.C.Scores[1], Is.Null);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void A_score_with_no_use_left_does_not_fill_a_slot(string set)
    {
        var r = Open(set);
        r.Items[ScoreUidA] = ItemOf(0xc, ScoreUidA, uses: 0);
        r.C.OnCallback("OnSelectTab", new object[] { 1 });
        r.C.OnCallback("OnItemDragEnd", new object[] { 1, Slot(ScoreUidA), null });
        Assert.That(r.C.Scores[0], Is.Null);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void Play_without_a_score_asks_for_one_and_play_with_a_score_sends_mode_3(string set)
    {
        var r = Open(set);
        r.C.OnCallback("OnSelectTab", new object[] { 1 });
        r.Sent.Clear();
        r.C.OnCallback("onPlayNote", Array.Empty<object>());
        Assert.That(r.Boxes, Is.EqualTo(new[] { "s_play_instrument_ui_need_score" }));
        Assert.That(r.Sent, Is.Empty);
        r.C.OnCallback("OnItemDragEnd", new object[] { 1, Slot(ScoreUidB), null });
        r.C.OnCallback("onPlayNote", Array.Empty<object>());
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { PlayInstrumentRequest.PlayScore(InstrumentUid, ScoreUidB) }));
        Assert.That(r.C.Mode, Is.EqualTo(2), "locked until the server answers");
        r.C.OnCallback("onStopNote", Array.Empty<object>());
        Assert.That(r.Modes(), Is.EqualTo(new List<byte> { 3 }), "a solo stop while waiting sends nothing: no performance yet");
        r.C.OnCallback("onPlayNote", Array.Empty<object>());
        r.M.OnPacket(new InstrumentMessage.ScoreStart(0, 0, 5, default, 100, 40, 0, false, ""));
        r.C.OnCallback("onStopNote", Array.Empty<object>());
        Assert.That(r.Modes(), Is.EqualTo(new List<byte> { 3, 3, 4 }));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void The_ensemble_play_needs_a_party_and_then_sends_mode_5(string set)
    {
        var r = Open(set);
        r.C.OnCallback("OnSelectTab", new object[] { 1 });
        r.C.OnCallback("OnItemDragEnd", new object[] { 1, Slot(ScoreUidA), null });
        r.C.OnCallback("onNoteRadioSelectChange", new object[] { 1 });
        r.Sent.Clear();
        r.C.OnCallback("onPlayNote", Array.Empty<object>());
        Assert.That(r.Boxes, Is.EqualTo(new[] { "s_play_instrument_ui_need_party_for_ensemble" }));
        Assert.That(r.Sent, Is.Empty);
        r.M.InParty = () => true;
        r.C.OnCallback("onPlayNote", Array.Empty<object>());
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { PlayInstrumentRequest.PlayEnsemble(InstrumentUid, ScoreUidA) }));
        r.C.OnCallback("onStopNote", Array.Empty<object>());
        Assert.That(r.Modes(), Is.EqualTo(new List<byte> { 5, 6 }), "a stop while waiting stops the ensemble");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void A_score_start_packet_moves_the_dialog_to_playing_and_the_end_back(string set)
    {
        var r = Open(set);
        r.C.OnCallback("OnSelectTab", new object[] { 1 });
        r.C.OnCallback("OnItemDragEnd", new object[] { 1, Slot(ScoreUidA), null });
        r.C.OnCallback("onPlayNote", Array.Empty<object>());
        r.M.OnPacket(new InstrumentMessage.ScoreStart(0, 0, 5, default, 100, 40, 0, false, ""));
        Assert.That(r.M.Performing, Is.True);
        Assert.That(r.C.Mode, Is.EqualTo(3));
        Assert.That(r.M.PcSub, Is.EqualTo(InstrumentManager.StateScore));
        r.M.OnPacket(new InstrumentMessage.Stop(0, 5, true));
        Assert.That(r.M.Performing, Is.False);
        Assert.That(r.C.Mode, Is.EqualTo(1));
        Assert.That(r.M.PcSub, Is.EqualTo(InstrumentManager.StateIdle));
    }

    /// <summary>OnPerformEnd @0x140d098a0 (instrumentmanager.cpp:1008-1030): the local score's end (dialog, state 0x7d) runs
    /// before the Release that lifts the music fade.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void The_score_end_runs_before_the_music_fade_lifts(string set)
    {
        var r = Open(set);
        var order = new List<string>();
        r.M.MusicDuck = on => order.Add(on ? "duck" : "unduck");
        r.M.PcStateChanged += s => order.Add("state " + s);
        r.M.ScorePlayEnded += () => order.Add("ended");
        r.C.OnCallback("OnSelectTab", new object[] { 1 });
        r.C.OnCallback("OnItemDragEnd", new object[] { 1, Slot(ScoreUidA), null });
        r.C.OnCallback("onPlayNote", Array.Empty<object>());
        r.M.OnPacket(new InstrumentMessage.ScoreStart(0, 0, 5, default, 100, 40, 0, false, ""));
        order.Clear();
        r.M.OnPacket(new InstrumentMessage.Stop(0, 5, true));
        Assert.That(order, Is.EqualTo(new[] { "ended", "state " + InstrumentManager.StateIdle, "unduck" }));
    }

    /// <summary>UpdateSlotCount @0x14100f1f0: the ensemble shows one slot and empties the others; solo shows the instrument's count.
    /// SetMode ends with it (uiplayinstrumentdialog.cpp:1160).</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void The_ensemble_keeps_one_score_slot_and_empties_the_rest(string set)
    {
        var r = Open(set);
        r.C.OnCallback("OnSelectTab", new object[] { 1 });
        r.C.OnCallback("OnItemDragEnd", new object[] { 1, Slot(ScoreUidA), null });
        r.C.OnCallback("OnItemDragEnd", new object[] { 2, Slot(ScoreUidB), null });
        Assert.That(r.C.Scores[1]?.Uid, Is.EqualTo(ScoreUidB));
        r.C.OnCallback("onNoteRadioSelectChange", new object[] { 1 });
        Assert.That(r.C.Scores[0]?.Uid, Is.EqualTo(ScoreUidA));
        Assert.That(r.C.Scores[1], Is.Null, "slot 2 is past the ensemble's one slot");
        r.C.OnCallback("onNoteRadioSelectChange", new object[] { 0 });
        r.C.OnCallback("OnItemDragEnd", new object[] { 3, Slot(ScoreUidB), null });
        Assert.That(r.C.Scores[2]?.Uid, Is.EqualTo(ScoreUidB), "solo takes the instrument's three slots again");
    }

    /// <summary>OnLoadComplete @0x14100a470 (uiplayinstrumentdialog.cpp:419-466): a closed inventory is opened at tab 7, an open one is left.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void The_load_opens_a_closed_inventory_at_tab_7(string set)
    {
        Assert.That(Open(set, inventoryClosed: true).InventoryTabs, Is.EqualTo(new[] { 7 }));
        Assert.That(Open(set).InventoryTabs, Is.Empty);
    }

    /// <summary>SetScore @0x14100ca90 (:904): an empty custom score (FUN_140525730: custom note, a music block without a writer) does not
    /// fill a slot, a written one does.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void An_empty_custom_score_does_not_fill_a_slot(string set)
    {
        var r = Open(set);
        var custom = r.Items[ScoreUidA];
        custom.Data.CustomNote = true;
        custom.Record.HasMusic = true; custom.Record.MusicTitle = "t"; custom.Record.MusicWriter = ""; custom.Record.MusicCategory = 7;
        r.C.OnCallback("OnSelectTab", new object[] { 1 });
        r.C.OnCallback("OnItemDragEnd", new object[] { 1, Slot(ScoreUidA), null });
        Assert.That(r.C.Scores[0], Is.Null);
        custom.Record.MusicWriter = "w";
        r.C.OnCallback("OnItemDragEnd", new object[] { 1, Slot(ScoreUidA), null });
        Assert.That(r.C.Scores[0]?.Uid, Is.EqualTo(ScoreUidA));
    }

    /// <summary>The right click's error chain (invenslot.cpp:1034-1049), in the client's order: not a score, no use left, the score page not
    /// shown, then the item itself.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void A_bag_items_add_error_follows_the_clients_order(string set)
    {
        var r = Open(set);
        r.Items[903] = ItemOf(0xc, 903, uses: 0);
        Assert.That(r.C.AddScoreError(r.Items[InstrumentUid]), Is.EqualTo("s_item_err_cannot_play_instrument"), "no score item");
        Assert.That(r.C.AddScoreError(r.Items[903]), Is.EqualTo("s_item_err_cannot_play_none_count"), "no use left");
        Assert.That(r.C.AddScoreError(r.Items[ScoreUidA]), Is.EqualTo("s_item_err_cannot_play_now"), "the keyboard tab");
        r.C.OnCallback("OnSelectTab", new object[] { 1 });
        Assert.That(r.C.AddScoreError(r.Items[ScoreUidA]), Is.Null, "the score page");
    }

    /// <summary>AddScore @0x14100c910: the first empty slot below the slot count takes the item, an item that is in a slot stays, a full
    /// page replaces slot 0; the keyboard tab adds nothing.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void A_bag_item_goes_to_the_first_empty_slot(string set)
    {
        var r = Open(set, slotCount: 2);
        r.Items[903] = ItemOf(0xc, 903);
        r.C.AddScore(r.Items[ScoreUidA]);
        Assert.That(r.C.Scores[0], Is.Null, "the keyboard tab adds nothing");
        r.C.OnCallback("OnSelectTab", new object[] { 1 });
        r.C.AddScore(r.Items[ScoreUidA]);
        r.C.AddScore(r.Items[ScoreUidB]);
        Assert.That((r.C.Scores[0]?.Uid, r.C.Scores[1]?.Uid), Is.EqualTo(((long?)ScoreUidA, (long?)ScoreUidB)));
        r.C.AddScore(r.Items[ScoreUidA]);
        Assert.That((r.C.Scores[0]?.Uid, r.C.Scores[1]?.Uid), Is.EqualTo(((long?)ScoreUidA, (long?)ScoreUidB)), "already in a slot: stays");
        r.C.AddScore(r.Items[903]);
        Assert.That((r.C.Scores[0]?.Uid, r.C.Scores[1]?.Uid), Is.EqualTo(((long?)903L, (long?)ScoreUidB)), "a full page: slot 0");
    }

    /// <summary>The slot of OnSetScore (:922-939): writer is always a member ("" without one), recommendInstrument names the custom
    /// score's own category (FUN_140529aa0), playTime is the duration cut to whole seconds.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void The_score_slot_carries_the_five_members(string set)
    {
        var r = Open(set);
        var custom = r.Items[ScoreUidA];
        custom.Data.CustomNote = true;
        custom.Record.HasMusic = true; custom.Record.MusicTitle = "t"; custom.Record.MusicWriter = "w"; custom.Record.MusicCategory = 7;
        custom.Record.MusicDuration = 61_999;
        var slot = r.C.ScoreInfo(custom);
        Assert.That(slot, Is.Not.Null);
        string Member(string n) => Rt.ToString(r.Host.Get(slot, n));
        Assert.That(Member("itemGUID"), Is.EqualTo(ScoreUidA.ToString()));
        Assert.That(Member("recommendInstrument"), Does.Not.Contain("{0}"));
        var plain = r.Items[ScoreUidB];
        plain.Data.MusicRecommendCategory = 999;
        var none = r.C.ScoreInfo(plain);
        Assert.That(Rt.ToString(r.Host.Get(none, "writer")), Is.EqualTo(""), "no writer is an empty member");
        Assert.That(r.C.RecommendCategoryName(plain), Is.EqualTo(""), "a category the table does not hold has no name");
        Assert.That(r.C.RecommendCategoryName(custom), Is.Not.Empty);
    }

    /// <summary>vfunc_72 @0x14100b1e0: a passed end tick stops the play and clears both ticks; TickAutoPlay @0x14100d920 replays the
    /// slots while auto-play is on and the manager is idle.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void The_frame_replays_the_scores_while_auto_play_is_on(string set)
    {
        var r = Open(set);
        r.C.OnCallback("OnSelectTab", new object[] { 1 });
        r.C.OnCallback("OnItemDragEnd", new object[] { 1, Slot(ScoreUidA), null });
        r.C.OnCallback("onPlayNote", Array.Empty<object>());
        Assert.That(r.C.AutoPlay, Is.True);
        r.M.OnPacket(new InstrumentMessage.ScoreStart(0, 0, 5, default, 100, 40, 0, false, ""));
        r.M.OnPacket(new InstrumentMessage.Stop(0, 5, true));
        Assert.That(r.C.Mode, Is.EqualTo(1));
        r.Sent.Clear();
        r.C.Update();
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { PlayInstrumentRequest.PlayScore(InstrumentUid, ScoreUidA) }), "the next frame plays the slots again");
        Assert.That(r.C.Mode, Is.EqualTo(2));
        r.C.OnCallback("onStopNote", Array.Empty<object>());
        Assert.That(r.C.AutoPlay, Is.False);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void Closing_while_a_score_plays_asks_first_and_a_yes_closes(string set)
    {
        var r = Open(set);
        r.C.OnCallback("OnSelectTab", new object[] { 1 });
        r.C.OnCallback("OnItemDragEnd", new object[] { 1, Slot(ScoreUidA), null });
        r.C.OnCallback("onPlayNote", Array.Empty<object>());
        r.M.OnPacket(new InstrumentMessage.ScoreStart(0, 0, 5, default, 100, 40, 0, false, ""));
        r.Sent.Clear();
        Assert.That(r.C.OnCallbackBeforeDialog("OnCloseDialog", null), Is.True);
        Assert.That(r.CloseBoxes, Has.Count.EqualTo(1));
        Assert.That(r.M.InstrumentSelected, Is.True);
        r.CloseBoxes[0].Callback(1, r.CloseBoxes[0]);
        r.Settle();
        Assert.That(r.C.IsClosed, Is.False, "a no keeps it open");
        Assert.That(r.M.InstrumentSelected, Is.True);
        r.CloseBoxes[0].Callback(0, r.CloseBoxes[0]);
        r.Settle();
        Assert.That(r.C.IsClosed, Is.True);
        Assert.That(r.M.InstrumentSelected, Is.False);
        Assert.That(r.Modes().FindAll(b => b == 4), Has.Count.EqualTo(1), "closing stops the performance once");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void Closing_with_no_score_playing_closes_at_once_and_leaves_the_instrument(string set)
    {
        var r = Open(set);
        Assert.That(r.C.OnCallbackBeforeDialog("OnCloseDialog", null), Is.True);
        r.Settle();
        Assert.That(r.C.IsClosed, Is.True);
        Assert.That(r.M.InstrumentSelected, Is.False);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void Closing_when_the_host_closes_the_dialog_on_the_manager_closing_does_not_recurse(string set)
    {
        var r = Open(set);
        int closes = 0;
        r.M.Closed += () => { closes++; r.C.Close(); };   // the host's wiring (EnsureInstrumentManager)
        Assert.That(r.C.OnCallbackBeforeDialog("OnCloseDialog", null), Is.True);
        r.Settle();
        Assert.That(r.C.IsClosed, Is.True);
        Assert.That(closes, Is.EqualTo(1), "the manager stops once");
    }

    [Test]
    public void Packets_other_players_note_plays_in_a_slot_of_their_own()
    {
        var sound = new Sound();
        var m = new InstrumentManager { LocalObjectId = () => 5, Sound = sound };
        m.OnPacket(new InstrumentMessage.Program(1, 9, default, 40, 0));
        m.OnPacket(new InstrumentMessage.Note(1, 9, InstrumentManager.NoteMessage(0, 60, 100)));
        Assert.That(sound.Notes, Has.Count.EqualTo(1));
        Assert.That(sound.Notes[0].slot, Is.Not.EqualTo(0), "slot 0 is the local player");
        m.OnPacket(new InstrumentMessage.Note(2, 10, InstrumentManager.NoteMessage(0, 61, 100)));
        Assert.That(sound.Notes, Has.Count.EqualTo(1), "a voice with no program has no slot");
    }

    [Test]
    public void A_blocked_player_makes_no_sound()
    {
        var sound = new Sound();
        var m = new InstrumentManager { LocalObjectId = () => 5, Sound = sound, IsBlocked = id => id == 9 };
        m.OnPacket(new InstrumentMessage.Program(1, 9, default, 40, 0));
        m.OnPacket(new InstrumentMessage.Note(1, 9, InstrumentManager.NoteMessage(0, 60, 100)));
        Assert.That(sound.Notes, Is.Empty);
    }

    [Test]
    public void The_concert_firework_kind_is_own_or_other()
    {
        var got = new List<(int, int)>();
        var m = new InstrumentManager { LocalObjectId = () => 5, ConcertFirework = (o, k) => got.Add((o, k)) };
        m.OnPacket(new InstrumentMessage.ConcertFirework(5));
        m.OnPacket(new InstrumentMessage.ConcertFirework(9));
        Assert.That(got, Is.EqualTo(new[] { (5, 1), (9, 3) }));
    }

    [Test]
    public void A_score_value_packet_sets_the_remaining_uses_and_a_map_change_clears_the_state()
    {
        var score = ItemOf(0xc, 40, uses: 5);
        int changed = 0;
        var m = new InstrumentManager { FindItem = u => u == 40 ? score : null };
        m.ItemChanged += _ => changed++;
        m.OnPacket(new InstrumentMessage.ScoreValue(40, 2));
        Assert.That(score.Record.RemainUses, Is.EqualTo(2));
        Assert.That(changed, Is.EqualTo(1));
        m.SetInstrument(1, 7);
        m.OnMapLeft();
        Assert.That(m.Ensemble, Is.False);
    }

    [Test]
    public void A_custom_score_is_empty_by_its_writer_and_times_by_its_own_block()
    {
        var m = new InstrumentManager();
        var custom = ItemOf(0xc, 41, uses: 0);
        custom.Data.CustomNote = true; custom.Data.MusicPlayTime = 9000;
        custom.Record.HasMusic = true; custom.Record.MusicTitle = "title"; custom.Record.MusicWriter = ""; custom.Record.MusicDuration = 1234;
        Assert.That(m.IsValid(custom), Is.True, "no writer: an empty score, so no use is needed (IsEmpty is the writer only)");
        custom.Record.MusicWriter = "writer";
        Assert.That(m.IsValid(custom), Is.False, "a written score with no use left");
        custom.Record.MusicTitle = "";
        Assert.That(InstrumentManager.ScoreDuration(custom), Is.EqualTo(1234), "a custom score's own time even with no title");
        custom.Record.HasMusic = false;
        Assert.That(InstrumentManager.ScoreDuration(custom), Is.EqualTo(0), "a custom score without a block has no time");
        var table = ItemOf(0xc, 42);
        table.Data.MusicPlayTime = 9000;
        table.Record.HasMusic = true; table.Record.MusicTitle = "title"; table.Record.MusicDuration = 1234;
        Assert.That(InstrumentManager.ScoreDuration(table), Is.EqualTo(9000), "a table score takes the table's play time");
    }

    [Test]
    public void The_note_message_packs_channel_note_and_velocity()
    {
        Assert.That(InstrumentManager.NoteMessage(0, 60, 100), Is.EqualTo(0x90 | (60 << 8) | (100 << 16)));
        Assert.That(InstrumentManager.NoteMessage(9, 200, 200), Is.EqualTo(0x99 | (200 << 8) | (200 << 16)), "midimessage.cpp masks note and velocity with 0xff");
        Assert.That(InstrumentManager.NoteOffMessage(0, 60, 0), Is.EqualTo(0x80 | (60 << 8)));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void A_stop_for_a_performer_without_a_slot_ends_nothing(string set)
    {
        var r = Open(set);
        int ended = 0;
        r.M.ScorePlayEnded += () => ended++;
        r.M.OnPacket(new InstrumentMessage.Stop(0, 5, true));
        Assert.That(ended, Is.EqualTo(0), "instrumentmanager.cpp:435 returns before the end when the key holds no slot");
        r.M.OnPacket(new InstrumentMessage.ScoreStart(0, 0, 5, default, 100, 40, 0, false, ""));
        r.M.OnPacket(new InstrumentMessage.Stop(0, 5, true));
        Assert.That(ended, Is.EqualTo(1));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void The_solo_checks_the_score_first_and_the_ensemble_the_instrument_first(string set)
    {
        var r = Open(set);
        r.M.InParty = () => true;
        r.Items.Clear();
        Assert.That(r.M.PlayScore(ScoreUidA), Is.False);
        Assert.That(r.M.PlayEnsemble(ScoreUidA), Is.False);
        Assert.That(r.Boxes, Is.EqualTo(new[] { "s_play_instrument_invalid_music_score", "s_play_instrument_invalid_instrument" }));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void A_note_without_the_instrument_item_shows_no_notice(string set)
    {
        var r = Open(set);
        var notices = new List<string>();
        r.M.Notice = notices.Add;
        r.Items.Remove(InstrumentUid);
        Assert.That(r.M.NoteOn(60), Is.False);
        Assert.That(notices, Is.Empty, "instrumentmanager.cpp:602 returns quietly on a missing item");
        r.Items[InstrumentUid] = ItemOf(1, InstrumentUid);
        r.Items[InstrumentUid].ExpiryTime = 1;
        r.M.ServerTime = () => 100;
        Assert.That(r.M.NoteOn(60), Is.False);
        Assert.That(notices, Is.EqualTo(new[] { "s_play_instrument_invalid_instrument" }));
    }

    sealed class Sound : IInstrumentSound
    {
        public readonly List<(int slot, int msg)> Notes = new();
        public void ProgramChange(int slot, int program) { }
        public void NoteMessage(int slot, int message) => Notes.Add((slot, message));
        public void ClearChannel(int slot) { }
        public void RemoveTrack(int key) { }
        public void PlayScore(int slot, byte kind, string text, int startTick) { }
    }
}
