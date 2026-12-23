using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Maple2.PacketLib.Tools;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/talk_side_wiring.tscn) of the hooks between the session, the field and the HUD's windows, in the HUD with a
/// LiveSession that has no server:
/// - a talk's exp and meso rewards (NpcTalk mode 3 subs 6 and 7, uitalkcinematic.cpp:1280-1298) with no talk window: on the talk's
///   list, and one reward toast each;
/// - the pet extraction's refused answer: one system notice and no chat line (uipetextractionscrolldialog.cpp:256-266);
/// - the item remake window closes an open pet window (unit_14129cfa0_itemremakeoptiondialog.cpp:246-250);
/// - a cooldown's start and end reach the pet's auto-use rows (uiitemautouseoptiondialog.cpp:566-582);
/// - a side popup's voice plays at the player and its id stops it (uisidepopuptalk_1.cpp:122-145);
/// - a removed player's and a removed npc's cut scene balloons go (NotifyRemoveGameObject, worldservice_1.cpp:3214).
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class TalkSideWiringCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        FieldContents.ShowInputGuide = false;
        var session = new Net.LiveSession();
        typeof(Net.LiveSession).GetProperty("Instance")!.SetValue(null, session);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new TalkSideWiringDriver(session));
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class TalkSideWiringDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    readonly Net.LiveSession session;
    readonly ulong startMs = Time.GetTicksMsec();
    readonly List<string> fails = new(), notChecked = new();
    HudScene hud;
    int wait;
    bool started;

    public TalkSideWiringDriver(Net.LiveSession s) { session = s; }

    void Check(bool ok, string what) { if (!ok) { fails.Add(what); GD.Print("talk side wiring: FAIL " + what); } }

    void Finish()
    {
        typeof(Net.LiveSession).GetProperty("Instance")!.SetValue(null, null);
        if (!session.IsInsideTree()) session.Free();
        string skipped = notChecked.Count == 0 ? "" : "; not checked: " + string.Join(", ", notChecked);
        GD.Print("talk side wiring: " + (fails.Count == 0 ? "OK" : $"FAIL {fails.Count}: " + string.Join("; ", fails)) + skipped);
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
        SetProcess(false);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    async Task<bool> Until(Func<bool> what, int frames)
    {
        for (int i = 0; i < frames; i++) { if (what()) return true; await Frames(1); }
        return what();
    }

    T HudField<T>(string name) where T : class => (T)typeof(HudScene).GetField(name, Private)!.GetValue(hud);
    object HudCall(string name, params object[] args) =>
        typeof(HudScene).GetMethod(name, Private, args.Select(a => a.GetType()).ToArray())!.Invoke(hud, args);
    static bool Up(UiController c) => c is { IsClosed: false } && c.Host?.Entity != null;

    /// <summary>The shown toast's text (NotifyMovie.prepareNotify's title), "" when none is up.</summary>
    static string Toast(RewardNotifyController rn)
    {
        if (rn.Host is not { Entity: not null } host) return "";
        var clip = host.Get(host.Entity, "m_notify");
        if (Ms2.Avm2.Rt.IsNullish(clip)) return "";
        var tf = host.Get(host.Get(clip, "title"), "textField");
        return Ms2.Avm2.Rt.IsNullish(tf) ? "" : Ms2.Avm2.Rt.ToString(host.Get(tf, "htmlText"));
    }

    async Task Rewards()
    {
        var talk = NpcTalk.Current;
        if (talk == null) { Check(false, "the field has no npc talk"); return; }
        var received = (Action<NpcTalkMessage>)typeof(Net.LiveSession).GetField("NpcTalkReceived", Private)!.GetValue(session);
        Check(!talk.Open, "a talk window is open before the rewards");
        received?.Invoke(new NpcTalkMessage.RewardMerat(457));
        received?.Invoke(new NpcTalkMessage.RewardMeso(683));
        var r = session.TalkRewards.Reward;
        Check(r.Merat == 457 && r.Meso == 683, $"the talk's list has exp {r.Merat} and meso {r.Meso}, not 457 and 683");
        Check(ReferenceEquals(talk.TalkRewardData, r), "the npc talk does not read the session's reward list");
        var rn = (RewardNotifyController)HudCall("EnsureRewardNotify");
        var shown = new List<string>();
        string last = "";
        int quiet = 0;
        // every toast shows for some seconds; the queue is over once none has come for a while
        for (ulong t0 = Time.GetTicksMsec(); Time.GetTicksMsec() - t0 < 60_000 && !(shown.Count >= 2 && quiet > 180); await Frames(1))
        {
            string t = Toast(rn);
            quiet = t.Length == 0 || t == last ? quiet + 1 : 0;
            if (t != last && t.Length != 0) shown.Add(t);
            last = t;
        }
        GD.Print($"talk side wiring: {shown.Count} reward toasts: {string.Join(" | ", shown)}");
        Check(shown.Count(t => t.Contains("457")) == 1 && shown.Count(t => t.Contains("683")) == 1, $"the exp and the meso reward gave {shown.Count} toasts: {string.Join(" | ", shown)}");
        r.Clear();
    }

    async Task PetExtraction()
    {
        var items = HudField<UiModel>("hudModel").Tables.Items;
        var scroll = new[] { 20000001, 20000002, 30000001, 40100001 }.Select(id => Item.Create(items, id, 1)).FirstOrDefault(i => i != null);
        if (scroll == null) { Check(false, "no candidate item for the scroll"); return; }
        HudCall("OpenPetExtraction", scroll);
        var c = HudField<PetExtractionScrollDialogController>("petExtraction");
        if (!await Until(() => Up(c), 600)) { Check(false, "the pet extraction window did not open"); return; }
        if (!c.Model.IsFeatureEnabled(PetExtractionScrollDialogController.FeatureId)) { notChecked.Add("the pet extraction's notice (the feature is off in this data)"); c.Close(); return; }
        int notices = hud.SystemNoticesScripted.Count, lines = HudScene.ChatLog.Logs.Count + HudScene.ChatLog.Pending.Count;
        var badge = (Action<PetSkinBadge>)typeof(Net.LiveSession).GetField("PetSkinBadgeReceived", Private)!.GetValue(session);
        badge?.Invoke(new PetSkinBadge(PetSkinBadge.Invalid, 0, 0, 0));
        Check(hud.SystemNoticesScripted.Count == notices + 1, $"the refused extraction showed {hud.SystemNoticesScripted.Count - notices} system notices");
        await Frames(5);
        int added = HudScene.ChatLog.Logs.Count + HudScene.ChatLog.Pending.Count - lines;
        Check(added == 0, $"the refused extraction wrote {added} chat lines");
        c.Close();
        await Frames(30);
    }

    async Task Remake()
    {
        HudCall("OpenPetSystem");
        var pet = HudField<PetSystemDialogController>("petSystem");
        if (!await Until(() => Up(pet), 600)) { Check(false, "the pet window did not open"); return; }
        HudCall("OpenItemRemake");
        var c = HudField<ItemRemakeOptionDialogController>("itemRemake");
        if (!await Until(() => Up(c), 600)) { Check(false, "the item remake window did not open"); return; }
        Check(await Until(() => pet.IsClosed, 600), "the pet window stayed open beside the item remake window");   // its close tween plays first
        c.Close();
        await Frames(30);
    }

    async Task AutoUse()
    {
        if (!hud.OpenItemAutoUseScripted()) { Check(false, "the auto-use window did not open"); return; }
        var c = HudField<ItemAutoUseOptionController>("itemAutoUse");
        if (!await Until(() => Up(c), 600)) { Check(false, "the auto-use window did not load"); return; }
        await Frames(10);
        // a row with a bound slot looks its item up on each cooldown event
        Check(((object[])typeof(ItemAutoUseOptionController).GetField("slotObjects", Private)!.GetValue(c)!).Any(o => o != null), "no auto-use row has its slot");
        if (!await Until(() => ReferenceEquals(HudField<Ms2.Ui.Skills.SkillCooltimes>("cooltimesWired"), session.Cooltimes), 600)) { Check(false, "the HUD did not take the session's cooldowns"); return; }
        int asked = 0;
        var find = c.FindPetItem;
        c.FindPetItem = id => { asked++; return find(id); };
        const ulong key = 0x7FFF_FFF1;
        uint now = (uint)Net.LiveSession.CastTick();
        await Frames(2);
        int idle = asked;
        session.Cooltimes.SetEnd(key, now + 3000, now);
        int atStart = asked - idle;
        Check(idle == 0, $"the rows looked their items up {idle} times without a cooldown");
        Check(atStart > 0, "a cooldown's start did not reach the auto-use rows");
        Check(await Until(() => asked > idle + atStart, 3600), "a cooldown's end did not reach the auto-use rows");
        c.Close();
        await Frames(30);
    }

    void SidePopup()
    {
        var popup = HudField<SidePopupTalkController>("sidePopup");
        if (popup == null) { Check(false, "the HUD has no side popup"); return; }
        var limits = UiAudio.Instance?.EventLimits;
        if (limits == null || FieldAudio.Instance == null) { Check(false, "no sound to play the voice with"); return; }
        var sound = GameOptions.Current.SoundOption;
        bool was = sound.MuteAll;
        sound.MuteAll = false;                       // in memory only
        try
        {
            string voice = DropEffects.SoundGroup + "/09200002";
            int id = popup.PlayVoice(voice);
            Check(id != 0 && limits.SlotOf(id) >= 0, $"the side popup's voice gave the id {id}, which holds no sound");
            popup.StopEffect(id);
            Check(limits.SlotOf(id) < 0, $"the side popup's stop left its voice {id} sounding");
        }
        finally { sound.MuteAll = was; }
    }

    void Balloons()
    {
        const int Pc = 70001, Npc = 70002, Other = 70003;
        var cinematic = session.Cinematic;
        foreach (int id in new[] { Pc, Npc, Other }) cinematic.Apply(new CinematicPacket.BalloonTalk(true, id, "a", 60000, 60000));
        Check(new[] { Pc, Npc, Other }.All(cinematic.BalloonGroups.ContainsKey), "the balloons were not queued");
        var link = typeof(Net.LiveSession).GetField("game", Private)!;
        var before = link.GetValue(session);
        var game = new TcpTransport();
        link.SetValue(session, game);
        try
        {
            var body = new ByteWriter();
            body.WriteInt(Pc);
            game.Incoming.Enqueue(new RawPacket(game.Profile.Number(Inbound.FieldRemoveUser), body.ToArray()));
            typeof(Net.LiveSession).GetMethod("DrainGame", Private)!.Invoke(session, null);
        }
        finally { link.SetValue(session, before); }
        Check(!cinematic.BalloonGroups.ContainsKey(Pc), "a removed player's balloons stayed");
        typeof(Net.LiveSession).GetMethod("OnNpcRemoved", Private)!.Invoke(session, new object[] { Npc });
        Check(!cinematic.BalloonGroups.ContainsKey(Npc), "a removed npc's balloons stayed");
        Check(cinematic.BalloonGroups.ContainsKey(Other), "the balloons of an object that is still there went too");
        cinematic.RemoveGameObject(Other);
    }

    async Task Run()
    {
        try
        {
            await Rewards();
            await PetExtraction();
            await Remake();
            await AutoUse();
            SidePopup();
            Balloons();
        }
        catch (Exception e) { Check(false, "threw " + e); }
        Finish();
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 300_000) { Check(false, "timed out"); Finish(); return; }
        if (started || GetTree().CurrentScene is not HudScene h || !Field.LoadComplete) return;
        if (++wait < 30) return;
        hud = h; started = true;
        _ = Run();
    }
}
