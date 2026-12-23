using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Net;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/scene_leave_handlers.tscn): the handlers a dialog hangs on the session leave with it when the game
/// scene is left with the dialog open (a disconnect). The session and its books outlive the HUD, so a handler a dialog removes only in
/// its Unloaded stays for the next character unless the leave closes the dialog, as the client's does (CSceneStateGame::OnLeave,
/// scenestategame.cpp:1318 -> CUIService::CloseClosableDialogs, uiservice.cpp:1496-1510). Each window that hooks the session is opened
/// over an unconnected session; the session's handlers (every delegate field of the session and of the objects it holds) must
/// rise with the open and be back to the count before it after <see cref="SceneChange.GameSceneLeft"/>, with the window closed. Last
/// they are all open together. Quits with 0 when all hold, else 1.
/// </summary>
public partial class SceneLeaveHandlersCheck : Node
{
    public override void _Ready()
    {
        FieldContents.ShowInputGuide = false;
        GetTree().Root.Size = new Vector2I(1280, 720);
        var session = new LiveSession();
        typeof(LiveSession).GetField("selfObject", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(session, 1);
        typeof(LiveSession).GetProperty("Instance")!.SetValue(null, session);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, session);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new SceneLeaveHandlersDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

/// <summary>The check's driver, at the tree root so it outlives the scene change to the HUD.</summary>
public partial class SceneLeaveHandlersDriver : Node
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    const int OpenFrames = 12, CloseFrames = 3;

    sealed record Window(string Field, string Method, object[] Args);

    /// <summary>The HUD's windows that hook the session, by the HUD field that holds the controller.</summary>
    static readonly Window[] Windows =
    {
        new("itemBreak", "ToggleItemBreak", new object[] { false }),
        new("itemRemake", "OpenItemRemake", Array.Empty<object>()),
        new("itemSocketSystem", "OpenItemSocketSystem", Array.Empty<object>()),
        new("shop", "OpenLiveShop", Array.Empty<object>()),
        new("meratMarket", "OpenMeratMarket", new object[] { -1, null }),
        new("meratRegister", "OpenMeratMarketRegister", new object[] { 0, default(Ms2.Net.Packets.MeratKey) }),
        new("blueprintMarket", "OpenBlueprintMarket", Array.Empty<object>()),
        new("skillCompact", "OpenSkillCompact", Array.Empty<object>()),
        new("ugcItemEdit", "OpenUgcItemEdit", new object[] { null }),
        new("skillBook", "OpenSkillBook", Array.Empty<object>()),
        new("housingPoint", "OpenHousingPointOnEntry", Array.Empty<object>()),
        new("store", "OpenStore", Array.Empty<object>()),
        new("blackMarket", "OpenBlackMarket", Array.Empty<object>()),
    };

    HudScene hud;
    LiveSession live;
    int at, wait, failures;
    bool opened;
    Dictionary<string, int> before;
    readonly ulong startMs = Time.GetTicksMsec();

    void Fail(string what) { failures++; GD.Print("scene leave handlers: FAIL " + what); }

    void Finish()
    {
        GD.Print(failures == 0 ? "scene leave handlers OK" : $"scene leave handlers: {failures} failures");
        SetProcess(false);
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    UiController Controller(Window w) => (UiController)typeof(HudScene).GetField(w.Field, Any)!.GetValue(hud);
    bool IsOpen(Window w) => Controller(w) is { IsClosed: false };

    void Open(Window w)
    {
        try { typeof(HudScene).GetMethods(Any).Single(x => x.Name == w.Method && x.GetParameters().Length == w.Args.Length).Invoke(hud, w.Args); }
        catch (Exception e) { Fail($"{w.Field}: the open threw {e.GetBaseException()}"); }
    }

    /// <summary>The handlers on the session: per delegate field of the session, of the own objects it holds and of theirs, the
    /// number of its targets. The HUD's nodes and controllers are not the session's. <paramref name="eventsOnly"/> leaves out the
    /// callbacks a first open sets once for the session's life (delegate properties); with every window opened before, those are
    /// set already and are counted too.</summary>
    Dictionary<string, int> Handlers(bool eventsOnly)
    {
        var counts = new Dictionary<string, int>();
        void Count(Type t, FieldInfo f, Delegate d, string path)
        {
            if (eventsOnly && !t.GetEvents(Any | BindingFlags.DeclaredOnly).Any(e => e.Name.Equals(f.Name, StringComparison.OrdinalIgnoreCase))) return;
            counts[path + "." + f.Name] = d.GetInvocationList().Length;
        }
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        void Walk(object o, string path, int depth)
        {
            if (!seen.Add(o)) return;
            for (var t = o.GetType(); t != null && t.Namespace?.StartsWith("Ms2", StringComparison.Ordinal) == true; t = t.BaseType)
                foreach (var f in t.GetFields(Any | BindingFlags.DeclaredOnly))
                {
                    if (f.FieldType.IsValueType || f.FieldType == typeof(string)) continue;
                    if (f.GetValue(o) is not { } v) continue;
                    if (v is Delegate d) Count(t, f, d, path);
                    else if (depth < 2 && v is not Node && v is not UiController && v is not UiModel
                             && v.GetType().Namespace?.StartsWith("Ms2", StringComparison.Ordinal) == true) Walk(v, path + "." + f.Name, depth + 1);
                }
        }
        Walk(live, "session", 0);
        if (typeof(HudScene).GetField("hudModel", Any)!.GetValue(hud) is UiModel model)
            foreach (var f in typeof(UiModel).GetFields(Any))
                if (f.GetValue(model) is Delegate d) Count(typeof(UiModel), f, d, "model");
        if (Cells() is { } cells)
            foreach (var f in cells.GetType().GetFields(Any))
                if (f.GetValue(cells) is Delegate d) Count(cells.GetType(), f, d, "cells");
        return counts;
    }

    /// <summary>The placed cubes of the field's player, which the housing point window follows.</summary>
    object Cells()
    {
        var player = typeof(HudScene).GetField("player", Any)!.GetValue(hud);
        var cubes = player?.GetType().GetProperty("Cubes", Any)?.GetValue(player) ?? player?.GetType().GetField("Cubes", Any)?.GetValue(player);
        return cubes?.GetType().GetProperty("Cells", Any)?.GetValue(cubes) ?? cubes?.GetType().GetField("Cells", Any)?.GetValue(cubes);
    }

    static List<string> Rises(Dictionary<string, int> from, Dictionary<string, int> to) =>
        to.Where(x => x.Value > from.GetValueOrDefault(x.Key)).Select(x => $"{x.Key} {from.GetValueOrDefault(x.Key)} -> {x.Value}").ToList();

    /// <summary>What the opens need of the session: a skill book, an open npc talk for the shop (which closes when the talk is over),
    /// and the own house for the housing point window. The UGC manager is the HUD's, made at its first use and hooked to the banner
    /// pictures until the HUD's end (_ExitTree): it is made here, so the item edit window's open does not count it.</summary>
    void Prepare()
    {
        var model = (UiModel)typeof(HudScene).GetField("hudModel", Any)!.GetValue(hud);
        typeof(LiveSession).GetProperty(nameof(LiveSession.SkillBook))!.SetValue(live,
            UiFixture.NewCharacterSkillBook(model.Tables.Skills.Jobs, model.Player.SubJob / 10));
        model.HasLocalPlayer = true;
        live.IsTalking = () => true;
        typeof(HudScene).GetMethod("WatchShop", Any)!.Invoke(hud, null);
        typeof(HudScene).GetMethod("Ugc", Any, Type.EmptyTypes)!.Invoke(hud, null);
        typeof(LiveSession).GetField("accountId", Any)!.SetValue(live, 1L);
        typeof(Ms2.Net.CubeMapInfo).GetProperty(nameof(Ms2.Net.CubeMapInfo.Owner))!.SetValue(live.CubeMap, 1L);
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 65_000) { Fail($"timed out at {(at < Windows.Length ? Windows[at].Field : "all")}"); Finish(); return; }
        if (hud == null)
        {
            if (GetTree().CurrentScene is not HudScene h || !Field.LoadComplete
                || GetTree().GetFirstNodeInGroup(FieldContents.Group) is not FieldContents { Portals: not null }) return;
            if (++wait < 30) return;
            hud = h; live = LiveSession.Instance; wait = 0;
            Prepare();
            return;
        }
        if (++wait < (opened ? OpenFrames : CloseFrames)) return;
        wait = 0;
        // the windows one by one, then all of them together
        var turn = at < Windows.Length ? new[] { Windows[at] } : Windows;
        bool eventsOnly = at < Windows.Length;
        if (!opened)
        {
            before = Handlers(eventsOnly);
            foreach (var w in turn) Open(w);
            opened = true;
            return;
        }
        string name = at < Windows.Length ? Windows[at].Field : "all together";
        var up = turn.Where(IsOpen).ToList();
        var hooked = Rises(before, Handlers(eventsOnly));
        if (turn.Length == 1 && up.Count == 0) Fail($"{name}: did not open");
        else if (hooked.Count == 0) Fail($"{name}: hooked nothing");
        GD.Print($"scene leave handlers: {name}: {up.Count} open, hooked {string.Join(", ", hooked)}");
        SceneChange.GameSceneLeft();
        foreach (var w in up) if (IsOpen(w)) Fail($"{name}: {w.Field} is still open after the leave");
        var kept = Rises(before, Handlers(eventsOnly));
        if (kept.Count > 0) Fail($"{name}: {kept.Count} handler(s) kept after the leave: {string.Join(", ", kept)}");
        if (live.BreakManager.DialogOpen) Fail($"{name}: the item break dialog counts as open");
        opened = false;
        if (++at > Windows.Length) Finish();
    }
}
