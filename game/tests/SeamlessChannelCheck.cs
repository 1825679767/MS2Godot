using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/seamless_channel.tscn) of the ways out of a channel change that keeps the field
/// (LiveSession.Seamless): the old server's word alone does not keep a field that cannot stay (no HUD, no loaded field): the
/// GameToGame tears it down as always; a kept field holds the input, and is torn down once when it does not stay after all;
/// a cancelled move leaves nothing kept; the own body stays only where the server has it too; when the new server's own character
/// does not come in time the field loads after all, once, and what that server sends waits for it; a change that may keep the field
/// counts as one from the ask to the own body, and never without an ask; the old channel's layers are freed over the frames;
/// a slow frame before the move takes nothing from the time the new server has. No server: the session's exit is
/// cancelled first, so the migration's connect gives up at once. Quits with 0 when all hold, else 1.
/// </summary>
public partial class SeamlessChannelCheck : Node
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    const int Map = 2000062;
    static readonly Type S = typeof(LiveSession);

    static object Get(LiveSession s, string name) => S.GetField(name, Any)!.GetValue(s);
    static void Set(LiveSession s, string name, object v) => S.GetField(name, Any)!.SetValue(s, v);
    static object Call(LiveSession s, string name, params object[] args) => S.GetMethod(name, Any)!.Invoke(s, args);

    readonly List<string> fails = new();

    static bool ran;   // the late entry's field load changes to this scene again, in place of the game's

    public override async void _Ready()
    {
        if (ran) return;
        ran = true;
        var tree = GetTree();
        try { Check(); await SlowFrame(tree); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"seamless channel: {fails.Count} failures");
        foreach (var f in fails) GD.PrintErr("seamless channel: FAIL " + f);
        tree.Quit(fails.Count == 0 ? 0 : 1);
    }

    void Must(bool ok, string what) { if (!ok) fails.Add(what); }

    /// <summary>The limit of a kept move starts in the frame after one of 0.7 s: the field still waits 2.7 s later.</summary>
    async System.Threading.Tasks.Task SlowFrame(SceneTree tree)
    {
        var session = new LiveSession { Name = "SlowFrameSession" };
        tree.Root.CallDeferred(Node.MethodName.AddChild, session);
        await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        ((System.Threading.CancellationTokenSource)Get(session, "exitCts")).Cancel();
        System.Threading.Thread.Sleep(700);
        await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        ulong began = Time.GetTicksMsec(), waited = 0;
        Set(session, "keptMap", Map);
        Call(session, "LimitKeptMove", Map, (int)Get(session, "moveTicket"));
        while (waited < 2700 && (int)Get(session, "keptMap") == Map)
        {
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            waited = Time.GetTicksMsec() - began;
        }
        Must((int)Get(session, "keptMap") == Map, $"the kept field was given up after {waited} ms of its 3 s");
        if (IsInstanceValid(session)) { Call(session, "CancelPendingMove"); session.Free(); }
    }

    void Check()
    {
        var session = new LiveSession { Name = "LiveSession" };
        AddChild(session);
        ((System.Threading.CancellationTokenSource)Get(session, "exitCts")).Cancel();
        var field = new Field();
        void OldField()
        {
            Set(session, "triggerField", field);
            session.FieldProperties.Apply(new FieldPropertyMessage.Add(new FieldProperty.Weather(3)));
        }
        bool Left() => Get(session, "triggerField") == null && session.FieldProperties.Count == 0;

        // the word is there, the field cannot stay
        OldField();
        session.HudKeepsField = () => null;
        Must((int)Call(session, "KeepableMap") == 0, "a field that is not loaded counts as one that can stay");
        ((SeamlessChannelMove)Get(session, "seamless")).Granted(new SeamlessChannelKept(Map));
        Call(session, "OnGameToGame", new GameToGame(0, 1, 2, new byte[] { 127, 0, 0, 1 }, 1, Map, 0));
        Must((int)Get(session, "keptMap") == 0 && !session.KeepsField, "the field was kept on the server's word alone");
        Must(Left(), "the old field is not torn down at the GameToGame");

        // a kept field that does not stay after all
        Call(session, "CancelPendingMove");
        OldField();
        Set(session, "keptMap", Map);
        Must(session.KeepsField, "a kept field does not hold the input");
        Call(session, "DropKeptField", Map, (int)Get(session, "moveTicket"));
        Must(!session.KeepsField && Left(), "the dropped field is not torn down");
        OldField();
        Call(session, "DropKeptField", Map, (int)Get(session, "moveTicket"));
        Must(!Left(), "a second drop tore down a field that was not kept");

        // a cancelled move
        Set(session, "keptMap", Map);
        Call(session, "CancelPendingMove");
        Must(!session.KeepsField, "a cancelled move leaves the field kept");

        Must(LiveSession.KeptBodyInReach(new Vector3(100, 0, 100), new Vector3(150, 20, 60)), "a body 64 away does not stay in place");
        Must(!LiveSession.KeptBodyInReach(new Vector3(100, 0, 100), new Vector3(400, 0, 100)), "a body 300 away stays in place");
        Must(!LiveSession.KeptBodyInReach(new Vector3(100, 0, 100), new Vector3(100, 300, 100)), "a body a floor below stays in place");
        LateEntry(session, OldField, Left);
        Running(session);
        OldLayers(session);
        Leaving(session, field);
        field.Free();
    }

    /// <summary>A field that stayed for two more channels leaves the tree: only the last channel's layers hear of it.</summary>
    void Leaving(LiveSession session, Field field)
    {
        var heard = new List<int>();
        for (int i = 1; i <= 3; i++) { int n = i; Call(session, "WhenLeavesTree", field, (Action)(() => heard.Add(n))); }
        field.EmitSignal(Node.SignalName.TreeExiting);
        Must(heard.Count == 1 && heard[0] == 3, $"the field's leaving is heard by {string.Join(",", heard)}, not by the last channel's layers only");
    }

    /// <summary>What the HUD's notice reads: on from the request, off as soon as the change is over, whatever ended it.</summary>
    void Running(LiveSession session)
    {
        var agreed = ExtensionSet.Of(ServerExtension.SeamlessChannel);
        var seamless = (SeamlessChannelMove)Get(session, "seamless");
        var link = new TcpTransport();
        Set(session, "game", link);
        Must(!session.ChangesChannel, "a change runs before any request");
        seamless.Ask(ExtensionSet.Empty, 2, Map);
        Must(!session.ChangesChannel, "a change is announced on a server without the extension");
        void Asked(ulong ago)
        {
            seamless.Ask(agreed, 2, Map);
            Set(session, "askedAt", Time.GetTicksMsec() - ago);
        }
        Asked(0);
        Must(session.ChangesChannel && !session.KeepsField, "the request is out and no change is announced, or it holds the input");
        Call(session, "OnGameToGame", new GameToGame(3, 0, 0, new byte[4], 0, 0, 0));
        Must(!session.ChangesChannel, "the server refused and the change is still announced");
        Call(session, "CancelPendingMove");
        Asked(10_001);
        Must(!session.ChangesChannel, "a request without an answer is announced forever");
        seamless.Clear();
        Set(session, "keptMap", Map);
        Must(session.ChangesChannel, "the kept field's change is not announced");
        Call(session, "CancelPendingMove");
        Must(!session.ChangesChannel, "a cancelled change is announced");
        Set(session, "game", null);
        link.Dispose();
    }

    /// <summary>A layer with more bodies than one frame frees goes over some frames, and at once when the session ends.</summary>
    void OldLayers(LiveSession session)
    {
        var old = (Queue<Node>)Get(session, "oldLayers");
        Node Layer(int bodies)
        {
            var n = new Node();
            for (int i = 0; i < bodies; i++) { var b = new Node(); for (int k = 0; k < 60; k++) b.AddChild(new Node()); n.AddChild(b); }
            old.Enqueue(n);
            return n;
        }
        var layer = Layer(2000);
        Call(session, "FreeOldLayers", false);
        Must(IsInstanceValid(layer) && layer.GetChildCount() is > 0 and < 2000, "the old layer is freed in one frame, or not at all");
        for (int i = 0; i < 5000 && old.Count > 0; i++) Call(session, "FreeOldLayers", false);
        Must(!IsInstanceValid(layer) && old.Count == 0, "the old layer is not freed");
        layer = Layer(2000);
        Call(session, "FreeOldLayers", true);
        Must(!IsInstanceValid(layer) && old.Count == 0, "the session's end leaves an old layer");
    }

    /// <summary>The new server answered the swap and its own FieldAddUser does not come.</summary>
    void LateEntry(LiveSession session, Action oldField, Func<bool> left)
    {
        string gameScene = Flow.Session.GameScene;
        Flow.Session.GameScene = "res://tests/seamless_channel.tscn";
        var enter = new RequestFieldEnter(0, Map, 1, 0, 0, 0, default, default, 3);
        var entry = new GameEntry(new ServerEnter { CharacterId = 5 }, null, enter);
        var fields = (FieldEntry)Get(session, "fieldEntry");
        var hold = (ChannelEntryHold)Get(session, "entryHold");
        var link = new TcpTransport();
        var body = new Player();
        int moves = 0;
        session.FieldMoveStarted += _ => moves++;
        Set(session, "game", link);
        Set(session, "entry", entry);
        void Swapped()
        {
            oldField();
            fields.TornDown();
            fields.Enter(enter);
            fields.FieldLoaded(_ => { });
            Set(session, "player", body);
            Set(session, "channelBody", body);
            Call(session, "FieldAnswered", new ResponseFieldEnter(3), true);
        }

        Swapped();
        Must(session.KeepsField && hold.Holds, "the answered entry does not hold the input and the packets");
        Set(session, "channelBody", null);
        Call(session, "LoadKeptEntry");
        Must(moves == 0 && !left(), "a bound body loads the field again");

        Swapped();
        Call(session, "TakePacket", new Ms2.Net.Wire.RawPacket(0xfffe, new byte[1]));
        Must(hold.Count == 1, "a packet before the own character was handled on the field that may go");
        Call(session, "LoadKeptEntry");
        Must(moves == 1 && left() && Get(session, "player") == null, "the late entry does not load the field");
        Must(!session.KeepsField && fields.Loading && !fields.Answered, "the late entry's field is not one that loads");
        Must(hold.Holds && hold.Count == 1, "the packets do not wait for the loaded field");
        Call(session, "LoadKeptEntry");
        Must(moves == 1, "the late entry loads the field twice");
        Set(session, "game", null);   // the loaded field's requests need a connected link
        Call(session, "FieldLoaded");
        Set(session, "game", link);
        Must(hold.Due, "the packets are not due on the loaded field");

        Swapped();
        link.Dispose();
        Call(session, "LoadKeptEntry");
        Must(moves == 1, "a lost connection brings the loading screen over its message");
        Call(session, "CancelPendingMove");
        Must(!hold.Holds && !hold.Due, "packets are held after the move was given up");

        Set(session, "game", null);
        Set(session, "entry", null);
        body.Free();
        Flow.Session.GameScene = gameScene;
    }
}
