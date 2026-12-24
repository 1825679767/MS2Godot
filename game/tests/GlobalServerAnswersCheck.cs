using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Maple2.PacketLib.Tools;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/global_server_answers.tscn, on the global data set) of answers an ordinary test server never sends, as packet bytes
/// through the live session of a global connection into the HUD: the platform's merat balance reaches the wallet, a forfeited home ends
/// the cooldown of the return skill its flag names, and the dungeon records decide who is a room's helper, in the dungeon window and in
/// the chat's helper link. A room that is not available leaves the dungeon window usable. Quits with 0 when all hold, else 1. MS2_SHOT_DIR=&lt;dir&gt; saves the dungeon window's two states.
/// </summary>
public partial class GlobalServerAnswersCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new GlobalServerAnswersDriver());
    }
}

/// <summary>Driver at tree root so it outlives the ChangeSceneToFile into res://ui/hud.tscn.</summary>
public partial class GlobalServerAnswersDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const long Self = 11;
    LiveSession session;
    TcpTransport game;
    bool running;
    readonly List<string> fails = new();
    readonly ulong startMs = Time.GetTicksMsec();

    static void SetField(object o, string name, object value) => o.GetType().GetField(name, Private)!.SetValue(o, value);

    public override void _Ready()
    {
        session = new LiveSession();
        game = new TcpTransport(false);            // a connection that is up, on no socket
        SetField(game, "session", new ClientSession(new MapleChannel(System.IO.Stream.Null) { Profile = ProtocolProfile.Gms2 }));
        SetField(game, "connected", true);
        SetField(session, "game", game);
        SetField(session, "selfObject", 1);
        var enter = new ServerEnter
        {
            ObjectId = 1, CharacterId = Self, Channel = 1, Wallet = new long[14], UnlockedMaps = Array.Empty<int>(), UnlockedTaxis = Array.Empty<int>(),
        };
        SetField(session, "entry", new GameEntry(enter, null, new RequestFieldEnter(0, 2000001, 0, 0, 0, 0, default, default, 0)));
        session.Me.User = new UserBlock { CharacterId = Self, Name = "Hero", Level = 60, JobCode = 10, Job = 100 };
        typeof(LiveSession).GetProperty("Instance")!.SetValue(null, session);
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 240_000) { fails.Add("timed out"); Finish(); return; }
        if (running || GetTree().CurrentScene is not HudScene hud || !Field.LoadComplete) return;
        running = true;
        _ = Run(hud);
    }

    async System.Threading.Tasks.Task Run(HudScene hud)
    {
        try
        {
            await Frames(30);
            Balance(hud);
            Forfeit();
            await Helper(hud);
            await PartyOfTwo(hud);
            await RefusedRoom(hud);
        }
        catch (Exception e) { fails.Add("threw " + e); }
        Finish();
    }

    async System.Threading.Tasks.Task Frames(int n)
    {
        while (n-- > 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    void Finish()
    {
        SetProcess(false);
        if (LiveSession.Instance == session) typeof(LiveSession).GetProperty("Instance")!.SetValue(null, null);
        SetField(session, "game", null);
        game.Dispose();
        if (!session.IsInsideTree()) session.Free();
        foreach (var f in fails) GD.Print("global_server_answers FAIL: " + f);
        GD.Print(fails.Count == 0 ? "global_server_answers OK" : $"global_server_answers {fails.Count} failures");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Receive(Inbound op, Action<ByteWriter> body)
    {
        var w = new ByteWriter();
        body(w);
        ushort code = Enumerable.Range(0, ushort.MaxValue).Select(i => (ushort) i).First(i => ProtocolProfile.Gms2.Is(i, op));
        typeof(LiveSession).GetMethod("Handle", Private)!.Invoke(session, new object[] { new RawPacket(code, w.Buffer.AsSpan(0, w.Length).ToArray()) });
    }

    void Balance(HudScene hud)
    {
        var model = (UiModel) typeof(HudScene).GetField("hudModel", Private)!.GetValue(hud);
        Receive(Inbound.SteamCashShop, w => { w.WriteByte(0); w.WriteLong(4321); w.WriteLong(21); });
        if (model.Player.Merats != 4321) fails.Add($"the wallet holds {model.Player.Merats} merat after the balance message, want 4321");
        Receive(Inbound.SteamCashShop, w => w.WriteByte(4));
        if (model.Player.Merats != 4321) fails.Add("a checkout message changed the wallet");
    }

    void Forfeit()
    {
        var own = new Player();             // only for the answers below: it stands in no field
        SetField(session, "player", own);
        try { ForfeitAnswers(); }
        finally { SetField(session, "player", null); own.Free(); }
    }

    void ForfeitAnswers()
    {
        foreach (bool flag in new[] { true, false })
        {
            uint now = (uint) Time.GetTicksMsec();
            var ids = new[] { new ResponseCubeForfeit(0, true, 0, 0), new ResponseCubeForfeit(0, false, 0, 0) }.Select(f => (uint) f.ReturnHomeSkill.Default).ToArray();
            foreach (uint id in ids) session.Cooltimes.SetDuration(now, id, 1000);
            if (ids.Any(id => session.Cooltimes.Remaining(id, now) <= 0)) { fails.Add("the return skills take no cooldown"); return; }
            Receive(Inbound.ResponseCube, w => { w.WriteByte(ResponseCubeForfeit.Mode); w.WriteShort(0); w.WriteBool(flag); w.WriteInt(0); w.WriteInt(0); });
            var cooling = ids.Select(id => session.Cooltimes.Remaining(id, now) > 0).ToArray();
            if (cooling[0] == flag || cooling[1] != flag) fails.Add($"flag {flag}: cooling after the forfeit {string.Join(", ", cooling)}");
        }
    }

    async System.Threading.Tasks.Task Helper(HudScene hud)
    {
        const uint Room = 20002001;             // a match room of level 31 with ten clears for the helper reward
        var model = (UiModel) typeof(HudScene).GetField("hudModel", Private)!.GetValue(hud);
        string Shown() => hud.DungeonRoomHelperWidgets();
        void Records(int clears) => Receive(Inbound.RoomDungeon, w =>
        {
            w.WriteByte(5); w.WriteInt(1); w.WriteInt((int) Room);
            w.WriteInt((int) Room); w.WriteLong(0); w.WriteByte(0); w.WriteByte(0); w.WriteLong(0); w.WriteByte(0); w.WriteByte(0); w.WriteLong(0);
            w.WriteInt(clears); w.WriteShort(0); w.WriteLong(0); w.WriteShort(0); w.WriteByte(0);
        });
        foreach (var (level, clears, want, what) in new[] { (40, 9, "h", "nine clears"), (40, 10, "c", "ten clears, no flag"), (60, 0, "c", "an easy room") })
        {
            model.Player.Level = level;
            session.Me.User.Level = (short) level;
            Records(clears);
            hud.PartyLinkClick("dungeonRoom," + Room);
            for (int i = 0; i < 600 && !hud.DungeonRoomText().Contains("panel=True"); i++) await Frames(1);
            await Frames(30);
            if (Shown() != want) fails.Add($"{what}: the window shows '{Shown()}', want '{want}' ({hud.DungeonRoomText()})");
            Shot($"room_level{level}_{clears}.png");
            hud.PartyLinkClick($"joinPartyDungeonHelper,77,Lead,{Room}");
            await Frames(2);
            bool asked = MessageBoxQueue.Current() != null;
            if (asked != (want == "c")) fails.Add($"{what}: the helper link {(asked ? "asked" : "did not ask")} to join");
            MessageBoxQueue.Clear(0);
        }
    }

    /// <summary>A room the tables do not have, asked for while the window is open: a link's box comes over the window on its first group, a
    /// portal closes the window, and the window's key opens it again.</summary>
    async System.Threading.Tasks.Task RefusedRoom(HudScene hud)
    {
        const int NoRoom = 99999999;
        async System.Threading.Tasks.Task Loaded()
        {
            for (int i = 0; i < 600 && !hud.DungeonRoomText().Contains("load=True"); i++) await Frames(1);
        }
        void Refused(string what)
        {
            if (MessageBoxQueue.Current() == null) fails.Add($"{what}: no box says that the room is not available");
            MessageBoxQueue.Clear(0);
        }
        hud.PartyLinkClick("dungeonRoom,20002001");
        await Loaded();
        hud.PartyLinkClick("dungeonRoom," + NoRoom);
        Refused("a link");
        await Loaded();
        if (!hud.DungeonRoomText().Contains("load=True") || hud.DungeonRoomText().Contains("room=20002001")) fails.Add($"a link to no room: the window is {hud.DungeonRoomText()}, want it open on its first group");
        session.OpenDungeonRoomDialog(NoRoom);
        Refused("a portal");
        await Frames(2);
        if (hud.DungeonRoomText() != "closed") fails.Add($"a portal to no room: the window is {hud.DungeonRoomText()}, want it closed");
        hud.DungeonRoomKey();
        await Loaded();
        if (!hud.DungeonRoomText().Contains("load=True")) fails.Add($"the key after a refused room: the window is {hud.DungeonRoomText()}, want it open");
        hud.DungeonRoomKey();
        await Frames(60);
    }

    /// <summary>The dungeon window of a party's leader: the same helper rule beside the party's own buttons.</summary>
    async System.Threading.Tasks.Task PartyOfTwo(HudScene hud)
    {
        Receive(Inbound.Party, w =>
        {
            w.WriteByte(9); w.WriteBool(false); w.WriteInt(5); w.WriteLong(Self); w.WriteByte(2);
            foreach (var (id, name) in new[] { (Self, "Hero"), (Self + 1, "Friend") })
            {
                w.WriteBool(false);
                new PartyUser { CharacterId = id, Name = name, Level = 60, Channel = 1, JobGroup = 10, Job = 100, MaxHp = 10, Hp = 10 }.Write(w, ProtocolProfile.Gms2);
                w.WriteInt(0);
            }
            w.WriteBool(false); w.WriteInt(0); w.WriteByte(0); w.WriteBool(false); w.WriteByte(0);
        });
        await Frames(30);
        if (!hud.PartyText().StartsWith($"party 5 leader {Self}", StringComparison.Ordinal)) fails.Add("the party did not arrive: " + hud.PartyText());
        if (Shown() != "c") fails.Add($"in a party: the window shows '{Shown()}', want 'c'");
        Shot("room_party.png");

        string Shown() => hud.DungeonRoomHelperWidgets().Replace("m", "");      // m: a leader's own button, by the party's size
    }

    void Shot(string name)
    {
        if (OS.GetEnvironment("MS2_SHOT_DIR") is { Length: > 0 } dir && DisplayServer.GetName() != "headless")
            GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(dir, name));
    }
}
