#if MS2_TESTHOOKS
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;

namespace Ms2Godot.Net;

/// <summary>
/// The live harness's steps on worn gear (MS2_LIVE_COMBAT_STEP); every item is named by its item id. After each change the own stats the
/// server sent and the abilities the client sums from the worn items are compared with the ones before it.
/// worngear:put:&lt;item&gt;[:&lt;rarity&gt;[:&lt;open sockets&gt;[:&lt;layer&gt;]]]  the item by the GM command, put on from the bag; layer 1 is
/// the first outfit set, without one the right click's layer (an outfit: the second set).
/// worngear:off:&lt;item&gt;  the worn item taken off.
/// worngear:wear:&lt;item&gt;[:&lt;layer&gt;]  an own item from the bag put on.
/// worngear:gemon:&lt;item&gt;:&lt;gem&gt; | gemoff:&lt;item&gt;  the gem window's put on / off page: the worn item is listed, socket 0 filled or emptied.
/// worngear:gemup:&lt;item&gt;  the upgrade page: the gem of the worn item's socket 0 is listed and upgraded, up to 8 tries.
/// worngear:merge:&lt;item&gt;:&lt;crystal&gt;  one merge on the worn item.
/// worngear:remake:&lt;item&gt;  one Change Attributes roll on the worn item, the new roll taken.
/// </summary>
public partial class LiveSession
{
    EquipItem WornById(int id) => Me.Equips?.FirstOrDefault(e => e.Id == id) ?? Me.Outfit2?.FirstOrDefault(e => e.Id == id);

    async Task<bool> WornGearStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        var a = step.Split(':');
        string what = a[1];
        int id = int.Parse(a[2], CultureInfo.InvariantCulture);
        int Arg(int i) => a.Length > i ? int.Parse(a[i], CultureInfo.InvariantCulture) : 0;
        long Count(int item) => Items.All.Where(e => e.Id == item).Sum(e => (long)e.Amount);
        string U(long uid) => unchecked((ulong)uid).ToString(CultureInfo.InvariantCulture);
        void Log(string s) => GD.Print($"live: worn gear {what} {id}: {s}");
        void Chk(string s, bool ok) => check($"worn gear {what} {id}: {s}", ok);

        async Task<long> Give(int item, string extra)
        {
            var known = Items.All.Select(e => e.Uid).ToHashSet();
            long had = Count(item);
            hud.SubmitChatLine($"/item {item}{extra}");
            await until(() => Count(item) > had, 60 * 5);
            await frames(30);
            var got = Items.All.FirstOrDefault(e => e.Id == item && !known.Contains(e.Uid)) ?? Items.All.FirstOrDefault(e => e.Id == item);
            Log($"gave {item}{extra} -> uid {got?.Uid ?? 0}, bag {had} -> {Count(item)}");
            return got?.Uid ?? 0;
        }
        async Task GiveUpTo(int item, long need)
        {
            if (item != 0 && Count(item) < need) await Give(item, $" --amount {need - Count(item)}");
        }
        async Task Boxes(string name)
        {
            await until(() => hud.ShownBoxScripted() != null, 60 * 3);
            for (int i = 0; i < 3 && hud.ShownBoxScripted() is { } box; i++)
            {
                await frames(20);
                Log($"{name} box \"{box.Msg}\"");
                hud.BagBoxAnswerScripted(box, 0, box.Extra ?? "");
                await frames(40);
            }
        }

        long[] stats = Me.Stats2.ToArray();
        var abilities = hud.OwnWornAbilitiesScripted();
        // the server's stats and the client's worn sums, what differs from the last reading; reads again for the next one
        async Task<bool> StatsChanged(string name)
        {
            await frames(90);
            var now = Me.Stats2.ToArray();
            var worn = hud.OwnWornAbilitiesScripted();
            var server = Enumerable.Range(0, now.Length).Where(i => now[i] != stats[i]).Select(i => $"{i}: {stats[i]} -> {now[i]}").ToList();
            var client = worn.Keys.Union(abilities.Keys).Order().Select(k => (k, was: abilities.GetValueOrDefault(k), to: worn.GetValueOrDefault(k)))
                .Where(x => x.was != x.to).Select(x => $"0x{x.k:x}: {x.was} -> {x.to}").ToList();
            Log($"stats after {name}: server [{string.Join(", ", server)}] worn abilities [{string.Join(", ", client)}]");
            stats = now;
            abilities = worn;
            return server.Count > 0 || client.Count > 0;
        }

        if (what == "put")
        {
            long uid = await Give(id, (Arg(3) > 0 ? $" --rarity {Arg(3)}" : "") + (Arg(4) > 0 ? $" --socket {Arg(4)}" : ""));
            Log($"put on {uid}: {(hud.EquipOwnScripted(uid, a.Length > 5 ? Arg(5) : -1) ? "sent" : "not in the bag")}");
            await until(() => WornById(id)?.Uid == uid, 60 * 10);
            Chk("it is worn", uid != 0 && WornById(id)?.Uid == uid);
            await StatsChanged("the put on");
            return true;
        }

