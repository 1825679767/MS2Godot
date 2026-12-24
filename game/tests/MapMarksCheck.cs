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
        Settings.OriginalInventory = true;   // the marks are read from the movies of the maps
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
            Check(await TooltipsOver(view, s.Clip, Tooltip(c, s.UserFunction), "telescope_before") == 1, "the telescope's tooltip did not come up");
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
        await Away();
        await Shot("pet");
        if (c.Pets.Count > 0)
        {
            var clip = (AsDisplayObject)c.Pets[0].Clip;
            GD.Print($"map marks: pet's clip at {clip.LocalToGlobal(0, 0)} visible {clip.visible} size {clip.width}x{clip.height}");
            Check(clip.visible && clip.width > 0, "the pet's clip draws nothing");
            Check(await TooltipsOver(view, clip, ((UiModel)Get(hud, "hudModel")).Tables.NpcName(npc), "pet_tooltip") == 0, "a pet has no name, but a tooltip came up");
        }
        Cost(c, "a pet more");
        session.PetProxies.Clear();
        Check(c.PetMarkShown(WildPet) == null, "the pet's mark stays after its proxy went");

        session.Me.Dead = true;
        await Away();
        await Frames(60);
        Check(OwnMark(c) == ("die", false), $"the dead character's own mark is {OwnMark(c)}");
        await Shot("dead");
        session.Me.Dead = false;
        await Frames(60);
        Check(OwnMark(c) == ("idle", true), $"the own mark after the revival is {OwnMark(c)}");

        // the field's own portals, as the server lists them
        if (GetTree().GetFirstNodeInGroup(World.FieldContents.Group) is World.FieldContents field)
            foreach (var p in field.Portals.All)
                if (MinimapController.PortalMark(c.Icons, CameFrom, new LivePortal
                    {
                        Id = p.Id, Type = (byte)p.Entity.Number("PortalType"), TargetMap = p.TargetField, Position = p.Position, Entity = p.Entity,
                        Minimap = p.Entity.Bool("MinimapIconVisible", true), Shown = p.Visible,
                    }) is { } mark)
                    c.AddPortal(mark);
        await Frames(30);
        Cost(c, "all portals");
        await Shot("portals");

        int texts = 0;
        MinimapController.Mark longest = null;
        int most = 0;
        var own = (AsDisplayObject)Get(c, "playerClip");
        var (ox, oy) = own.LocalToGlobal(0, 0);
        foreach (var m in c.Marks.Where(m => m.HasPortal && m.Clip != null))
        {
            string text = Tooltip(c, m.UserFunction);
            if (string.IsNullOrEmpty(text)) continue;
            texts++;
            GD.Print($"map marks: portal {m.PortalId} {m.Entity.Icon} -> {text.ReplaceLineEndings(" | ")}");
            if (m.Clip is not AsDisplayObject { visible: true } d) continue;
            var (x, y) = d.LocalToGlobal(0, 0);
            bool inCorner = Math.Abs(x - ox) < 70 && Math.Abs(y - oy) < 60;      // the corner map cuts the rest off
            if (inCorner && text.Length > most) { most = text.Length; longest = m; }
        }
        Check(texts > 0, "no portal has a tooltip");
        if (longest != null)
        {
            // beside an open window the minimap keeps its mouse
            foreach (bool open in new[] { false, true })
            {
                if (DailyMissions != open) typeof(HudScene).GetMethod("ToggleDailyMission", Private)!.Invoke(hud, null);
                await Frames(60);
                bool isOpen = DailyMissions;
                int up = await TooltipsOver(view, longest.Clip, Tooltip(c, longest.UserFunction), "portal_tooltip" + (isOpen ? "_window" : ""));
                GD.Print($"map marks: daily missions open {isOpen}, {up} tooltips, covered by [{string.Join(",", Over(view))}]");
                Check(up == 1, $"the portal's tooltip did not come up, daily missions open {isOpen}");
            }
        }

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
            await Away();
            await Shot("boss_dungeon");
            if (portal?.Clip != null) await Hover(view, portal.Clip);
            await Shot("boss_dungeon_tooltip");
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
        // the server's answer to the icon request, without icons: the map queues its tiles on it
        ((Action<Worldmap>)Get(session, "WorldmapReceived"))?.Invoke(new Worldmap(0, Array.Empty<SpecialNpcInfo>(), Array.Empty<SpecialNpcInfo>(), null));
        int tiles = map.QueuedTiles;
        GD.Print($"map marks: {tiles} tiles queued");
        Check(tiles > 0, "the world map has no tiles");
        await Until(() => map.QueuedTiles == 0, 1200);
        await Frames(240);
        await Shot("worldmap");
    }

    static string Tooltip(MinimapController c, Func<object[], object> f) =>
        f?.Invoke(new object[] { "tooltip" }) is AsObject tip ? Rt.ToString(c.Host.Get(tip, "text")) : null;

    /// <summary>The visible text fields of all the movies that hold the text's first line: a tooltip that is up adds one, whichever
    /// movie draws it.</summary>
    int FieldsWith(string text)
    {
        string line = System.Text.RegularExpressions.Regex.Replace(text ?? "", "</p>|<br ?/?>|\r", "\n");
        line = System.Text.RegularExpressions.Regex.Replace(line, "<[^>]*>", "").TrimStart('\n').Split('\n')[0].Trim();
        if (line.Length == 0) return 0;
        int n = 0;
        var nodes = new Stack<Node>();
        nodes.Push(GetTree().Root);
        while (nodes.Count > 0)
        {
            var node = nodes.Pop();
            foreach (var k in node.GetChildren()) nodes.Push(k);
            if (node is not As3View { Player.Stage: { } stage }) continue;
            var todo = new Stack<AsDisplayObject>();
            todo.Push(stage);
            while (todo.Count > 0)
            {
                var o = todo.Pop();
                if (!o.visible) continue;
                if (o is AsTextField t && t.text?.Contains(line, StringComparison.Ordinal) == true) n++;
                if (o is AsContainer c) foreach (var k in c.Children) todo.Push(k);
            }
        }
        return n;
    }

    /// <summary>How many more fields show the text's first line with the cursor on the clip than beside it.</summary>
    async Task<int> TooltipsOver(As3View view, AsObject clip, string text, string shot)
    {
        await Away();
        int before = FieldsWith(text);
        await Hover(view, clip);
        await Shot(shot);
        return FieldsWith(text) - before;
    }

    /// <summary>The other movies with a shape under the cursor.</summary>
    IEnumerable<string> Over(As3View view)
    {
        var at = GetViewport().GetMousePosition();
        var todo = new Stack<Node>();
        todo.Push(GetTree().Root);
        while (todo.Count > 0)
        {
            var n = todo.Pop();
            if (n is As3View v && v != view && v.HitsShapesAt(at)) yield return (v.GetParent() is MovieDialog m ? (Get(m, "stageController") as UiController)?.Movie : null) ?? v.Name;
            foreach (var k in n.GetChildren()) todo.Push(k);
        }
    }

    bool DailyMissions => (bool)typeof(HudScene).GetProperty("DailyMissionOpen", Private)!.GetValue(hud)!;

    static (string Label, bool Arrow) OwnMark(MinimapController c)
    {
        var clip = (AsObject)Get(c, "playerClip");
        return (Rt.ToString(c.Host.Get(clip, "currentLabel")), Rt.ToBoolean(c.Host.Get(c.Host.Get(clip, "m_arrow"), "visible")));
    }

    /// <summary>The pointer itself goes there too: a movie samples its place every 50 ms, so with the event alone the hover ends
    /// at the next sample, and a window under the real pointer takes the mouse.</summary>
    void Move(Vector2 pos)
    {
        GetViewport().WarpMouse(pos);
        Input.ParseInputEvent(new InputEventMouseMotion { Position = pos, GlobalPosition = pos });
    }

    async Task Away()
    {
        Move(new Vector2(640, 500));
        await Frames(30);
    }

    /// <summary>The cursor comes from beside the clip and rests on it for longer than a tooltip's delay (300 ms).</summary>
    async Task Hover(As3View view, AsObject clip)
    {
        if (clip is not AsDisplayObject d) return;
        await Away();
        var (x, y) = d.LocalToGlobal(0, 0);
        var pos = view.GetGlobalTransformWithCanvas() * new Vector2((float)x, (float)y);
        foreach (float off in new[] { 30f, 2f, 1f }) { Move(pos + new Vector2(off, 0)); await Frames(3); }
        await ToSignal(GetTree().CreateTimer(1.0), SceneTreeTimer.SignalName.Timeout);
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
