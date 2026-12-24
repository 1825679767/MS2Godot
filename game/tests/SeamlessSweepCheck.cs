using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Hud;
using Ms2Godot.Movement;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/seamless_sweep.tscn): the state after a channel change that keeps the field against the state a load
/// gives (docs/server-extensions.md, SeamlessChannel). The HUD opens on 02000001_tw_tria; every instance field of the loaded field, its
/// parts, the HUD and the minimap is written down (a value as it is, a collection by its count, anything else by whether it is there);
/// what an old channel's server puts into them is put in; the two sides of the kept change run (HudScene.SeamlessChannelLeft,
/// Field.ResetForChannel, HudScene.SeamlessChannelEntered); and every field that then reads otherwise than after the load is a failure
/// unless <see cref="Moves"/> says why it may. A new per-field value nobody resets fails here once something sets it. The second part
/// stands the own body on a thing of the old channel: it falls to the floor when that goes, as a body that is placed anew does.
/// What the server changes in the triggers, breakables and lifts has its own checks (trigger_actor, breakable_actors, lift_collision).
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class SeamlessSweepCheck : Node
{
    public override void _Ready()
    {
        FieldContents.ShowInputGuide = false;
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new SeamlessSweepDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

/// <summary>The check's driver, at the tree root so it outlives the scene change to the HUD.</summary>
public partial class SeamlessSweepDriver : Node
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    HudScene hud;
    Field field;
    int stage, wait, failures;
    readonly ulong startMs = Time.GetTicksMsec();

    /// <summary>The fields that move by themselves, are the map's or the character's, or need a session: owner.name, and why.</summary>
    static readonly Dictionary<string, string> Moves = new()
    {
        ["HudScene.FieldMoves"] = "counts the change, as it counts a load",
        ["HudScene.slotRefreshStamp"] = "read again on the next slot refresh",
        ["HudScene.slotRefreshWorld"] = "made again on the next slot refresh",
        ["HudScene.playArcadeHudHost"] = "a helper without state, made when it is first asked for",
        ["Field.PullInResets"] = "counts the resets",
        ["Field.looseNow"] = "the ease's looseness begins small with the change, as with a load, and stays there while nothing moves",
        ["Field.camBlendTime"] = "the time of the last ease",
        ["RegionSkills.nextHandle"] = "a counter: the handles of the service that stays go on",
        ["RegionSkills.Spawned"] = "a counter for the checks",
        ["RegionSkills.playParts"] = "the list of the parts of the last play, filled anew by each",
        ["Minimap.npcs"] = "the server sends the new channel's; this field without a server had its map's own",
        ["Minimap.refreshKind"] = "the turn of the marks, 1 to 4 and round: three reads can meet the same one",
        ["DamageText.entryPool"] = "the used clips wait there for the next number",
    };

    /// <summary>Written on any frame of a field nobody touches: found by reading the same state twice, frames apart.</summary>
    readonly HashSet<string> alive = new();

    static object Get(object o, string name) => o?.GetType().GetField(name, Any)?.GetValue(o);
    static void Call(object o, string name) => o.GetType().GetMethod(name, Any, Type.EmptyTypes)!.Invoke(o, null);

    void Fail(string what) { failures++; GD.Print("seamless sweep: FAIL " + what); }

    static string Sign(object v) => v switch
    {
        null => "none",
        GodotObject g when !IsInstanceValid(g) => "freed",
        string s => s,
        ICollection c => "count " + c.Count,
        ValueType t when t.GetType().IsPrimitive || t is Enum => t.ToString(),
        ValueType => "value",
        _ => v.GetType().GetProperty("Count", typeof(int))?.GetValue(v) is int n ? "count " + n : "set",
    };

    Dictionary<string, string> Read()
    {
        var all = new Dictionary<string, string>();
        void Take(string owner, object o)
        {
            if (o == null) { all[owner] = "none"; return; }
            for (var t = o.GetType(); t != null && t.Namespace?.StartsWith("Ms2") == true; t = t.BaseType)
                foreach (var f in t.GetFields(Any | BindingFlags.DeclaredOnly))
                    if (!typeof(Delegate).IsAssignableFrom(f.FieldType))
                    {
                        string name = f.Name.StartsWith('<') ? f.Name[1..f.Name.IndexOf('>')] : f.Name;
                        all[owner + "." + name] = Sign(f.GetValue(o));
                    }
        }
        Take("Field", field);
        Take("Triggers", field.Triggers);
        Take("Breakables", field.Breakables);
        Take("Liftables", field.Liftables);
        Take("Vibrates", field.Vibrates);
        Take("RegionSkills", Get(field, "effectService"));
        Take("TriggerCamera", field.TriggerCamera);
        Take("CameraShakes", Net.CameraShakes.Effects);
        Take("HudScene", hud);
        Take("Minimap", MinimapNow);
        Take("DamageText", Get(hud, "damageText"));
        return all;
    }

    MinimapController MinimapNow => (Get(hud, "minimap") as MovieDialog)?.Host.Controller as MinimapController;

    const ulong OldBoss = 70003;
    int ownCue;
    FieldAudio Music => Get(this.field, "Audio") as FieldAudio;   // this.: a bare "field" in a getter is its backing field

    /// <summary>What a channel's server and its players leave behind in the field and the HUD.</summary>
    void OldChannel()
    {
        field.ApplyWeatherProperty(3);
        // a boss of the old channel in range, and the music it brought in
        if (Music is { MusicState: { } music } audio)
        {
            ownCue = music.CurrentCueId;
            audio.BossAdded(OldBoss);
            audio.PlayTriggerMusic(ownCue == 23 ? 59 : 23);
            if (music.CurrentCueId == ownCue || !audio.BossBgm.Tracks(OldBoss)) Fail("the old channel's music did not start");
        }
        else Fail("the field has no music");
        Net.CameraShakes.Effects.Add(new CameraVibrate(0, 1e9, 10, 5, 1, 1e9), true);
        ((DamageText)Get(hud, "damageText")).OnPlayer(100, 0);
        var m = MinimapNow;
        if (m == null) { Fail("no minimap"); return; }
        m.AddOtherPlayer(new MinimapController.OtherPlayer { ObjectId = 70001, CharacterId = 7, Name = "old", Position = () => default });
        m.AddNpc(new MinimapController.Npc { ObjectId = 70002, Row = new NpcRow { Id = 21000001, Class = 4 }, Position = () => default });
        bool allowed = m.PingAllowed;   // the map's
        m.PingAllowed = true;
        m.AddPing(7, 0, default);
        m.PingAllowed = allowed;
        m.AddStormMarker("old", 100, default);
        var magics = Get(hud, "ownTagMagics");
        var list = (IList)magics.GetType().GetFields(Any).First(f => typeof(IList).IsAssignableFrom(f.FieldType) && f.FieldType.IsGenericType
            && f.FieldType.GetGenericArguments()[0].Name == "Magic").GetValue(magics);
        list.Add(Activator.CreateInstance(list.GetType().GetGenericArguments()[0], nonPublic: true));
    }

    void Compare(Dictionary<string, string> loaded, Dictionary<string, string> now, string when, bool must)
    {
        int differ = 0;
        foreach (var (name, was) in loaded)
        {
            if (alive.Contains(name) || Moves.ContainsKey(name) || !now.TryGetValue(name, out var v) || v == was) continue;
            differ++;
            if (must) Fail($"{when}: {name} is {v}, after a load it is {was}");
            else GD.Print($"seamless sweep: {when}: {name} {was} -> {v}");
        }
        if (!must && differ < 6) Fail($"{when}: only {differ} fields differ, the check proves nothing");
    }

    Dictionary<string, string> fresh;
    StaticBody3D box;
    float floor;

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 420_000) { Fail($"timed out at stage {stage}"); Finish(); return; }
        try { Step(); }
        catch (Exception e) { Fail($"stage {stage}: {e}"); Finish(); }
    }

    /// <summary>The HUD's own field has no player: one is stood on its start point.</summary>
    Player MakeBody()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
        var map = FieldMap.Load(packs, new FlatLibrary(packs), "02000001_tw_tria");
        var (visual, anim, md, dir) = Look.PlayerLook.Build(builder, packs);
        var pc = Player.Create(visual, anim, new NxController.FaceGrids());
        pc.Gender = dir == "male" ? 0 : 1;
        pc.Anims = ActionAnims.Load(packs, builder, md, anim, dir);
        MoveConfig.LoadConstants(packs);
        pc.Gravity = MoveConfig.FieldGravity(map);
        pc.BoundsMin = new Vector3(-50000, -50000, -50000);
        pc.BoundsMax = new Vector3(50000, 50000, 50000);
        var start = map.Entities.First(e => e.ModelName.StartsWith("SpawnPointPC", StringComparison.Ordinal));
        pc.SpawnPoint = FieldBuilder.ToGodotPoint(start.Position) + new Vector3(0, 5, 0);
        field.AddChild(pc);
        pc.GlobalPosition = pc.SpawnPoint;
        return pc;
    }

    Player body;

    /// <summary>The body stands at this height above the floor; false: not yet, the stage runs again.</summary>
    bool Stands(float above, string what)
    {
        if (body.Grounded && Mathf.Abs(body.GlobalPosition.Y - floor - above) < 2) { tries = 0; return true; }
        if (++tries < 20) { stage--; return false; }
        Fail($"{what}: the body is {body.GlobalPosition.Y - floor:0.0} above the floor, grounded {body.Grounded}");
        tries = 0;
        return true;
    }

    void Step()
    {
        if (stage == 0)
        {
            if (GetTree().CurrentScene is not HudScene h || !Field.LoadComplete || Field.Active == null) return;
            hud = h; field = Field.Active;
        }
        // by the clock too: the minimap takes its marks in turns of 60 ms (Minimap.Process), a frame here is shorter
        if (++wait < (stage == 0 ? 60 : 20) || Time.GetTicksMsec() - stageMs < 600) return;
        // the camera eases in for up to 3 s after a load, and its values with it: both reads wait until it is at rest
        if (stage is 0 or 5 && !(field.CameraAtPlacedView && Get(field, "camBlending") is false))
        {
            if (restMs == 0) restMs = Time.GetTicksMsec();
            if (Time.GetTicksMsec() - restMs < 20_000) return;
            Fail($"stage {stage}: the camera does not come to rest");
        }
        restMs = 0;
        wait = 0;
        stageMs = Time.GetTicksMsec();
        switch (stage++)
        {
            case 0: fresh = Read(); break;
            case 1:
            case 2:
            case 3:
                foreach (var (name, was) in Read()) if (fresh.TryGetValue(name, out var v) && v != was) alive.Add(name);
                break;
            case 4:
                GD.Print($"seamless sweep: {fresh.Count} fields read, {alive.Count} change by themselves");
                OldChannel();
                Compare(fresh, Read(), "with the old channel's state", must: false);
                Call(hud, "SeamlessChannelLeft");
                field.ResetForChannel();
                field.ApplyAreaEffect(field.MapEffectId);   // OnFieldBuilt's, with no field effect event
                Call(hud, "SeamlessChannelEntered");
                if (Music is { } audio && (audio.MusicState.CurrentCueId != ownCue || audio.BossBgm.Tracks(OldBoss)))
                    Fail($"after the kept change: music cue {audio.MusicState.CurrentCueId}, the field's is {ownCue}; the old boss is tracked: {audio.BossBgm.Tracks(OldBoss)}");
                // at once: the HUD of this field without an own character empties the list by itself on its next frame
                if (Read()["HudScene.ownTagMagics"] is var magics && magics != fresh["HudScene.ownTagMagics"])
                    Fail($"after the kept change: the own magics in flight are {magics}: they would hit on the new server");
                break;
            case 5: Compare(fresh, Read(), "after the kept change", must: true); break;
            case 6:
                body = MakeBody();
                floor = body.GlobalPosition.Y;
                break;
            case 7:
                if (!body.Grounded && ++tries < 20) { stage--; break; }
                if (!body.Grounded) Fail("the body found no floor at the start point");
                tries = 0;
                floor = body.GlobalPosition.Y;
                box = new StaticBody3D { Name = "OldChannelsBox" };
                box.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(100, 22, 100) } });
                NpcPresence.SetGroup(box, NpcPresence.TerrainGroup);
                field.AddChild(box);
                box.GlobalPosition = body.GlobalPosition + new Vector3(0, 11, 0);
                body.GlobalPosition += new Vector3(0, 40, 0);
                body.ResetMotion();
                break;
            case 8:
                if (!Stands(22, "on the old channel's box")) break;
                field.RemoveChild(box);
                box.QueueFree();
                field.ResetForChannel();
                break;
            case 9:
                if (!Stands(0, "after its ground went with the old channel")) break;
                RewardList();
                DamageMeters();
                Finish();
                break;
        }
    }

    /// <summary>The open list of the timed rewards: the new server's entry empties the session's events and sends them again, and the
    /// list then has one card of the event, as the list a load opens.</summary>
    void RewardList()
    {
        var instance = typeof(Net.LiveSession).GetProperty(nameof(Net.LiveSession.Instance));
        var session = new Net.LiveSession();   // not in the tree
        instance.SetValue(null, session);
        try
        {
            var reward = Ms2.Net.Packets.DtRewardEvent.Build(12, "0,3600,0,20302686,1,1,0,0,0", "1,1", "1", "0");
            var starts = new Ms2.Net.Packets.GameEventMessage(0, Array.Empty<Ms2.Net.Packets.ShutdownInteractObjectEvent>(), Array.Empty<int>(), false)
                { EventContexts = new object[] { reward } };
            Call(hud, "WatchDtEvent");
            session.DtRewards.Apply(starts);
            string Cards() => Get(hud, "dtEvent") is DtEventDialogController { IsClosed: false } c ? $"{c.ActiveCount} active, {c.Binds.Count} cards" : "closed";
            string loaded = Cards();
            if (loaded != "1 active, 1 cards") Fail($"the reward list after a load: {loaded}");
            Call(hud, "SeamlessChannelLeft");
            session.DtRewards.Clear();   // TakeEntry's
            session.DtRewards.Apply(starts);
            Call(hud, "SeamlessChannelEntered");
            if (Cards() is var kept && kept != loaded) Fail($"the reward list after the kept change: {kept}, after a load {loaded}");
            // the next load closes the windows with the other dialogs, and each field entry opens them again
            Call(hud, "WatchSnowman");
            session.Snowmen.Apply(starts with { EventContexts = new object[] { new Ms2.Net.Packets.SnowmanEvent(13, 1, "") } });
            bool Snowman() => Get(hud, "snowman") is SnowmanEventDialogController { IsClosed: false };
            if (!Snowman()) Fail("the snowman window did not open at the event's start");
            for (int load = 1; load <= 2; load++)
            {
                Call(hud, "CloseClosableDialogs");
                if (Cards() != "closed" || Snowman()) Fail($"load {load}: the field unload left the event windows open");
                Call(hud, "WorldLoadComplete");
                if (Cards() != loaded) Fail($"the reward list after load {load}: {Cards()}, before it {loaded}");
                if (!Snowman()) Fail($"the snowman window stays closed after load {load}");
            }
            ((Action)Get(hud, "unwatchSnowman"))();
            ((Action)Get(hud, "unwatchDtEvent"))();
        }
        finally
        {
            instance.SetValue(null, null);
            session.Free();
        }
    }

    /// <summary>The damage meters on a global server (@gms 0x140eca3f0): a squad survival field closes the open meter and keeps the saved
    /// state of both, whatever the options window applies there; the next field opens the meter again.</summary>
    void DamageMeters()
    {
        const int SquadMap = 82000002, Town = 2000062;
        var instance = typeof(Net.LiveSession).GetProperty(nameof(Net.LiveSession.Instance));
        var session = new Net.LiveSession();
        var option = GameOptions.Current.InterfaceOption;
        bool was = option.EnableIndividualDamageMeter;
        var remember = typeof(Settings).GetField("rememberUtilityPanels", BindingFlags.Static | BindingFlags.NonPublic)!;
        object remembered = remember.GetValue(null);
        var shot = CharacterFolder.Shot;
        var folder = CharacterFolder.Shot = new CharacterFolder(1, 2);
        void Forget() { folder.Delete("IndividualDPSDialog.xml"); folder.Delete("ChaosDPSDialog.xml"); }
        Forget();
        using var game = new Ms2.Net.TcpTransport(false);
        void Set(string name, object value) => typeof(Net.LiveSession).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(session, value);
        try
        {
            instance.SetValue(null, session);
            typeof(Ms2.Net.TcpTransport).GetField("session", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(game,
                new Ms2.Net.ClientSession(new Ms2.Net.Wire.MapleChannel(System.IO.Stream.Null) { Profile = Ms2.Net.ProtocolProfile.Gms2 }));
            Set("game", game);
            void Load(int map)
            {
                Call(hud, "CloseClosableDialogs");
                Set("entry", new Ms2.Net.GameEntry(null, null, new Ms2.Net.Packets.RequestFieldEnter(0, map, 0, 0, 0, 0, default, default, 0)));
                Call(hud, "WorldLoadComplete");
                Call(hud, "TickIndividualDps");
            }
            bool Open() => (bool)typeof(HudScene).GetProperty("IndividualDpsOpen", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(hud);
            option.EnableIndividualDamageMeter = true;
            Load(Town);
            if (!Open()) Fail("the personal damage meter is closed in a town with its option on");
            Load(SquadMap);
            bool squad = session.GlobalSurvivalKind == Ms2.Ui.Skills.SurvivalFieldRules.Squad;
            if (Open() == squad) Fail($"the personal damage meter on the squad map (squad rules {squad}): open {Open()}");
            Load(Town);
            if (!Open()) Fail("the personal damage meter stays closed after the squad field");
            // with the panels remembered: the options window's apply on the squad field is no close by the player
            remember.SetValue(null, (bool?)true);
            Load(Town);
            if (!Open()) Fail("the remembered personal damage meter is closed in a town");
            Load(SquadMap);
            if (squad) foreach (var apply in new[] { "ShowIndividualDps", "ShowChaosDps" }) hud.GetType().GetMethod(apply, Any)!.Invoke(hud, new object[] { false });
            Load(Town);
            if (!Open()) Fail("the remembered personal damage meter stays closed after an options apply on the squad field");
            if (squad && UtilityPanelState.ReadOpen(folder, "ChaosDPSDialog") == false)
                Fail("the chaos meter is remembered as closed after an options apply on the squad field");
            GD.Print($"seamless sweep: damage meters checked, squad rules {squad}");
        }
        finally
        {
            option.EnableIndividualDamageMeter = was;
            Call(hud, "TickIndividualDps");
            remember.SetValue(null, remembered);
            Forget();
            CharacterFolder.Shot = shot;
            Set("game", null);
            instance.SetValue(null, null);
            session.Free();
        }
    }

    int tries;
    ulong stageMs, restMs;

    void Finish()
    {
        SetProcess(false);
        GD.Print($"seamless sweep: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        GetTree().Quit(failures == 0 ? 0 : 1);
    }
}
