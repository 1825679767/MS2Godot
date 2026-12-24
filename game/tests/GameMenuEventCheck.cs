using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/game_menu_event.tscn): the game menu's entries of a running event in the HUD as the game wires it
/// (CGameMenuItem::IsVisible @0x140cf0bf0, UIGameMenuDialog::OnNotifyGameEventChanged @0x14193a020). An offline session gets the
/// packets that start and end the events of the menu's set: the entries come, and go again, without a field load. With
/// MS2_MENU_SHOTS=dir and a display it saves before.png, running.png, list.png and after.png there. Quits with 0 on PASS, 1 on FAIL.
/// </summary>
public partial class GameMenuEventCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new GameMenuEventDriver());
    }
}

/// <summary>Driver at tree root so it outlives the ChangeSceneToFile into res://ui/hud.tscn.</summary>
public partial class GameMenuEventDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const int SettleFrames = 90;
    readonly string shots = System.Environment.GetEnvironmentVariable("MS2_MENU_SHOTS");
    LiveSession session;
    HudScene hud;
    int stage, wait;
    List<GameMenuItem> entries;
    List<(int Id, string Name)> events;
    readonly List<string> fails = new();
    readonly ulong startMs = Time.GetTicksMsec();

    void Check(bool ok, string what)
    {
        if (ok) GD.Print("game menu event: ok - " + what);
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
        foreach (var f in fails) GD.PrintErr("game menu event: FAIL - " + f);
        GD.Print($"game menu event: {(fails.Count == 0 ? "ok" : "FAIL")}, {fails.Count} failures");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
        SetProcess(false);
    }

    T Field<T>(string name) => (T)typeof(HudScene).GetField(name, Private)!.GetValue(hud);
    GameMenuController Menu => Field<GameMenuController>("gameMenu");

    static IEnumerable<GameMenuItem> All(IEnumerable<GameMenuItem> items) => items.SelectMany(i => All(i.Children).Prepend(i));

    void Send(byte kind) => session.EventStates.Apply(new GameEventMessage(kind, Array.Empty<ShutdownInteractObjectEvent>(),
        kind == 2 ? events.Select(e => e.Id).ToArray() : Array.Empty<int>(), false)
        { Names = kind == 2 ? Array.Empty<(int, string)>() : events.Select(e => (e.Id, e.Name)).ToArray() });

    void Shot(string name)
    {
        if (string.IsNullOrEmpty(shots) || DisplayServer.GetName() == "headless") return;
        GetViewport().GetTexture().GetImage().SavePng(Path.Combine(shots, name + ".png"));
    }

    /// <summary>The pointer on the first list that holds an entry of an event, so the list drops down.</summary>
    void OpenList()
    {
        var c = Menu;
        foreach (var e in entries)
        {
            int top = c.Table.FindTopId(e.Id);
            if (top == 0 || top == e.Id || c.Table.Find(top)?.Name is not { Length: > 0 } name) continue;
            typeof(HudScene).GetMethod("Hover", Private)!.Invoke(hud, new object[] { $"uigamemenudialog:m_menus.{name}.m_button" });
            return;
        }
    }

    public override void _Ready()
    {
        try
        {
            GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), "en");
            session = new LiveSession();
            typeof(LiveSession).GetProperty("Instance")!.SetValue(null, session);
            GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
        }
        catch (Exception e)
        {
            fails.Add("setup threw " + e);
            Finish();
        }
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 240_000) { fails.Add($"timed out at stage {stage}"); Finish(); return; }
        try { Step(); }
        catch (Exception e)
        {
            fails.Add($"stage {stage} threw {e}");
            Finish();
        }
    }

    void Next() { stage++; wait = 0; }

    void Step()
    {
        switch (stage)
        {
            case 0:
                if (GetTree().CurrentScene is not HudScene h || !Ms2Godot.Field.LoadComplete || ++wait < 10) return;
                hud = h;
                var model = Field<UiModel>("hudModel");
                model.HasLocalPlayer = true;
                model.Player.Level = 60;
                Field<GameSceneHudOpen>("hudOpen").OnLocalPlayerCreated();
                Next();
                return;
            case 1:
                if (Menu?.Host?.Entity == null || Menu.Listed.Count == 0)
                {
                    if (++wait > 600) { fails.Add("game menu never built"); Finish(); }
                    return;
                }
                if (++wait < SettleFrames) return;
                // the entries an event alone shows: the ones that need more (a package quest, a payback) are left out
                entries = All(Menu.Table.TopItems()).Where(i => i.FilterType is "eventType" or "eventID"
                    && Menu.Table.Find(i.Id) is { } def && (def.EnabledBy == null || Menu.EnabledBy(def))).ToList();
                events = entries.Select((i, n) => i.FilterType == "eventID" ? (int.Parse(i.FilterValue), "AnyType") : (900001 + n, i.FilterValue)).ToList();
                Check(entries.Count > 0, $"the menu has {entries.Count} entries of events: {string.Join(", ", entries.Select(i => i.FilterValue))}");
                Check(!entries.Any(i => Menu.Listed.Contains(i.Id)), "none is listed before its event");
                Shot("before");
                Send(1);
                Next();
                return;
            case 2:
                if (++wait < SettleFrames) return;
                foreach (var i in entries) Check(Menu.Listed.Contains(i.Id), $"{i.FilterValue} is listed while its event runs");
                Shot("running");
                OpenList();
                Next();
                return;
            case 3:
                if (++wait < SettleFrames) return;
                Shot("list");
                Send(2);
                Next();
                return;
            case 4:
                if (++wait < SettleFrames) return;
                Check(!entries.Any(i => Menu.Listed.Contains(i.Id)), "none is listed after its event");
                Shot("after");
                Finish();
                return;
        }
    }
}
