using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Maple2.PacketLib.Crypto;
using Maple2.PacketLib.Tools;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2Godot.Flow;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/failed_start.tscn): a start at character select that does not enter never leaves the list
/// without input or with a start button that does nothing. A login and a game server of the check's own, on the loopback, end the hand-over in each way;
/// the start is the list's own (OnGameStart), the box's OK its own click. Per case: the reason's box when the client has one,
/// then the list's input and a second start that reaches the login server when the login connection still answers, else one
/// connection-lost box on the login scene and no second one. Also the silent ones: a reset of the login connection while the
/// game server is being entered, and a clean close of an idle list. User argument `--cases a,b` runs only those.
/// Quits with 0 when every case did what it says, else 1.
/// </summary>
public partial class FailedStartCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new FailedStartDriver());
        GameFlow.Start(GetTree());
    }
}

/// <summary>The check's driver, at the tree root so it outlives the scene changes.</summary>
public partial class FailedStartDriver : Node
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static readonly ProtocolProfile Kms = ProtocolProfile.Kms2525;
    int failures;
    string current;

    /// <summary>One accepted connection on the server's side: the hello sent, frames read and sent.</summary>
    sealed class Peer : IDisposable
    {
        readonly MapleCipher.Encryptor send = new(2525, 1, 23);
        TcpClient tcp;
        NetworkStream s;
        public int Frames;

        public static async Task<Peer> Accept(TcpListener l)
        {
            var p = new Peer { tcp = await l.AcceptTcpClientAsync() };
            p.s = p.tcp.GetStream();
            var w = new ByteWriter();
            w.WriteShort((short)Kms.Number(Inbound.RequestVersion)); w.WriteInt(2525); w.WriteInt(2); w.WriteInt(1); w.WriteInt(23); w.WriteByte(2);
            var hello = p.send.WriteHeader(w.Buffer, 0, w.Length);
            await p.s.WriteAsync(hello.Buffer.AsMemory(0, hello.Length));
            await p.Frame();   // ResponseVersion
            p.Frames = 0;
            return p;
        }

        public async Task Frame()
        {
            var head = new byte[6]; await s.ReadExactlyAsync(head);
            await s.ReadExactlyAsync(new byte[BitConverter.ToInt32(head, 2)]);
            Frames++;
        }

        public async Task Send(ByteWriter w) { var e = send.Encrypt(w); await s.WriteAsync(e.Buffer.AsMemory(0, e.Length)); }

        public void Close(bool reset)
        {
            if (reset) tcp.Client.LingerState = new LingerOption(true, 0);
            tcp.Close();
        }

        public void Dispose() => tcp?.Dispose();
    }

    enum Login { Open, Clean, Reset }
    enum GameServer { None, Refuses, Closes }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task<bool> Until(Func<bool> cond, double seconds)
    {
        ulong end = Time.GetTicksMsec() + (ulong)(seconds * 1000);
        while (Time.GetTicksMsec() < end) { if (cond()) return true; await Frames(1); }
        return cond();
    }
    async Task Seconds(double s) => await Until(() => false, s);

    void Fail(string why) { failures++; GD.Print($"failed start: {current}: FAIL {why}"); }
    bool Check(bool ok, string what) { if (!ok) Fail(what); return ok; }

    GameFlow Flow => GetTree().Root.GetNodeOrNull<GameFlow>("GameFlow");
    CharacterListScene List => GetTree().CurrentScene as CharacterListScene;
    static string Box => MessageBoxQueue.IsIdle ? null : MessageBoxQueue.Current()?.Msg;

    static TcpListener Listen() { var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); return l; }
    static int PortOf(TcpListener l) => ((IPEndPoint)l.LocalEndpoint).Port;

    static ByteWriter LoginToGame(int port)
    {
        var w = new ByteWriter();
        w.WriteShort((short)Kms.Number(Inbound.LoginToGame));
        w.WriteByte(0); w.WriteBytes(new byte[] { 127, 0, 0, 1 }); w.WriteShort((short)port); w.WriteLong(5); w.WriteInt(2000001);
        return w;
    }

    /// <summary>Character select on a new login connection to the check's own server, ready for input.</summary>
    async Task<Peer> Lobby()
    {
        while (!MessageBoxQueue.IsIdle) { MessageBoxLayer.Instance.Click(0); await Frames(30); }
        using var l = Listen();
        var accept = Peer.Accept(l);
        var t = new TcpTransport();
        await t.ConnectAsync("127.0.0.1", PortOf(l));
        var peer = await accept;
        typeof(LiveSession).GetMethod("UseLogin", Any)!.Invoke(LiveSession.Instance, new object[] { t });
        if (Flow.Current != GameFlow.State.Lobby) Flow.Go(GameFlow.State.Lobby);
        Check(await Until(() => List is { ListReady: true }, 60), "character select never took input");
        await Frames(10);
        return peer;
    }

    static string FirstId => Session.List()[0].User.CharacterId.ToString(System.Globalization.CultureInfo.InvariantCulture);
    void Start() => List.Controller.OnCallback("OnGameStart", new object[] { FirstId });

    /// <summary>One connection-lost box on the login scene, and none after its OK.</summary>
    async Task Lost()
    {
        Check(await Until(() => Flow.Current == GameFlow.State.Login && Box != null, 10), $"no lost box on the login scene (state {Flow.Current}, box '{Box}', input {List?.ListReady})");
        await Seconds(0.7);
        if (!Check(Box != null, "the lost box went away")) return;
        MessageBoxLayer.Instance.Click(0);
        await Seconds(0.7);
        Check(Box == null, $"a second box after the lost one: '{Box}'");
    }

    /// <summary>A start whose login connection and game server end as given.</summary>
    async Task FailedStart(Login login, GameServer server)
    {
        using var peer = await Lobby();
        var game = Listen();
        int port = PortOf(game);
        if (server == GameServer.None) game.Stop();
        Start();
        await peer.Frame().WaitAsync(TimeSpan.FromSeconds(10));   // the list's select
        var entered = server == GameServer.None ? null : Peer.Accept(game);
        await peer.Send(LoginToGame(port));
        if (login != Login.Open) { await Task.Delay(100); peer.Close(login == Login.Reset); }
        if (entered != null)
        {
            using var g = await entered.WaitAsync(TimeSpan.FromSeconds(10));
            await Seconds(0.7);   // the normal hand-over up to here: the login connection's end shows nothing
            Check(Flow.Current == GameFlow.State.Lobby && Box == null, $"the hand-over is not silent: state {Flow.Current}, box '{Box}'");
            if (server == GameServer.Refuses)
            {
                var w = new ByteWriter(); w.WriteShort((short)Kms.Number(Inbound.MoveResult)); w.WriteByte(1);
                await g.Send(w);
                await Seconds(0.3);
            }
            g.Close(false);
            game.Stop();
        }
        if (server != GameServer.Closes)
        {
            if (!Check(await Until(() => Box != null, 10), "no box with the reason")) return;
            await Seconds(0.5);
            Check(Flow.Current == GameFlow.State.Lobby, "the reason's box is not on character select");
            MessageBoxLayer.Instance.Click(0);
        }
        if (login != Login.Open) { await Lost(); return; }
        Check(await Until(() => List is { ListReady: true } && Box == null, 5), $"the list takes no input after the failed start (state {Flow.Current}, box '{Box}')");
        int before = peer.Frames;
        var second = peer.Frame();
        await Until(() => !LiveSession.Instance.Busy, 5);
        Start();
        await Until(() => second.IsCompleted, 10);
        Check(peer.Frames > before, "the second start sent nothing");
        // a socket error on the kept login connection is a loss again
        peer.Close(true);
        await Lost();
    }

    /// <summary>A request on an idle list whose login connection the server closed cleanly: the close shows nothing, the request's end is the loss.</summary>
    async Task ClosedList(Action request)
    {
        using var peer = await Lobby();
        peer.Close(false);
        await Seconds(0.7);
        Check(Flow.Current == GameFlow.State.Lobby && Box == null, "a clean close of an idle list showed something");
        request();
        await Lost();
    }

    async Task Run()
    {
        var flow = Flow;
        LiveSession.UseServer("127.0.0.1", 9);
        LiveSession.Attach(flow);
        typeof(GameFlow).GetMethod("WireLive", Any)!.Invoke(flow, null);
        var cases = new List<(string Name, Func<Task> Body)>
        {
            ("refused-clean", () => FailedStart(Login.Clean, GameServer.None)),
            ("refused-reset", () => FailedStart(Login.Reset, GameServer.None)),
            ("refused-open", () => FailedStart(Login.Open, GameServer.None)),
            ("move-clean", () => FailedStart(Login.Clean, GameServer.Refuses)),
            ("move-open", () => FailedStart(Login.Open, GameServer.Refuses)),
            ("dropped-reset", () => FailedStart(Login.Reset, GameServer.Closes)),
            ("dropped-open", () => FailedStart(Login.Open, GameServer.Closes)),
            ("start-after-close", () => ClosedList(Start)),
            ("delete-after-close", () => ClosedList(() => GameFlow.Manage(CharacterIdCommand.BeginDelete, FirstId))),
        };
        var args = OS.GetCmdlineUserArgs();
        int at = Array.IndexOf(args, "--cases");
        var only = at >= 0 && at + 1 < args.Length ? args[at + 1].Split(',') : null;
        int ran = 0;
        foreach (var (name, body) in cases.Where(c => only == null || only.Contains(c.Name)))
        {
            current = name;
            int before = failures;
            ran++;
            await body();
            GD.Print($"failed start: {name}: {(failures == before ? "ok" : "FAILED")}");
        }
        Check(ran > 0, "no case ran");
    }

    public override async void _Ready()
    {
        try
        {
            await Frames(5);
            await Run();
        }
        catch (Exception e) { Fail("threw " + e); }
        GD.Print($"failed start: {(failures == 0 ? "ok" : failures + " FAILED")}");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }
}
