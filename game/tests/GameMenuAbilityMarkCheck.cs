using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Avm2;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/game_menu_ability_mark.tscn), riyukuro/MS2Godot#235: the game menu's characterability up mark
/// (FUN_141938850, uigamemenudialog.cpp:1278-1300) in the live open order. Live, the HUD builds with no own MyPC yet, so
/// the game menu waits (GameSceneHudOpen) while CharacterAbility() runs at once; the menu then opens at the MyPC. The menu
/// must still read the HUD's ability table, ability data and quest state, so with the open quest
/// (CharacterAbilityOpenQuestID) rewarded, points left and an unlearned ability at the level, its first RefreshMenu raises
/// the entry's up mark (skipped, with a line that says so, on data whose menu has no such entry). Quits with 0 on PASS, 1 on FAIL.
/// </summary>
public partial class GameMenuAbilityMarkCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new GameMenuAbilityMarkDriver());
    }
}

/// <summary>Driver at tree root so it outlives the ChangeSceneToFile into res://ui/hud.tscn.</summary>
public partial class GameMenuAbilityMarkDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    LiveSession session;
    HudScene hud;
    int stage, wait;
    readonly List<string> fails = new();
    readonly ulong startMs = Time.GetTicksMsec();

    void Check(bool ok, string what)
    {
        if (ok) GD.Print("game menu ability mark: ok - " + what);
        else fails.Add(what);
    }

    void Finish()
    {
        if (LiveSession.Instance == session && session != null && !session.IsInsideTree())
        {
            typeof(LiveSession).GetProperty("Instance")!.SetValue(null, null);
            session.Free();
            session = null;
        }
        foreach (var f in fails) GD.PrintErr("game menu ability mark: FAIL - " + f);
        GD.Print($"game menu ability mark: {(fails.Count == 0 ? "ok" : "FAIL")}, {fails.Count} failures");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
        SetProcess(false);
    }

    T Field<T>(string name) => (T)typeof(HudScene).GetField(name, Private)!.GetValue(hud);

    public override void _Ready()
    {
        try
        {
            var tables = GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), "en");
            session = new LiveSession();   // selfObject -1: the HUD builds before the own FieldAddUser, as live
            session.Quests.Apply(new QuestMessage.Load(new[]
            {
                new QuestRecord { Id = (int)tables.CharacterAbilityOpenQuestID, State = 2 },
            }));
            typeof(LiveSession).GetProperty("Instance")!.SetValue(null, session);
            GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
        }
        catch (Exception e)
        {
            fails.Add("setup threw " + e);
            Finish();
        }
    }

    /// <summary>Entry 0x14's up mark: its item's notifyUp in its top entry's list (SystemDropdown.setNotifyUp), or the top
    /// button's m_notifyUp when it is a top entry itself; null when the menu does not list it.</summary>
    static bool? AbilityUp(GameMenuController c)
    {
        var h = c.Host;
        int top = c.Table.FindTopId(0x14);
        string topName = top == 0 ? null : c.Table.Find(top)?.Name;
        if (string.IsNullOrEmpty(topName)) return null;
        var entry = h.Invoke(h.Child("m_menus"), "getChildByName", topName);
        if (Rt.IsNullish(entry)) return null;
        var button = h.Invoke(entry, "getChildByName", "m_button");
        if (Rt.IsNullish(button)) return null;
        if (top == 0x14) return Rt.ToBoolean(h.Get(h.Get(button, "m_notifyUp"), "visible"));
        var dp = h.Get(button, "dataProvider");
        if (Rt.IsNullish(dp)) return null;
        int n = (int)Rt.ToNumber(h.Get(dp, "length"));
        for (int i = 0; i < n; i++)
        {
            var item = h.Invoke(dp, "requestItemAt", i);
            if (Rt.ToString(h.Get(item, "name")) == "characterability") return Rt.ToBoolean(h.Get(item, "notifyUp"));
        }
        return null;
    }

    /// <summary>Whether the data's table/gamemenu.xml names the CharacterAbility entry with its feature on: read here from
    /// the raw table, so an entry the menu's own reader dropped still fails.</summary>
    static bool MenuHasAbility()
    {
        var packs = Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir);
        var xml = GameStrings.Parse(packs.Read("Xml", "table/gamemenu.xml"));
        return xml.Descendants().Any(e => (string)e.Attribute("id") == "CharacterAbility"
            && LobbyFeatures.IsEnabledByName(packs, (string)e.Attribute("feature")));
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 240_000) { fails.Add($"timed out at stage {stage}"); Finish(); return; }
        try
        {
            switch (stage)
            {
                case 0:
                {
                    if (GetTree().CurrentScene is not HudScene h || !Ms2Godot.Field.LoadComplete) return;
                    if (++wait < 10) return;
                    hud = h;
                    Check(Field<GameMenuController>("gameMenu") == null, "with no own MyPC the game menu waits");
                    Check(Field<CharacterAbilityController>("characterAbility") != null, "the HUD build wired the character abilities");
                    var model = Field<UiModel>("hudModel");
                    model.HasLocalPlayer = true;
                    model.Player.Level = 60;
                    Field<GameSceneHudOpen>("hudOpen").OnLocalPlayerCreated();   // the own MyPC: the waiting set opens
                    wait = 0;
                    stage = 1;
                    return;
                }
                case 1:
                {
                    var c = Field<GameMenuController>("gameMenu");
                    if (c?.Host?.Entity == null || c.Listed.Count == 0) { if (++wait > 600) { fails.Add("game menu never built"); Finish(); } return; }
                    var ability = Field<CharacterAbilityController>("characterAbility");
                    Check(ReferenceEquals(c.AbilityTable, ability.Table) && ReferenceEquals(c.Abilities, ability.Data),
                        "the game menu opened at the MyPC reads the HUD's ability table and data");
                    int quest = (int)Field<UiModel>("hudModel").Tables.CharacterAbilityOpenQuestID;
                    Check(c.IsQuestRewarded(quest), $"the game menu sees the open quest {quest} rewarded");
                    var up = AbilityUp(c);
                    if (up == null && !MenuHasAbility()) GD.Print("game menu ability mark: SKIPPED the up mark, this data's game menu has no characterability entry");
                    else if (up == null) fails.Add("the menu does not list the characterability entry of its table");
                    else Check(up == true, "the first RefreshMenu raises the characterability up mark (points left, unlearned ability)");
                    Finish();
                    return;
                }
            }
        }
        catch (Exception e)
        {
            fails.Add($"stage {stage} threw {e}");
            Finish();
        }
    }
}
