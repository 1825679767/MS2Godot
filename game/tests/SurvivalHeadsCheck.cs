using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Net.Wire;
using Ms2.Ui.Skills;
using Ms2Godot.Look;
using Ms2Godot.Net;
using Ms2Godot.World;
using V3 = System.Numerics.Vector3;

namespace Ms2Godot.Tests;

/// <summary>
/// The other players' name tags and head hp bars on the Mushking Royale fields (res://tests/survival_heads.tscn, game data), through
/// RemoteLayer and a session of made packets: a squad mate and an enemy in the open and one of each in a bush.
/// - squad field: a squad mate has its tag and bar in a bush too, whatever the name options say; an enemy has a bar and no tag, and in a
///   bush neither;
/// - solo field: every other player is an enemy;
/// - a Korean session, and data without the mode: the options and the bush decide as on every field;
/// - a survival tail has the length and the skin the server gave;
/// - a frame of the tags and bars allocates no more on a survival field than on another.
/// MS2_SHOT_DIR writes a picture of each step. Quits with 0 when all hold, else 1.
/// </summary>
public partial class SurvivalHeadsCheck : Node3D
{
    const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    const int Self = 1, Mate = 5, MateBush = 6, Enemy = 7, EnemyBush = 8;
    const int SquadMap = 82000002, SoloMap = 82000007, Mount = 50600212, Tail = 203;
    static readonly string ShotDir = System.Environment.GetEnvironmentVariable("MS2_SHOT_DIR");
    readonly List<string> fails = new();
    int checks;
    RemoteLayer layer;
    LiveNameTags tags;
    LiveHpBars bars;
    LiveSession session;
    IDictionary users;
    TcpTransport game;

    void Check(bool ok, string what) { checks++; if (!ok) fails.Add(what); }

