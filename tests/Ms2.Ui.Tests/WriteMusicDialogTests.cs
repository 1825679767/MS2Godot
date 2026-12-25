using Maple2.PacketLib.Tools;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>MML parsing, the score editor's make checks, its compose packet and the score item's flows (uiwritemusicdialog.cpp, instrumentmanager.cpp).</summary>
[DataFixture]
public class WriteMusicDialogTests
{
    static readonly PerDataSet<(PackSet, MovieSource)> dataBySet = new();

    static (PackSet, MovieSource) Data()
    {
        if (dataBySet.Value.Item1 == null)
        {
            var p = TestData.Packs(DataSets.Dir());
            dataBySet.Value = (p, TestData.Movies(p));
        }
        return dataBySet.Value;
    }

    static string Tx(string key) => GameTables.Shared(Data().Item1, "en").Common(key) ?? "";

    static IEnumerable<TestCaseData> Sets()
    {
        yield return DataSets.Name != "gms2" ? new TestCaseData("restore").SetName("Restore") : new TestCaseData("gms2").SetName("Gms2");
    }

    // ---- the parser (no data) ----------------------------------------------------------------------------------------
    [Test]
    public void Mml_notes_rests_and_lengths_become_timed_tokens()
    {
        var p = new MmlParser("T120 O4 L4 C D8 R4 E.");
        p.Parse();
        Assert.That(p.Tokens.Count, Is.EqualTo(4));
        Assert.That(p.Tokens[0].Type, Is.EqualTo(0));
        Assert.That(p.Tokens[0].Pitch, Is.EqualTo(4 * 12 + 0xc));
        Assert.That(p.Tokens[0].Time, Is.EqualTo(500.0).Within(0.001));
        Assert.That(p.Tokens[1].Time, Is.EqualTo(250.0).Within(0.001));
        Assert.That(p.Tokens[2].Type, Is.EqualTo(1));
        Assert.That(p.Tokens[3].Time, Is.EqualTo(750.0).Within(0.001), "a dot adds half");
    }

    [Test]
    public void Mml_ties_octave_shifts_and_the_fixed_tempo()
    {
        var p = new MmlParser("O3 C&C >C <<C");
        p.Parse();
        Assert.That(p.Tokens.Count, Is.EqualTo(3), "the tie merges the two C");
        Assert.That(p.Tokens[0].Time, Is.EqualTo(1000.0).Within(0.001));
        Assert.That(p.Tokens[1].Pitch, Is.EqualTo(4 * 12 + 0xc));
        Assert.That(p.Tokens[2].Pitch, Is.EqualTo(2 * 12 + 0xc));
        var f = new MmlParser("T60 C") { FixedTempo = true };
        f.Parse();
        Assert.That(f.Tokens[0].Time, Is.EqualTo(500.0).Within(0.001), "T is ignored with a fixed tempo");
    }

    [Test]
    public void Mml_sharps_flats_numbers_and_events()
    {
        var p = new MmlParser("O4 C+ D- N10 S1 P100 M3 Y7,9 I1,2");
        p.Parse();
        Assert.That(p.Tokens[0].Pitch, Is.EqualTo(48 + 0xd));
        Assert.That(p.Tokens[1].Pitch, Is.EqualTo(48 + 0xd));
        Assert.That(p.Tokens[2].Pitch, Is.EqualTo(10 + 0xc));
        Assert.That((p.Tokens[3].Type, p.Tokens[3].Value), Is.EqualTo((2, 0x7f)));
        Assert.That((p.Tokens[4].Type, p.Tokens[4].Pitch, p.Tokens[4].Value), Is.EqualTo((5, 0, 100)));
        Assert.That((p.Tokens[5].Type, p.Tokens[5].Pitch, p.Tokens[5].Value), Is.EqualTo((5, 1, 3)));
        Assert.That((p.Tokens[6].Type, p.Tokens[6].Pitch, p.Tokens[6].Value), Is.EqualTo((2, 7, 9)));
        Assert.That((p.Tokens[7].Type, p.Tokens[7].Pitch, p.Tokens[7].Value), Is.EqualTo((4, 1, 2)));
    }

    [Test]
    public void A_score_text_ends_with_its_longest_line()
    {
        Assert.That(MmlScore.EndOfText("L4 CCCC:L1 C", 0, 1000, 1000), Is.EqualTo(3000u));
        Assert.That(MmlScore.EndOfText("CC", 0, 0, 0), Is.EqualTo(1000u));
    }

    [Test]
    public void The_compose_stream_holds_the_item_the_length_the_instrument_the_title_and_the_text()
    {
        var d = new ScoreDraft { ItemUid = 77, Length = 3000, Instrument = 4, Title = "Song", Mml = "CDE:G" };
        var r = new ByteReader(d.ToStream());
        Assert.That(r.ReadLong(), Is.EqualTo(77));
        Assert.That(r.ReadInt(), Is.EqualTo(3000));
        Assert.That(r.ReadInt(), Is.EqualTo(4));
        Assert.That(r.ReadUnicodeString(), Is.EqualTo("Song"));
        Assert.That(r.ReadString(), Is.EqualTo("CDE:G"));
        d.Reset();
        Assert.That(d.ItemUid, Is.EqualTo(0));
    }

