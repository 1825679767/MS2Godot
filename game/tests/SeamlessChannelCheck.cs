using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/seamless_channel.tscn) of the ways out of a channel change that keeps the field
/// (LiveSession.Seamless): the old server's word alone does not keep a field that cannot stay (no HUD, no loaded field): the
/// GameToGame tears it down as always; a kept field holds the input, and is torn down once when it does not stay after all;
/// a cancelled move leaves nothing kept; the own body stays only where the server has it too. No server: the session's exit is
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

    public override void _Ready()
    {
        try { Check(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"seamless channel: {fails.Count} failures");
        foreach (var f in fails) GD.PrintErr("seamless channel: FAIL " + f);
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Must(bool ok, string what) { if (!ok) fails.Add(what); }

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
        session.HudKeepsField = () => true;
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
        field.Free();
    }
}
