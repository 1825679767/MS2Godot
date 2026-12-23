using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/social_session.tscn): the social books of a new LiveSession follow the account's refuse
/// options with no window opened. The friends' load (protocol 20) is answered with the option, a friend request, a group chat
/// invite and a guild invite are refused by it, and the trade book asks it. Quits with 0 when all checks pass, else 1.
/// </summary>
public partial class SocialSessionCheck : Node
{
    readonly List<string> fails = new();

    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    public override void _Ready()
    {
        try { Refusals(); }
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
}