    // ---- the dialog ----------------------------------------------------------------------------------------------------
    sealed class Rig
    {
        public UiHost Host;
        public WriteMusicDialogController C;
        public WriteMusicSession S;
        public InstrumentManager M;
        public readonly List<IOutPacket> Sent = new();
        public readonly List<string> Notices = new(), Errors = new();
        public readonly List<MessageBoxData> Boxes = new();
        public int Tick = 10000;
        public string Saved;
        public Item Blank;
        public bool InBag = true;
        public object Tabs(params string[] t) => new AsArray(Host.RT, t.Select(s => (object)Host.Obj(("content", s))).ToList());
        public void Settle() { for (int i = 0; i < 60; i++) Host.Player.Tick(); }
        public List<byte> Modes() => Sent.Select(p => { var w = new Maple2.PacketLib.Tools.ByteWriter(); p.Write(w); return w.ToArray()[0]; }).ToList();
    }

    static Item ScoreItem(long uid, string writer = "", byte state = 0, int noteMax = 100)
    {
        var d = new ItemData { Id = (int)uid, Type = 0xc, MusicNoteLengthMax = noteMax };
        var it = Item.Create(d, 1);
        it.Uid = uid;
        it.Record = new EquipItem { Id = d.Id, Uid = uid, HasMusic = true, MusicWriter = writer, MusicTitle = writer.Length > 0 ? "Old" : "", MusicState = state };
        return it;
    }

