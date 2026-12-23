#if MS2_TESTHOOKS
using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Ms2Godot.Net;

/// <summary>
/// The live run's title step (MS2_LIVE_COMBAT_STEP): title:&lt;id&gt; gives the title when it is missing (the GM title command),
/// picks it in the character window's title menu (RequestUserEnv 1) and waits for the server's UserEnv mode 1 on the own record
/// and the own name tag's prefix; title:0 takes it off. The item maker has its own step (enhcreate:&lt;item id&gt;).
/// pcinfo:&lt;name&gt;[:&lt;title id&gt;[:&lt;item id&gt;]] waits for that player in the field, opens its character window from the popup menu (a right
/// press on its PC, or the nearby list's menu) and logs what the window shows; with a title or an item it closes the window and
/// asks again until the answer has them. It then presses everything the window has, which may send and change nothing. pcinfoclose shuts it.
/// </summary>
public partial class LiveSession
{
    internal async Task<bool> CharacterStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        if (step.StartsWith("title:"))
        {
            int id = int.Parse(step[6..]);
            if (id != 0)
            {
                hud.SubmitChatLine($"/title {id}");
                await frames(60);
            }
            int before = Me.Title;
            string prefix = id == 0 ? "" : hud.TitleNameScripted(id);
            bool picked = false;
            for (int i = 0; i < 10 && !picked; i++)
            {
                picked = hud.TitleChangeScripted(id);
                if (!picked) await frames(30);
            }
            check($"{step}: the title menu's pick", picked);
            await until(() => Me.Title == id, 60 * 5);
            await frames(60);
            string tag = hud.OwnTagNameScripted();
            GD.Print($"live: title {before} -> {Me.Title} (asked {id}): own tag '{tag}'");
            shot($"title_{id}.png");
            check($"{step}: the server's own title is {id}", Me.Title == id);
            check($"{step}: the own name tag {(id == 0 ? "has no title" : $"starts with '{prefix}'")}",
                  id == 0 ? !string.IsNullOrEmpty(tag) && (hud.TitleNameScripted(before) is not { Length: > 0 } old || !tag.StartsWith(old + " "))
                          : prefix.Length > 0 && tag.StartsWith(prefix + " "));
            hud.CloseMyInfoScripted();
            return true;
        }
        if (step == "pcinfoclose")
        {
            hud.ClosePcInfoScripted();
            await frames(90);
            check($"{step}: the window is gone with its picture", hud.PcInfoScripted() == null && hud.PcInfoGoneScripted);
            shot("pcinfo_closed.png");
            return true;
        }
        if (step.StartsWith("pcinfo:"))
        {
            var arg = step[7..].Split(':');
            int title = arg.Length > 1 ? int.Parse(arg[1]) : 0, item = arg.Length > 2 ? int.Parse(arg[2]) : 0;
            Ms2.Net.Packets.UserBlock who = null;
            await until(() => (who = FieldUsers().FirstOrDefault(u => u.Name == arg[0])) != null, 60 * 300);
            check($"{step}: the player is in the field", who != null);
            if (who == null) return true;
            await frames(120);
            Ms2.Net.Packets.PcInfo seen = null;
            bool Has() => seen != null && (title == 0 || seen.Title == title) && (item == 0 || seen.Equips?.Any(e => e.Id == item) == true);
            for (int i = 0; i < 40 && !Has(); i++)
            {
                if (hud.PcInfoScripted() != null)       // no new request goes out while the window is open on that character
                {
                    hud.ClosePcInfoScripted();
                    await frames(60);
                }
                var menu = hud.RightClickPcScripted(who.Name);
                bool Offers() => menu?.Contains(Ms2.Ui.Hud.PopupMenuController.ViewCharacter) == true;
                string from = "the pc";
                if (!Offers()) { menu = hud.NearbyMenuScripted(who.CharacterId); from = "the nearby list"; }   // the own pc stands in front
                if (!Offers()) { await frames(60); continue; }
                hud.ClickPopupItemScripted(Ms2.Ui.Hud.PopupMenuController.ViewCharacter);
                await frames(150);
                seen = hud.PcInfoScripted();
                GD.Print($"live: pcinfo ask {i} from {from}: {hud.PcInfoTextScripted()}");
            }
            check($"{step}: the window shows that player{(title != 0 ? $" with title {title}" : "")}{(item != 0 ? $" and item {item}" : "")}",
                  Has() && seen.Name == who.Name && seen.CharacterId == who.CharacterId);
            shot($"pcinfo_{title}_{item}.png");
            string before = hud.PcInfoTextScripted();
            int title0 = Me.Title, worn0 = Me.Equips?.Count ?? 0;
            hud.PcInfoPressAllScripted();
            await frames(120);
            check($"{step}: the presses changed nothing", hud.PcInfoTextScripted() == before && Me.Title == title0 && (Me.Equips?.Count ?? 0) == worn0);
            shot($"pcinfo_{title}_{item}_pressed.png");
            return true;
        }
        return false;
    }
}
#endif
