using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Movement;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/random_target_body_hide.tscn) of the own body's bind and PC::vfunc_23 (pc.cpp:4633-4660),
/// through the session's own wiring:
/// - The random target effect hides with the body (m_spRandomTarget12c8->Hide, pc.cpp:4654-4660) and shows with it: the own
///   pc bound by LiveSession.BindPlayer (its BodyShownSet), also after the first own tail (the tail add must not replace that
///   hook), and another pc spawned by RemoteLayer (its BodyShownSet); a pc without an effect is left alone.
/// - The bind of a body added dead enters the load's held fall once the state hooks are wired (the server state left).
/// - A repeat own FieldAddUser on the same field (TryBindPlayer keeps the body): added dead, the held fall; added alive
///   after a death, the death is left for the load's fall.
/// - The invincible blink (PC::vfunc_42, pc.cpp:4545-4571) hands its factor to the own tails and the random target's kept
///   factor (CRandomTargetEffect::SetScale) and 1 at the end, for the own pc and another pc.
/// Quits with 0 when clean, else 1.
/// </summary>
public partial class RandomTargetBodyHideCheck : Node3D
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    const int Self = 7, Other = 9, Without = 11, Leaver = 13;
    readonly NxController.FaceGrids faceGrids = new();
    readonly List<string> fails = new();
    LiveSession session;

    public override void _Ready()
    {
        try { Run(); }
        catch (Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        Finish();
    }

    void Run()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
        var floor = new StaticBody3D { Position = new Vector3(0, -50, 0) };
        floor.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(4000, 100, 4000) } });
        AddChild(floor);

        session = new LiveSession { Name = "LiveSession", ProcessMode = ProcessModeEnum.Disabled };
        AddChild(session);
        typeof(LiveSession).GetProperty(nameof(LiveSession.Instance)).SetValue(null, session);   // the game's LiveSession.Start
        var field = new FieldStub(packs);
        AddChild(field);
        var layer = new RemoteLayer(field, builder, 1);
        typeof(LiveSession).GetField("remote", Any).SetValue(session, layer);
        typeof(LiveSession).GetField("selfObject", Any).SetValue(session, Self);

        // another pc, through the layer's own spawn
        var u = new FieldAddUser { ObjectId = Other, User = new UserBlock { Name = "o", CharacterId = 139, Gender = 1 } };
        u.Stats[0].Health = 100; u.Stats[2].Health = 100;
        layer.Tracker.Events.Enqueue(new UserAddedEvent(0, u, false));
        layer._Process(0);
        var rpc = layer.PcOf(Other);
        if (rpc == null) { fails.Add("setup: the layer made no pc for the other player"); return; }

        // the own body, added dead with a server state still set: the bind enters the load's fall past the flag, and the body's
        // state hook (BodyStateEntered) leaves the server state
        var (visual, anim, md, bodyDir) = Ms2Godot.Look.PlayerLook.Build(builder, packs);
        var pc = Player.Create(visual, anim, faceGrids);
        pc.Name = "Player";
        pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
        AddChild(pc);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        pc.ScriptDriven = true;
        pc.GlobalPosition = new Vector3(0, 5, 0);
        var me = session.Me;
        var meState = typeof(MyCharacter).GetProperty(nameof(MyCharacter.State));
        me.Dead = true;
        meState.SetValue(me, 0x21);
        typeof(LiveSession).GetMethod("BindPlayer", Any).Invoke(session, new object[] { pc });
        Expect(pc.DeadFlag && pc.State == Player.MoveState.Fall && me.State == 0,
            $"bind added dead: flag {pc.DeadFlag}, {pc.State}, server state 0x{me.State:x}, want the fall with the server state left (0)");
        me.Dead = false;
        typeof(LiveSession).GetMethod("SyncDeadFlag", Any).Invoke(session, null);
        pc.ResetMotion();

        var nodes = new Dictionary<int, Node3D> { [Self] = pc, [Other] = rpc.Body };
        var host = new RandomTargetEffectHost(id => nodes.GetValueOrDefault(id), (_, _, _) => 1, _ => { });
        typeof(LiveSession).GetField("randomTargetHost", Any).SetValue(session, host);
        host.Create(Self, "fx");
        host.Create(Other, "fx");
        host.SetVisible(Self, true);
        host.SetVisible(Other, true);
        var ownAnchor = pc.GetNodeOrNull<Node3D>($"RandomTargetEffect_{Self}");
        var otherAnchor = rpc.Body.GetNodeOrNull<Node3D>($"RandomTargetEffect_{Other}");
        if (ownAnchor == null || otherAnchor == null) { fails.Add("setup: anchors were not made"); return; }

        void OwnDeath(string when)
        {
            pc.DeadFlag = true;
            pc.EnterDead(false, 1);   // StateDead's vfunc_23(1)
            Expect(!pc.Visual.Visible && !ownAnchor.Visible && otherAnchor.Visible,
                $"own death {when}: body shown {pc.Visual.Visible}, own random target shown {ownAnchor.Visible}, other's shown {otherAnchor.Visible}");
            pc.DeadFlag = false;
            pc.LeaveDeath();          // StateDead::vfunc_5's vfunc_23(0)
            Expect(pc.Visual.Visible && ownAnchor.Visible, $"own revival {when}: body shown {pc.Visual.Visible}, own random target shown {ownAnchor.Visible}");
        }
        OwnDeath("after the bind");
        // the first own tail (AdditionalCliList::Add): its set follows the body through the same hook
        session.OwnBuffBody.AddTail(1, 1, 1);
        Expect(session.OwnTails != null, "own tail: no tail set made");
        OwnDeath("after the first tail");

        rpc.EnterDead(false, 0);
        Expect(!otherAnchor.Visible && ownAnchor.Visible, $"other's death: its random target shown {otherAnchor.Visible}, own shown {ownAnchor.Visible}");
        rpc.LeaveDead();
        Expect(otherAnchor.Visible, "other's revival: its random target stays hidden");
        session.RandomTargetShown(Without, false);   // no m_spRandomTarget12c8: nothing to hide

        // a repeat of the own FieldAddUser on the same field: TryBindPlayer keeps the bound body
        var pending = typeof(LiveSession).GetField("bindPending", Any);
        var tryBind = typeof(LiveSession).GetMethod("TryBindPlayer", Any);
        void AddAgain() { pending.SetValue(session, true); tryBind.Invoke(session, null); }
        me.Dead = true;
        AddAgain();
        Expect(pc.DeadFlag && pc.State == Player.MoveState.Fall, $"added again dead: flag {pc.DeadFlag}, {pc.State}, want the held fall");
        pc.EnterDead(false, 1);       // the DeadUser after it
        me.Dead = false;
        AddAgain();
        Expect(!pc.DeadFlag && pc.State == Player.MoveState.Fall && pc.Visual.Visible && ownAnchor.Visible,
            $"added again alive after a death: flag {pc.DeadFlag}, {pc.State}, body shown {pc.Visual.Visible}, random target shown {ownAnchor.Visible}, want the load's fall");

        // the invincible blink's vfunc_42 (pc.cpp:4545-4571): the tree, the tails, then the random target's kept factor
        var setAlpha = typeof(Ms2.Ui.Skills.BuffTailSet).GetField("alpha", Any);
        float OwnTailAlpha() => (float)setAlpha.GetValue(session.OwnTails.Set);
        uint now = (uint)Time.GetTicksMsec();
        session.Invincible.Start(10000, Ms2.Ui.Hud.InvincibleBlink.RevivalTimer, now);
        typeof(LiveSession).GetMethod("TickCombatEffects", Any).Invoke(session, null);
        Expect(Math.Abs(host.AlphaOf(Self) - 0.9f) < 1e-4f && Math.Abs(OwnTailAlpha() - 0.9f) < 1e-4f && host.AlphaOf(Other) == 1f,
            $"own blink: random target factor {host.AlphaOf(Self)}, tails {OwnTailAlpha()}, other's factor {host.AlphaOf(Other)}, want 0.9, 0.9, 1");
        typeof(LiveSession).GetMethod("EndInvincible", Any).Invoke(session, new object[] { session.Invincible.TimerId });
        Expect(host.AlphaOf(Self) == 1f && OwnTailAlpha() == 1f, $"own blink end: random target factor {host.AlphaOf(Self)}, tails {OwnTailAlpha()}, want 1");
        var users = (System.Collections.IDictionary)typeof(RemoteLayer).GetField("users", Any).GetValue(layer);
        typeof(RemoteLayer).GetMethod("StartInvincible", Any, null, new[] { users[Other].GetType() }, null).Invoke(layer, new[] { users[Other] });
        var inv = layer.InvincibleOf(Other);
        inv.Tick((uint)Time.GetTicksMsec(), rpc.Body);   // its start took the clock after now
        Expect(Math.Abs(host.AlphaOf(Other) - 0.9f) < 1e-4f && host.AlphaOf(Self) == 1f,
            $"other's blink: its random target factor {host.AlphaOf(Other)}, own {host.AlphaOf(Self)}, want 0.9, 1");
        inv.End(rpc.Body, null);
        Expect(host.AlphaOf(Other) == 1f, $"other's blink end: its random target factor {host.AlphaOf(Other)}, want 1");
        // a pc that never went invincible (its blink end, which writes 1 through vfunc_42, never runs) keeps a factor from the
        // sight fade's vfunc_42, then leaves: ~PC drops its CRandomTargetEffect (made in PC::PC, pc.cpp:738) and the factor
        var lu = new FieldAddUser { ObjectId = Leaver, User = new UserBlock { Name = "l", CharacterId = 141, Gender = 0 } };
        lu.Stats[0].Health = 100; lu.Stats[2].Health = 100;
        layer.Tracker.Events.Enqueue(new UserAddedEvent(0, lu, false));
        layer._Process(0);
        Expect(layer.PcOf(Leaver) != null, "leaver: the layer made no pc");
        session.RandomTargetAlpha(Leaver, 0.5f);
        Expect(Math.Abs(host.AlphaOf(Leaver) - 0.5f) < 1e-4f, $"leaver's sight fade: its random target factor {host.AlphaOf(Leaver)}, want 0.5");
        // a repeat add of the same object replaces the pc in place: the old one's ~PC drops the factor, the new pc starts at 1
        layer.Tracker.Events.Enqueue(new UserAddedEvent(0, lu, false));
        layer._Process(0);
        Expect(layer.PcOf(Leaver) != null && host.AlphaOf(Leaver) == 1f,
            $"leaver replaced by a repeat add: pc made {layer.PcOf(Leaver) != null}, its random target factor {host.AlphaOf(Leaver)}, want 1");
        session.RandomTargetAlpha(Leaver, 0.5f);
        layer.Tracker.Events.Enqueue(new UserRemovedEvent(0, Leaver));
        layer._Process(0);
        Expect(layer.PcOf(Leaver) == null && host.AlphaOf(Leaver) == 1f && host.AlphaOf(Other) == 1f,
            $"leaver left: pc kept {layer.PcOf(Leaver) != null}, its random target factor {host.AlphaOf(Leaver)}, other's {host.AlphaOf(Other)}, want gone, 1, 1");

        typeof(LiveSession).GetField("randomTargetHost", Any).SetValue(session, null);
        session.RandomTargetShown(Other, false);   // no host (between fields): no throw
        host.Clear();
    }

    void Expect(bool ok, string what) { if (!ok) fails.Add(what); }

    void Finish()
    {
        if (LiveSession.Instance == session) typeof(LiveSession).GetProperty(nameof(LiveSession.Instance)).SetValue(null, null);
        GD.Print($"random target body hide: {fails.Count} failures");
        foreach (var f in fails) GD.PrintErr("random target body hide: FAIL " + f);
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