        if (what == "wear")
        {
            var own = Items.All.FirstOrDefault(i => i.Id == id);
            if (WornById(id) == null && own != null) hud.EquipOwnScripted(own.Uid, a.Length > 3 ? Arg(3) : -1);
            await until(() => WornById(id) != null, 60 * 10);
            Chk("the own item is worn again", WornById(id) != null);
            return true;
        }

        if (WornById(id) is not { } gear) { Chk("it is worn at the start", false); return true; }
        long g = gear.Uid;
        int GemAt0() => hud.ItemSocketSystemScripted()?.FindItem(g)?.Record?.Socket?.Gems is { Count: > 0 } gems ? gems[0]?.GemId ?? 0 : -1;
        async Task<ItemSocketSystemPage> GemPage(int tab)
        {
            if (!hud.ItemSocketSystemOpenScripted()) hud.ItemSocketSystemButtonScripted();
            await until(hud.ItemSocketSystemOpenScripted, 60 * 5);
            await frames(30);
            hud.ItemSocketSystemScripted()?.SelectTab(tab);
            await frames(30);
            return hud.ItemSocketSystemScripted()?.Page;
        }

        switch (what)
        {
            case "off":
                Inventory?.RequestUnequip?.Invoke(g);
                await until(() => WornById(id) == null && Items.Get(g) != null, 60 * 10);
                Chk("it is off and in the bag", WornById(id) == null && Items.Get(g) != null);
                await StatsChanged("the take off");
                break;

            case "gemon":
            case "gemoff":
            {
                bool on = what == "gemon";
                int gem = on ? Arg(3) : 0;
                if (on) await Give(gem, "");
                if (await GemPage(1) is not GemStoneManagePage page) { Chk("the put on / off page is shown", false); break; }
                int row = page.Equipment.ToList().FindIndex(i => i.Uid == g);
                Chk($"the worn item is listed (row {row} of {page.Equipment.Count})", row >= 0);
                if (row < 0) break;
                hud.ItemSocketSystemCallScripted(GemStoneManagePage.SelectEquipmentCall, (double)row);
                await until(() => page.Selected?.Uid == g, 60 * 3);
                await frames(30);
                int was = GemAt0();
                int back = on ? gem : was;
                long bag = Count(back);
                shot($"worngear_{what}_{id}_open.png");
                if (on)
                {
                    int gi = page.Gems.ToList().FindIndex(i => i.ItemId == gem);
                    Chk($"gem {gem} is listed for it (row {gi} of {page.Gems.Count})", gi >= 0);
                    if (gi < 0) break;
                    hud.ItemSocketSystemCallScripted(GemStoneManagePage.SelectGemCall, (double)gi);
                }
                else hud.ItemSocketSystemCallScripted(ItemSocketSystemPage.SocketDelCall, 0.0);
                await Boxes(what);
                await until(() => GemAt0() == gem, 60 * 5);
                bool changed = await StatsChanged(on ? "the gem on" : "the gem off");
                Chk($"socket 0 {was} -> {GemAt0()}, bag {bag} -> {Count(back)}", GemAt0() == gem && Count(back) == bag + (on ? -1 : 1));
                Chk("the stats changed", changed);
                Chk("it is still listed and worn", page.Equipment.Any(i => i.Uid == g) && WornById(id)?.Uid == g);
                shot($"worngear_{what}_{id}_done.png");
                hud.ItemSocketSystemCloseScripted();
                await frames(30);
                break;
            }

            case "gemup":
            {
                if (await GemPage(0) is not GemStoneUpgradePage page) { Chk("the upgrade page is shown", false); break; }
                int gem = GemAt0();
                var entry = hud.ItemSocketSystemScripted().Model.Tables.GemstoneUpgrades.Find(gem);
                Chk($"gem {gem} of socket 0 can be upgraded", entry is { NextItemId: > 0 });
                if (entry is not { NextItemId: > 0 }) break;
                int tries = 0;
                for (; tries < 8 && GemAt0() == gem; tries++)
                {
                    for (int i = 0; i < entry.Ingredients.Count; i++) await GiveUpTo(entry.Ingredients[i], entry.IngredientCounts[i]);
                    int row = page.Gems.ToList().FindIndex(i => page.Equipped.TryGetValue(i.Uid, out var s) && s.Equip.Uid == g && s.Slot == 0);
                    if (tries == 0) Chk($"the worn item's gem is listed (row {row} of {page.Gems.Count})", row >= 0);
                    if (row < 0) break;
                    hud.ItemSocketSystemCallScripted(ItemSocketSystemPage.IndexChangeSlotCall, (double)row);
                    await until(() => page.State == 1 && page.SelectedUid != 0, 60 * 5);
                    await frames(30);
                    if (tries == 0) shot($"worngear_gemup_{id}_open.png");
                    hud.ItemSocketSystemCallScripted(ItemSocketSystemPage.ClickActionCall);
                    await until(() => page.State == 2, 60 * 8);
                    await frames(60);
                    Log($"try {tries + 1}: page state {page.State}, socket 0 gem {GemAt0()}");
                    if (GemAt0() == gem) { hud.ItemSocketSystemCallScripted(ItemSocketSystemPage.ClickActionCall); await frames(60); }
                }
                bool changed = await StatsChanged("the upgrade");
                Chk($"gem {gem} became {GemAt0()} in {tries} tries", GemAt0() == entry.NextItemId);
                Chk("the stats changed", changed);
                shot($"worngear_gemup_{id}_done.png");
                hud.ItemSocketSystemCloseScripted();
                await frames(30);
                break;
            }

            case "merge":
            {
                int crystal = Arg(3);
                long cr = await Give(crystal, " --amount 2");
                hud.SubmitChatLine("/player currency meso 5000000");
                await frames(60);
                hud.ItemMergeInventoryScripted();
                await until(() => hud.ItemMergeOpenScripted() && hud.ItemMergeStateScripted().Phase >= 1, 60 * 5);
                await frames(60);
                bool tile = hud.ItemMergeClickScripted(g, false);
                if (!tile) hud.ItemMergeCallScripted("onMergeItemSelect", U(g));
                await until(() => hud.ItemMergeStateScripted() is { Phase: 2, Materials: { } m } && m.Contains(cr), 60 * 5);
                await frames(60);
                var st = hud.ItemMergeStateScripted();
                Chk($"the merge window takes the worn item ({(tile ? "its tile clicked" : "no tile, the pick raised")})", st.Item == g && st.Materials?.Contains(cr) == true);
                if (!hud.ItemMergeClickScripted(cr, true)) hud.ItemMergeCallScripted("onMaterialItemSelect", U(cr));
                await until(() => hud.ItemMergeStateScripted() is { Phase: 3, Meso: > 0 }, 60 * 5);
                await frames(60);
                foreach (var (item, need) in hud.ItemMergeIngredientsScripted()) await GiveUpTo(item, need);
                shot($"worngear_merge_{id}_open.png");
                long c0 = Count(crystal);
                hud.ItemMergePressScripted();
                await until(() => hud.ItemMergeStateScripted().Phase == 6, 60 * 10);
                bool changed = await StatsChanged("the merge");
                st = hud.ItemMergeStateScripted();
                Chk($"merged (phase {st.Phase}, option {st.Merged}), crystals {c0} -> {Count(crystal)}", st is { Phase: 6, Merged: true } && Count(crystal) < c0);
                Chk("the stats changed", changed);
                Chk("it is still worn", WornById(id)?.Uid == g);
                shot($"worngear_merge_{id}_done.png");
                hud.ItemMergeCloseScripted();
                await frames(30);
                break;
            }

            case "remake":
            {
                var costs = new List<EnchantIngredient>();
                void Seen(ChangeAttributesPacket p, Maple2.PacketLib.Tools.ByteReader _)
                {
                    if (p.Kind != 4) return;
                    costs.Clear();
                    costs.AddRange(p.Ingredients);
                }
                hud.ItemRemakeButtonScripted();
                await until(hud.ItemRemakeOpenScripted, 60 * 5);
                await frames(60 * 3);
                ChangeAttributesReceived += Seen;
                hud.ItemRemakeCallScripted("onSelectItem", g.ToString(CultureInfo.InvariantCulture));
                await until(() => hud.ItemRemakeStateScripted().Cur == g && costs.Count > 0, 60 * 5);
                await frames(60);
                Chk($"the window takes the worn item ({costs.Count} ingredients)", hud.ItemRemakeStateScripted().Cur == g && costs.Count > 0);
                foreach (var c in costs.ToArray()) await GiveUpTo(c.ItemId != 0 ? c.ItemId : hud.TagItemIdScripted(c.Tag), c.Count);
                costs.Clear();
                hud.ItemRemakeCallScripted("onSelectItem", g.ToString(CultureInfo.InvariantCulture));      // again for the new counts
                await until(() => costs.Count > 0, 60 * 5);
                await frames(60);
                ChangeAttributesReceived -= Seen;
                shot($"worngear_remake_{id}_open.png");
                hud.ItemRemakeCallScripted("onClickRemake", g.ToString(CultureInfo.InvariantCulture), -1);
                await Boxes("remake");
                await until(() => hud.ItemRemakeStateScripted().New != 0, 60 * 10);
                bool early = await StatsChanged("the roll, not taken yet");
                Chk("a new roll came and the stats wait for the choice", hud.ItemRemakeStateScripted().New != 0 && !early);
                await frames(60 * 3);
                hud.ItemRemakeCallScripted("onClickApply", 1);
                await frames(60 * 3);
                Chk("the stats changed with the new roll", await StatsChanged("the new roll"));
                Chk("it is still worn", WornById(id)?.Uid == g);
                shot($"worngear_remake_{id}_done.png");
                hud.ItemRemakeCloseScripted();
                await frames(60);
                break;
            }

            default: Chk("the step is known", false); break;
        }
        return true;
    }
}
#endif
