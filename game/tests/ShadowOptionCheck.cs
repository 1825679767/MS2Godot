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
    int liveCastersAt3, livePlayerCastMeshesAt3;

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

        // Initial load at ShadowLevel 0: no sun shadow, no static casters, no blob shadow, no real player casters
        Check(FieldShadows.Level == 0 && !FieldShadows.MapObjects, $"load at 0: FieldShadows.Level={FieldShadows.Level}, MapObjects={FieldShadows.MapObjects}");
        Check(!field.SunShadowEnabled, $"load at 0: SunShadowEnabled={field.SunShadowEnabled}");
        Check(field.VisibleStaticShadowCasters == 0, $"load at 0: VisibleStaticShadowCasters={field.VisibleStaticShadowCasters}");
        Check(!player.HasSimpleShadow, $"load at 0: player HasSimpleShadow={player.HasSimpleShadow}");
        Check(CountActiveCasters(player.Visual) == 0, $"load at 0: player active casters={CountActiveCasters(player.Visual)}");

        var host = new GameOptionHost(this, field.Packs, s => s);
        var dialog = new GameOptionDialog(host);
        var page = (GraphicOptionPage)dialog.Page(6);
        page.Open(0);
        page.State = GameOptions.Current.GraphicOption.Clone();

        // Transition 0 -> 2 (Medium): sun shadow + static casters + blob shadow ON, real player casters still OFF
        MessageBoxQueue.Clear(-1);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        page.State.ShadowLevel = 2;
        page.Save();
        double ms0to2 = sw.Elapsed.TotalMilliseconds;
        GD.Print($"shadow option: live 0 -> 2 took {ms0to2:F2} ms (static casters {field.VisibleStaticShadowCasters})");
        Check(FieldShadows.Level == 2 && FieldShadows.MapObjects, $"live 0->2: Level={FieldShadows.Level}, MapObjects={FieldShadows.MapObjects}");
        Check(field.SunShadowEnabled, $"live 0->2: SunShadowEnabled={field.SunShadowEnabled}");
        Check(field.VisibleStaticShadowCasters > 0, $"live 0->2: VisibleStaticShadowCasters={field.VisibleStaticShadowCasters}");
        Check(player.HasSimpleShadow, $"live 0->2: player HasSimpleShadow={player.HasSimpleShadow}");
        Check(CountActiveCasters(player.Visual) == 0, $"live 0->2: player active casters={CountActiveCasters(player.Visual)}");
        Check(MessageBoxQueue.IsIdle, "live 0->2: no restart notice queued");

        // Transition 2 -> 3 (High): sun shadow + static casters stay ON, blob shadow removed, real player casters ON
        sw.Restart();
        page.State.ShadowLevel = 3;
        page.Save();
        double ms2to3 = sw.Elapsed.TotalMilliseconds;
        liveCastersAt3 = field.VisibleStaticShadowCasters;
        livePlayerCastMeshesAt3 = CountActiveCasters(player.Visual);
        GD.Print($"shadow option: live 2 -> 3 took {ms2to3:F2} ms (static casters {liveCastersAt3}, player casters {livePlayerCastMeshesAt3})");
        Check(FieldShadows.Level == 3 && FieldShadows.MapObjects, $"live 2->3: Level={FieldShadows.Level}, MapObjects={FieldShadows.MapObjects}");
        Check(field.SunShadowEnabled, $"live 2->3: SunShadowEnabled={field.SunShadowEnabled}");
        Check(liveCastersAt3 > 0, $"live 2->3: VisibleStaticShadowCasters={liveCastersAt3}");
        Check(!player.HasSimpleShadow, $"live 2->3: player HasSimpleShadow={player.HasSimpleShadow}");
        Check(livePlayerCastMeshesAt3 > 0, $"live 2->3: player active casters={livePlayerCastMeshesAt3}");
        Check(MessageBoxQueue.IsIdle, "live 2->3: no restart notice queued");

        // Transition 3 -> 0 (Off): sun shadow OFF, static casters hidden, blob shadow OFF, real player casters OFF
        sw.Restart();
        page.State.ShadowLevel = 0;
        page.Save();
        double ms3to0 = sw.Elapsed.TotalMilliseconds;
        GD.Print($"shadow option: live 3 -> 0 took {ms3to0:F2} ms");
        Check(FieldShadows.Level == 0 && !FieldShadows.MapObjects, $"live 3->0: Level={FieldShadows.Level}");
        Check(!field.SunShadowEnabled, $"live 3->0: SunShadowEnabled={field.SunShadowEnabled}");
        Check(field.VisibleStaticShadowCasters == 0, $"live 3->0: VisibleStaticShadowCasters={field.VisibleStaticShadowCasters}");
        Check(!player.HasSimpleShadow, $"live 3->0: player HasSimpleShadow={player.HasSimpleShadow}");
        Check(CountActiveCasters(player.Visual) == 0, $"live 3->0: player active casters={CountActiveCasters(player.Visual)}");
        Check(MessageBoxQueue.IsIdle, "live 3->0: no restart notice queued");

        // Transition 0 -> 3 (Off -> High directly): restores exact caster counts
        sw.Restart();
        page.State.ShadowLevel = 3;
        page.Save();
        double ms0to3 = sw.Elapsed.TotalMilliseconds;
        GD.Print($"shadow option: live 0 -> 3 took {ms0to3:F2} ms");
        Check(field.SunShadowEnabled && field.VisibleStaticShadowCasters == liveCastersAt3,
              $"live 0->3: SunShadowEnabled={field.SunShadowEnabled}, static casters={field.VisibleStaticShadowCasters} (want {liveCastersAt3})");
        Check(!player.HasSimpleShadow && CountActiveCasters(player.Visual) == livePlayerCastMeshesAt3,
              $"live 0->3: HasSimpleShadow={player.HasSimpleShadow}, player casters={CountActiveCasters(player.Visual)} (want {livePlayerCastMeshesAt3})");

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
        int reloadCasters = field.VisibleStaticShadowCasters;
        int reloadPlayerCasters = CountActiveCasters(player.Visual);
        Check(FieldShadows.Level == 3 && field.SunShadowEnabled, $"reload at 3: Level={FieldShadows.Level}, SunShadowEnabled={field.SunShadowEnabled}");
        Check(reloadCasters == liveCastersAt3, $"reload parity: static casters={reloadCasters} vs live={liveCastersAt3}");
        Check(!player.HasSimpleShadow, $"reload parity: player HasSimpleShadow={player.HasSimpleShadow}");
        Check(reloadPlayerCasters == livePlayerCastMeshesAt3, $"reload parity: player casters={reloadPlayerCasters} vs live={livePlayerCastMeshesAt3}");
    }
}
