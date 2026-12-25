using Maple2.PacketLib.Tools;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>UIMusicConcertDialog (uimusicconcertdialog.cpp): the six concert buttons, the countdown text and the field property that owns the dialog.</summary>
[DataFixture]
public class MusicConcertDialogTests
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

    static IEnumerable<TestCaseData> Sets()
    {
        yield return DataSets.Name != "gms2" ? new TestCaseData("restore").SetName("Restore") : new TestCaseData("gms2").SetName("Gms2");
    }

    static string Tx(string key) => GameTables.Shared(Data().Item1, "en").Common(key) ?? "";

    sealed class Rig
    {
        public UiHost Host;
        public MusicConcertDialogController C;
        public readonly List<IOutPacket> Sent = new();
        public readonly List<string> Notices = new();
        public readonly List<MessageBoxData> Boxes = new();
        public readonly List<int> Emotions = new();
        public int ServerTick = 1000, ClientTick = 10000;
        public (long, int) State = (7, 61_000);
        public bool CanEmote = true, CameraSwitched;
        public long Local = 7;
        public PacketThrottle Throttle = new();
        public object Child(string n, object parent = null) => Host.Child(n, parent);
        public string Text(object o) => Rt.ToString(Host.Get(o, "text"));
        public void Settle() { for (int i = 0; i < 60; i++) Host.Player.Tick(); }
        public List<byte> Modes() => Sent.Select(p => { var w = new ByteWriter(); p.Write(w); return w.ToArray()[0]; }).ToList();
    }

    static Rig Open(string set, PacketThrottle throttle = null)
    {
        var (packs, src) = Data();
        var r = new Rig();
        if (throttle != null) r.Throttle = throttle;
        r.C = new MusicConcertDialogController
        {
            Send = r.Sent.Add,
            Notice = r.Notices.Add,
            ShowBox = r.Boxes.Add,
            Concert = () => r.State,
            ServerTick = () => r.ServerTick,
            ThrottleTick = () => r.ClientTick,
            LocalCharacterId = () => r.Local,
            CanEmote = () => r.CanEmote,
            StartEmotion = r.Emotions.Add,
            ChangeCamera = () => r.CameraSwitched,
            Throttle = r.Throttle,
        };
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
    public void The_six_buttons_get_their_names(string set)
    {
        var r = Open(set);
        Assert.That(r.Host.Entity, Is.Not.Null);
        string[] keys = { "s_music_concert_abort_play", "s_music_concert_move_stage", "s_music_concert_change_camera", "s_music_concert_firework", "s_music_concert_emotion_shake", "s_music_concert_emotion_clap" };
        for (int i = 0; i < 6; i++)
            Assert.That(r.Text(r.Child("m_actionName", r.Child("m_actionButton" + (i + 1)))), Is.EqualTo(Tx(keys[i])), "button " + (i + 1));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void The_top_text_counts_down_to_the_start_and_then_offers_the_stage(string set)
    {
        var r = Open(set);
        Assert.That(r.Text(r.Child("m_topText")), Is.EqualTo(Tx("s_music_concert_playing_text").Replace("{0}", "1").Replace("{1:02d}", "00").Replace("{1}", "0")), "60 s left");
        if (DataSets.Name != "cms2") Assert.That(r.Text(r.Child("m_topText", null)), Does.Contain("1:00"));
        r.ServerTick = 61_001;
        r.C.Update();
        Assert.That(r.Text(r.Child("m_topText")), Is.EqualTo(Tx("s_music_concert_can_register_text")));
        Assert.That(r.Text(r.Child("m_actionName", r.Child("m_actionButton1"))), Is.EqualTo(Tx("s_music_concert_can_play")));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void The_owner_sees_the_abort_label_only_before_the_start(string set)
    {
        var r = Open(set);
        r.Local = 8;
        r.C.Update();
        Assert.That(r.Text(r.Child("m_actionName", r.Child("m_actionButton1"))), Is.EqualTo(Tx("s_music_concert_can_play")));
        r.Local = 7;
        r.C.Update();
        Assert.That(r.Text(r.Child("m_actionName", r.Child("m_actionButton1"))), Is.EqualTo(Tx("s_music_concert_abort_play")));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void Register_after_the_start_asks_then_sends_mode_11_and_a_no_sends_nothing(string set)
    {
        var r = Open(set);
        r.ServerTick = 61_001;
        r.C.OnActionButton(0);
        Assert.That(r.Boxes.Last().Msg, Is.EqualTo(Tx("s_music_concert_msg_confirm_register")));
        r.Boxes.Last().Callback(1, r.Boxes.Last());
        Assert.That(r.Sent, Is.Empty);
        r.Boxes.Last().Callback(0, r.Boxes.Last());
        Assert.That(r.Modes(), Is.EqualTo(new List<byte> { 11 }));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void Before_the_start_the_owner_unregisters_and_others_get_a_notice(string set)
    {
        var r = Open(set);
        r.C.OnActionButton(0);
        Assert.That(r.Boxes.Last().Msg, Is.EqualTo(Tx("s_music_concert_msg_confirm_unregister")));
        r.Boxes.Last().Callback(0, r.Boxes.Last());
        Assert.That(r.Modes(), Is.EqualTo(new List<byte> { 12 }));
        r.Local = 9;
        r.Boxes.Clear();
        r.C.OnActionButton(0);
        Assert.That(r.Boxes, Is.Empty);
        Assert.That(r.Notices.Last(), Is.EqualTo("s_music_concert_msg_cant_register"));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void Stage_and_firework_buttons_send_modes_13_and_14_throttled(string set)
    {
        var r = Open(set);
        r.C.OnActionButton(1);
        r.C.OnActionButton(1);
        Assert.That(r.Modes(), Is.EqualTo(new List<byte> { 13 }), "once per second");
        r.ClientTick += 1100;
        r.C.OnActionButton(1);
        r.C.OnActionButton(3);
        Assert.That(r.Modes(), Is.EqualTo(new List<byte> { 13, 13, 14 }));
    }

    /// <summary>SendPacketThrottled keeps one table for the client: closing and opening the dialog again does not reset the wait.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void The_wait_outlives_the_dialog(string set)
    {
        var shared = new PacketThrottle();
        var a = Open(set, shared);
        a.C.OnActionButton(3);
        var b = Open(set, shared);
        b.ClientTick = a.ClientTick + 1500;
        b.C.OnActionButton(3);
        Assert.That(b.Sent, Is.Empty, "the firework waits 2000 ms across dialogs");
        b.ClientTick = a.ClientTick + 2000;
        b.C.OnActionButton(3);
        Assert.That(b.Modes(), Is.EqualTo(new List<byte> { 14 }));
    }

    /// <summary>OnLoadComplete binds the movie's m_dragBar (BindDragBar, uimusicconcertdialog.cpp:101).</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void The_movie_has_its_drag_bar(string set)
        => Assert.That(Open(set).Child("m_dragBar"), Is.Not.Null);

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void Emotion_buttons_start_the_emotion_and_send_mode_15_only_when_idle(string set)
    {
        var r = Open(set);
        r.CanEmote = false;
        r.C.OnActionButton(4);
        Assert.That(r.Sent, Is.Empty);
        Assert.That(r.Emotions, Is.Empty);
        r.CanEmote = true;
        r.C.OnActionButton(4);
        r.ClientTick += 2100;
        r.C.OnActionButton(5);
        Assert.That(r.Emotions, Is.EqualTo(new[] { MusicConcertDialogController.LightStickEmotion, MusicConcertDialogController.ClapEmotion }));
        Assert.That(r.Sent, Is.EqualTo(new[] { PlayInstrumentRequest.ConcertEmotion(MusicConcertDialogController.LightStickEmotion), PlayInstrumentRequest.ConcertEmotion(MusicConcertDialogController.ClapEmotion) }));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void The_camera_button_shows_a_notice_when_the_camera_cannot_switch(string set)
    {
        var r = Open(set);
        r.C.OnActionButton(2);
        Assert.That(r.Notices.Last(), Is.EqualTo("s_music_concert_msg_cant_change_camera"));
        r.Notices.Clear();
        r.CameraSwitched = true;
        r.C.OnActionButton(2);
        Assert.That(r.Notices, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void The_fold_button_toggles_the_movie_fold(string set)
    {
        var r = Open(set);
        r.C.OnFold();
        Assert.That(r.C.Folded, Is.True);
        r.C.OnFold();
        Assert.That(r.C.Folded, Is.False);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void A_click_event_on_a_movie_button_reaches_its_handler(string set)
    {
        var r = Open(set);
        var btn = r.Child("m_button", r.Child("m_actionButton2"));
        r.Host.Invoke(btn, "dispatchEvent", r.Host.RT.Construct(r.Host.RT.GetClass("scaleform.clik.events.ButtonEvent"), new object[] { "buttonClick" }));
        Assert.That(r.Modes(), Is.EqualTo(new List<byte> { 13 }));
    }

    [Test]
    public void The_dialog_opens_in_map_2000064_with_feature_0x60_not_with_the_property()
    {
        Assert.That(MusicConcertDialogController.OpensInField(2000064, true), Is.True);
        Assert.That(MusicConcertDialogController.OpensInField(2000064, false), Is.False);
        Assert.That(MusicConcertDialogController.OpensInField(2000065, true), Is.False);
    }

    [Test]
    public void The_music_concert_property_tells_its_owner_start_and_applied_state()
    {
        var f = new FieldProperties();
        var seen = new List<bool>();
        f.MusicConcertApplied += seen.Add;
        Assert.That(f.MusicConcert, Is.EqualTo((0L, 0)));
        f.Apply(new FieldPropertyMessage.Add(new FieldProperty.MusicConcert(5, 1234)));
        Assert.That(f.MusicConcert, Is.EqualTo((5L, 1234)));
        Assert.That(seen, Is.EqualTo(new[] { true }));
        f.Apply(new FieldPropertyMessage.Remove(2));
        Assert.That(f.MusicConcert, Is.EqualTo((0L, 0)));
        Assert.That(seen, Is.EqualTo(new[] { true, false }));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void A_frame_with_the_same_second_allocates_nothing_and_the_next_second_still_shows(string set)
    {
        // FUN_140e6a290 sets the top line and the first label every frame; ours sets them only when they change
        var r = Open(set);
        r.C.Update();
        long least = long.MaxValue;
        for (int round = 0; round < 3; round++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 600; i++) r.C.Update();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        TestContext.WriteLine($"600 concert frames in one second: {least} bytes");
        Assert.That(least, Is.Zero);
        r.ServerTick = 2000;
        r.C.Update();
        Assert.That(r.Text(r.Child("m_topText")), Is.EqualTo(Tx("s_music_concert_playing_text").Replace("{0}", "0").Replace("{1:02d}", "59").Replace("{1}", "59")));
        Assert.That(r.Text(r.Child("m_actionName", r.Child("m_actionButton1"))), Is.EqualTo(Tx("s_music_concert_abort_play")));
        r.ServerTick = 61_001;
        r.C.Update();
        Assert.That(r.Text(r.Child("m_topText")), Is.EqualTo(Tx("s_music_concert_can_register_text")));
        Assert.That(r.Text(r.Child("m_actionName", r.Child("m_actionButton1"))), Is.EqualTo(Tx("s_music_concert_can_play")));
    }
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void The_light_stick_and_clap_rows_are_emotions_and_the_firework_has_an_effect(string set)
    {
        // FUN_14166ed70 enters StateEmotion with the skill row's paramStr; OnPacket type 14 inserts CommonResource +0x598
        var t = GameTables.Shared(Data().Item1, "en");
        foreach (int id in new[] { MusicConcertDialogController.LightStickEmotion, MusicConcertDialogController.ClapEmotion })
        {
            var row = t.Skills.GetSkillData((uint)id);
            TestContext.WriteLine($"{id}: main {row?.MainType} param '{row?.ParamStr}'");
            Assert.That(row, Is.Not.Null, id.ToString());
            Assert.That(row.MainType, Is.EqualTo(EmotionCast.MainTypeEmotion), id.ToString());
            Assert.That(row.ParamStr, Is.Not.Empty, id.ToString());
        }
        string fx = t.CommonResource("EFFECT_INSTRUMENT_CONCERT_FIREWORK");
        TestContext.WriteLine($"firework: '{fx}'");
        Assert.That(fx, Is.Not.Empty);
    }

    /// <summary>vfunc_43 (@0x140e6a050, uimusicconcertdialog.cpp:155-162): after UIDialog's layout the movie entity is placed with
    /// vfunc_2(5, 0, 0x19), the stage's top left corner 25 down, on every stage size (a resize included).</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void The_strip_sits_in_the_top_left_corner_on_every_stage_size(string set)
    {
        var r = Open(set);
        foreach (var (w, h) in new[] { (1600, 1200), (1920, 1080), (2560, 1440) })
        {
            r.Host.Player.StageW = w; r.Host.Player.StageH = h;
            r.C.Layout(w, h);
            double x = Rt.ToNumber(r.Host.Get(r.Host.Entity, "x")), y = Rt.ToNumber(r.Host.Get(r.Host.Entity, "y"));
            TestContext.WriteLine($"{w}x{h}: entity at ({x}, {y})");
            Assert.That((x, y), Is.EqualTo((0.0, 25.0)), $"{w}x{h}");
        }
    }
}
