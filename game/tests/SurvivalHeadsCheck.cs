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
using Ms2Godot.Movement;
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
/// - the battle mount of an enemy in a bush is as hidden as its rider, with its shadow and its bar, whichever came first;
/// - a squad member who leaves the party on the field is an enemy from the next frame;
/// - the event buff that lets a mount run on water does not count on a survival field, for the own and another's mount;
/// - a frame of the tags and bars allocates no more on a survival field than on another.
/// MS2_SHOT_DIR writes a picture of each step. Quits with 0 when all hold, else 1.
/// </summary>
public partial class SurvivalHeadsCheck : Node3D
{
    const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    const int Self = 1, Mate = 5, MateBush = 6, Enemy = 7, EnemyBush = 8;
    const int SquadMap = 82000002, SoloMap = 82000007, Tail = 203;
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
        int shadows = GameOptions.Current.GraphicOption.ShadowLevel;
        var (friendly, enemy, symbol, party, monster) = (status.DisplayFriendlyName, status.DisplayEnemyName, status.DisplayPlayerSymbol,
            status.DisplayPartyHpGauge, status.DisplayMonsterHpGauge);
        try { await Run(); }
        catch (Exception e) { fails.Add("threw " + e); }
        status = GameOptions.Current.StatusOption;
        (status.DisplayFriendlyName, status.DisplayEnemyName, status.DisplayPlayerSymbol, status.DisplayPartyHpGauge, status.DisplayMonsterHpGauge) =
            (friendly, enemy, symbol, party, monster);
        GameOptions.Current.GraphicOption.ShadowLevel = shadows;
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

    static void AddBushes(Field field)
    {
        foreach (int x in new[] { -450, 450 })
            foreach (int z in new[] { 10, -160 }) field.Bushes.Add(new V3(x, 0, z), 251);
    }

