using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Guide;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/guide_sequence_camera.tscn) of the guide's SequenceCamera action over a field's trigger
/// objects (CGuideActionSequenceCamera, guideaction.cpp:1154-1202) through <see cref="GuideCameraPort"/>, the camera side of
/// the live session's guide world:
/// - 63000041 with the camera objects 8014 (a fly-by in) and 8001 (a lock): the action takes the camera out of the follow mode
///   (mode type != 2), holds PlayerControl and CubeKeyAll while it runs, and is done once the steps ran and the camera is
///   back in the follow mode; both limits are released then. Without a cinematic scene (isUseCinematicCutScene 0) and with it.
/// - The same event on a world that does not wire the camera (the base GuideWorld, as the live world was) never ends:
///   the mode reads 0 and PlayerControl stays held, which is the soft lock the port removes.
/// - A world without a field (no trigger objects) reads the follow mode, so the action is done on its first tick.
/// Needs MS2_DATA. Quits with 0 when it holds, else 1.
/// </summary>
public partial class GuideSequenceCameraCheck : Node
{
    const int Field = 63000041;

    sealed class Follow : ITargetCamera
    {
        public CameraSetting Setting => new()
        {
            Fov = 40, DofNear = 250, DofFar = 18000, Position = new Vector3(0, 0, 1000), Rotation = new Vector3(90, 45, 0),
        };
    }

    sealed class PaneStub : IGuideEventPane
    {
        public bool Loaded => true;
        public void ShowTutorial(int entityId, int textId, bool first) { }
        public void HideTutorial(int entityId) { }
        public bool TutorialShowing => false;
        public void ShowSummary(int entityId, int textId, int durationMs = 0) { }
        public void HideSummary(int entityId) { }
        public bool SummaryShowing => false;
        public void AddArrow(GuideArrow arrow) { }
        public void ReleaseArrow(int entityId) { }
        public void QueueOrShowTextTip(int entityId, int textId) { }
        public void AdvanceTextTip(int entityId) { }
        public int LastClosedTip => 0;
    }

    /// <summary>The guide world with the camera port wired as the live world wires it, or not wired (<see cref="GuideWorld"/>'s own camera).</summary>
    sealed class World : GuideWorld
    {
        readonly PaneStub pane = new();
        public GuideCameraPort Port;
        public uint Tick = 1000;
        public override uint Now => Tick;
        public override int SceneId => 0x620000c;
        public override bool HasPlayer => true;
        public override IGuideEventPane Pane => pane;
        public override int CameraMode => Port?.ModeType ?? base.CameraMode;
        public override void CameraInterpolation(float time) { if (Port != null) Port.Reset(time); }
        public override void QueueCameraSteps(IReadOnlyList<int> ids) { if (Port != null) Port.QueueSteps(ids); }
    }

    readonly List<string> fails = new();
    readonly List<string> notes = new();
    bool done;

    public override void _Ready()
    {
        try { Run(); }
        catch (Exception e) { fails.Add(e.ToString()); }
    }

    public override void _Process(double delta) => Done();

