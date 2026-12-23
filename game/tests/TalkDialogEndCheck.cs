using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/talk_dialog_end.tscn) of two talk ends and the dialogs CUIService::FUN_141adc2c0 (uiservice.cpp:1545-1563)
/// closes there, in the HUD with a LiveSession that has no connection and the field's NpcTalk:
/// - a talk end with the wedding invitation (0x4f8e) open: its close (vfunc_67 @0x140fe58e0) calls SendNpcTalkMode0, which returns at
///   once with the talk already over (uitalkcinematic.cpp:1439-1441). So no second NpcTalk 0 and no second talk end, both for the
///   server's end (NpcTalk mode 0) and for the player's (Esc). The player's own close of the dialog in a live talk still ends it.
///   Every NpcTalk 0 of LiveSession.EndTalk and EndTalkMode0 raises TalkEnded, so TalkEnded counts them.
/// - a talk without an npc (the inventory's limit break button: script 10 of npc 0xa7eb82 and UnlimitedEnchantDialog 0x4f97): its
///   end runs ResetTalk as well (cinematiccomponent.cpp:474), so the dialog closes with the talk. A talk that ends at its own load
///   (data without the npc's row) closes the dialogs before the queued one opens, so that one stays.
/// Every one of these ends, and the field's end in a talk, empties the talk's reward list (ResetTalk's m_reward, uitalkcinematic.cpp:1537),
/// although no talk window is up: the next npc's reward page does not show it.
/// The talk without an npc runs first, on the field's NpcTalk; the wedding steps then use this check's own NpcTalk.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class TalkDialogEndCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        var session = new Net.LiveSession();
        typeof(Net.LiveSession).GetProperty("Instance")!.SetValue(null, session);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new TalkDialogEndDriver(session));
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class TalkDialogEndDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const string Invitation = "WeddingInvitationDialog";
    readonly Net.LiveSession session;
    readonly ulong startMs = Time.GetTicksMsec();
    HudScene hud;
    NpcTalk talk;
    FieldNpcs.Placed npc;
    int wait, overs, ended;
    bool started;

    public TalkDialogEndDriver(Net.LiveSession s) { session = s; }

    void Finish(bool ok, string what)
    {
        typeof(Net.LiveSession).GetProperty("Instance")!.SetValue(null, null);
        if (!session.IsInsideTree()) session.Free();
        GD.Print("talk dialog end: " + (ok ? "OK " : "FAIL ") + what);
        GetTree().Quit(ok ? 0 : 1);
        SetProcess(false);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    async Task<bool> Until(System.Func<bool> what, int frames)
    {
        for (int i = 0; i < frames; i++) { if (what()) return true; await Frames(1); }
        return what();
    }

    UiController InvitationDialog() => (UiController)typeof(HudScene).GetField("weddingInvitation", Private)!.GetValue(hud);
    bool InvitationOpen() => InvitationDialog() is { IsClosed: false };

    /// <summary>The talk hands out exp and an affinity; <see cref="RewardLeft"/>: some of it is still on the list.</summary>
    void GiveReward() { session.TalkRewards.OnRewardMerat(450); session.TalkRewards.OnRewardAffinity(5, true); }
    bool RewardLeft() => session.TalkRewards.Reward is { } r && (r.Merat != 0 || r.Affinity != 0 || r.Jackpot);

    /// <summary>A live talk with the npc (m_nTalking and the talk npc's object id) and the talk's open-dialog action for the card.</summary>
    async Task<bool> TalkWithInvitation()
    {
        talk.LiveTalkingForCheck = npc;
        session.TalkNpcId = npc.ObjectId;
        session.RaiseTalkDialogOpen(Invitation, "");
        session.TalkDialogs.OpenPending();          // no talk window in this check: its load is what flushes the queue
        if (!await Until(InvitationOpen, 300)) return false;
        await Frames(30);
        return InvitationOpen();
    }

    /// <summary>A talk without an npc: the inventory's limit break button begins script 10 of npc 0xa7eb82 and opens the window;
    /// the talk's end closes it. On the field's own talk (its scripts and player); null when it holds, else what failed.</summary>
    async Task<string> NoNpcTalk()
    {
        var fieldTalk = NpcTalk.Current;
        if (fieldTalk == null || typeof(NpcTalk).GetField("live", Private)!.GetValue(fieldTalk) != session) return "the field has no live npc talk";
        overs = 0;
        hud.UnlimitedEnchantInventoryScripted();
        if (!fieldTalk.WithoutNpc) { noNpc = "no talk script 10 of npc 0xa7eb82 in the data, the talk without an npc is not checked"; return null; }
        // the window's notices and its reward page read the session's list, which the exp and meso packets fill
        if (typeof(NpcTalk).GetField("side", Private)!.GetValue(fieldTalk) is not TalkCinematicController window) return "the talk without an npc has no window";
        if (!ReferenceEquals(window.Rewards, session.TalkRewards)) return "the talk window does not read the session's talk rewards";
        if (!await Until(() => (fieldTalk.CinematicLoaded && hud.UnlimitedEnchantOpenScripted()) || !fieldTalk.Open, 1800))
            return $"the limit break talk: window loaded {fieldTalk.CinematicLoaded}, dialog open {hud.UnlimitedEnchantOpenScripted()}";
        await Frames(30);
        var ue = (UiController)typeof(HudScene).GetField("unlimitedEnchant", Private)!.GetValue(hud);
        if (!fieldTalk.Open)
        {
            // the talk ended at its load (no data row for the npc: button set 0, CreateComponent none, ShowCurrentPage ends it).
            // ResetTalk's closes run inside ShowCurrentPage, before OnLoadComplete's OpenPendingDialogs (uitalkcinematic.cpp:
            // 277-279), so the queued window opens after them and stays open
            if (overs != 1) return $"the talk without an npc that ended at its load raised TalkOver {overs} times";
            await Frames(90);
            if (!hud.UnlimitedEnchantOpenScripted()) return "the limit break window the talk queued was closed by the talk that ended at its load (the client opens it after the closes)";
            ue?.Close();
            await Until(() => ue == null || ue.IsClosed, 90);
            noNpc = "the talk without an npc ended at its load (no npc data row) before its queued limit break window opened, and the window stayed open";
            return null;
        }
        fieldTalk.End();
        if (!await Until(() => !fieldTalk.Open, 600)) return "the talk without an npc did not end";
        if (!await Until(() => ue == null || ue.IsClosed, 90)) return $"the limit break window stayed open after the talk without an npc ended (TalkOver raised {overs} times)";
        if (overs != 1) return $"the talk without an npc raised TalkOver {overs} times at its end";
        noNpc = "the limit break window closed with the talk without an npc";
        return null;
    }

    string noNpc;

    async Task Run()
    {
        session.TalkOver += () => overs++;
        session.TalkEnded += () => ended++;

        // 1. a talk without an npc ends: its dialogs close (on the field's talk, before this check's own talk takes the session's hooks)
        if (await NoNpcTalk() is { } bad) { Finish(false, bad); return; }
        await Frames(30);

        talk = new NpcTalk(null, new List<FieldNpcs.Placed>(), null, null, session);
        AddChild(talk);
        npc = new FieldNpcs.Placed { Row = new NpcRow { Id = 11003341 }, Root = new Node3D(), ObjectId = 50000172 };

        // 2. the server's end of the talk (NpcTalk mode 0: m_nTalking 0, ResetTalk) with the card open
        if (!await TalkWithInvitation()) { Finish(false, "the talk's open-dialog action did not open the wedding invitation"); return; }
        overs = 0; ended = 0;
        GiveReward();
        talk.LiveTalkingForCheck = null;
        session.TalkNpcId = 0;
        if (RewardLeft()) { Finish(false, "the server's talk end kept the talk's rewards for the next npc"); return; }
        if (overs != 1) { Finish(false, $"the server's talk end raised TalkOver {overs} times"); return; }
        if (!await Until(() => !InvitationOpen(), 90)) { Finish(false, "the wedding invitation stayed open after the server ended the talk"); return; }
        if (ended != 0) { Finish(false, $"the server's talk end with the card open sent {ended} NpcTalk 0 of our own (the client sends none)"); return; }
        await Frames(30);

        // 3. the player's end (Esc: one NpcTalk 0, then ResetTalk) with the card open: the card's close adds none
        if (!await TalkWithInvitation()) { Finish(false, "the second open-dialog action did not open the wedding invitation"); return; }
        overs = 0; ended = 0;
        GiveReward();
        talk.End();
        if (RewardLeft()) { Finish(false, "the player's talk end kept the talk's rewards for the next npc"); return; }
        if (overs != 1) { Finish(false, $"the player's talk end raised TalkOver {overs} times"); return; }
        if (!await Until(() => !InvitationOpen(), 90)) { Finish(false, "the wedding invitation stayed open after the player ended the talk"); return; }
        if (ended != 0) { Finish(false, $"the player's talk end with the card open sent {ended} more NpcTalk 0 (the client sends one, the end's own)"); return; }
        await Frames(30);

        // 4. the player's own close of the card in a live talk still ends the talk (SendNpcTalkMode0 with m_nTalking set)
        if (!await TalkWithInvitation()) { Finish(false, "the third open-dialog action did not open the wedding invitation"); return; }
        overs = 0; ended = 0;
        GiveReward();
        InvitationDialog().Close();
        if (RewardLeft()) { Finish(false, "the card's own close ended the talk and kept its rewards for the next npc"); return; }
        if (ended != 1 || overs != 1 || session.IsTalking()) { Finish(false, $"the card's own close in a live talk: {ended} NpcTalk 0, TalkOver {overs}, talking {session.IsTalking()} (want 1, 1, false)"); return; }
        if (!await Until(() => !InvitationOpen(), 90)) { Finish(false, "the wedding invitation stayed open after its own close"); return; }

        // 5. the field goes in a talk (UISceneGame::vfunc_56, uiscenegame.cpp:300-306: ResetTalk)
        talk.LiveTalkingForCheck = npc;
        GiveReward();
        RemoveChild(talk);
        if (RewardLeft()) { Finish(false, "the field's end in a talk kept its rewards for the next npc"); return; }
        talk.QueueFree();
        Finish(true, $"{noNpc}; each talk end emptied the reward list; the wedding invitation closed at the server's and the player's talk end with no NpcTalk 0 of its own, its own close in a live talk ended the talk");
    }

    async Task RunChecked()
    {
        try { await Run(); }
        catch (System.Exception e) { Finish(false, "threw " + e); }
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 300_000) { Finish(false, "timed out"); return; }
        if (started || GetTree().CurrentScene is not HudScene h || !Field.LoadComplete) return;
        if (++wait < 30) return;
        hud = h; started = true;
        _ = RunChecked();
    }
}
