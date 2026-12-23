using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/social_session.tscn): the social books of a new LiveSession follow the account's refuse
/// options with no window opened. The friends' load (protocol 20) is answered with the option, a friend request, a group chat
/// invite and a guild invite are refused by it, and the trade book asks it. The server enter says the guild's notice once per
/// character. Quits with 0 when all checks pass, else 1.
/// </summary>
public partial class SocialSessionCheck : Node
{
    readonly List<string> fails = new();

    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    public override void _Ready()
    {
        try { Refusals(); GuildNotice(); }
        catch (Exception e) { fails.Add("threw " + e); }
        foreach (var f in fails) GD.Print("social_session FAIL: " + f);
        GD.Print(fails.Count == 0 ? "social_session OK" : $"social_session {fails.Count} failures");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Refusals()
    {
        var live = new LiveSession();
        AddChild(live);
        var options = GameOptions.AccountCommunity;
        foreach (bool on in new[] { false, true })
        {
            options.DisableBuddyRequest = options.DisableGroupRequest = options.DisableGuildRequest = options.DisableTradeRequest = on;
            var sent = new List<IOutPacket>();
            live.Buddies.Send = sent.Add;
            live.Buddies.Apply(new BuddyMessage(20));
            Check(sent.SequenceEqual(new IOutPacket[] { new BuddyAutoRejectRequest(on) }), $"option {on}: protocol 20 answered with {string.Join(", ", sent)}");
            Check(live.GroupChats.RefuseInvite() == on, $"option {on}: the group chat book refuses {live.GroupChats.RefuseInvite()}");
            Check(live.Guilds.RefuseInvite() == on, $"option {on}: the guild book refuses {live.Guilds.RefuseInvite()}");
            Check(live.Trades.RefuseTrade() == on, $"option {on}: the trade book refuses {live.Trades.RefuseTrade()}");
        }
        options.DisableBuddyRequest = options.DisableGroupRequest = options.DisableGuildRequest = options.DisableTradeRequest = false;
    }

    /// <summary>LiveSession.TakeEntry with the guild's load before it (the login), then the same character's next server and
    /// another character.</summary>
    void GuildNotice()
    {
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        var live = new LiveSession();
        AddChild(live);
        live.Guilds.CommonByKey = key => key + " {0}";
        live.Guilds.Apply(new GuildMessage((byte)0) { GuildId = 7, Info = new GuildInfo { Id = 7, Name = "Gd", Notice = "Raid at 8" } });
        void Enter(long character)
        {
            var enter = new ServerEnter
            {
                ObjectId = 20000002, CharacterId = character, Channel = 1, Wallet = new long[14],
                UnlockedMaps = Array.Empty<int>(), UnlockedTaxis = Array.Empty<int>(),
            };
            typeof(LiveSession).GetField("entry", hidden)!.SetValue(live, new GameEntry(enter, null, new RequestFieldEnter(0, 2000001, 0, 0, 0, 0, default, default, 0)));
            typeof(LiveSession).GetMethod("TakeEntry", hidden)!.Invoke(live, null);
        }
        var lines = new List<string>();
        Enter(20000002);
        live.Guilds.ChatLine += (text, kind) => lines.Add($"{kind:x} {text}");
        live.Guilds.SayHeldNotice();
        const string line = "d s_guild_notify_notify_message Raid at 8";
        Check(lines.SequenceEqual(new[] { line }), "login: " + string.Join(" | ", lines));
        Enter(20000002);
        Check(lines.Count == 1, "the same character's next server: " + string.Join(" | ", lines));
        Enter(20000003);
        Check(lines.SequenceEqual(new[] { line, line }), "another character: " + string.Join(" | ", lines));
    }
}