    static Rig Open(string set, bool read = false, string text = "", int noteMax = 100)
    {
        var (packs, src) = Data();
        var r = new Rig();
        var table = InstrumentTable.Of(
            new[] { new InstrumentTable.Instrument(1, 7, 0, 3) },
            new[] { new InstrumentTable.Category(7, 40, 0, "o5"), new InstrumentTable.Category(8, 20, 38, "o4") });
        r.M = new InstrumentManager
        {
            Throttle = new PacketThrottle(),
            Send = r.Sent.Add,
            LocalObjectId = () => 5,
            ClientTick = () => r.Tick,
            Notice = r.Notices.Add,
            FindCategory = id => table.Categories.Where(c => c.Id == id).Cast<InstrumentTable.Category?>().FirstOrDefault(),
        };
        r.S = new WriteMusicSession
        {
            LocalName = () => "Me",
            Notice = r.Errors.Add,
            Common = k => k,
            CommonById = id => "id" + id,
            ShowBox = r.Boxes.Add,
        };
        r.S.Attach(r.M);
        r.Blank = ScoreItem(900, read ? "Me" : "", noteMax: noteMax);
        r.M.FindItem = uid => r.InBag && uid == r.Blank.Uid ? r.Blank : null;
        if (read) { r.S.Mode = 2; r.S.Item = r.Blank; r.S.Text = text; } else r.S.BeginWriteWithItem(r.Blank);
        r.C = new WriteMusicDialogController { Session = r.S, Table = table, ShowBox = r.Boxes.Add };
        r.C.PickSavePath = done => done("/nonexistent-dir/never.ms2mml");
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var (rt, p) = src.Open(r.C.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1600; p.StageH = 1200;
        r.Host = new UiHost(p, r.C, model);
        Assert.That(r.Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        return r;
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void Opening_a_blank_score_takes_the_editor_flag_and_closing_gives_it_back(string set)
    {
        var r = Open(set);
        Assert.That(r.C.IsClosed, Is.False);
        Assert.That(r.M.HasOtherFlags(0), Is.True, "flag 1 is held");
        Assert.That(r.M.HasOtherFlags(1), Is.False);
        r.C.Close();
        r.Settle();
        Assert.That(r.M.HasOtherFlags(0), Is.False, "the flag is released");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void Make_checks_run_in_the_clients_order_and_each_shows_its_error(string set)
    {
        var r = Open(set, noteMax: 20);
        r.C.OnClickMake("   ", 7, r.Tabs("CDEF"));
        Assert.That(r.Boxes.Last().Msg, Is.EqualTo(Tx("s_writemusic_error_make_empty_title")));
        r.C.OnClickMake("T", 99, r.Tabs("CDEF"));
        Assert.That(r.Boxes.Last().Msg, Is.EqualTo(Tx("s_writemusic_error_make_invalid_instrument_type")));
        r.C.OnClickMake("T", 7, r.Tabs(" : "));
        Assert.That(r.Boxes.Last().Msg, Is.EqualTo(Tx("s_writemusic_error_make_empty_score")));
        r.C.OnClickMake("T", 7, r.Tabs(new string('C', 30)));
        Assert.That(r.Boxes.Last().Msg, Is.EqualTo(Tx("s_writemusic_error_make_maxlength")));
        r.C.OnClickMake("T", 7, r.Tabs("C"));
        Assert.That(r.Boxes.Last().Msg, Is.EqualTo(Tx("s_writemusic_error_make_zero_time")), "under two seconds");
        Assert.That(r.Sent, Is.Empty);
        r.C.CheckTitle = t => "banned";
        r.C.OnClickMake("T", 7, r.Tabs("CDEF"));
        Assert.That(r.Boxes.Last().Msg, Is.EqualTo("banned"));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void A_confirmed_make_sends_the_compose_packet_and_locks_until_the_answer(string set)
    {
        var r = Open(set);
        r.C.OnClickMake(" Song ", 7, r.Tabs("L1 C", "L1 E"));
        var terms = r.Boxes.Last();
        Assert.That(terms.Msg, Is.EqualTo(Tx("s_writemusic_msg_terms")));
        terms.Callback(0, terms);
        Assert.That(r.Modes(), Is.EqualTo(new List<byte> { 8 }));
        var sent = (PlayInstrumentRequest)r.Sent[0];
        var rd = new ByteReader(sent.Body);
        Assert.That(rd.ReadLong(), Is.EqualTo(900));
        Assert.That(rd.ReadInt(), Is.EqualTo(2000));
        Assert.That(rd.ReadInt(), Is.EqualTo(7));
        Assert.That(rd.ReadUnicodeString(), Is.EqualTo("Song"));
        Assert.That(rd.ReadString(), Is.EqualTo("L1C:L1E"));
        Assert.That(r.C.Locked, Is.GreaterThan(0));
        r.M.OnPacket(new InstrumentMessage.ComposeResult(8));
        Assert.That(r.C.Locked, Is.EqualTo(0));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void A_declined_terms_box_sends_nothing(string set)
    {
        var r = Open(set);
        r.C.OnClickMake("Song", 7, r.Tabs("L1 C L1 E"));
        var terms = r.Boxes.Last();
        terms.Callback(1, terms);
        Assert.That(r.Sent, Is.Empty);
        Assert.That(r.C.Draft.ItemUid, Is.EqualTo(0));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void The_score_made_answer_shows_the_complete_box_and_closes_on_ok(string set)
    {
        var r = Open(set);
        r.C.OnClickMake("Song", 7, r.Tabs("L1 C L1 E"));
        r.Boxes.Last().Callback(0, r.Boxes.Last());
        r.M.OnPacket(new InstrumentMessage.ScoreMade(900, Array.Empty<byte>()));
        var done = r.Boxes.Last();
        Assert.That(done.Msg, Is.EqualTo("s_writemusic_complete_make"), "the session text");
        done.Callback(0, done);
        r.Settle();
        Assert.That(r.C.IsClosed, Is.True);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void The_complete_box_carries_the_bag_item_entry_and_another_answer_keeps_the_dialog(string set)
    {
        var r = Open(set);
        var written = ScoreItem(900, "Me");   // the bag's item after the score made answer: a new object for the same uid
        r.M.FindItem = uid => uid == 900 ? written : null;
        r.M.OnPacket(new InstrumentMessage.ScoreMade(900, Array.Empty<byte>()));
        var done = r.Boxes.Last();
        Assert.That(done.Extra, Is.EqualTo("completeMakeScore"));
        var e = done.ItemEntry;
        Assert.That(e.Item, Is.SameAs(written), "the entry is the bag's item (FindItemByUid), not the blank the dialog opened with");
        Assert.That((e.Count, e.Max, e.Price, e.UnitCount), Is.EqualTo((0, -1, -1, 1)), "SetItemEntry(item, name, 1, 0, -1, -1, 1)");
        done.Callback(1, done);
        r.Settle();
        Assert.That(r.C.IsClosed, Is.False, "only answer 0 closes");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void A_score_no_longer_in_the_bag_shows_no_complete_box(string set)
    {
        var r = Open(set);
        r.InBag = false;
        int before = r.Boxes.Count;
        r.M.OnPacket(new InstrumentMessage.ScoreMade(900, Array.Empty<byte>()));
        Assert.That(r.Boxes.Count, Is.EqualTo(before));
        Assert.That(r.C.IsClosed, Is.False);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void An_empty_tab_writes_no_element_to_the_score_file(string set)
    {
        var r = Open(set);
        var path = Path.Combine(TestContext.CurrentContext.WorkDirectory, "gd-empty-" + Guid.NewGuid().ToString("N") + ".ms2mml");
        try
        {
            r.C.LoadText("L4 C:L4 D:L4 E");
            var dp = r.Host.Get(r.Host.Child("m_tabMusic"), "dataProvider");
            r.Host.Set(r.Host.Invoke(dp, "requestItemAt", 1), "content", "");
            Assert.That(r.C.SaveMmlFile(path), Is.True);
            var x = System.Xml.Linq.XDocument.Load(path).Root!;
            Assert.That(x.Elements().Select(el => el.Name.LocalName + (string)el.Attribute("index")), Is.EqualTo(new[] { "melody", "chord2" }));
        }
        finally { File.Delete(path); }
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void The_play_bar_gets_the_time_tooltip_on_the_first_play(string set)
    {
        var r = Open(set);
        var bar = r.Host.Child("m_playBar");
        r.C.OnClickPlayStart(7, r.Tabs("L1 C"), 0);
        Assert.That(r.Host.Get(bar, "tooltiplabelFunction"), Is.InstanceOf<AsPlainFunction>());
        Assert.That(r.C.PlayBarTooltip(new object[] { 75.4 }), Is.EqualTo(Ms2.Quest.ClientFormat.Format(Tx("s_writemusic_text_playtimer_cur"), 1, 15)));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void A_play_bar_move_past_the_end_leaves_the_range(string set)
    {
        var r = Open(set);
        r.Tick = 1_000_000;   // the start tick (now - offset) stays above 0
        r.C.OnClickPlayStart(7, r.Tabs("L1 C"), 0);
        int end = r.C.EndTick;
        r.C.OnCallback("onChangeValuePlayBar", new object[] { 7, 30.0 });
        Assert.That(r.C.EndTick, Is.EqualTo(end), "a preview that does not start moves nothing");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void Removing_a_tab_does_not_redraw_the_piano_roll(string set)
    {
        var r = Open(set);
        r.C.LoadText("L4 CDEF:L4 GAB");
        r.C.RefreshPianoRoll();
        Assert.That(r.C.Drawn.Count, Is.EqualTo(7));
        r.C.OnCallback("onAskRemoveTabMusic", new object[] { 1 });
        var ask = r.Boxes.Last();
        ask.Callback(0, ask);
        Assert.That(r.C.Drawn.Count, Is.EqualTo(7), "askRemoveTabMusic (uiwritemusicdialog.cpp:621-627) only removes the tab");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void Compose_results_unlock_and_result_10_returns_to_idle_and_16_shows_the_format_box(string set)
    {
        var r = Open(set);
        r.C.Lock();
        r.M.OnPacket(new InstrumentMessage.ComposeResult(10));
        Assert.That(r.C.Locked, Is.EqualTo(0));
        Assert.That(r.S.Mode, Is.EqualTo(0));
        r.C.Lock();
        r.M.OnPacket(new InstrumentMessage.ComposeResult(0x10));
        Assert.That(r.Boxes.Last().Msg, Is.EqualTo("id" + 0x8b7));
        r.C.Lock();
        r.M.OnPacket(new InstrumentMessage.ComposeResult(3));
        Assert.That(r.C.Locked, Is.GreaterThan(0), "other results leave the lock");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void The_viewer_loads_the_text_into_tabs_and_draws_the_piano_roll(string set)
    {
        var r = Open(set, read: true, text: "L4 CDEF:L4 GAB");
        Assert.That(r.C.PageCount, Is.GreaterThan(0));
        Assert.That(r.C.Drawn.Count, Is.EqualTo(7), "one note rectangle per note");
        Assert.That(r.C.Drawn.Select(d => d.Tab).Distinct().Count(), Is.EqualTo(2));
        Assert.That(r.C.Drawn.All(d => d.Pitch >= WriteMusicDialogController.MinNote && d.Pitch <= WriteMusicDialogController.MaxNote));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void Preview_play_starts_and_stops_and_empty_or_unknown_scores_show_their_errors(string set)
    {
        var r = Open(set);
        r.C.OnClickPlayStart(99, r.Tabs("CDEF"), 0);
        Assert.That(r.Boxes.Last().Msg, Is.Empty, "the client reads a key the string table lacks: the box text is empty");
        r.C.OnClickPlayStart(7, r.Tabs(""), 0);
        Assert.That(r.Boxes.Last().Msg, Is.EqualTo(Tx("s_writemusic_error_play_empty_score")));
        Assert.That(r.C.Playing, Is.False);
        r.C.OnClickPlayStart(7, r.Tabs("L1 C"), 0);
        Assert.That(r.C.Playing, Is.True);
        Assert.That(r.C.EndTick - r.C.StartTick, Is.EqualTo(2000));
        r.C.StopPlayback();
        Assert.That(r.C.Playing, Is.False);
    }

    /// <summary>A save that cannot be written tells the player and throws nothing; one over a file replaces it whole.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void A_failed_score_save_says_so_and_a_save_replaces_the_file_whole(string set)
    {
        var r = Open(set);
        var dir = Path.Combine(TestContext.CurrentContext.WorkDirectory, "gd-save-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            r.C.LoadText("L4 CDEF:L4 GAB");
            var path = Path.Combine(dir, "score.ms2mml");
            File.WriteAllText(path, new string('x', 5000));
            int boxes = r.Boxes.Count;
            Assert.That(r.C.SaveMmlFile(Path.Combine(path, "under-a-file.ms2mml")), Is.False);
            Assert.That(r.Boxes.Count, Is.EqualTo(boxes + 1));
            Assert.That(r.Boxes.Last().Msg, Is.EqualTo(Tx("s_writemusic_error_savefile")));
            using (var old = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                Assert.That(r.C.SaveMmlFile(path), Is.True);
                Assert.That(new StreamReader(old).ReadToEnd(), Is.EqualTo(new string('x', 5000)), "the old file is not written in place");
            }
            Assert.That(Directory.GetFiles(dir), Is.EqualTo(new[] { path }));
            Assert.That(Open(set).C.LoadMmlFile(path), Is.True);
        }
        finally { Directory.Delete(dir, true); }
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void Save_and_load_round_trip_a_score_file(string set)
    {
        var r = Open(set);
        var path = Path.Combine(Path.GetTempPath(), "gd-score-" + Guid.NewGuid().ToString("N") + ".ms2mml");
        try
        {
            r.C.LoadText("L4 CDEF:L4 GAB");
            Assert.That(r.C.SaveMmlFile(path), Is.True);
            var r2 = Open(set);
            Assert.That(r2.C.LoadMmlFile(path), Is.True);
            r2.C.RefreshPianoRoll();
            Assert.That(r2.C.Drawn.Count, Is.EqualTo(7));
        }
        finally { File.Delete(path); }
    }

    // OnClickSaveFile (uiwritemusicdialog.cpp:1048-1065): the save dialog's pick; ".ms2mml" added when the path holds it nowhere
    // (CStringW::Find, case kept). The port's pick answers later: a dialog closed meanwhile saves nothing.
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void Saving_asks_the_save_dialog_and_adds_the_extension_only_when_the_path_lacks_it(string set)
    {
        var r = Open(set);
        var dir = Path.Combine(TestContext.CurrentContext.WorkDirectory, "gd-save-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            r.C.LoadText("L4 C:L4 D");
            r.Host.Set(r.Host.Entity, "m_totalLength", 2);
            int asked = 0;
            string pick = Path.Combine(dir, "song");
            r.C.PickSavePath = done => { asked++; done(pick); };
            Assert.That(r.C.OnCallback("onClickSaveFile", null), Is.True);
            Assert.That(asked, Is.EqualTo(1));
            Assert.That(File.Exists(pick + ".ms2mml"), Is.True);

            pick = Path.Combine(dir, "kept.ms2mml.bak");
            r.C.OnCallback("onClickSaveFile", null);
            Assert.That(File.Exists(pick), Is.True, "the extension inside the path is enough");

            pick = Path.Combine(dir, "UPPER.MS2MML");
            r.C.OnCallback("onClickSaveFile", null);
            Assert.That(File.Exists(pick + ".ms2mml"), Is.True, "the find keeps the case");

            pick = "";
            r.C.OnCallback("onClickSaveFile", null);
            Assert.That(Directory.GetFiles(dir).Length, Is.EqualTo(3), "a cancelled pick saves nothing");

            Action<string> later = null;
            r.C.PickSavePath = done => later = done;
            r.C.OnCallback("onClickSaveFile", null);
            r.C.Close();
            r.Settle();
            Assert.That(r.C.IsClosed, Is.True);
            later(Path.Combine(dir, "late"));
            Assert.That(Directory.GetFiles(dir).Length, Is.EqualTo(3), "a pick after the close saves nothing");
        }
        finally { Directory.Delete(dir, true); }
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void An_empty_score_shows_its_error_and_asks_no_save_dialog(string set)
    {
        var r = Open(set);
        r.Host.Set(r.Host.Entity, "m_totalLength", 0);
        int asked = 0;
        r.C.PickSavePath = done => { asked++; done(null); };
        r.C.OnCallback("onClickSaveFile", null);
        Assert.That(asked, Is.EqualTo(0));
    }

    // ImportMmlFile (uiwritemusicdialog.cpp:1146-1153): the open dialog's pick loads.
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void Loading_asks_the_open_dialog_and_loads_its_pick(string set)
    {
        var r = Open(set);
        var path = Path.Combine(TestContext.CurrentContext.WorkDirectory, "gd-load-" + Guid.NewGuid().ToString("N") + ".ms2mml");
        try
        {
            File.WriteAllText(path, "<ms2><melody><![CDATA[\nL4 CDE\n]]></melody></ms2>");
            r.C.PickLoadPath = done => done(path);
            Assert.That(r.C.OnCallback("onClickLoadFile", null), Is.True);
            var dp = r.Host.Get(r.Host.Child("m_tabMusic"), "dataProvider");
            Assert.That(r.Host.Get(r.Host.Invoke(dp, "requestItemAt", 0), "content")?.ToString(), Does.Contain("L4 CDE"));
        }
        finally { File.Delete(path); }
    }

    // onClickHelpStoryBook (:473-481): the cartoon dialog opens the WriteMusicStoryBookID book; the web page button the constant.
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void The_help_buttons_open_the_story_book_constant_and_the_web_page_constant(string set)
    {
        var r = Open(set);
        var books = new List<int>();
        var urls = new List<string>();
        r.C.StoryBookId = 77;
        r.C.OpenBook = books.Add;
        r.C.WebPageUrl = "http://example.com/music";
        r.C.OpenUrl = urls.Add;
        Assert.That(r.C.OnCallback("onClickHelpStoryBook", null), Is.True);
        Assert.That(r.C.OnCallback("onClickHelpWebPage", null), Is.True);
        Assert.That(books, Is.EqualTo(new[] { 77 }));
        Assert.That(urls, Is.EqualTo(new[] { "http://example.com/music" }));
    }

    // CheckMusicTitle's error package (commonstringtable.cpp:851-866) and the constants (constantsblocks.cpp:1504-1505) on the data.
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void The_title_check_texts_and_the_help_constants_load(string set)
    {
        var (packs, _) = Data();
        var t = GameTables.Shared(packs, "en");
        foreach (var k in new[] { "s_ban_check_title_err_min_length", "s_ban_check_title_err_max_length", "s_ban_check_title_err_invalid_char",
                     "s_ban_check_title_err_invalid_char_space", "s_ban_check_title_err_any_word" })
            Assert.That(t.Common(k), Is.Not.Null.And.Not.Empty, k);
        var checker = Ms2.Formats.Text.BanTextChecker.FromPacks(packs, "en");
        Assert.That(checker.CheckMusicTitle("Ab", out var msg), Is.EqualTo(1));
        Assert.That(msg, Is.EqualTo(t.Common("s_ban_check_title_err_min_length").Replace("{0}", "3")));
        Assert.That(t.WriteMusicDetailWebPage, Is.Not.Null);
        TestContext.Out.WriteLine($"{set}: WriteMusicDetailWebPage=\"{t.WriteMusicDetailWebPage}\" WriteMusicStoryBookID={t.WriteMusicStoryBookId}");
        // the UGC terms box's guide constants (constantsblocks.cpp:1502-1503)
        Assert.That(t.UgcInfoDetailViewPage, Is.Not.Null);
        TestContext.Out.WriteLine($"{set}: UGCInfoDetailViewPage=\"{t.UgcInfoDetailViewPage}\" UGCInfoStoryBookID={t.UgcInfoStoryBookId}"
            + $" UGCAttention={t.UgcAttention} UGCInfringementCenter={t.UgcInfringementCenter}");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void A_file_past_the_note_limit_shows_the_uncut_total_and_still_loads_the_cut_text(string set)
    {
        var r = Open(set, noteMax: 10);
        var path = Path.Combine(TestContext.CurrentContext.WorkDirectory, "gd-limit-" + Guid.NewGuid().ToString("N") + ".ms2mml");
        try
        {
            File.WriteAllText(path, "<ms2><melody><![CDATA[\nL4 CDEFGABCD\n]]></melody><chord index=\"1\"><![CDATA[\nL4 CD\n]]></chord></ms2>");
            Assert.That(r.C.LoadMmlFile(path), Is.True);
            Assert.That(r.Boxes.Last().Msg, Is.EqualTo(Ms2.Quest.ClientFormat.Format(Tx("s_writemusic_error_loadfile_maxlength"), 12, 10)), "the total counts the uncut melody");
            r.C.RefreshPianoRoll();
            Assert.That(r.C.Drawn.Count, Is.EqualTo(7), "the cut melody L4 CDEFGAB loads; no chord once the melody fills the limit");
        }
        finally { File.Delete(path); }
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void Loading_text_clears_the_dirty_flag_and_skips_empty_parts(string set)
    {
        var r = Open(set);
        r.Host.Set(r.Host.Entity, "m_dirtyMusicScore", true);
        r.C.LoadText(":L4 CDEF::L4 GAB");
        Assert.That(Rt.ToBoolean(r.Host.Get(r.Host.Entity, "m_dirtyMusicScore")), Is.False, "SetTabFromText clears the dirty flag");
        r.C.RefreshPianoRoll();
        Assert.That(r.C.Drawn.Count, Is.EqualTo(7), "every written part draws");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void Closing_without_a_preview_keeps_the_live_slot_and_go_first_zeroes_the_timer(string set)
    {
        var r = Open(set);
        r.C.OnClickPlayStart(7, r.Tabs("L1 C"), 0);
        r.Tick += 1500;
        r.Settle();
        Assert.That(r.C.OnCallback("onClickPlayGoFirstAndPause", null), Is.True);
        Assert.That(r.C.Playing, Is.False);
        var timer = r.Host.Child("m_timer", r.Host.Child("m_playingMusic"));
        Assert.That(Rt.ToString(r.Host.Get(timer, "text")), Is.EqualTo(Ms2.Quest.ClientFormat.Format(Tx("s_writemusic_text_playtimer_cur"), 0, 0)));
        r.M.OnPacket(new InstrumentMessage.ScoreStart(0, 0, 5, default, 100, 40, 0, false, ""));
        Assert.That(r.M.SlotOf(0), Is.EqualTo(0));
        r.C.Close();
        Assert.That(r.M.SlotOf(0), Is.EqualTo(0), "closing with no preview playing leaves the shared key 0 slot");
    }

    // ---- the session (the score item) ------------------------------------------------------------------------------
    /// <summary>SendPacketThrottled runs on the process tick (GetTickCountMs2, packet.cpp:241): a new session's clock at 0
    /// does not hold a request for the old session's time; the concert dialog's sends use the same clock.</summary>
    [Test]
    public void The_score_text_throttle_runs_on_the_process_tick_not_the_session_clock()
    {
        // read between two reads of the process tick: the value is the process tick whatever the load (no wall-clock tolerance)
        long lo = Environment.TickCount64;
        var m = new InstrumentManager { ClientTick = () => 0 };
        long managerTick = m.ThrottleTick();
        var c = new MusicConcertDialogController();
        long concertTick = c.ThrottleTick();
        long hi = Environment.TickCount64;
        Assert.That(managerTick, Is.InRange(lo, hi));
        Assert.That(concertTick, Is.InRange(lo, hi), "the concert's sends share the table");
    }


    /// <summary>SendScoreText goes through SendPacketThrottled(key 10, 3000 ms) (instrumentmanager.cpp:1075-1080).</summary>
    [Test]
    public void The_score_text_request_waits_three_seconds()
    {
        var sent = new List<IOutPacket>();
        int tick = 5000;
        var m = new InstrumentManager { Send = sent.Add, ThrottleTick = () => tick, Throttle = new PacketThrottle() };
        m.SendScoreText(1);
        tick += 2999;
        m.SendScoreText(2);
        Assert.That(sent, Is.EqualTo(new[] { PlayInstrumentRequest.ScoreText(1) }));
        tick += 1;
        m.SendScoreText(2);
        Assert.That(sent, Is.EqualTo(new[] { PlayInstrumentRequest.ScoreText(1), PlayInstrumentRequest.ScoreText(2) }));
    }

    [Test]
    public void A_blank_score_cannot_open_while_a_written_one_is_viewed_and_the_reverse()
    {
        var sent = new List<IOutPacket>();
        var errors = new List<string>();
        var m = new InstrumentManager { Send = sent.Add, FindItem = uid => ScoreItem(uid, "Me"), Throttle = new PacketThrottle() };
        var s = new WriteMusicSession { LocalName = () => "Me", Notice = errors.Add, Common = k => k };
        s.Attach(m);
        Assert.That(s.ViewScore(ScoreItem(1, "Me")), Is.True);
        Assert.That(sent.Select(p => ((PlayInstrumentRequest)p).Mode), Is.EqualTo(new byte[] { 10 }), "the text is requested once");
        Assert.That(s.BeginWriteWithItem(ScoreItem(2)), Is.False);
        Assert.That(errors.Last(), Is.EqualTo("s_writemusic_error_cant_write_when_viewscore"));
        s.Mode = 1;
        Assert.That(s.ViewScore(ScoreItem(3, "Me")), Is.False);
        Assert.That(errors.Last(), Is.EqualTo("s_writemusic_error_cant_viewscore_when_write"));
        s.Mode = 0;
        Assert.That(s.ViewScore(ScoreItem(4, "Other")), Is.False);
        Assert.That(errors.Last(), Is.EqualTo("s_writemusic_error_not_write_myself"));
        Assert.That(s.ViewScore(ScoreItem(5, "Me", state: 1)), Is.False);
        Assert.That(errors.Last(), Is.EqualTo("s_writemusic_error_cant_edit"));
        Assert.That(s.ViewScore(ScoreItem(6, "")), Is.False);
        Assert.That(errors.Last(), Is.EqualTo("s_writemusic_error_cant_know_writer"));
    }

    [Test]
    public void A_cached_score_text_opens_without_a_request_and_the_answer_opens_the_dialog()
    {
        var sent = new List<IOutPacket>();
        int opened = 0;
        var m = new InstrumentManager { Send = sent.Add, Throttle = new PacketThrottle() };
        var s = new WriteMusicSession { LocalName = () => "Me", Common = k => k, OpenDialog = () => opened++ };
        m.FindItem = _ => ScoreItem(1, "Me");
        s.Attach(m);
        s.ViewScore(ScoreItem(1, "Me"));
        m.OnPacket(new InstrumentMessage.ScoreText(1, "CDE"));
        Assert.That(opened, Is.EqualTo(1));
        Assert.That(s.Text, Is.EqualTo("CDE"));
        s.Mode = 0;
        sent.Clear();
        s.ViewScore(ScoreItem(1, "Me"));
        Assert.That(sent, Is.Empty, "the cache answers");
        Assert.That(opened, Is.EqualTo(2));
    }

    [Test]
    public void A_score_text_already_cached_keeps_its_first_text()
    {
        var s = new WriteMusicSession { LocalName = () => "Me", Common = k => k };
        s.ShowScoreText(1, "CDE");
        s.ShowScoreText(1, "GAB");
        Assert.That(s.Texts[1], Is.EqualTo("CDE"), "m_texts.insert keeps the first");
    }

    [Test]
    public void Viewing_a_score_the_bag_no_longer_holds_asks_nothing()
    {
        var sent = new List<IOutPacket>();
        var m = new InstrumentManager { Send = sent.Add, Throttle = new PacketThrottle() };
        var s = new WriteMusicSession { LocalName = () => "Me", Common = k => k };
        s.Attach(m);
        Assert.That(s.ViewScore(ScoreItem(1, "Me")), Is.True);
        Assert.That(sent, Is.Empty);
    }

    [Test]
    public void Editor_flags_count_references_and_report_other_flags()
    {
        var m = new InstrumentManager();
        m.AddFlags(1);
        Assert.That(m.HasOtherFlags(1), Is.False);
        m.AddFlags(2);
        Assert.That(m.HasOtherFlags(1), Is.True);
        m.RemoveFlags(2);
        m.RemoveFlags(1);
        Assert.That(m.HasOtherFlags(0), Is.False);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void A_preview_frame_in_the_same_second_sets_only_the_moved_line_and_the_line_follows(string set)
    {
        // vfunc_72 sets the timer text, the bar and the play line every frame; ours sets each only when it changes. The 60 frames
        // 5 ms apart move the line 30 times; each x set passes its value through the display object's setter as a one-element
        // argument array (32 bytes), the only allocation left
        var r = Open(set);
        r.Tick = 1_000_000;
        r.C.OnClickPlayStart(7, r.Tabs("L1 CDEFGAB"), 0);
        Assert.That(r.C.Playing, Is.True);
        r.C.Update();
        long least = long.MaxValue;
        for (int round = 0; round < 3; round++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 60; i++) { r.Tick += 5; r.C.Update(); }
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        TestContext.WriteLine($"60 preview frames in one second: {least} bytes");
        Assert.That(least, Is.LessThanOrEqualTo(30 * 32));
        int t = r.Tick - r.C.StartTick;
        var line = r.Host.Child("m_playingLine", r.Host.Child("m_playLine"));
        Assert.That(Rt.ToNumber(r.Host.Get(line, "x")), Is.EqualTo(t % WriteMusicDialogController.PageMs / 10 + 35 - 15));
        r.Tick += 1500;
        r.C.Update();
        var timer = r.Host.Child("m_timer", r.Host.Child("m_playingMusic"));
        Assert.That(Rt.ToString(r.Host.Get(timer, "text")), Is.EqualTo(Ms2.Quest.ClientFormat.Format(Tx("s_writemusic_text_playtimer_cur"), 0, 2)), "the next second's text");
        Assert.That(Rt.ToNumber(r.Host.Get(r.Host.Child("m_playBar"), "value")), Is.EqualTo(2));
        r.C.StopPlayback();
        Assert.That(Rt.ToNumber(r.Host.Get(line, "x")), Is.EqualTo(WriteMusicDialogController.RollLeft));
    }

    /// <summary>GetNoteTooltip (@0x140ff5be0, uiwritemusicdialog.cpp:1693-1706): the part's name is $s_writemusic_tab_N with the tab's own
    /// number, from 0, a row of the movies' string table (korflash.xml; stringcommon.xml has none of them).</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheNoteTooltipNamesTheTabTheNoteIsOn(string set)
    {
        var r = Open(set);
        var packs = Data().Item1;
        var flash = Ms2.Formats.World.GameStrings.FlashTable(packs, "en", LobbyFeatures.LocaleOf(packs));
        r.Host.Player.Translate = k => flash.GetValueOrDefault(k, k);
        var names = Enumerable.Range(0, WriteMusicDialogController.MaxTabs).Select(tab => flash["$s_writemusic_tab_" + tab]).ToArray();
        if (DataSets.Name != "cms2") Assert.That(names.Take(3), Is.EqualTo(new[] { "Melody", "Harmony A", "Harmony B" }));
        for (int tab = 0; tab < names.Length; tab++)
            Assert.That(r.C.NoteTooltip(tab, 60), Does.Contain(">" + names[tab] + "<"), $"tab {tab}");
    }
}
