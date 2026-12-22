using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/game_to_game_teardown.tscn): a GameToGame tears the old field down as LoadMap does. The client's
/// OnGameToGame (networkservice.cpp:953) runs WorldService FUN_141bbc580, the teardown LoadMap runs (worldservice_1.cpp:3353),
/// which clears the region skills (m_3a0, :10068), the field properties (:10093) and fishing (:10132); the trigger state and
/// the trigger effect nifs go with the field. The next server's entry then takes its RequestFieldEnter's dungeon room id
/// (OnRequestFieldEnter, FUN_140930ba0: DAT_143ab2884), as an in-game move does. No server: the session's exit is cancelled
/// first, so the migration's connect gives up at once. Quits with 0 when nothing of the old field is left and the room id
/// is the new entry's, else 1.
/// </summary>
public partial class GameToGameTeardownCheck : Node
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static readonly Type S = typeof(LiveSession);

    static object Get(LiveSession s, string name) => S.GetField(name, Any)!.GetValue(s);
    static void Set(LiveSession s, string name, object v) => S.GetField(name, Any)!.SetValue(s, v);

    public override void _Ready()
    {
        var fails = new List<string>();
        var session = new LiveSession { Name = "LiveSession" };
        AddChild(session);
        ((System.Threading.CancellationTokenSource)Get(session, "exitCts")).Cancel();   // no connect: the migration stops at once

        // the old field's state
        var oldField = new Field();
        ((Dictionary<int, (int Skill, short Level)>)Get(session, "regionSkills"))[7] = (100, 1);
        ((List<byte[]>)Get(session, "pendingTriggers")).Add(new byte[] { 1 });
        Set(session, "triggerField", oldField);
        session.EffectNifs.Load(new[] { (1, new TriggerEffectNif(1, "x.nif", false, 1, 0)) });
        session.FieldProperties.Apply(new FieldPropertyMessage.Add(new FieldProperty.Weather(3)));
        session.Fishing.ApplyGuide(new GuideObjectMessage.Create(GuideObjectMessage.TypeFishing, 5, 42, System.Numerics.Vector3.Zero, System.Numerics.Vector3.Zero, 0, null), 42, out _);
        Set(session, "dungeonRoomId", 99);

        int left = 0;
        session.ServerLeft += () => { left++; if (!session.Migrating) fails.Add("ServerLeft came before the move began"); };
        try { S.GetMethod("OnGameToGame", Any)!.Invoke(session, new object[] { new GameToGame(0, 1, 2, new byte[] { 127, 0, 0, 1 }, 1, 2000062, 0) }); }
        catch (Exception e) { fails.Add($"OnGameToGame threw {e.InnerException?.Message ?? e.Message}"); }

        if (left != 1) fails.Add($"ServerLeft was raised {left} times, not once");   // the HUD ends an upload the old server took
        if (((Dictionary<int, (int Skill, short Level)>)Get(session, "regionSkills")).Count != 0) fails.Add("a region skill of the old field is left");
        if (((List<byte[]>)Get(session, "pendingTriggers")).Count != 0) fails.Add("a trigger packet waiting for the old field is left");
        if (Get(session, "triggerField") != null) fails.Add("the trigger field is still the old field");
        if (session.EffectNifs.Count != 0) fails.Add("a trigger effect nif of the old field is left");
        if (session.FieldProperties.Count != 0) fails.Add("a field property of the old field is left");
        if (session.Fishing.Guides.Count != 0) fails.Add("the old field's fishing guide is left");

        // the next server's entry: its RequestFieldEnter's dungeon room id is taken
        var enter = new RequestFieldEnter(0, 2000062, 0, 0, 0, 42, default, default, 0);
        Set(session, "entry", new GameEntry(null, null, enter));
        try { S.GetMethod("TakeEntry", Any)!.Invoke(session, null); }
        catch (Exception e) { fails.Add($"TakeEntry threw {e.InnerException?.Message ?? e.Message}"); }
        if (session.DungeonRoomId != 42) fails.Add($"the dungeon room id after the next server's entry is {session.DungeonRoomId}, not the entry's 42");

        GD.Print($"game to game teardown: {fails.Count} failures");
        foreach (var f in fails) GD.PrintErr("game to game teardown: FAIL " + f);
        oldField.Free();
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
