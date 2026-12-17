using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Ui.Hud;
using Ms2Godot.Net;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/pc_hud_parts.tscn, game data) of what the buff balloon and the shield bar read from a PC:
/// <list type="bullet">
/// <item>A player no <see cref="PcHudFeed"/> part feeds (the local player) takes UIHudEntity::Entity::vfunc_8's inputs
/// (uihudentity.cpp:185-214: action state 0x3f, the hide flag, IsDead) from its target's state every frame.</item>
/// <item>Another player's shield bar sits at PCBase::FUN_141670390 (pcbase.cpp:2327-2334): OffsetPcHpbar plus its m_f174,
/// also when it has no HP bar here.</item>
/// </list>
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class PcHudPartsCheck : Node3D
{
    const int Self = 5, Other = 6;
    const float Extra = 30;
    readonly List<string> fails = new();
    void Is(bool ok, string what) { if (!ok) fails.Add(what); }
    PcHudState state;

    public override async void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        RemoteHeight(packs);

        var cam = new Camera3D { Compositor = Ms2Bloom.GammaOut() };
        AddChild(cam);
        cam.Current = true;
        var root = new Node3D { Position = new Vector3(0, 0, -5) };
        AddChild(root);
        var balloons = new LiveBuffBalloons(packs) { SelfObjectId = () => Self, Viewer = () => root };
        balloons.Resolve = id => id == Self ? new LiveBuffBalloons.Target(root, null, true, () => state) : null;
        var shields = new LiveShieldBars(packs) { SelfObjectId = () => Self, Viewer = () => root };
        shields.Resolve = id => id == Self ? new LiveShieldBars.Target(root, null, 0, () => state, () => 0) : null;
        AddChild(balloons);
        AddChild(shields);
        for (int i = 0; i < 300 && (balloons.Controller?.Host?.Entity == null || shields.Controller?.Host?.Entity == null); i++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        bool loaded = balloons.Controller?.Host?.Entity != null && shields.Controller?.Host?.Entity != null;
        Is(loaded, "a movie did not load");
        if (loaded)
        {
            balloons.Of(Self)?.Show(1, "icon", uint.MaxValue);
            var bar = shields.Of(Self);
            bar?.Set(100, 100);
            bar?.SetShown(true);
            await Frames(2);
            Is(balloons.Controller.Entities.TryGetValue(Self, out var be) && be.Active, "the balloon is not active");
            Is(shields.Controller.Entities.TryGetValue(Self, out var se) && se.Active, "the shield bar is not active");
            if (be?.Actor != null && se?.Actor != null)
                foreach (var (s, name) in new[] { (new PcHudState(true, false, false), "state 0x3f"), (new PcHudState(false, true, false), "hidden"),
                             (new PcHudState(false, false, true), "dead"), (default(PcHudState), "shown") })
                {
                    state = s;
                    await Frames(2);
                    Is(be.Actor.StateHidden == s.StateHidden && be.Actor.Hidden == s.Hidden && be.Actor.Dead == s.Dead,
                        $"balloon: the local player's {name} state is not taken");
                    Is(se.Actor.StateHidden == s.StateHidden && se.Actor.Hidden == s.Hidden && se.Actor.Dead == s.Dead,
                        $"shield bar: the local player's {name} state is not taken");
                }
        }
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "pc hud parts: ok" : $"pc hud parts: {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async System.Threading.Tasks.Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    /// <summary>Another player without an HP bar: its shield target's height still carries its m_f174.</summary>
    void RemoteHeight(PackSet packs)
    {
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var field = new FieldStub(packs);
        AddChild(field);
        field.AddChild(new RegionSkills(packs, builder));
        var layer = new RemoteLayer(field, builder, 1);
        var u = new FieldAddUser { ObjectId = Other, User = new UserBlock { Name = "r6", CharacterId = 106, Gender = 1 } };
        layer.Tracker.Events.Enqueue(new UserAddedEvent(0, u, false));
        layer._Process(0);
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var users = (System.Collections.IDictionary)typeof(RemoteLayer).GetField("users", Any).GetValue(layer);
        var r = users[Other];
        Is(r != null, "the player was not added");
        if (r == null) return;
        Is(r.GetType().GetField("Bar", Any).GetValue(r) == null, "the player has an HP bar: the check proves nothing");
        var pc = (RemotePc)r.GetType().GetField("Pc", Any).GetValue(r);
        typeof(RemotePc).GetProperty("HpBarExtra", Any).SetValue(pc, Extra);
        var t = (LiveShieldBars.Target?)typeof(RemoteLayer).GetMethod("ShieldTarget", Any).Invoke(layer, new object[] { Other });
        float want = FieldContents.Constants(packs).Float("OffsetPcHpbar", 32) + Extra;
        float got = t?.Height?.Invoke() ?? float.NaN;
        Is(Mathf.IsEqualApprox(got, want), $"shield height without an HP bar {got}, want OffsetPcHpbar + m_f174 = {want}");
        GD.Print($"pc hud parts: remote shield height {got} (want {want})");
    }
}
