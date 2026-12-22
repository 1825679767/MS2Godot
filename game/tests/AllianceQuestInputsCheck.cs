using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/alliance_quest_inputs.tscn): the alliance officer's window, opened by the HUD the way an officer's talk
/// opens it, lists the quests the character's fame grade allows (the quest require's fame grade, CQuestManager::vfunc_o10_13,
/// questmanager_2.cpp:501). For every alliance of the data's fame table: each listed quest with a fame grade is listed at that grade's
/// points and not listed one grade below. The character is level 99 with the quests each alliance quest requires done. Prints the
/// listed counts per alliance. Quits with 0 when all hold, else 1.
/// </summary>
public partial class AllianceQuestInputsCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new AllianceQuestInputsDriver());
    }
}

/// <summary>Driver at tree root so it outlives the ChangeSceneToFile into res://ui/hud.tscn.</summary>
public partial class AllianceQuestInputsDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    LiveSession session;
    int stage, wait;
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
        foreach (var f in fails) GD.Print("alliance_quest_inputs FAIL: " + f);
        GD.Print(fails.Count == 0 ? "alliance_quest_inputs OK" : $"alliance_quest_inputs {fails.Count} failures");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
        SetProcess(false);
    }

    public override void _Ready()
    {
        session = new LiveSession();
        typeof(LiveSession).GetField("selfObject", Private)!.SetValue(session, 1);   // the HUD opens its game menu
        session.Me.User = new UserBlock { Name = "Hero", Level = 99, JobCode = 10, Job = 100 };
        typeof(LiveSession).GetProperty("Instance")!.SetValue(null, session);
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 240_000) { fails.Add($"timed out at stage {stage}"); Finish(); return; }
        try
        {
            if (GetTree().CurrentScene is not HudScene hud || !Field.LoadComplete || ++wait < 30) return;
            if (stage == 0)
            {
                session.RaiseTalkUiOpen(AllianceQuestDialogController.UiId);
                stage = 1; wait = 0;
                return;
            }
            var window = (AllianceQuestDialogController)typeof(HudScene).GetField("allianceQuest", Private)!.GetValue(hud);
            if (window == null) { fails.Add("the officer's talk did not open the window"); Finish(); return; }
            Lists(window);
            Finish();
        }
        catch (Exception e) { fails.Add("threw " + e); Finish(); }
    }

    /// <summary>The window's list for every alliance: the window is one per officer, so its npc kind is set to each officer's in turn.</summary>
    void Lists(AllianceQuestDialogController window)
    {
        var fame = window.Fame.Table;
        var ids = new HashSet<int>();
        foreach (var def in fame.Defs)
            foreach (uint id in window.Quests.QuestIdsByAlliance(def.Alliance)) ids.Add((int)id);
        session.Quests.Apply(new QuestMessage.Counts(false, false, ids.ToArray()));
        session.Quests.Apply(new QuestMessage.Counts(true, false, ids.ToArray()));
        foreach (int id in ids)
        {
            var d = window.Quests.Quest(id);
            foreach (uint q in d.RequireQuest) Reward((int)q);
            if (d.SelectableQuest.Length > 0) Reward((int)d.SelectableQuest[0]);
        }
        int alliances = 0;
        foreach (var def in fame.Defs.OrderBy(d => d.Alliance))
        {
            window.NpcKind = def.OfficerNpcKind;
            if (def.OfficerNpcKind == 0 || window.Alliance != def.Alliance) continue;
            var quests = window.Quests.QuestIdsByAlliance(def.Alliance).Select(i => window.Quests.Quest((int)i)).Where(q => q != null).ToList();
            if (quests.Count == 0) continue;
            alliances++;
            int max = fame.GetMaxGrade(def.Alliance);
            var top = At(window, def.Alliance, max);
            var graded = top.Where(q => q.Require.FameGrade > 0).ToList();
            GD.Print($"alliance_quest_inputs: alliance {def.Alliance}: quests {quests.Count}, listed at grade {max}: {top.Count}, of them with a fame grade {graded.Count}; "
                     + "at grade " + string.Join(" ", Enumerable.Range(0, max + 1).Select(g => $"{g}:{At(window, def.Alliance, g).Count}")));
            int want = quests.Count(q => q.Require.FameGrade > 0);
            if (want > 0 && graded.Count == 0) fails.Add($"alliance {def.Alliance}: none of its {want} fame quests is listed at the top grade {max}");
            foreach (var g in graded.GroupBy(q => q.Require.FameGrade))
            {
                var at = At(window, def.Alliance, g.Key).Select(q => q.Id).ToHashSet();
                var below = At(window, def.Alliance, g.Key - 1).Select(q => q.Id).ToHashSet();
                foreach (var q in g)
                {
                    if (!at.Contains(q.Id)) fails.Add($"alliance {def.Alliance}: quest {q.Id} is not listed at its grade {g.Key}");
                    if (below.Contains(q.Id)) fails.Add($"alliance {def.Alliance}: quest {q.Id} is listed below its grade {g.Key}");
                }
            }
        }
        if (alliances < 8) fails.Add($"only {alliances} alliances with an officer and quests");
    }

    List<QuestData> At(AllianceQuestDialogController window, int alliance, int grade)
    {
        int points = grade <= 0 ? -1 : window.Fame.Table.GetGradePoint(alliance, grade);
        session.Fame.Apply(new UserEnvMessage.FameByAlliance(true, new Dictionary<ushort, int> { [(ushort)alliance] = points }));
        return window.ListQuests();
    }

    void Reward(int q)
    {
        if (q == 0) return;
        session.Quests.Apply(new QuestMessage.Start(q, 1_700_000_000, false, new long[] { 0 }));
        session.Quests.Apply(new QuestMessage.Complete(q, 1, 1_700_000_001));
    }
}
