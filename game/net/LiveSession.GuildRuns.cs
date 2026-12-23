#if MS2_TESTHOOKS
using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Ms2Godot.Net;

/// <summary>
/// The live harness's guild steps for two clients (MS2_LIVE_COMBAT_STEP), through the guild book as the guild window calls it.
/// guild:create:&lt;name&gt;  a new guild, or the one this character is in already.
/// guild:invite:&lt;character&gt;  the invite, then the wait for the character in the member list.
/// guild:accept  the wait for an invite, then its acceptance.
/// guild:expel:&lt;character&gt;  the expulsion, then the wait until the member is gone.
/// guild:gift:&lt;character&gt;  the master gives one of the first item in the guild storage, then the wait until the storage has one less.
/// </summary>
public partial class LiveSession
{
    async Task<bool> GuildStep(string step, Func<int, Task> frames, Func<Func<bool>, int, Task> until, Action<string> shot, Action<string, bool> check)
    {
        var a = step.Split(':');
        string what = a[1], name = a.Length > 2 ? a[2] : "";
        var book = Guilds;
        bool Member() => book.Info?.Members.Any(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)) == true;
        bool ok;
        switch (what)
        {
            case "create":
                if (!book.InGuild) book.Create(name);
                await until(() => book.InGuild, 60 * 10);
                ok = book.InGuild;
                break;
            case "invite":
                if (!Member()) book.Invite(name);
                await until(Member, 60 * 60);
                ok = Member();
                break;
            case "accept":
                await until(() => book.InGuild || book.HasInvite, 60 * 60);
                if (!book.InGuild) book.AnswerInvite(true);
                await until(() => book.InGuild, 60 * 10);
                ok = book.InGuild;
                break;
            case "expel":
                if (Member()) book.Expel(name);
                await until(() => !Member(), 60 * 10);
                ok = book.InGuild && !Member();
                break;
            case "gift":
                await until(() => book.InGuild && Member() && book.Info.StorageItems.Count > 0, 60 * 20);
                ok = false;
                if (book.Info?.StorageItems is not { Count: > 0 } stored) break;
                var gift = stored[0];
                bool sent = book.SendStorageGift(gift with { Count = 1 }, name);
                await until(() => book.StorageItemCount(gift.ItemId, gift.Rank) == gift.Count - 1, 60 * 10);
                int left = book.StorageItemCount(gift.ItemId, gift.Rank);
                GD.Print($"live: guild gift of item {gift.ItemId} rank {gift.Rank}: sent {sent}, stored {gift.Count} -> {left}");
                ok = sent && left == gift.Count - 1;
                break;
            default:
                return false;
        }
        await frames(60);
        GD.Print($"live: guild step {what} {name}: in guild {book.InGuild}, members {book.Info?.Members.Count ?? 0}");
        shot($"guild_{what}.png");
        check($"guild step {what} {name}", ok);
        return true;
    }
}
#endif
