#if MS2_TESTHOOKS
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2Godot.World;

namespace Ms2Godot.Net;

/// <summary>
/// The live harness's checks of the rooms that reward nothing (the design lab), each a path the game itself has; no step changes
/// how the game behaves. They are among the combat steps and the moves (HarnessStep).
/// labx:drop:itemId        the bag's drag to the field, the drop box answered with one: the bag keeps the item, no drop is on the field
/// labx:pickup             the pickup key held 4 s: the bag count is the same after
/// labx:trade:name         the popup menu's Trade on the field user of that name (waited for): no trade dialog opens
/// labx:mail:to:title:text the mail send window filled and sent: the server answers with the send error, no mail comes
/// labx:shop:N             the system shop tab N asked: the shop window does not open
/// labx:portal:id:use|blocked  a walk into the room's runtime portal: use moves the player (or leaves), blocked: no request goes out
/// Each prints the notices the room gave (the system text count and last line) so the run can quote the refusal.
/// </summary>
public partial class LiveSession
{
    internal async Task<bool> LabRefusalStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        if (!step.StartsWith("labx:", StringComparison.Ordinal)) return false;
        var a = step.Split(':');
        string Arg(int i) => a.Length > i ? a[i] : "";
        string Notices() { var (n, last) = hud.SystemNoticesScripted; return $"notices {n}, last \"{last}\""; }
        string Box() => hud.ShownBoxScripted() is { } b ? $"box \"{b.Msg?.Replace('\n', ' ')}\"" : "no box";
        switch (Arg(1))
        {
            case "drop":
            {
                if (!int.TryParse(Arg(2), out int id)) { check($"{step}: the item id is a number", false); return true; }
                long Count() { long n = 0; foreach (var e in Items.All) if (e.Id == id) n += e.Amount; return n; }
                long n0 = Count();
                hud.OpenInventoryScripted();
                await frames(60);
                var boxes = new List<Ms2.Ui.Hud.MessageBoxData>();
                hud.WatchBagBoxes(boxes.Add);
                string slot = hud.BagSlotScripted(id, Items.TabOf(id));
                bool overField = false;
                foreach (var p in new[] { new Vector2(120, 330), new Vector2(240, 220), new Vector2(400, 420), new Vector2(640, 300) })
                {
                    Input.WarpMouse(p); await frames(12);
                    if (!hud.CursorOverUiNow()) { overField = true; break; }
                }
                check($"{step}: the item is held ({n0}), the bag shows it and the pointer is over the field", n0 > 0 && slot != null && overField);
                if (n0 == 0 || slot == null || !overField) { hud.CloseInventoryScripted(); hud.WatchBagBoxes(null); return true; }
                bool ended = hud.BagDragEndScripted(slot);
                await frames(30);
                var drop = boxes.LastOrDefault(b => b.Extra == Ms2.Ui.Hud.InventoryController.DropBox);
                GD.Print($"live: labx drop {id}: drag ended {ended}, drop box {(drop != null ? "asked, count " + drop.InputDefault : "none")}, {Box()}");
                if (drop != null) hud.BagBoxAnswerScripted(drop, 0, "drop,1");
                await frames(120);
                GD.Print($"live: labx drop {id}: bag {n0} -> {Count()}, {Notices()}, {Box()}");
                shot("labx_drop.png");
                check($"{step}: the bag kept the item ({n0} -> {Count()})", Count() == n0);
                hud.WatchBagBoxes(null);
                hud.CloseInventoryScripted();
                return true;
            }
            case "pickup":
            {
                long bag = BagSum(this);
                PickupKeyHeld = true;
                await frames(60 * 4);
                PickupKeyHeld = false;
                await frames(60);
                GD.Print($"live: labx pickup: bag {bag} -> {BagSum(this)}, {Notices()}");
                shot("labx_pickup.png");
                check($"{step}: the bag count is the same ({bag} -> {BagSum(this)})", BagSum(this) == bag);
                return true;
            }
            case "trade":
            {
                Ms2.Net.Packets.UserBlock partner = null;
                await until(() => (partner = FieldUsers().FirstOrDefault(u => u.Name == Arg(2))) != null, 60 * 90);
                check($"{step}: {Arg(2)} is in the field", partner != null);
                if (partner == null) return true;
                hud.TradeAsk(partner.CharacterId);
                await frames(60 * 4);
                GD.Print($"live: labx trade: asked {partner.CharacterId}, dialog {(hud.TradeDialogShown ? "open" : "not open")}, {Notices()}, {Box()}");
                shot("labx_trade.png");
                check($"{step}: no trade dialog opened", !hud.TradeDialogShown);
                return true;
            }
            case "mail":
            {
                int mails0 = Mails.Mails.Count;
                bool open = hud.OpenMailSendScripted();
                await frames(90);
                bool filled = hud.FillMailScripted(Arg(2), Arg(3), string.Join(':', a.Skip(4)));
                await frames(30);
                var sent = filled ? hud.SendMailScripted() : null;
                await frames(60 * 3);
                GD.Print($"live: labx mail: open {open}, filled {filled}, sent {sent}, window up after {hud.MailSendOpenScripted}, mails {mails0} -> {Mails.Mails.Count}, {Notices()}, {Box()}");
                shot("labx_mail.png");
                check($"{step}: the send was tried", open && filled && sent != null);
                check($"{step}: no mail came ({mails0} -> {Mails.Mails.Count})", Mails.Mails.Count == mails0);
                return true;
            }
            case "shop":
            {
                if (!int.TryParse(Arg(2), out int tab)) { check($"{step}: the tab is a number", false); return true; }
                int rc = hud.SystemShopToggleScripted(tab);
                await frames(60 * 4);
                GD.Print($"live: labx shop {tab}: ToggleShopTab returned {rc}, window open {hud.ShopWindowOpen}, {Notices()}, {Box()}");
                shot("labx_shop.png");
                check($"{step}: the shop was asked for (ToggleShopTab {rc})", rc == 1);
                check($"{step}: the shop window did not open", !hud.ShopWindowOpen);
                return true;
            }
            case "portal":
            {
                bool blocked = Arg(3) == "blocked";
                var fc = player?.GetTree().GetFirstNodeInGroup(FieldContents.Group) as FieldContents;
                check($"{step}: the field is up", fc != null);
                if (fc == null) return true;
                var p = Portals?.All.FirstOrDefault(x => x.Id.ToString() == Arg(2));
                int sends = PortalSends, moves = ServerMoves;
                int entered = 0; void Entered(int map, long ms) => entered++;
                FieldEntered += Entered;
                bool stood = p != null && fc.StandInPortal(p.Id);
                if (stood)
                {
                    if (GodotObject.IsInstanceValid(player)) { player.ForceSyncStep(); player.FlushStateSync(); }
                    await frames(60);
                    if (GodotObject.IsInstanceValid(player)) { player.ForceSyncStep(); player.FlushStateSync(); await frames(10); }
                    if (fc.LivePortalPoll()) fc.LivePortalUse();
                    await frames(10);
                }
                bool sent = PortalSends > sends;
                if (sent && !blocked) await until(() => entered > 0 || ServerMoves > moves, 60 * 30);
                await frames(blocked ? 120 : 240);
                FieldEntered -= Entered;
                GD.Print($"live: labx portal {Arg(2)}: {(p == null ? "not listed" : $"listed type {p.Type} shown {p.Shown} glow {p.Glow} target {p.TargetMap}")}, stood {stood}, request {(sent ? "sent" : "not sent")}, server moves {ServerMoves - moves}, field entries {entered}, {Notices()}");
                shot($"labx_portal_{Arg(2)}_{Arg(3)}.png");
                if (blocked) check($"{step}: no request went out and the player stayed (sends {PortalSends - sends}, moves {ServerMoves - moves})", !sent && ServerMoves == moves && entered == 0);
                else check($"{step}: the walk moved the player or left the room (moves {ServerMoves - moves}, entries {entered})", p != null && sent && (ServerMoves > moves || entered > 0));
                return true;
            }
            default:
                check($"{step}: unknown lab step", false);
                return true;
        }
    }
}
#endif
