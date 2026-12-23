using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/community_nearby.tscn): the open friend list follows the field's player proxies (0x7E) from the
/// session to its movie, as UICommunityDialog's entity listener does (uibuddyeventlistener.cpp:883, :904, :923). A newcomer is a
/// new row, a change past the position and the state byte writes the row again, a leaver's row goes; the own character is no
/// newcomer; on another tab a newcomer sets the mark of tab 0. The session's proxy keeps its updates. Quits with 0 when all hold,
/// else 1.
/// </summary>
public partial class CommunityNearbyCheck : Node
{
    const long Own = 7, Other = 205;
    readonly List<string> fails = new();
    readonly List<string> calls = new();

    void Check(bool ok, string what) { if (!ok) fails.Add(what); }
    void Calls(string what, params string[] want)
    {
        Check(calls.SequenceEqual(want), $"{what}: {string.Join(" | ", calls)}, want {string.Join(" | ", want)}");
        calls.Clear();
    }

    public override void _Ready()
    {
        try { Run(); }
        catch (Exception e) { fails.Add("threw " + e); }
        foreach (var f in fails) GD.Print("community_nearby FAIL: " + f);
        GD.Print(fails.Count == 0 ? "community_nearby OK" : $"community_nearby {fails.Count} failures");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Run()
    {
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        var live = new LiveSession();
        AddChild(live);
        var enter = new ServerEnter
        {
            ObjectId = 20, CharacterId = Own, Channel = 1, Wallet = new long[14],
            UnlockedMaps = Array.Empty<int>(), UnlockedTaxis = Array.Empty<int>(),
        };
        typeof(LiveSession).GetField("entry", hidden)!.SetValue(live, new GameEntry(enter, null, new RequestFieldEnter(0, 2000001, 0, 0, 0, 0, default, default, 0)));
        typeof(LiveSession).GetMethod("TakeEntry", hidden)!.Invoke(live, null);
        Check(live.CharacterId == Own, $"the own character is {live.CharacterId}");
        var keep = typeof(LiveSession).GetMethod("KeepProxyHome", hidden)!;
        void Proxy(ProxyGameObj p) => keep.Invoke(live, new object[] { p });

        var packs = PackSet.Shared(Settings.DataDir);
        var tables = GameTables.Shared(packs, GameOptions.StringLanguage);
        var c = new CommunityController(live.Buddies) { Common = tables.Common, JobName = job => $"job{job}", SelfCharacterId = () => Own };
        var movie = new MovieDialog(UiAssets.Shared(packs), c, new UiModel(tables), new Vector2(1280, 720));
        AddChild(movie);
        Check(movie.Loaded, "the friend list did not load");
        var end = HudScene.WatchNearby(live, c, _ => id => $"home{id}");
        c.ChangeTab(0);
        c.Host.Invoked += (_, method, args) =>
        {
            if (method is not ("addBuddy" or "removeBuddy" or "updateBuddy" or "setNew")) return;
            if (method is "addBuddy" or "updateBuddy")
            {
                object Of(string member) => c.Host.Get(args[0], member);
                calls.Add($"{method} {Of("buddysn")} {Of("charname")} new{Of("isNew")} {Of("address")} {Of("todaymemo")} {$"{Of("charinfo")}" == Info(tables, live.PlayerProxy(Other))}");
            }
            else calls.Add($"{method} {string.Join(",", args)}");
        };

        Proxy(new ProxyGameObj { Command = 3, ObjectId = 20, CharacterId = Own, Name = "Me", Level = 50 });
        Calls("the own proxy is no newcomer");
        Proxy(new ProxyGameObj { Command = 3, ObjectId = 30, CharacterId = Other, Name = "Eve", Motto = "hi", Level = 21, Job = 100 });
        Calls("a newcomer", $"addBuddy {Other} Eve new1 home{Other} hi True");
        Proxy(new ProxyGameObj { Command = 5, ObjectId = 30, UpdateFlags = 3, UpdateKind = 0, UpdatePosition = new System.Numerics.Vector3(1, 2, 3) });
        Calls("a move alone");
        Proxy(new ProxyGameObj { Command = 5, ObjectId = 30, UpdateFlags = 0x14, UpdateLevel = 22, UpdateMotto = "bye" });
        Calls("a new level and motto", $"updateBuddy {Other} Eve new0 home{Other} bye True");
        Check(live.PlayerProxy(Other) is { Level: 22, Motto: "bye", Job: 100 }, "the proxy did not keep its update");
        Proxy(new ProxyGameObj { Command = 5, ObjectId = 99, UpdateFlags = 4, UpdateLevel = 9 });
        Calls("an unknown proxy");
        Proxy(new ProxyGameObj { Command = 4, ObjectId = 30 });
        Calls("a leaver", $"removeBuddy {Other}");
        Check(live.PlayerProxy(Other) == null, "the leaver's proxy is still held");

        c.ChangeTab(1);
        calls.Clear();
        Proxy(new ProxyGameObj { Command = 3, ObjectId = 31, CharacterId = Other, Name = "Eve" });
        Check(calls.Count == 1 && calls[0].StartsWith("setNew 0,", StringComparison.Ordinal), "a newcomer on the friends tab: " + string.Join(" | ", calls));
        calls.Clear();
        end();
        Proxy(new ProxyGameObj { Command = 4, ObjectId = 31 });
        Proxy(new ProxyGameObj { Command = 3, ObjectId = 32, CharacterId = Other, Name = "Eve" });
        Calls("after the watch ended");
    }

    static string Info(GameTables tables, ProxyGameObj p) =>
        Ms2.Quest.ClientFormat.Format(tables.Common(0x20), (ushort)p.Level, $"job{p.Job}");
}
