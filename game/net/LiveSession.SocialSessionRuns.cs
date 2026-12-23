#if MS2_TESTHOOKS
using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Ms2Godot.Net;

/// <summary>
/// The live run's steps for the social windows with two clients (MS2_LIVE_COMBAT_STEP): the field menu that closes with its
/// player, the refuse options over a login, the guild notice line, the nearby tab's rows, and a pet's evolution.
/// </summary>
public partial class LiveSession
{
    internal async Task<bool> SocialSessionStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        if (step.StartsWith("go:"))      // go:<file>: tells the run script and the other client that this side is here
        {
            System.IO.File.WriteAllText(step[3..], "");
            GD.Print($"live: social go {System.IO.Path.GetFileName(step[3..])}");
            return true;
        }
        if (step.StartsWith("refuse:"))      // refuse:<on|off>: the friend, group chat, guild and trade refuse options set and saved
        {
            bool on = step[7..] == "on";
            var o = GameOptions.AccountCommunity;
            o.DisableBuddyRequest = o.DisableGroupRequest = o.DisableGuildRequest = o.DisableTradeRequest = on;
            GameOptions.Save();
            GD.Print($"live: social {step}: saved");
            return true;
        }
        if (step.StartsWith("refusestate:"))      // refusestate:<on|off>: the four options as this login reads them, before any window opened
        {
            var o = GameOptions.AccountCommunity;
            bool[] set = { o.DisableBuddyRequest, o.DisableGroupRequest, o.DisableGuildRequest, o.DisableTradeRequest };
            GD.Print($"live: social {step}: friend {set[0]}, group {set[1]}, guild {set[2]}, trade {set[3]}");
            check($"the four refuse options are {step[12..]}", set.All(x => x == (step[12..] == "on")));
            return true;
        }
        if (step.StartsWith("fieldmenu:"))      // fieldmenu:<name>[:<s>]: a right press on the player, the menu's items; then the wait for the player to leave, which closes it
        {
            var a = step[10..].Split(':');
            int secs = a.Length > 1 ? int.Parse(a[1]) : 60;
            await until(() => ProxyUserByName(a[0]) != null, 60 * 60);
            await frames(120);
            var items = hud.RightClickPcScripted(a[0]);
            GD.Print($"live: social {step}: items {(items == null ? "none" : string.Join(" ", items))}");
            await frames(30);
            shot("fieldmenu_open.png");
            check($"the menu of {a[0]} opened", items is { Count: > 0 } && hud.PopupMenuOpenScripted);
            if (items == null) return true;
            await until(() => ProxyUserByName(a[0]) == null, 60 * secs);
            bool left = ProxyUserByName(a[0]) == null;
            await frames(10);
            GD.Print($"live: social {step}: player left {left}, menu {(hud.PopupMenuOpenScripted ? "open" : "closed")}");
            check($"the menu closed when {a[0]} left", left && !hud.PopupMenuOpenScripted);
            shot("fieldmenu_left.png");
            return true;
        }
        if (step.StartsWith("ask:"))      // ask:<friend|group|guild|trade>:<name>: the request sent to the other player; the answer's box, notice and chat line logged
        {
            var a = step[4..].Split(':');
            string kind = a[0], name = a[1];
            int lines = Ui.HudScene.ChatLog.Logs.Count, notices = hud.SystemNoticesScripted.Count;
            bool sent = true;
            if (kind == "friend") SendBuddy(Ms2.Net.Packets.BuddyRequest.Invite(name, ""));
            else if (kind == "group")
            {
                if (!GroupChats.Chats.Any()) { GroupChats.Create(name); await until(() => GroupChats.Chats.Any(), 60 * 10); }
                sent = GroupChats.Chats.FirstOrDefault() != null;
                if (sent) GroupChats.Invite(GroupChats.Chats.First().Oid, name);
            }
            else if (kind == "guild") sent = Guilds.Invite(name);
            else if (kind == "trade")
            {
                long id = ProxyUserByName(name)?.CharacterId ?? 0;
                sent = id != 0;
                Trades.RequestTrade(id);
            }
            else sent = false;
            await frames(60 * 6);
            var box = hud.ShownBoxScripted();
            GD.Print($"live: social {step}: sent {sent}, box {(box == null ? "none" : $"\"{box.Msg}\"")}, notices +{hud.SystemNoticesScripted.Count - notices} " +
                     $"last \"{hud.SystemNoticesScripted.Last}\", chat {string.Join(" | ", Ui.HudScene.ChatLog.Logs.Skip(lines).Select(l => l.Msg))}");
            check($"{kind} request sent to {name}", sent);
            shot($"ask_{kind}.png");
            return true;
        }
        if (step.StartsWith("nobox:"))      // nobox:<go file>:<s>: no message box and no invite until the go file comes
        {
            var a = step[6..].Split(':');
            var seen = new System.Collections.Generic.List<string>();
            bool Go()
            {
                if (hud.ShownBoxScripted() is { } b && (seen.Count == 0 || seen[^1] != b.Msg)) seen.Add(b.Msg);
                return System.IO.File.Exists(a[0]);
            }
            await until(Go, 60 * int.Parse(a[1]));
            bool done = System.IO.File.Exists(a[0]);
            GD.Print($"live: social nobox: the other side done {done}, boxes {seen.Count}: {string.Join(" | ", seen)}; group chats {GroupChats.Chats.Count()}, guild invite {Guilds.HasInvite}, trade {Trades.Partner}");
            check("no box and no invite came up", done && seen.Count == 0 && !GroupChats.Chats.Any() && !Guilds.HasInvite && Trades.Partner == 0);
            shot("nobox.png");
            return true;
        }
        if (step.StartsWith("guildnotice:"))      // guildnotice:<text>: the guild's notice set by its master
        {
            Send(new Ms2.Net.Packets.GuildTextRequest(1, step[12..]));
            await until(() => Guilds.GuildNotice == step[12..], 60 * 10);
            GD.Print($"live: social {step}: notice \"{Guilds.GuildNotice}\"");
            check("the guild notice is set", Guilds.GuildNotice == step[12..]);
            return true;
        }
        if (step.StartsWith("noticelines:"))      // noticelines:<n>:<text>: the chat lines with the notice since the login
        {
            var a = step[12..].Split(':');
            await frames(60 * 4);
            int n = Ui.HudScene.ChatLog.Logs.Count(l => l.Msg.Contains(a[1]));
            GD.Print($"live: social {step}: {n} lines, map {CurrentMapId}: {string.Join(" | ", Ui.HudScene.ChatLog.Logs.Where(l => l.Msg.Contains(a[1])).Select(l => $"{l.Kind} {l.Msg}"))}");
            check($"the guild notice has {a[0]} chat lines", n == int.Parse(a[0]));
            shot($"noticelines_{CurrentMapId}.png");
            return true;
        }
        if (step.StartsWith("nearby:"))      // nearby:<name>:<s>: the nearby tab open; the player's row comes, changes its level and goes
        {
            var a = step[7..].Split(':');
            if (!hud.CommunityOpenScripted) hud.ToggleCommunityScripted();
            await frames(60);
            hud.CommunityCallbackScripted("onchangetab", 0);
            await frames(30);
            var log = new System.Collections.Generic.List<string>();
            void Look()
            {
                int level = hud.NearbyRowLevelScripted(a[0]);
                string now = level < 0 ? "no row" : $"level {level}";
                if (log.Count > 0 && log[^1] == now) return;
                log.Add(now);
                GD.Print($"live: social nearby {a[0]}: {now}");
                shot($"nearby_{log.Count}.png");
            }
            bool Done() { Look(); return log.Count >= 4 && log[^1] == "no row"; }
            await until(Done, 60 * int.Parse(a[1]));
            var levels = log.Where(x => x != "no row").Distinct().ToList();
            GD.Print($"live: social nearby {a[0]}: {string.Join(", ", log)}");
            check("the row came, changed and went", log[0] == "no row" && levels.Count >= 2 && log[^1] == "no row");
            return true;
        }
        if (step.StartsWith("petevolve:"))      // petevolve:<pet item>:<kit item>: a pet given, trained to the top level, its points filled, evolved in the pet window
        {
            var a = step[10..].Split(':');
            int id = int.Parse(a[0]), kit = int.Parse(a[1]);
            var had = Items.All.Where(e => e.Id == id).Select(e => e.Uid).ToHashSet();
            hud.SubmitChatLine($"/item {id} -r 1");
            await until(() => Items.All.Any(e => e.Id == id && !had.Contains(e.Uid)), 60 * 8);
            var pet = Items.All.FirstOrDefault(e => e.Id == id && !had.Contains(e.Uid));
            check($"pet item {id} in the bag", pet != null);
            if (pet == null) return true;
            long uid = pet.Uid;
            hud.SubmitChatLine($"/item {kit} -a 20");
            await until(() => Items.All.Any(e => e.Id == kit), 60 * 8);
            for (int i = 0; i < 20 && Items.Get(uid) is { PetLevel: < 50 } && Items.All.FirstOrDefault(e => e.Id == kit) is { } k; i++)
            {
                long exp = Items.Get(uid).PetExp; int level = Items.Get(uid).PetLevel;
                Send(new Ms2.Net.ItemUseRequest(k.Uid, uid.ToString()));
                await until(() => Items.Get(uid) is { } p && (p.PetExp != exp || p.PetLevel != level), 60 * 5);
            }
            GD.Print($"live: social petevolve: level {Items.Get(uid)?.PetLevel}, grade {Items.Get(uid)?.Rarity}, points {Items.Get(uid)?.PetEvolutionPoint}");
            hud.SubmitChatLine($"/petevolutionpoint {uid} 1000");
            await until(() => Items.Get(uid)?.PetEvolutionPoint > 0, 60 * 5);
            int grade = Items.Get(uid)?.Rarity ?? 0;
            string slot = hud.BagSlotScripted(id, Items.TabOf(id));      // the bag stays open on the pet's tab over the evolution
            await frames(60);
            GD.Print($"live: social petevolve: bag slot {slot} grade {hud.BagSlotGradeScripted(slot, uid)}");
            if (hud.PetSystemScripted() == null) hud.PetSystemToggleScripted();
            await until(() => hud.PetSystemScripted() != null, 60 * 5);
            await frames(90);
            GD.Print($"live: social petevolve: points {Items.Get(uid)?.PetEvolutionPoint}, tab {hud.PetEvolutionTabScripted()}");
            await frames(60);
            bool sent = hud.PetEvolveScripted(uid);
            shot("petevolve_before.png");
            await until(() => Items.Get(uid)?.Rarity == grade + 1, 60 * 8);
            await frames(60);
            shot("petevolve_result.png");
            int drawn = hud.BagSlotGradeScripted(slot, uid);
            GD.Print($"live: social petevolve: sent {sent}, grade {grade} to {Items.Get(uid)?.Rarity}, points {Items.Get(uid)?.PetEvolutionPoint}, bag slot {drawn}, page {hud.PetEvolutionStateScripted()}");
            check("the pet's grade went up by one", Items.Get(uid)?.Rarity == grade + 1);
            check("the bag slot has the new grade", drawn == grade + 1);
            hud.PetSystemToggleScripted();
            await frames(60);
            shot("petevolve_bag.png");
            hud.CloseInventoryScripted();
            return true;
        }
        return false;
    }
}
#endif