    static GuideManager Manager(World w, int cut, string ids)
    {
        var g = new GuideManager(w);
        string camIds = string.Concat(ids.Split(',').Select(i => "<triggerCameraId v=\"" + i + "\" />"));
        var root = XElement.Parse($@"<ms2><event id=""999001"" desc=""seq"" saveId=""0"" saveStep=""0"" force=""1"">
  <open><condition type=""trigger"" trigger=""ShopOpen"" value=""1"" /></open>
  <close><condition type=""timeout"" value=""0"" /></close>
  <openAction><action type=""sequenceCamera"" isUseCinematicCutScene=""{cut}"">{camIds}</action></openAction>
</event></ms2>");
        var tbl = new GuideTable();
        tbl.Files.Add(new GuideTableFile("table/test.xml", root.Elements("event").Select(e => (Ms2.Formats.Text.TableXml.Node)e).ToList()));
        g.Load(tbl);
        if (g.LoadErrors.Count > 0) throw new InvalidOperationException(string.Join("; ", g.LoadErrors));
        g.AddTrigger(GuideTrigger.ShopOpen, 1);
        w.Tick += 300;
        g.Tick();
        return g;
    }

    void Run()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var fd = FieldData.FindById(packs, Field) ?? throw new InvalidOperationException($"no field {Field}");
        var map = FieldMap.Load(packs, new FlatLibrary(packs), fd.XBlock);

        foreach (int cut in new[] { 0, 1 })
        {
            var t = new FieldTriggers(map.Entities, new Dictionary<FieldEntity, List<(MultiMesh, int)>>());
            var c = new TriggerCamera(new Follow());
            t.Bind(c);
            var w = new World { Port = new GuideCameraPort(t, () => c.ModeType) };
            var g = Manager(w, cut, "8014,8001");
            string tag = $"cut {cut}";
            if (c.ModeType == TriggerCamera.Target) fails.Add($"{tag}: the steps left the camera in the follow mode");
            if (!g.IsRestricted(GuideLimit.PlayerControl) || !g.IsRestricted(GuideLimit.CubeKeyAll)) fails.Add($"{tag}: the limits are not held while it runs");
            int frames = 0;
            while (g.IsRestricted(GuideLimit.PlayerControl) && frames++ < 200)
            {
                c.Update(0.05f);
                w.Tick += 250;
                g.Tick();
            }
            if (g.IsRestricted(GuideLimit.PlayerControl) || g.IsRestricted(GuideLimit.CubeKeyAll))
                fails.Add($"{tag}: still held after {frames} frames (camera mode {c.ModeType})");
            else if (c.ModeType != TriggerCamera.Target) fails.Add($"{tag}: done with the camera in mode {c.ModeType}");
            notes.Add($"{tag}: done after {frames} frames");
        }

        {
            var w = new World();   // the live world before the port: CameraMode 0, no steps
            var g = Manager(w, 0, "8014,8001");
            for (int i = 0; i < 40; i++) { w.Tick += 1000; g.Tick(); }
            if (!g.IsRestricted(GuideLimit.PlayerControl)) fails.Add("unwired world: expected the old soft lock (PlayerControl held for good)");
        }

        {
            var w = new World { Port = new GuideCameraPort(null, null) };
            var g = Manager(w, 0, "8014,8001");
            w.Tick += 250; g.Tick();
            if (g.IsRestricted(GuideLimit.PlayerControl)) fails.Add("no field: PlayerControl still held after one tick");
        }

        // CTriggerService::FUN_141863460 (triggerservice.cpp:857-881) -> CameraMgr::SetMode(2, bFade) (camera.cpp:1997-2065):
        // SequenceCamera starting while free camera (mode 6) or home camera (mode 17) is active resets out of it and returns to mode 2.
        foreach (var (flagField, modeLabel, expectedMode) in new[]
        {
            ("freeCameraOn", "free camera", ToolCameraMode.ModeId),
            ("homeCameraOn", "home camera", HomeCameraMode.ModeId),
        })
        {
            var field = new Ms2Godot.Field();
            try
            {
                var t = new FieldTriggers(map.Entities, new Dictionary<FieldEntity, List<(MultiMesh, int)>>());
                var c = new TriggerCamera(new Follow());
                t.Bind(c);
                const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
                typeof(Ms2Godot.Field).GetProperty(nameof(Ms2Godot.Field.Triggers), Any).SetValue(field, t);
                typeof(Ms2Godot.Field).GetProperty(nameof(Ms2Godot.Field.TriggerCamera), Any).SetValue(field, c);
                typeof(Ms2Godot.Field).GetField(flagField, Any).SetValue(field, true);
                if (field.CameraModeType != expectedMode)
                    fails.Add($"{modeLabel}: expected initial mode {expectedMode}, got {field.CameraModeType}");
                var w = new World { Port = new GuideCameraPort(t, () => field.CameraModeType, field.ResetTriggerCamera) };
                var g = Manager(w, 0, "8014,8001");
                int frames = 0;
                while (g.IsRestricted(GuideLimit.PlayerControl) && frames++ < 200)
                {
                    c.Update(0.05f);
                    w.Tick += 250;
                    g.Tick();
                }
                if (g.IsRestricted(GuideLimit.PlayerControl) || g.IsRestricted(GuideLimit.CubeKeyAll))
                    fails.Add($"{modeLabel}: soft-locked after {frames} frames (mode {field.CameraModeType})");
                else if (field.CameraModeType != TriggerCamera.Target)
                    fails.Add($"{modeLabel}: finished in mode {field.CameraModeType}, expected {TriggerCamera.Target}");
                notes.Add($"{modeLabel}: done after {frames} frames");
            }
            finally { field.Free(); }
        }

        // Per-tick allocation guard for LiveGuideWorld.Camera (godot-csharp-perf): polling CameraMode must allocate 0 B/poll.
        {
            const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
            var session = new Net.LiveSession();
            var field = new Ms2Godot.Field();
            try
            {
                var t = new FieldTriggers(map.Entities, new Dictionary<FieldEntity, List<(MultiMesh, int)>>());
                var c = new TriggerCamera(new Follow());
                t.Bind(c);
                typeof(Ms2Godot.Field).GetProperty(nameof(Ms2Godot.Field.Triggers), Any).SetValue(field, t);
                typeof(Ms2Godot.Field).GetProperty(nameof(Ms2Godot.Field.TriggerCamera), Any).SetValue(field, c);
                typeof(Net.LiveSession).GetField("triggerField", Any).SetValue(session, field);
                var gwType = typeof(Net.LiveSession).GetNestedType("LiveGuideWorld", Any) ?? throw new InvalidOperationException("LiveGuideWorld not found");
                var gw = (GuideWorld)Activator.CreateInstance(gwType, Any, null, new object[] { session }, null);
                typeof(Net.LiveSession).GetField("guideWorld", Any)?.SetValue(session, gw);
                int warm = gw.CameraMode;
                if (warm != TriggerCamera.Target) fails.Add($"camera alloc check: expected mode 2, got {warm}");
                const int Polls = 1000;
                long before = GC.GetAllocatedBytesForCurrentThread();
                int sum = 0;
                for (int i = 0; i < Polls; i++) sum += gw.CameraMode;
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                if (sum != Polls * TriggerCamera.Target) fails.Add($"camera alloc check: unexpected sum {sum}");
                long perPoll = allocated / Polls;
                notes.Add($"camera poll alloc: {allocated} B / {Polls} polls ({perPoll} B/poll)");
                if (allocated > 0) fails.Add($"camera poll allocated {allocated} B across {Polls} polls ({perPoll} B/poll, expected 0)");

                // Field teardown (LeaveField, worldservice_1.cpp:3320, :3353; networkservice.cpp:953) must drop cached
                // Field/FieldTriggers/GuideCameraPort immediately without waiting for another CameraMode poll.
                if (gwType.GetField("camField", Any).GetValue(gw) == null) fails.Add("camera cache check: camField was not populated before LeaveField");
                typeof(Net.LiveSession).GetMethod("LeaveField", Any).Invoke(session, null);
                if (gwType.GetField("camField", Any).GetValue(gw) != null) fails.Add("camera cache check: LeaveField left stale camField reference");
                if (gwType.GetField("camTriggers", Any).GetValue(gw) != null) fails.Add("camera cache check: LeaveField left stale camTriggers reference");
                if (gwType.GetField("camPort", Any).GetValue(gw) != null) fails.Add("camera cache check: LeaveField left stale camPort reference");
                notes.Add("LeaveField cleared camera cache");
            }
            finally
            {
                field.Free();
                session.Free();
            }
        }
    }

    void Done()
    {
        if (done) return;
        done = true;
        GD.Print($"guide sequence camera check: {string.Join("; ", notes)}");
        GD.Print($"guide sequence camera check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
