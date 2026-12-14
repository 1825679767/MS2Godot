using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Ui.Skills;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/remote_hit_fx.tscn, game data) of the hit function of a damage record on another PC
/// (PC::vfunc_33 pc.cpp:885-964, vfunc_35 :1010-1088), which plays the buffs' invoke effects of event 1 (pc.cpp:891-893,
/// :1016) and ends with vfunc_113 (the hit tick) with no HasDamage test, while only its damage part (FUN_141671c20,
/// OnSplashDamageRecord) needs HasDamage and a hit (<see cref="HitRecordGate"/>):
/// - a cast record (mode 1) whose attack has no damage still plays the invoke effect and sets the hit tick;
/// - a splash record (mode 6) plays the invoke effect of its attack (the packet's skill and level, motion 0, attack 0);
/// - a splash record with no hits still runs vfunc_35 (CMagicService::FUN_14146bc80 has no hit test);
/// - a cast record with no hits never reaches vfunc_33 (FUN_14146b440 returns on an empty m_arrB0);
/// - a cast record of a skill level the table lacks (CDamageRecord::Init fails) reaches nothing.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class RemoteHitFxCheck : Node3D
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    sealed class Recorder : IBuffMotionEffects
    {
        public readonly List<string> Inserted = new();
        public int Keep(string effect, int ownerId, int casterId) => 0;
        public void Insert(string effect, int ownerId, int casterId) => Inserted.Add(effect);
        public void Stop(int id) { }
        public bool OwnerShown(int ownerId) => true;
    }

    static readonly AdditionalLevelData HitLevel = new() { Level = 1, InvokeEffect = "hit.xml", InvokeEvent = 1 };
    static readonly int[] Players = { 5, 6, 7, 8, 9 };
    readonly Dictionary<int, Recorder> recorders = new();
    RemoteLayer layer;
    int frame;

    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var field = new FieldStub(packs);
        AddChild(field);
        layer = new RemoteLayer(field, new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs), 1);
        foreach (int id in Players)
        {
            var u = new FieldAddUser { ObjectId = id, User = new UserBlock { Name = "r" + id, CharacterId = 100 + id, Gender = 1 } };
            u.Stats[0].Health = 100; u.Stats[2].Health = 100;
            layer.Tracker.Events.Enqueue(new UserAddedEvent(0, u, false));
        }
        layer._Process(0);
    }

    /// <summary>Gives each player's record an AdditionalCliList of one buff with an invoke effect of event 1, just before the
    /// records are read (a first run bakes the pc animations meanwhile).</summary>
    void InstallLists()
    {
        var users = (IDictionary)typeof(RemoteLayer).GetField("users", Private).GetValue(layer);
        foreach (int id in Players)
        {
            var fx = new Recorder();
            var list = new AdditionalBuffList((_, _) => HitLevel) { Effects = fx };
            list.Apply(new BuffPacket(BuffPacket.Add, id, 1, id, 0, new BuffState(0, uint.MaxValue, 1, 1, 1, 1), 0));
            var r = users[id];
            r.GetType().GetField("Buffs").SetValue(r, list);
            recorders[id] = fx;
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (++frame < 3) { layer._Process(1f / 60f); return; }
        if (frame > 3) return;
        var packs = PackSet.Shared(Settings.DataDir);
        var table = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage).SkillDamage;
        // a cast attack with no damage (HasDamage false) whose invoke effects are not disabled, and a splash attack (motion 0,
        // attack 0) whose are not
        int castSkill = 0, castMotion = 0, castAttack = 0, splashSkill = 0;
        foreach (uint id in table.SkillIds)
        {
            for (int m = 0; m < 4 && castSkill == 0; m++)
                for (int a = 0; a < 4 && castSkill == 0; a++)
                    if (layer.AttackDamage((int)id, 1, m, a) is { HasDamage: false, InvokeEffectDisable: 0 })
                        (castSkill, castMotion, castAttack) = ((int)id, m, a);
            if (splashSkill == 0 && layer.AttackDamage((int)id, 1, 0, 0) is { InvokeEffectDisable: 0 }) splashSkill = (int)id;
            if (castSkill != 0 && splashSkill != 0) break;
        }
        Check(castSkill != 0, "no cast attack without damage in the table");
        Check(splashSkill != 0, "no motion 0 attack 0 splash attack in the table");

        SkillDamage Cast(int skill, short level, int target, bool hits) => new()
        {
            Mode = 1, OwnerId = 99, SkillId = skill, Level = level, Motion = (byte)castMotion, AttackPoint = (byte)castAttack,
            Position = new Vector3S(-200, 0, 0), DirectionShort = new Vector3S(1, 0, 0),
            Targets = { new HitTarget(target, hits ? new[] { new Hit(0, -10) } : System.Array.Empty<Hit>(), default, default) },
        };
        SkillDamage Splash(int target, bool hits) => new()
        {
            Mode = 6, OwnerId = 0, SkillId = splashSkill, Level = 1,
            Targets = { new HitTarget(target, hits ? new[] { new Hit(0, -10) } : System.Array.Empty<Hit>(),
                new Vector3S(-200, 0, 0), new System.Numerics.Vector3(1, 0, 0)) },
        };
        InstallLists();
        layer.Tracker.Events.Enqueue(new SkillDamageEvent(0, Cast(castSkill, 1, 5, true)));
        layer.Tracker.Events.Enqueue(new SkillDamageEvent(0, Splash(6, true)));
        layer.Tracker.Events.Enqueue(new SkillDamageEvent(0, Splash(7, false)));
        layer.Tracker.Events.Enqueue(new SkillDamageEvent(0, Cast(castSkill, 1, 8, false)));
        layer.Tracker.Events.Enqueue(new SkillDamageEvent(0, Cast(castSkill, short.MaxValue, 9, true)));
        layer._Process(1f / 60f);

        void Expect(int id, bool runs, string what)
        {
            int played = recorders[id].Inserted.Count;
            uint tick = HitTickOf(id);
            var users = (IDictionary)typeof(RemoteLayer).GetField("users", Private).GetValue(layer);
            var r = users[id];
            bool ours = r != null && r.GetType().GetField("Buffs").GetValue(r) is AdditionalBuffList l && l.Effects == recorders[id];
            Check(runs ? played == 1 && tick != 0 : played == 0 && tick == 0,
                $"{what}: invoke effects {played}, hit tick {tick} (expected {(runs ? "1 and set" : "none")}), shown {r != null}, list kept {ours}");
        }
        Expect(5, true, "a cast record whose attack has no damage");
        Expect(6, true, "a splash record");
        Expect(7, true, "a splash record with no hits");
        Expect(8, false, "a cast record with no hits");
        Expect(9, false, "a cast record of a level the table lacks");

        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0
            ? $"remote hit fx: cast {castSkill} {castMotion}/{castAttack}, splash {splashSkill}, ok"
            : $"remote hit fx: cast {castSkill} {castMotion}/{castAttack}, splash {splashSkill}, {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    /// <summary>A shown player's vfunc_113 tick: the private Remote record's HitTick.</summary>
    uint HitTickOf(int id)
    {
        var users = (IDictionary)typeof(RemoteLayer).GetField("users", Private).GetValue(layer);
        var r = users[id];
        return r == null ? 0 : (uint)r.GetType().GetField("HitTick").GetValue(r);
    }
}
