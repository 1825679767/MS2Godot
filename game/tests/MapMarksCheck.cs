using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.WorldMap;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Check scene (res://tests/map_marks.tscn): the minimap's marks and the world map's field in the running HUD, over a session
/// without a server. <c>--mode town</c> (a field with a telescope): the telescope's mark and its first use, a wild pet's mark by the
/// proxy packet's modes and gone at a session reset, the own marker's dead frame, every portal's tooltip and a boss dungeon's portal.
/// <c>--mode home</c> and <c>--mode dungeon</c> (a field without a tile): the world map shows the field the player came from. Pictures
/// with --shot-dir DIR --tag TAG on a display. Prints the marks, the tooltips and the refresh's bytes per frame. Quits with 0 when all
/// checks hold, else 1.
/// </summary>
public partial class MapMarksCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new MapMarksDriver());
    }
}

/// <summary>The check's driver, at the tree root so it outlives the scene change to the HUD.</summary>
public partial class MapMarksDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const int CameFrom = 2000001, WildPet = 77;
    readonly List<string> bad = new();
    string mode = "town", shotDir, tag = "run";
    int from = CameFrom;
    LiveSession session;
    HudScene hud;

    static object Get(object o, string name) => o?.GetType().GetField(name, Private)?.GetValue(o);
    void Check(bool ok, string what) { if (!ok) { bad.Add(what); GD.Print("map marks FAIL: " + what); } }
    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    async Task<bool> Until(Func<bool> cond, int frames)
    {
        for (int i = 0; i < frames; i++) { if (cond()) return true; await Frames(1); }
        return cond();
    }

    async Task Shot(string name)
    {
        if (string.IsNullOrEmpty(shotDir) || DisplayServer.GetName() == "headless") return;
        await Frames(20);
        DirAccess.MakeDirRecursiveAbsolute(shotDir);
        GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(shotDir, $"{tag}_{name}.png"));
    }

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--mode") mode = args[i + 1];
            else if (args[i] == "--shot-dir") shotDir = args[i + 1];
            else if (args[i] == "--tag") tag = args[i + 1];
            else if (args[i] == "--from") from = int.Parse(args[i + 1]);
        }
        session = new LiveSession();
        typeof(LiveSession).GetField("selfObject", Private)!.SetValue(session, 1);
        typeof(LiveSession).GetProperty("Instance")!.SetValue(null, session);
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
        CallDeferred(nameof(Run));
    }

    async void Run()
    {
        try
        {
            if (!await Until(() => (hud = GetTree().CurrentScene as HudScene) != null && Field.LoadComplete, 6000)) Check(false, "the HUD's field did not load");
            else
            {
                await Frames(60);
                if (mode == "town") await Town();
                else await WorldMapFrom();
            }
        }
        catch (Exception e) { Check(false, "exception: " + e); }
        typeof(LiveSession).GetProperty("Instance")!.SetValue(null, null);
        GD.Print(bad.Count == 0 ? $"map marks: {mode} OK" : $"map marks: {mode} {bad.Count} failures");
        GetTree().Quit(bad.Count == 0 ? 0 : 1);
    }

    async Task Town()
    {
        if (!await Until(() => Get(hud, "minimapSide") is MinimapController { FieldClip: not null } && Get(hud, "minimap") is MovieDialog { Loaded: true }, 1200))
        {
            Check(false, "the minimap did not load");
            return;
        }
        var c = (MinimapController)Get(hud, "minimapSide");
        var view = ((MovieDialog)Get(hud, "minimap")).View;
        await Frames(60);
        Cost(c, "loaded");
        await Shot("town");

        var scopes = c.Marks.Where(m => m.TelescopeId != 0).ToList();
        GD.Print($"map marks: {scopes.Count} telescopes [{string.Join(",", scopes.Select(m => m.TelescopeId))}]");
        Check(scopes.Count > 0, "no telescope mark");
        Check(scopes.All(m => m.Entity.Frame == "disabled"), "an unused telescope's mark is lit");
        if (scopes.Count > 0)
        {
            var s = scopes[0];
            GD.Print("map marks: telescope tooltip " + Tooltip(c, s.UserFunction));
            Hover(view, s.Clip);
            await Shot("telescope_before");
            session.Me.UsedInteractIds.Add(s.TelescopeId);
            ((Action<int>)Get(session, "TelescopeFound"))?.Invoke(s.TelescopeId);
            Check(s.Entity.Frame == "enabled", "the used telescope's mark did not light");
            Check(scopes.Skip(1).All(m => m.Entity.Frame == "disabled"), "another telescope's mark lit");
            await Shot("telescope_after");
        }

        var (me, _, _) = c.LocalPlayer();
        int npc = World.FieldContents.Npcs(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir)).Find(60000001) != null ? 60000001 : c.Npcs[0].Row.Id;
        session.PetProxies.Apply(9, WildPet, 1, npc, new Vec3(me.X + 900, me.Y + 300, me.Z));
        Check(c.PetMarkShown(WildPet) == true, "the wild pet has no mark");
        await Frames(30);
        if (c.Pets.Count > 0) { GD.Print("map marks: pet tooltip " + c.Pets[0].Name); Hover(view, c.Pets[0].Clip); }
        await Shot("pet");
        Cost(c, "a pet more");
        session.PetProxies.Clear();
        Check(c.PetMarkShown(WildPet) == null, "the pet's mark stays after its proxy went");

        session.Me.Dead = true;
        await Frames(10);
        Check((string)Get(c, "playerState") == "die", "the own marker is not dead");
        await Shot("dead");
        session.Me.Dead = false;
        await Frames(10);
        Check((string)Get(c, "playerState") == "idle", "the own marker stays dead after the revival");

        int texts = 0;
        MinimapController.Mark longest = null;
        int most = 0;
        foreach (var m in c.Marks.Where(m => m.HasPortal && m.Clip != null))
        {
            string text = Tooltip(c, m.UserFunction);
            if (string.IsNullOrEmpty(text)) continue;
            texts++;
            GD.Print($"map marks: portal {m.PortalId} {m.Entity.Icon} -> {text.ReplaceLineEndings(" | ")}");
            if (text.Length > most) { most = text.Length; longest = m; }
        }
        Check(texts > 0, "no portal has a tooltip");
        if (longest != null) { Hover(view, longest.Clip); await Shot("portal_tooltip"); }

        var rooms = c.Icons.DungeonRooms?.Invoke();
        var boss = rooms?.RoomList.FirstOrDefault(r => r.IsUseBossIcon && r.Id >= 100000);
        GD.Print($"map marks: boss room {boss?.Id}");
        if (boss != null)
        {
            var at = new Vec3(me.X - 900, me.Y + 300, me.Z);
            var portal = MinimapController.PortalMark(c.Icons, CameFrom, new LivePortal { Id = (int)boss.Id, Type = 8, Minimap = true, Shown = true, Position = at });
            Check(portal?.Entity.Icon == "boss_portal", $"the boss dungeon's icon is {portal?.Entity.Icon}");
            c.AddPortal(portal);
            await Frames(30);
            if (portal?.Clip != null) Hover(view, portal.Clip);
            await Shot("boss_dungeon");
        }
    }

    /// <summary>The field entry the player came by, as the session gives it, then the world map opened where the HUD stands.</summary>
    async Task WorldMapFrom()
    {
        var trail = (WorldMapFieldTrail)Get(hud, "worldMapTrail");
        int here = (int)typeof(HudScene).GetField("xblockFieldId", Private)!.GetValue(hud)!;
        if (mode == "home") session.HomeReturnMap = from;
        else { trail.Entered(from, null); trail.Entered(here, null); }
        typeof(HudScene).GetMethod("ToggleWorldMap", Private)!.Invoke(hud, null);
        if (!await Until(() => Get(hud, "worldMap") is MovieDialog { Loaded: true }, 1200)) { Check(false, "the world map did not open"); return; }
        await Frames(60);
        var map = (WorldMapController)Get(hud, "worldMapSide");
        int shown = (int)typeof(WorldMapController).GetMethod("GetFieldToShow", Private)!.Invoke(map, null)!;
        GD.Print($"map marks: world map opened in {here} shows {shown}");
        Check(shown == from, $"the world map shows {shown}, not {from}");
        await Shot("worldmap");
    }

    static string Tooltip(MinimapController c, Func<object[], object> f) =>
        f?.Invoke(new object[] { "tooltip" }) is AsObject tip ? Rt.ToString(c.Host.Get(tip, "text")) : null;

    static void Hover(As3View view, AsObject clip)
    {
        if (clip is not AsDisplayObject d) return;
        var (x, y) = d.LocalToGlobal(0, 0);
        var pos = view.GetGlobalTransformWithCanvas() * new Vector2((float)x, (float)y);
        Input.ParseInputEvent(new InputEventMouseMotion { Position = pos, GlobalPosition = pos });
    }

    static void Cost(MinimapController c, string when)
    {
        const int n = 600;
        ulong now = Time.GetTicksMsec();
        for (int i = 0; i < 40; i++) c.Process(now);
        long a0 = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < n; i++) c.Process(now);
        double per = (GC.GetAllocatedBytesForCurrentThread() - a0) / (double)n;
        GD.Print($"map marks: {when}: {c.Marks.Count} marks, {c.Pets.Count} pets, {per:F1} B per refresh");
    }
}
