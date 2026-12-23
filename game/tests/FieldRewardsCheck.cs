using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Xml.Linq;
using Godot;
using Maple2.PacketLib.Tools;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Scene check (res://tests/field_rewards.tscn), riyukuro/MS2Godot#252: the field rewards window and its locks in the HUD, fed through the
/// session's own packet handler. On a game connection to a stock server of either region the classic, gamepad and native menus have no
/// entry, the toggle opens nothing and packet 0xE004 changes nothing, whatever the data. On an extended server's connection the packet fills
/// the session's list; where the data has the entry and the movie, the window opens, follows an update with a tooltip up, a refill and a
/// clear, closes with Escape, keeps its pick, and leaves nothing behind when the HUD goes. With MS2_SHOTS=dir it saves a picture per step.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class FieldRewardsCheck : Node
{
    public override void _Ready() => GetTree().Root.CallDeferred(Node.MethodName.AddChild, new FieldRewardsDriver());
}

/// <summary>Driver at tree root so it outlives the ChangeSceneToFile into res://ui/hud.tscn.</summary>
public partial class FieldRewardsDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    readonly ulong startMs = Time.GetTicksMsec();
    readonly List<string> fails = new();
    static readonly string shots = System.Environment.GetEnvironmentVariable("MS2_SHOTS");
    LiveSession session;
    HudScene hud;
    TcpTransport game;
    int wait;
    bool started;

    void Is(bool ok, string what) { GD.Print($"field rewards: {(ok ? "ok" : "FAIL")} - {what}"); if (!ok) fails.Add(what); }
    static object Get(object o, string name) => o.GetType().GetField(name, Private)!.GetValue(o);
    void Call(string name) => typeof(HudScene).GetMethod(name, Private, Type.EmptyTypes)!.Invoke(hud, null);
    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    public override void _Ready()
    {
        session = new LiveSession();
        typeof(LiveSession).GetField("selfObject", Private)!.SetValue(session, 1);   // the HUD opens its game menu
        session.Me.User = new UserBlock { Name = "Hero", Level = 99, JobCode = 10, Job = 100 };
        typeof(LiveSession).GetProperty("Instance")!.SetValue(null, session);
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }

    void Finish()
    {
        SetProcess(false);
        if (session != null)
        {
            Connect(null);
            typeof(LiveSession).GetProperty("Instance")!.SetValue(null, null);
            session.Free();
            session = null;
        }
        GD.Print(fails.Count == 0 ? "field rewards: OK" : $"field rewards: {fails.Count} FAILED: {string.Join("; ", fails)}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 240_000) { fails.Add("timed out"); Finish(); return; }
        if (started || GetTree().CurrentScene is not HudScene h || !Field.LoadComplete || ++wait < 30) return;
        hud = h; started = true;
        _ = Guarded();
    }

    async Task Guarded()
    {
        try { await Run(); }
        catch (Exception e) { fails.Add("threw " + e); }
        if (session != null) Finish();
    }

    /// <summary>The session's game connection: one that is up, to a server of <paramref name="profile"/>, on no socket.</summary>
    void Connect(ProtocolProfile profile)
    {
        var field = typeof(LiveSession).GetField("game", Private)!;
        field.SetValue(session, null);
        game?.Dispose();
        game = null;
        if (profile == null) return;
        game = new TcpTransport(false);
        typeof(TcpTransport).GetField("session", Private)!.SetValue(game, new ClientSession(new MapleChannel(Stream.Null) { Profile = profile }));
        field.SetValue(session, game);
    }

    void Receive(Action<ByteWriter> body)
    {
        var w = new ByteWriter();
        body(w);
        typeof(LiveSession).GetMethod("Handle", Private, new[] { typeof(RawPacket) })!
            .Invoke(session, new object[] { new RawPacket(DialectExtension.FieldRewardsOp, w.Buffer.AsSpan(0, w.Length).ToArray()) });
    }

    static Action<ByteWriter> Snapshot(int rotation, int seconds, byte refilled, params (int Map, int Drops, (int Id, int Amount)[] Items)[] fields) => w =>
    {
        w.WriteByte(FieldRewardMessage.Snapshot);
        w.WriteInt(rotation); w.WriteInt(seconds); w.WriteInt(1500); w.WriteByte(4); w.WriteByte(refilled);
        w.WriteShort((short)fields.Length);
        foreach (var f in fields)
        {
            w.WriteInt(f.Map); w.WriteInt(f.Drops); w.WriteByte((byte)f.Items.Length);
            foreach (var (id, amount) in f.Items) { w.WriteInt(id); w.WriteInt(1); w.WriteInt(amount); w.WriteInt(0); }
        }
    };

    static Action<ByteWriter> Update(int rotation, int map, int item, int amount, int drops) => w =>
    {
        w.WriteByte(FieldRewardMessage.Update);
        w.WriteInt(rotation); w.WriteInt(map); w.WriteInt(item); w.WriteInt(amount); w.WriteInt(drops);
    };

    // ---- what the menus and the window show

    bool InClassic()
    {
        var menu = (GameMenuController)Get(hud, "gameMenu");
        menu.RefreshMenu();
        return menu.Listed.Contains(GameMenuTable.FieldRewardsId);
    }

    /// <summary>The bar queues every top entry the check of its definition lets through; the entry is in a group there, so its check is asked.</summary>
    bool InGamePad()
    {
        Call("OpenGamePadMenu");
        var pad = (GamePadMenuController)Get(hud, "gamePadMenu");
        bool listed = pad.Table.Find(GameMenuTable.FieldRewardsId) is { } def && pad.EnabledBy(def);
        pad.Close();
        return listed;
    }

    static bool InNative()
    {
        var menu = new Ms2Godot.Ui.Native.NGameMenu();
        var packs = Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir);
        var entries = menu.Entries(XDocument.Load(new MemoryStream(packs.Read("Xml", "table/gamemenu.xml"))));
        menu.Free();
        return entries.Any(e => e.Name == "fieldrewards" || e.Children?.Any(c => c.Name == "fieldrewards") == true);
    }

    RewardDashboardDialogController Window => (RewardDashboardDialogController)Get(hud, "fieldRewards");
    MovieDialog Movie => (MovieDialog)Get(hud, "fieldRewardsMovie");
    static int TooltipsUp => TooltipLayer.Instance?.Controller?.Open.Count ?? 0;
    bool Shown => Movie != null && Window is { IsClosed: false };
    string Text(string name) => Rt.ToString(Window.Host.Get(Window.Host.Child(name), "text"));
    string Amount(int i) => Rt.ToString(Window.Host.Get(Window.Host.Child("m_amount" + i, Window.Host.Child("m_rewardPreview")), "text"));

    void Pointer(Vector2 at)
    {
        GetViewport().WarpMouse(at);
        GetViewport().PushInput(new InputEventMouseMotion { Position = at, GlobalPosition = at }, true);
    }

    async Task Shot(string name)
    {
        await Frames(12);
        if (string.IsNullOrEmpty(shots) || DisplayServer.GetName() == "headless") return;
        Directory.CreateDirectory(shots);
        GetViewport().GetTexture().GetImage().SavePng(Path.Combine(shots, name + ".png"));
    }

    async Task Run()
    {
        var packs = Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir);
        bool data = packs.Exists("Resource/Gfx", RewardDashboardDialogController.MovieName + ".gfx")
            && XDocument.Load(new MemoryStream(packs.Read("Xml", "table/gamemenu.xml"))).Descendants().Any(e => (string)e.Attribute("id") == "FieldRewards");
        GD.Print($"field rewards: the data {(data ? "has" : "has no")} entry and window");
        var tables = GameTables.Shared(packs, "en");
        var ids = UiFixture.InventoryItems().Select(i => i.Id).Concat(tables.Items.Ids().Order())
            .Where(i => !string.IsNullOrEmpty(tables.Items.Get(i)?.IconPath)).Distinct().Take(12).ToArray();
        var world = WindowTables.WorldMap(packs, "en");
        int Level(int m) => world.FindField((uint)m)?.MapLevel ?? 0;
        var maps = world.Search.Keys.Select(k => (int)k).Where(m => Level(m) > 0 && !string.IsNullOrEmpty(tables.MapName(m)))
            .GroupBy(m => RewardDashboardDialogController.Band(Level(m))).OrderBy(g => g.Key.Min).SelectMany(g => g.OrderBy(Level).ThenBy(m => m).Take(3)).ToArray();
        (int, int)[] Items(int from, int n) => ids.Skip(from).Take(n).Select((id, i) => (id, 5 + 30 * i)).ToArray();
        var fields = maps.Select((m, i) => (m, 40 + i, Items(i % 5, i % 3 == 0 ? 7 : 4))).ToArray();

        foreach (var profile in new[] { ProtocolProfile.Kms2525, ProtocolProfile.Gms2 })
        {
            Connect(profile);
            Is(!session.ExtendedServer && !InClassic() && !InGamePad() && !InNative(), $"{profile.Name}: no menu has the entry");
            Receive(Snapshot(1, 5400, 2, fields));
            Is(session.FieldRewards.Fields.Count == 0, $"{profile.Name}: its 0xE004 fills nothing");
            Call("ToggleFieldRewards");
            Is(!Shown, $"{profile.Name}: the toggle opens nothing");
        }

        // between two servers: no connection, the menus go by the one that was left
        Connect(null);
        Is(!session.ExtendedServer && !InClassic(), "no connection: no entry");
        typeof(LiveSession).GetProperty("Migrating")!.SetValue(session, true);
        foreach (bool left in new[] { false, true })
        {
            typeof(LiveSession).GetField("leftExtendedServer", Private)!.SetValue(session, left);
            Is(session.ExtendedServer == left && InClassic() == (left && data), $"a move from {(left ? "an extended" : "a stock")} server keeps its answer");
        }
        Connect(ProtocolProfile.Gms2);
        Is(!session.ExtendedServer && !InClassic(), "a move that ends on a stock server: no entry");
        typeof(LiveSession).GetProperty("Migrating")!.SetValue(session, false);

        Connect(ProtocolProfile.Gms2Extended);
        Is(session.ExtendedServer, "an extended server's connection");
        Is((InClassic(), InGamePad(), InNative()) == (data, data, data), "the menus have the entry where the data has it");
        Receive(Snapshot(1, 5400, 2, fields));
        Is(session.FieldRewards.Fields.Count == fields.Length, "0xE004 fills the session's list");
        Call("ToggleFieldRewards");
        Is(Shown == data, "the toggle opens the window where the data has it");
        if (data) await TheWindow(maps, ids, fields, Level);

        // the window open while the HUD goes: the session's list outlives it
        if (data && !Shown) Call("ToggleFieldRewards");
        GetTree().UnloadCurrentScene();
        await Frames(10);
        Is(typeof(FieldRewardBook).GetField("Changed", Private)!.GetValue(session.FieldRewards) == null, "nothing listens to the list once the HUD is gone");
        Receive(w => w.WriteByte(FieldRewardMessage.Clear));
        Is(session.FieldRewards.Fields.Count == 0, "a clear with no HUD");
        Finish();
    }

    async Task TheWindow(int[] maps, int[] ids, (int Map, int Drops, (int Id, int Amount)[] Items)[] fields, Func<int, int> level)
    {
        await Shot("1-snapshot");
        Is(Window.SelectedMap == maps[0] && Text("m_fieldName").Length > 0, $"the first field is picked ({Text("m_fieldName")}, {Text("m_fieldLevel")}, {Text("m_timer")}, {Text("m_footer")})");
        Is(Window.Items.Count == 7 && Amount(1) == "35", "its items and amounts");

        // the pointer on an item: its tooltip (it may wait 300 ms), which an update leaves up
        var spots = new List<(Vector2 At, double Area)>();
        void Walk(AsDisplayObject o)
        {
            if (o == null || !o.IsVisible) return;
            var b = o.GetBounds(null);
            var at = Movie.View.GetGlobalTransformWithCanvas() * new Vector2((float)(b.X + b.W / 2), (float)(b.Y + b.H / 2));
            if (o is AsInteractiveObject && b.W >= 6 && b.H >= 6 && b.W < 100 && b.H < 100 && Movie.View.HitsShapesAt(at)) spots.Add((at, b.W * b.H));
            if (o is AsContainer c) foreach (var child in c.Children) Walk(child);
        }
        Walk((AsDisplayObject)Window.Host.Child("m_rewardPreview"));
        Is(spots.Count > 0, "the bag takes the pointer");
        foreach (var (at, _) in spots.OrderBy(q => q.At.Y).ThenBy(q => q.At.X).ThenBy(q => q.Area).Take(12))
        {
            Pointer(at);
            for (int f = 0; f < 25 && TooltipsUp == 0; f++) await Frames(1);
            if (TooltipsUp > 0) { GD.Print($"field rewards: tooltip at {at}"); break; }
        }
        Is(TooltipsUp > 0, "an item has its tooltip");
        Receive(Update(1, maps[0], fields[0].Items[0].Id, 4, 39));
        await Frames(3);
        Is(Amount(0) == "4" && Amount(1) == "35" && Text("m_footer").Contains("39"), $"an update changes the numbers ({Amount(0)}, {Text("m_footer")})");
        Is(TooltipsUp > 0, "the tooltip stays up over an update");
        await Shot("2-update-tooltip");
        Receive(Update(2, maps[0], fields[0].Items[0].Id, 1, 1));
        Receive(Update(1, 1, 1, 1, 1));
        Is(Amount(0) == "4", "an update of another rotation or an unknown field changes nothing");
        Pointer(new Vector2(3, 300));
        await Frames(10);
        Is(TooltipsUp == 0, "it goes with the pointer");

        Window.Host.Invoke(Window.Host.Entity, "selectField", maps[^1]);
        await Frames(3);
        Is(Window.SelectedMap == maps[^1], "another field is picked");
        Receive(Snapshot(1, 4000, 3, fields.Select(f => (f.Map, 50, f.Items)).ToArray()));
        Is(Window.SelectedMap == maps[^1] && Text("m_footer").Contains("50"), $"a refill keeps the pick ({Text("m_fieldName")}, {Text("m_footer")})");
        await Shot("3-refill");

        hud.GetViewport().PushInput(new InputEventKey { Keycode = Key.Escape, PhysicalKeycode = Key.Escape, Pressed = true }, true);
        hud.GetViewport().PushInput(new InputEventKey { Keycode = Key.Escape, PhysicalKeycode = Key.Escape, Pressed = false }, true);
        await Frames(5);
        Is(!Shown && Movie == null, "Escape closes it");
        Receive(Update(1, maps[^1], fields[^1].Items[0].Id, 2, 30));
        Call("ToggleFieldRewards");
        await Frames(3);
        Is(Shown && Window.SelectedMap == maps[^1] && Amount(0) == "2", "opened again it has the pick and what came meanwhile");

        Receive(w => w.WriteByte(FieldRewardMessage.Clear));
        Is(Window.SelectedMap == -1 && Text("m_fieldName") == "" && Window.Items.Count == 0, "a clear empties it");
        await Shot("4-clear");

        // the largest list the data allows: every field with a level
        var all = WindowTables.WorldMap(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), "en").Search.Keys.Select(k => (int)k).Where(m => level(m) > 0).ToArray();
        ulong t = Time.GetTicksUsec();
        Receive(Snapshot(2, 0, 1, all.Select(m => (m, 1, fields[0].Items)).ToArray()));
        GD.Print($"field rewards: a list of {all.Length} fields took {(Time.GetTicksUsec() - t) / 1000.0:0.0} ms");
        await Frames(3);
        Is(Window.SelectedMap >= 0, $"no time left keeps the list ({Text("m_timer")})");
        await Shot("5-all-fields");
        Is(Movie.Player.RT.Errors.Count == 0, "the movie has no error " + string.Join("; ", Movie.Player.RT.Errors.Take(3)));
    }
}
