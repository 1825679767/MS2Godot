using System;
using Godot;
using Ms2.Formats.Options;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/shadow_option.tscn) that changing the shadow option on the Graphics page applies live to
/// the active field without a field change, matches a fresh field load at the same level, and raises no restart notice
/// (nor do antialiasing or vsync).
///   godot-mono --headless --path . res://tests/shadow_option.tscn -- --options-file &lt;fresh file&gt; --field 02000001_tw_tria
/// --options-file is a user argument (after "--"): the check writes the option file, so it quits with 2 without one rather
/// than write the shared user file. Quits with 0 when it holds, 1 on failure, 2 on timeout/usage.
/// </summary>
public partial class ShadowOptionCheck : Node
{
    const int LoadFrames = 60 * 300;
    int frames, fails, stage;
    Field first;
    int liveCastersAt3, liveCopiesAt3, livePropCastersAt3, livePlayerCastMeshesAt3, liveNpcCastersAt3;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        var args = OS.GetCmdlineUserArgs();
        bool optionsFile = false;
        for (int i = 0; i + 1 < args.Length; i++)
            if (args[i] == "--options-file") optionsFile = true;
        if (!optionsFile)
        {
            GD.Print("shadow option: FAIL no --options-file after \"--\": the check would write the shared user option file");
            SetProcess(false);
            GetTree().Quit(2);
            return;
        }
        // Start with shadows completely off (level 0) to verify the hardest live transition (0 -> 2 -> 3 -> 0 -> 3)
        GameOptions.Load();
        GameOptions.Current.GraphicOption.ShadowLevel = 0;
        GameOptions.Save();
        CallDeferred(MethodName.Move);
    }

    void Move()
    {
        var root = GetTree().Root;
        GetParent().RemoveChild(this);
        root.AddChild(this);
        GetTree().ChangeSceneToFile("res://field.tscn");
    }

    void Check(bool ok, string what)
    {
        GD.Print($"shadow option: {(ok ? "ok" : "FAIL")} {what}");
        if (!ok) fails++;
    }

    static Player FindPlayer(Field field)
    {
        int count = field.GetChildCount();
        for (int i = 0; i < count; i++)
            if (field.GetChild(i) is Player p) return p;
        return null;
    }

    static int CountActiveCasters(Node root)
    {
        if (root == null) return 0;
        int n = 0;
        if (root is GeometryInstance3D g)
        {
            if (g.CastShadow == GeometryInstance3D.ShadowCastingSetting.ShadowsOnly)
            {
                if (g.Visible) n++;
            }
            else if (g.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off)
            {
                n++;
            }
        }
        int count = root.GetChildCount();
        for (int i = 0; i < count; i++) n += CountActiveCasters(root.GetChild(i));
        return n;
    }

    static int CountBlobShadows(Node root)
    {
        if (root == null) return 0;
        int n = root is BlobShadow ? 1 : 0;
        int count = root.GetChildCount();
        for (int i = 0; i < count; i++) n += CountBlobShadows(root.GetChild(i));
        return n;
    }

    static int CountNpcCasters(Node npcsRoot)
    {
        if (npcsRoot == null) return 0;
        int n = 0;
        int count = npcsRoot.GetChildCount();
        for (int i = 0; i < count; i++)
        {
            var c = npcsRoot.GetChild(i);
            if (c.Name.ToString().StartsWith("Npc_", StringComparison.Ordinal))
                n += CountActiveCasters(c);
        }
        return n;
    }

    static bool HasBlob(Node owner) => CountBlobShadows(owner) > 0;

    static (Node3D Owner, Node3D Model, MeshInstance3D Mesh) SpawnTestActor(Field field, string name, string kind)
    {
        var owner = new Node3D { Name = name };
        var model = new Node3D { Name = "Model" };
        var mesh = new MeshInstance3D { Name = "Body", Mesh = new BoxMesh(), CastShadow = GeometryInstance3D.ShadowCastingSetting.On };
        model.AddChild(mesh);
        owner.AddChild(model);
        field.AddChild(owner);
        FieldShadows.Character(owner, model, kind, 40f, 0f);
        return (owner, model, mesh);
    }

    public override void _Process(double delta)
    {
        if (!(Field.LoadComplete && GetTree().CurrentScene is Field field) || (stage == 1 && field == first))
        {
            if (++frames > LoadFrames) { GD.Print("shadow option: FAIL the field did not load"); GetTree().Quit(2); }
            return;
        }
        frames = 0;
        if (stage == 0)
        {
            first = field;
            CheckLiveTransitions(field);
            stage = 1;
            GetTree().ReloadCurrentScene();
            return;
        }
        CheckReloadParity(field);
        GD.Print(fails == 0 ? "shadow option: PASS" : $"shadow option: FAIL ({fails})");
        GetTree().Quit(fails == 0 ? 0 : 1);
    }

    void CheckLiveTransitions(Field field)
    {
        var player = FindPlayer(field);
        Check(player != null, "player spawned");
        if (player == null) return;
        var propsRoot = field.GetNodeOrNull<Node3D>("FieldContents/AnimatedProps");
        var npcsRoot = field.GetNodeOrNull<Node3D>("FieldContents/Characters");
        Check(propsRoot != null, "AnimatedProps root exists");
        Check(npcsRoot != null, "Characters (NPCs) root exists");

        // Initial load at ShadowLevel 0: no sun shadow, no static/prop casters, no blob shadows, no real character/NPC casters
        Check(FieldShadows.Level == 0 && !FieldShadows.MapObjects, $"load at 0: FieldShadows.Level={FieldShadows.Level}, MapObjects={FieldShadows.MapObjects}");
        Check(!field.SunShadowEnabled, $"load at 0: SunShadowEnabled={field.SunShadowEnabled}");
        Check(field.VisibleStaticShadowCasters == 0, $"load at 0: VisibleStaticShadowCasters={field.VisibleStaticShadowCasters}");
        Check(CountActiveCasters(propsRoot) == 0, $"load at 0: prop active casters={CountActiveCasters(propsRoot)}");
        Check(!player.HasSimpleShadow, $"load at 0: player HasSimpleShadow={player.HasSimpleShadow}");
        Check(CountActiveCasters(player.Visual) == 0, $"load at 0: player active casters={CountActiveCasters(player.Visual)}");
        Check(CountBlobShadows(npcsRoot) == 0, $"load at 0: npc blobs={CountBlobShadows(npcsRoot)}");
        Check(CountNpcCasters(npcsRoot) == 0, $"load at 0: npc active casters={CountNpcCasters(npcsRoot)}");

        var host = new GameOptionHost(this, field.Packs, s => s);
        var dialog = new GameOptionDialog(host);
        var page = (GraphicOptionPage)dialog.Page(6);
        page.Open(0);
        page.State = GameOptions.Current.GraphicOption.Clone();

        // Transition 0 -> 2 (Medium): sun shadow + static/prop casters + player/NPC blob shadows ON, real character casters OFF
        MessageBoxQueue.Clear(-1);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        page.State.ShadowLevel = 2;
        page.Save();
        double ms0to2 = sw.Elapsed.TotalMilliseconds;
        int npcBlobsAt2 = CountBlobShadows(npcsRoot);
        int propCastersAt2 = CountActiveCasters(propsRoot);
        GD.Print($"shadow option: live 0 -> 2 took {ms0to2:F2} ms (static casters {field.VisibleStaticShadowCasters}, props {propCastersAt2}, npc blobs {npcBlobsAt2})");
        Check(FieldShadows.Level == 2 && FieldShadows.MapObjects, $"live 0->2: Level={FieldShadows.Level}, MapObjects={FieldShadows.MapObjects}");
        Check(field.SunShadowEnabled, $"live 0->2: SunShadowEnabled={field.SunShadowEnabled}");
        Check(field.VisibleStaticShadowCasters > 0, $"live 0->2: VisibleStaticShadowCasters={field.VisibleStaticShadowCasters}");
        Check(propCastersAt2 > 0, $"live 0->2: prop active casters={propCastersAt2}");
        Check(player.HasSimpleShadow, $"live 0->2: player HasSimpleShadow={player.HasSimpleShadow}");
        Check(CountActiveCasters(player.Visual) == 0, $"live 0->2: player active casters={CountActiveCasters(player.Visual)}");
        Check(npcBlobsAt2 > 0, $"live 0->2: npc blobs={npcBlobsAt2}");
        Check(CountNpcCasters(npcsRoot) == 0, $"live 0->2: npc active casters={CountNpcCasters(npcsRoot)}");
        Check(MessageBoxQueue.IsIdle, "live 0->2: no restart notice queued");

        // Post-toggle actor registered at level 2 must get simple blob shadow and 0 real casters
        var postAt2 = SpawnTestActor(field, "PostToggleAt2", "PC");
        Check(HasBlob(postAt2.Owner), "post-toggle actor at 2: has BlobShadow");
        Check(CountActiveCasters(postAt2.Model) == 0, $"post-toggle actor at 2: active casters={CountActiveCasters(postAt2.Model)}");

        // Transition 2 -> 3 (High): sun shadow + static/prop casters stay ON, blob shadows removed, real player/NPC/post-actor casters ON
        sw.Restart();
        page.State.ShadowLevel = 3;
        page.Save();
        double ms2to3 = sw.Elapsed.TotalMilliseconds;
        liveCastersAt3 = field.VisibleStaticShadowCasters;
        liveCopiesAt3 = field.VisibleStaticShadowCopies;
        livePropCastersAt3 = CountActiveCasters(propsRoot);
        livePlayerCastMeshesAt3 = CountActiveCasters(player.Visual);
        liveNpcCastersAt3 = CountNpcCasters(npcsRoot);
        GD.Print($"shadow option: live 2 -> 3 took {ms2to3:F2} ms (static {liveCastersAt3}, props {livePropCastersAt3}, player {livePlayerCastMeshesAt3}, npcs {liveNpcCastersAt3})");
        Check(FieldShadows.Level == 3 && FieldShadows.MapObjects, $"live 2->3: Level={FieldShadows.Level}, MapObjects={FieldShadows.MapObjects}");
        Check(field.SunShadowEnabled, $"live 2->3: SunShadowEnabled={field.SunShadowEnabled}");
        Check(liveCastersAt3 > 0, $"live 2->3: VisibleStaticShadowCasters={liveCastersAt3}");
        Check(livePropCastersAt3 == propCastersAt2, $"live 2->3: prop active casters={livePropCastersAt3} (want {propCastersAt2})");
        Check(!player.HasSimpleShadow, $"live 2->3: player HasSimpleShadow={player.HasSimpleShadow}");
        Check(livePlayerCastMeshesAt3 > 0, $"live 2->3: player active casters={livePlayerCastMeshesAt3}");
        Check(CountBlobShadows(npcsRoot) == 0, $"live 2->3: npc blobs={CountBlobShadows(npcsRoot)}");
        Check(liveNpcCastersAt3 > 0, $"live 2->3: npc active casters={liveNpcCastersAt3}");
        Check(!HasBlob(postAt2.Owner), "live 2->3: postAt2 blob removed");
        Check(CountActiveCasters(postAt2.Model) == 1, $"live 2->3: postAt2 active casters={CountActiveCasters(postAt2.Model)}");
        Check(MessageBoxQueue.IsIdle, "live 2->3: no restart notice queued");

        // Post-toggle actor registered at level 3 must get real caster and no blob shadow
        var postAt3 = SpawnTestActor(field, "PostToggleAt3", "PC");
        Check(!HasBlob(postAt3.Owner), "post-toggle actor at 3: no BlobShadow");
        Check(CountActiveCasters(postAt3.Model) == 1, $"post-toggle actor at 3: active casters={CountActiveCasters(postAt3.Model)}");

        // Transition 3 -> 2 (High -> Medium): real character/NPC casters OFF, blob shadows back ON, map objects/props stay ON
        sw.Restart();
        page.State.ShadowLevel = 2;
        page.Save();
        double ms3to2 = sw.Elapsed.TotalMilliseconds;
        GD.Print($"shadow option: live 3 -> 2 took {ms3to2:F2} ms");
        Check(FieldShadows.Level == 2 && FieldShadows.MapObjects, $"live 3->2: Level={FieldShadows.Level}, MapObjects={FieldShadows.MapObjects}");
        Check(field.SunShadowEnabled && field.VisibleStaticShadowCasters == liveCastersAt3,
              $"live 3->2: SunShadowEnabled={field.SunShadowEnabled}, static casters={field.VisibleStaticShadowCasters}");
        Check(CountActiveCasters(propsRoot) == livePropCastersAt3, $"live 3->2: prop active casters={CountActiveCasters(propsRoot)}");
        Check(player.HasSimpleShadow && CountActiveCasters(player.Visual) == 0,
              $"live 3->2: player HasSimpleShadow={player.HasSimpleShadow}, casters={CountActiveCasters(player.Visual)}");
        Check(CountBlobShadows(npcsRoot) == npcBlobsAt2 && CountNpcCasters(npcsRoot) == 0,
              $"live 3->2: npc blobs={CountBlobShadows(npcsRoot)} (want {npcBlobsAt2}), casters={CountNpcCasters(npcsRoot)}");
        Check(HasBlob(postAt3.Owner) && CountActiveCasters(postAt3.Model) == 0,
              $"live 3->2: postAt3 blob restored and casters={CountActiveCasters(postAt3.Model)}");

        // Transition 2 -> 0 (Medium -> Off): sun shadow OFF, static/prop casters OFF, all blobs OFF
        sw.Restart();
        page.State.ShadowLevel = 0;
        page.Save();
        double ms2to0 = sw.Elapsed.TotalMilliseconds;
        GD.Print($"shadow option: live 2 -> 0 took {ms2to0:F2} ms");
        Check(FieldShadows.Level == 0 && !FieldShadows.MapObjects, $"live 2->0: Level={FieldShadows.Level}");
        Check(!field.SunShadowEnabled, $"live 2->0: SunShadowEnabled={field.SunShadowEnabled}");
        Check(field.VisibleStaticShadowCasters == 0, $"live 2->0: VisibleStaticShadowCasters={field.VisibleStaticShadowCasters}");
        Check(CountActiveCasters(propsRoot) == 0, $"live 2->0: prop active casters={CountActiveCasters(propsRoot)}");
        Check(!player.HasSimpleShadow && CountActiveCasters(player.Visual) == 0,
              $"live 2->0: player HasSimpleShadow={player.HasSimpleShadow}, casters={CountActiveCasters(player.Visual)}");
        Check(CountBlobShadows(npcsRoot) == 0 && CountNpcCasters(npcsRoot) == 0,
              $"live 2->0: npc blobs={CountBlobShadows(npcsRoot)}, casters={CountNpcCasters(npcsRoot)}");
        Check(!HasBlob(postAt3.Owner) && CountActiveCasters(postAt3.Model) == 0,
              "live 2->0: postAt3 blob and casters off");
        Check(MessageBoxQueue.IsIdle, "live 2->0: no restart notice queued");

        // Transition 0 -> 3 (Off -> High directly): restores exact caster counts
        sw.Restart();
        page.State.ShadowLevel = 3;
        page.Save();
        double ms0to3 = sw.Elapsed.TotalMilliseconds;
        GD.Print($"shadow option: live 0 -> 3 took {ms0to3:F2} ms");
        Check(field.SunShadowEnabled && field.VisibleStaticShadowCasters == liveCastersAt3,
              $"live 0->3: SunShadowEnabled={field.SunShadowEnabled}, static casters={field.VisibleStaticShadowCasters} (want {liveCastersAt3})");
        Check(CountActiveCasters(propsRoot) == livePropCastersAt3,
              $"live 0->3: prop casters={CountActiveCasters(propsRoot)} (want {livePropCastersAt3})");
        Check(!player.HasSimpleShadow && CountActiveCasters(player.Visual) == livePlayerCastMeshesAt3,
              $"live 0->3: HasSimpleShadow={player.HasSimpleShadow}, player casters={CountActiveCasters(player.Visual)} (want {livePlayerCastMeshesAt3})");
        Check(CountBlobShadows(npcsRoot) == 0 && CountNpcCasters(npcsRoot) == liveNpcCastersAt3,
              $"live 0->3: npc blobs={CountBlobShadows(npcsRoot)}, npc casters={CountNpcCasters(npcsRoot)} (want {liveNpcCastersAt3})");

        // Transition 3 -> 0 -> 3 also clean (no-op re-apply at 3 keeps counts intact)
        field.ApplyShadowLevel(3);
        Check(field.VisibleStaticShadowCasters == liveCastersAt3 && CountActiveCasters(player.Visual) == livePlayerCastMeshesAt3,
              "no-op ApplyShadowLevel(3): preserves exact shadow state");

        field.RemoveChild(postAt2.Owner); postAt2.Owner.QueueFree();
        field.RemoveChild(postAt3.Owner); postAt3.Owner.QueueFree();

        // Changing AA and VSync applies live and queues NO restart notice
        page.State.MultisamplingIndex = 2;
        page.State.Vsync = !page.State.Vsync;
        page.Save();
        Check(GetTree().Root.Msaa3D == Viewport.Msaa.Msaa4X, $"live AA 4x: root Msaa3D={GetTree().Root.Msaa3D}");
        Check(MessageBoxQueue.IsIdle, "live AA + VSync: no restart notice queued");

        host.SaveGameSettings();
    }

    void CheckReloadParity(Field field)
    {
        var player = FindPlayer(field);
        Check(player != null, "reload: player spawned");
        if (player == null) return;
        var propsRoot = field.GetNodeOrNull<Node3D>("FieldContents/AnimatedProps");
        var npcsRoot = field.GetNodeOrNull<Node3D>("FieldContents/Characters");
        int reloadCasters = field.VisibleStaticShadowCasters;
        int reloadPropCasters = CountActiveCasters(propsRoot);
        int reloadPlayerCasters = CountActiveCasters(player.Visual);
        int reloadNpcCasters = CountNpcCasters(npcsRoot);
        Check(FieldShadows.Level == 3 && field.SunShadowEnabled, $"reload at 3: Level={FieldShadows.Level}, SunShadowEnabled={field.SunShadowEnabled}");
        // the copies, not the cells: a load without shadows puts the copies a mesh draws at runtime and its other ones in
        // cells of their own (FieldBuilder.DeferShadowCells), so a place with both has one cell more than after this load
        int reloadCopies = field.VisibleStaticShadowCopies;
        Check(reloadCopies == liveCopiesAt3 && reloadCopies > 0,
              $"reload parity: static copies cast={reloadCopies} vs live={liveCopiesAt3} (cells {reloadCasters} vs {liveCastersAt3})");
        Check(reloadPropCasters == livePropCastersAt3, $"reload parity: prop casters={reloadPropCasters} vs live={livePropCastersAt3}");
        Check(!player.HasSimpleShadow, $"reload parity: player HasSimpleShadow={player.HasSimpleShadow}");
        Check(reloadPlayerCasters == livePlayerCastMeshesAt3, $"reload parity: player casters={reloadPlayerCasters} vs live={livePlayerCastMeshesAt3}");
        Check(CountBlobShadows(npcsRoot) == 0 && reloadNpcCasters == liveNpcCastersAt3,
              $"reload parity: npc blobs={CountBlobShadows(npcsRoot)}, npc casters={reloadNpcCasters} vs live={liveNpcCastersAt3}");
    }
}