    public override async void _Ready()
    {
        var status = GameOptions.Current.StatusOption;
        var (friendly, enemy, symbol, party, monster) = (status.DisplayFriendlyName, status.DisplayEnemyName, status.DisplayPlayerSymbol,
            status.DisplayPartyHpGauge, status.DisplayMonsterHpGauge);
        try { await Run(); }
        catch (Exception e) { fails.Add("threw " + e); }
        status = GameOptions.Current.StatusOption;
        (status.DisplayFriendlyName, status.DisplayEnemyName, status.DisplayPlayerSymbol, status.DisplayPartyHpGauge, status.DisplayMonsterHpGauge) =
            (friendly, enemy, symbol, party, monster);
        typeof(LiveSession).GetProperty("Instance")!.SetValue(null, null);
        foreach (var f in fails) GD.PrintErr("survival heads FAIL: " + f);
        GD.Print($"survival heads: {checks} checks, " + (fails.Count == 0 ? "ok" : $"{fails.Count} FAILED"));
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Set(string name, object value) => typeof(LiveSession).GetField(name, Any)!.SetValue(session, value);

    /// <summary>The session's field and the server it is on, a connection on no socket.</summary>
    void Enter(ProtocolProfile profile, int map)
    {
        game?.Dispose();
        game = new TcpTransport(false);
        typeof(TcpTransport).GetField("session", Any)!.SetValue(game, new ClientSession(new MapleChannel(System.IO.Stream.Null) { Profile = profile }));
        Set("game", game);
        Set("entry", new GameEntry(null, null, new RequestFieldEnter(0, map, 0, 0, 0, 0, default, default, 0)));
    }

    static FieldAddUser User(int id, string name, V3 at)
    {
        var u = new FieldAddUser { ObjectId = id, Position = at, TailParts = 4, User = new UserBlock { Name = name, CharacterId = 100 + id, Gender = (byte)(id & 1), Level = 50 } };
        u.Stats[0].Health = 100; u.Stats[1].Health = 100; u.Stats[2].Health = 70;
        u.SurvivalSkins[SurvivalSkins.Tail] = Tail.ToString();
        return u;
    }

    object Part(int id, string name) => users[id] is { } r ? r.GetType().GetField(name, Any)!.GetValue(r) : null;
    async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    async Task Spawn()
    {
        foreach (int id in new[] { Mate, MateBush, Enemy, EnemyBush })
            if (users.Contains(id)) layer.Tracker.Events.Enqueue(new UserRemovedEvent(0, id));
        await Frame();
        foreach (var (id, name, x) in new[] { (Mate, "Mate", -150), (MateBush, "Mate in a bush", -450), (Enemy, "Enemy", 150), (EnemyBush, "Enemy in a bush", 450) })
            layer.Tracker.Events.Enqueue(new UserAddedEvent(0, User(id, name, new V3(x, 0, 0)), false));
        for (int i = 0; i < 30; i++) await Frame();
    }

    bool TagOn(int id) => tags.TagNode(Part(id, "Root") as Node3D) is { Visible: true };
    bool BarOn(int id)
    {
        if (Part(id, "Bar") is not PcHpBar bar) return false;
        return ((Ms2Godot.Ui.HpBarClip)typeof(PcHpBar).GetField("clip", Any)!.GetValue(bar)).Drawn;
    }

    /// <summary>The players whose tag and whose bar is drawn, against the wanted ones.</summary>
    async Task Expect(string what, int[] tagged, int[] barred)
    {
        for (int i = 0; i < 3; i++) await Frame();
        foreach (int id in new[] { Mate, MateBush, Enemy, EnemyBush })
        {
            Check(TagOn(id) == tagged.Contains(id), $"{what}: player {id}'s tag is {(TagOn(id) ? "on" : "off")}");
            Check(BarOn(id) == barred.Contains(id), $"{what}: player {id}'s bar is {(BarOn(id) ? "on" : "off")}");
        }
        if (string.IsNullOrEmpty(ShotDir)) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var img = GetViewport().GetTexture().GetImage();
        img?.SavePng(System.IO.Path.Combine(ShotDir, what.Replace(' ', '-').Replace(",", "") + ".png"));
    }

    /// <summary>The bytes 200 frames of the tags and bars allocate.</summary>
    long Allocated()
    {
        for (int i = 0; i < 50; i++) { tags._Process(0); bars._Process(0); }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++) { tags._Process(0); bars._Process(0); }
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    async Task Run()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        bool mode = FieldData.FindById(packs, SquadMap) is { MapType: 16 };
        GD.Print($"survival heads: the data {(mode ? "has" : "does not have")} the mode");
        var field = new FieldStub(packs);
        AddChild(field);
        var floor = new StaticBody3D { CollisionLayer = 1, Position = new Vector3(0, -50, 0) };
        floor.SetMeta(FieldBuilder.GroupMeta, 0);
        var cs = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(8000, 100, 8000) } };
        FieldBuilder.TagGround(cs, "stone");
        floor.AddChild(cs);
        floor.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(1600, 100, 1600) } });
        foreach (int x in new[] { -450, 450 })
            floor.AddChild(new MeshInstance3D { Position = new Vector3(x, 51, 0), Mesh = new BoxMesh { Size = new Vector3(150, 2, 150) }, MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.2f, 0.5f, 0.2f) } });
        field.AddChild(floor);
        AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-50, 30, 0) });
        var camera = new Camera3D { Position = new Vector3(0, 350, 1100), Fov = 45, Far = 10000 };
        AddChild(camera);
        camera.LookAt(new Vector3(0, 80, 0));
        camera.MakeCurrent();

        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        AddChild(session = new LiveSession { ProcessMode = ProcessModeEnum.Disabled });
        ((System.Threading.CancellationTokenSource)typeof(LiveSession).GetField("exitCts", Any)!.GetValue(session)).Cancel();
        typeof(LiveSession).GetProperty("Instance")!.SetValue(null, session);
        session.OwnPcRelation = () => new HitCandidate { Id = Self, Kind = HitKind.Pc, Team = 1, PartyId = session.Party.PartyId, Survival = session.GlobalSurvivalKind };
        layer = new RemoteLayer(field, builder, 100 + Self) { OwnPosition = () => new V3(0, -600, 0) };
        users = (IDictionary)typeof(RemoteLayer).GetField("users", Any)!.GetValue(layer);
        tags = (LiveNameTags)typeof(RemoteLayer).GetField("tags", Any)!.GetValue(layer);
        bars = (LiveHpBars)typeof(RemoteLayer).GetField("bars", Any)!.GetValue(layer);
        layer.Tracker.Entered(Self);
        foreach (int x in new[] { -450, 450 })
            foreach (int z in new[] { 10, -160 }) field.Bushes.Add(new V3(x, 0, z), 251);
        static PartyInfoMember Member(int id) => new(false, new PartyUser { CharacterId = 100 + id, Name = "r" + id });
        session.Party.Apply(new PartyInfo(false, 9, 100 + Self, [Member(Self), Member(Mate), Member(MateBush)], false, 0), 100 + Self, false);

        var status = GameOptions.Current.StatusOption;
        void Names(bool on) => status.DisplayFriendlyName = status.DisplayEnemyName = status.DisplayPlayerSymbol = on;
        status.DisplayPartyHpGauge = status.DisplayMonsterHpGauge = true;
        int[] none = [], ordinaryBars = none;   // elsewhere a party member's bar waits for its first hp change

        Enter(ProtocolProfile.Kms2525, SquadMap);
        await Spawn();
        Check(session.GlobalSurvivalKind == SurvivalFieldRules.None, "a Korean session has a survival field");
        Names(true); await Expect("korean, names on", [Mate, Enemy], ordinaryBars);
        long ordinary = Allocated();
        Names(false); await Expect("korean, names off", none, ordinaryBars);

        Enter(ProtocolProfile.Gms2, SquadMap);
        Check(session.GlobalSurvivalKind == (mode ? SurvivalFieldRules.Squad : SurvivalFieldRules.None), $"the squad field's kind is {session.GlobalSurvivalKind}");
        await Spawn();
        int[] squadTags = mode ? [Mate, MateBush] : none, squadBars = mode ? [Mate, MateBush, Enemy] : ordinaryBars;
        Names(false); await Expect("squad, names off", squadTags, squadBars);
        Names(true); await Expect("squad, names on", mode ? squadTags : [Mate, Enemy], squadBars);
        long survival = Allocated();
        Check(survival <= ordinary, $"200 frames allocate {survival} B on a survival field, {ordinary} B on another");
        GD.Print($"survival heads: 200 frames allocate {ordinary} B, on a survival field {survival} B");
        status.DisplayMonsterHpGauge = false; await Expect("squad, no monster bars", mode ? squadTags : [Mate, Enemy], mode ? [Mate, MateBush] : ordinaryBars);
        status.DisplayMonsterHpGauge = true;
        var body = Part(Enemy, "Body");
        var set = (body?.GetType().GetField("Tails", Any)?.GetValue(body) as PcTails)?.Set;
        // the packet's count alone makes the tail, on any field; only the global FieldAddUser has one
        Check((set?.Own?.LinkCount ?? 0) == 4, $"the enemy's tail has {set?.Own?.LinkCount ?? 0} parts");
        Check(set?.Own?.Data.Id == Tail, $"the enemy's tail is {set?.Own?.Data.Id}");

        Enter(ProtocolProfile.Gms2, SoloMap);
        Check(session.GlobalSurvivalKind == (mode ? SurvivalFieldRules.Solo : SurvivalFieldRules.None), $"the solo field's kind is {session.GlobalSurvivalKind}");
        await Spawn();
        await Expect("solo", mode ? none : [Mate, Enemy], mode ? [Mate, Enemy] : ordinaryBars);
        game.Dispose();
        Set("game", null);
    }
}
