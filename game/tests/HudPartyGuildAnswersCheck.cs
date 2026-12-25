using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/hud_party_guild_answers.tscn) of two calls the managers make into the HUD's parts whether their window is
/// open or not. The guild battle's match asks the champion box with the guild window never opened (FindGuildDialog finds the registered
/// dialog, usercommandcli.cpp:2229) and its yes sends Pvp 4. A party leader change that takes or gives the own lead stops the ensemble the
/// character plays in (OnPartyLeaderChange, partymanager.cpp:1092). The championship's guild (Pvp 4) reaches the guild manager, so the next
/// match asks to join instead of for a guild (guildmanager.cpp:2395). A red lapenshard's skill is learnt at the lapenshard's level
/// (jobsystemcli.cpp:72, :99) until content 0x5b is shut down (mypc.cpp:4338). Quits with 0 when all hold, else 1.
/// </summary>
public partial class HudPartyGuildAnswersCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new HudPartyGuildAnswersDriver());
    }
}

/// <summary>Driver at tree root so it outlives the ChangeSceneToFile into res://ui/hud.tscn.</summary>
public partial class HudPartyGuildAnswersDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const long Self = 11, Other = 12, Third = 13;
    LiveSession session;
    int wait;
    readonly List<string> fails = new();
    readonly ulong startMs = Time.GetTicksMsec();

    void Finish()
    {
        if (LiveSession.Instance == session && session != null && !session.IsInsideTree())
        {
            typeof(LiveSession).GetProperty("Instance")!.SetValue(null, null);
            session.Free();
            session = null;
        }
        foreach (var f in fails) GD.Print("hud_party_guild_answers FAIL: " + f);
        GD.Print(fails.Count == 0 ? "hud_party_guild_answers OK" : $"hud_party_guild_answers {fails.Count} failures");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
        SetProcess(false);
    }

    public override void _Ready()
    {
        session = new LiveSession();
        typeof(LiveSession).GetField("selfObject", Private)!.SetValue(session, 1);   // the HUD opens its game menu
        session.Me.User = new UserBlock { Name = "Hero", Level = 99, JobCode = 10, Job = 100 };
        session.Party.Apply(new PartyInfo(false, 1, Self, new[] { Member(Self, "Hero"), Member(Other, "B"), Member(Third, "C") }, false, 0), Self, false);
        typeof(LiveSession).GetProperty("Instance")!.SetValue(null, session);
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }

    static PartyInfoMember Member(long id, string name) => new(false, new PartyUser { CharacterId = id, Name = name, Level = 50, JobGroup = 10, Job = 100 });

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 240_000) { fails.Add("timed out"); Finish(); return; }
        try
        {
            if (GetTree().CurrentScene is not HudScene hud || !Field.LoadComplete || ++wait < 30) return;
            ChampionBox(hud);
            TargetGuild();
            LapenshardSkill(hud);
            LeaderChange(hud);
            Finish();
        }
        catch (Exception e) { fails.Add("threw " + e); Finish(); }
    }

    void ChampionBox(HudScene hud)
    {
        if (typeof(HudScene).GetField("guild", Private)!.GetValue(hud) != null) fails.Add("the guild window was opened before the check");
        var sent = new List<IOutPacket>();
        var book = session.Guilds;
        book.Send = sent.Add;
        book.InformArena = () => true;
        book.Apply(new GuildMessage(0x28) { Accepted = true });
        var box = MessageBoxQueue.Current();
        if (box?.Extra != "checkChampionGuild") { fails.Add($"the match shows no champion box: {box?.Extra ?? "no box"}"); return; }
        if (string.IsNullOrEmpty(box.Msg)) fails.Add("the champion box has no text");
        box.Listener.OnMessageBox(null, 0, box.Extra + ",checkbox0:1");       // the terms box adds its check box's state
        if (!sent.SequenceEqual(new IOutPacket[] { new PvpRequest(4) })) fails.Add($"the box's yes sent: {string.Join(", ", sent)}");
    }

    void TargetGuild()
    {
        var book = session.Guilds;
        var joins = new List<MessageBoxData>();
        int confirms = 0;
        book.ArenaJoinBoxRequested += joins.Add;
        book.ChampionGuildConfirmRequested += () => confirms++;
        typeof(LiveSession).GetMethod("OnPvp", Private)!.Invoke(session, new object[] { new PvpTargetGuild(777, "Target") });
        if (book.TargetGuildId != 777) fails.Add($"Pvp 4 left the guild manager's target guild at {book.TargetGuildId}");
        book.Apply(new GuildMessage(0x28) { Accepted = true });
        if ((joins.Count, confirms) != (1, 0)) fails.Add($"the match with a target guild: {joins.Count} join boxes and {confirms} champion boxes, want 1 and 0");
    }

    void LapenshardSkill(HudScene hud)
    {
        var model = (Ms2.Ui.UiModel)typeof(HudScene).GetField("hudModel", Private)!.GetValue(hud)!;
        var jobsOf = typeof(HudScene).GetMethod("EnsureSlotJobs", Private)!;
        var worldOf = typeof(HudScene).GetMethods(Private).First(m => m.Name == "QuickSlotWorld" && m.GetParameters().Length == 0);
        var rows = model.Tables.Lapenshards;
        // a red lapenshard (mask 1) whose skill has the row of its level, above the level 1 every free skill has
        var item = rows.ItemIds().Where(id => rows.Get(id) != null && rows.Mask(id) == 1).Select(id => model.Tables.Items.Get(id))
            .FirstOrDefault(d => d != null && d.SkillId != 0 && d.SkillLevel > 1 && model.Tables.Skills.Skills.GetSkillLevelData((uint)d.SkillId, (ushort)d.SkillLevel) != null);
        if (item == null) { fails.Add("the data has no red lapenshard with a skill above level 1"); return; }
        model.Features.Add(0xd3);
        uint skill = (uint)item.SkillId;
        var jobs = (Ms2.Ui.Skills.JobSystem)jobsOf.Invoke(hud, null)!;
        int Level() => jobs.LevelData(skill)?.Level ?? 0;
        int World() => ((Ms2.Ui.Skills.SlotWorld)worldOf.Invoke(hud, null)!).LapenshardLevel(skill);
        int bare = Level();
        session.Lapenshards.Apply(new LapenshardMessage.Equipped(1, item.Id));
        if (Level() != item.SkillLevel || World() != item.SkillLevel)
            fails.Add($"lapenshard {item.Id}'s skill {skill} is at level {Level()} (slot check {World()}), want {item.SkillLevel}");
        session.ContentShutdown.Apply(new ushort[] { 0x5b });
        if (Level() != bare || World() != 0) fails.Add($"with content 0x5b shut down skill {skill} is at level {Level()} (slot check {World()}), want {bare} and 0");
        session.ContentShutdown.Clear();
        session.Lapenshards.Apply(new LapenshardMessage.Unequipped(1));
    }

    void LeaderChange(HudScene hud)
    {
        var manager = (InstrumentManager)typeof(HudScene).GetMethod("EnsureInstrumentManager", Private)!.Invoke(hud, new object[] { session });
        var sent = new List<IOutPacket>();
        manager.Send = sent.Add;
        manager.EnterPcState();
        typeof(InstrumentManager).GetProperty(nameof(InstrumentManager.PcSub))!.SetValue(manager, InstrumentManager.StateEnsemble);
        foreach (var (to, stops, what) in new[] { (Other, 1, "the own lead goes"), (Third, 1, "between two others"), (Self, 2, "the own lead comes") })
        {
            session.Party.Apply(new PartyLeaderChange(to), Self, true);
            if (sent.Count != stops) fails.Add($"{what}: {sent.Count} ensemble stops sent, want {stops}");
        }
        manager.LeavePcState();
    }
}