    /// <summary>The first battle mount's row that hides in a bush and shows its rider.</summary>
    static int BattleMount(PackSet packs, ModelBuilder builder)
    {
        foreach (var e in packs.List("Xml").Where(e => e.StartsWith("riding/", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal))
        {
            if (!int.TryParse(System.IO.Path.GetFileNameWithoutExtension(e), out int id)) continue;
            Mount m;
            try { m = Mount.Load(packs, builder, id); } catch (Exception) { continue; }
            m.Visual.Free();
            if (m.Data is { Type: Ms2.Ui.RideOff.TypeBattle, HideRider: false, DisableHideOnBush: false }) return id;
        }
        return 0;
    }

    /// <summary>Whether a player's mount, its simple shadow and its bar are all shown or all hidden as wanted.</summary>
    async Task ExpectMount(string what, int id, bool shown, bool bar)
    {
        for (int i = 0; i < 3; i++) await Frame();
        var ridee = Part(id, "Ridee") as RemotePc;
        Check(ridee?.Mount != null, $"{what}: player {id} has no mount");
        if (ridee?.Mount == null) return;
        Check(ridee.Visual.IsVisibleInTree() == shown, $"{what}: player {id}'s mount is {(shown ? "hidden" : "shown")}");
        var blob = ridee.Body.GetNodeOrNull<BlobShadow>(FieldShadows.ShadowNode);
        Check(blob != null, $"{what}: player {id}'s mount has no simple shadow");
        Check(blob?.Off == !shown, $"{what}: the shadow of player {id}'s mount is {(blob?.Off == true ? "off" : "on")}");
        bool drawn = Part(id, "RideeBar") is PcHpBar b && ((Ms2Godot.Ui.HpBarClip)typeof(PcHpBar).GetField("clip", Any)!.GetValue(b)).Drawn;
        Check(drawn == bar, $"{what}: the bar of player {id}'s mount is {(drawn ? "on" : "off")}");
        if (string.IsNullOrEmpty(ShotDir)) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var img = GetViewport().GetTexture().GetImage();
        img?.SavePng(System.IO.Path.Combine(ShotDir, "mount-" + what.Replace(' ', '-') + ".png"));
    }

    /// <summary>The own mount's event buff 3 (Ridee::FUN_1417075e0) in the session's field.</summary>
    void OwnWaterBuff(string what, bool counts)
    {
        var own = new Player();
        var before = session.OwnEventBuff;
        session.OwnEventBuff = type => type == 3;
        typeof(LiveSession).GetMethod("WireRunX", Any)!.Invoke(session, [own]);
        Check(own.RiderEventBuff(3) == counts, $"{what}: the own mount's water buff {(counts ? "does not count" : "counts")}");
        session.OwnEventBuff = _ => false;
        Check(!own.RiderEventBuff(3), $"{what}: the own mount has a water buff without one");
        session.OwnEventBuff = before;
        own.Free();
    }

    /// <summary>The enemies' battle mounts on the squad field, the bushes taken away and set again.</summary>
    async Task Mounts(PackSet packs, ModelBuilder builder, bool mode, Action<bool> bushes)
    {
        int row = BattleMount(packs, builder);
        Check(row != 0, "the data has no battle mount that hides in a bush");
        if (row == 0) return;
        void On(int id) => layer.OnRide(new ResponseRide(0, id, new RideOnAction(0, row, 5000 + id, false, 0, 0, 0, 0), null, 0, 0, 0, 0, false));
        void Off(int id) => layer.OnRide(new ResponseRide(1, id, null, new RideOffAction(0, 0), 0, 0, 0, 0, false));
        On(Enemy); On(EnemyBush);
        var rider = users[Enemy];
        var buffsOf = rider.GetType().GetField("Buffs", Any)!;
        var kept = buffsOf.GetValue(rider);
        var water = new AdditionalBuffList((_, _) => new AdditionalLevelData { EventBuffType = 3 });
        buffsOf.SetValue(rider, water);
        var asked = ((RemotePc)Part(Enemy, "Ridee")).RiderEventBuff;
        Check(!asked(3), "another's mount has a water buff without one");
        water.Add(new BuffPacket(BuffPacket.Add, Enemy, 1, Enemy, 0, new BuffState(0, uint.MaxValue, 1, 1, 1, 1), 0));
        Check(asked(3) == !mode, $"squad: the water buff of another's mount {(mode ? "counts" : "does not count")}");
        Enter(ProtocolProfile.Kms2525, SquadMap);
        Check(asked(3), "korean: the water buff of another's mount does not count");
        Enter(ProtocolProfile.Gms2, SquadMap);
        buffsOf.SetValue(rider, kept);
        await ExpectMount("in the open", Enemy, true, mode);
        await ExpectMount("got on in a bush", EnemyBush, false, false);
        bushes(false);
        await ExpectMount("out of the bush", EnemyBush, true, mode);
        bushes(true);
        await ExpectMount("back in the bush", EnemyBush, false, false);
        // the reason of a mount that hides its rider hides the rider alone (PCBase::vfunc_120)
        var pc = (RemotePc)Part(Enemy, "Pc");
        pc.SetHideReason(RemotePc.HideReasonRide, true);
        await ExpectMount("only the rider hidden", Enemy, true, mode);
        Check(!pc.BodyShown, "the rider of a mount that hides it is shown");
        pc.SetHideReason(RemotePc.HideReasonRide, false);
        Check(pc.BodyShown, "the rider is not shown again");
        Off(Enemy); Off(EnemyBush);
        for (int i = 0; i < 3; i++) await Frame();
        Check(Part(Enemy, "Ridee") == null && pc.BodyShown, "the enemy got off and is not shown");
        Check(!((RemotePc)Part(EnemyBush, "Pc")).BodyShown, "the enemy that got off in a bush is shown");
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
        GameOptions.Current.GraphicOption.ShadowLevel = 0;   // a level with the simple shadow under a player
        for (int level = 0; level < 6; level++)
        {
            FieldShadows.Begin(packs, level);
            if (FieldShadows.SimpleShadow(Ms2.Formats.Options.GraphicOptionTable.PC)) break;
        }
        BlobShadow.Load(packs);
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
        AddBushes(field);
        static PartyInfoMember Member(int id) => new(false, new PartyUser { CharacterId = 100 + id, Name = "r" + id });
        void Squad() => session.Party.Apply(new PartyInfo(false, 9, 100 + Self, [Member(Self), Member(Mate), Member(MateBush)], false, 0), 100 + Self, false);
        Squad();

        var status = GameOptions.Current.StatusOption;
        void Names(bool on) => status.DisplayFriendlyName = status.DisplayEnemyName = status.DisplayPlayerSymbol = on;
        status.DisplayPartyHpGauge = status.DisplayMonsterHpGauge = true;
        int[] none = [], ordinaryBars = none;   // elsewhere a party member's bar waits for its first hp change

        Enter(ProtocolProfile.Kms2525, SquadMap);
        await Spawn();
        Check(session.GlobalSurvivalKind == SurvivalFieldRules.None, "a Korean session has a survival field");
        OwnWaterBuff("korean", true);
        Names(true); await Expect("korean, names on", [Mate, Enemy], ordinaryBars);
        long ordinary = Allocated();
        Names(false); await Expect("korean, names off", none, ordinaryBars);

        Enter(ProtocolProfile.Gms2, SquadMap);
        Check(session.GlobalSurvivalKind == (mode ? SurvivalFieldRules.Squad : SurvivalFieldRules.None), $"the squad field's kind is {session.GlobalSurvivalKind}");
        await Spawn();
        OwnWaterBuff("squad", !mode);
        int[] squadTags = mode ? [Mate, MateBush] : none, squadBars = mode ? [Mate, MateBush, Enemy] : ordinaryBars;
        Names(false); await Expect("squad, names off", squadTags, squadBars);
        Names(true); await Expect("squad, names on", mode ? squadTags : [Mate, Enemy], squadBars);
        long survival = Allocated();
        Check(survival <= ordinary, $"200 frames allocate {survival} B on a survival field, {ordinary} B on another");
        GD.Print($"survival heads: 200 frames allocate {ordinary} B, on a survival field {survival} B");
        status.DisplayMonsterHpGauge = false; await Expect("squad, no monster bars", mode ? squadTags : [Mate, Enemy], mode ? [Mate, MateBush] : ordinaryBars);
        status.DisplayMonsterHpGauge = true;
        session.Party.Apply(new PartyLeave(100 + Mate, false), 100 + Self, false);
        session.Party.Apply(new PartyLeave(100 + MateBush, false), 100 + Self, false);
        await Expect("squad, the mates left the party", mode ? none : [Mate, Enemy], mode ? [Mate, Enemy] : ordinaryBars);
        Squad();
        await Expect("squad, the mates are back", mode ? squadTags : [Mate, Enemy], squadBars);
        var body = Part(Enemy, "Body");
        var set = (body?.GetType().GetField("Tails", Any)?.GetValue(body) as PcTails)?.Set;
        // the packet's count alone makes the tail, on any field; only the global FieldAddUser has one
        Check((set?.Own?.LinkCount ?? 0) == 4, $"the enemy's tail has {set?.Own?.LinkCount ?? 0} parts");
        Check(set?.Own?.Data.Id == Tail, $"the enemy's tail is {set?.Own?.Data.Id}");

        await Mounts(packs, builder, mode, on =>
        {
            field.Bushes.Clear();
            if (on) AddBushes(field); else field.Bushes.Add(new V3(6000, 0, 10), 251);   // a field without a bush skips the test
        });

        Enter(ProtocolProfile.Gms2, SoloMap);
        Check(session.GlobalSurvivalKind == (mode ? SurvivalFieldRules.Solo : SurvivalFieldRules.None), $"the solo field's kind is {session.GlobalSurvivalKind}");
        await Spawn();
        OwnWaterBuff("solo", !mode);
        await Expect("solo", mode ? none : [Mate, Enemy], mode ? [Mate, Enemy] : ordinaryBars);
        game.Dispose();
        Set("game", null);
    }
}
