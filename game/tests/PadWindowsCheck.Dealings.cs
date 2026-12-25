using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Net.Wire;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Pad;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>The windows in which something is given away, bought or asked of others: trade, black market, guild, enchanting, changing
/// attributes, party search, and the questions other players send while a window has the focus.</summary>
public partial class PadWindowsDriver
{
    static void SetStatic(string name, object value) => typeof(HudScene).GetField(name, BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, value);

    bool Questioned => Focus.Menu.Open || In<MessageBoxWindowHost>();

    async Task On(Enum spot, int index = 0)
    {
        Check(await Find(Convert.ToInt32(spot), index), $"walks to {spot} {index}: {Where}");
        await Seconds(0.35);
    }

    /// <summary>The shortest way to a place by the d-pad. A step that leaves the focus where it was (left and right change the place's
    /// number) is not tried again.</summary>
    async Task<bool> Find(int kind, int index)
    {
        var parts = new PadParts();
        var ways = new[] { (0, 1, Down), (0, -1, Up), (1, 0, Right), (-1, 0, Left) };
        var shut = new HashSet<(int, int, JoyButton)>();
        for (int i = 0; i < 60 && !Focus.At.Is(kind, index); i++)
        {
            parts.Clear();
            Focus.Window.ListPlaces(parts);
            int start = parts.Find(Focus.At.Kind, Focus.At.Index), goal = parts.Find(kind, index);
            if (start < 0 || goal < 0) return false;
            var first = new Dictionary<int, JoyButton?> { [start] = null };
            var open = new Queue<int>(first.Keys);
            while (!first.ContainsKey(goal) && open.TryDequeue(out int at))
                foreach (var (dx, dy, way) in ways)
                {
                    if (shut.Contains((parts[at].Kind, parts[at].Index, way))) continue;
                    int to = parts.Next(parts[at], dx, dy, true);
                    if (to < 0) to = parts.Next(parts[at], dx, dy, false);
                    if (to < 0) to = parts.Around(parts[at], dx, dy);
                    if (to >= 0 && first.TryAdd(to, first[at] ?? way)) open.Enqueue(to);
                }
            if (!first.TryGetValue(goal, out var step) || step is not { } go) return false;
            var before = Focus.At;
            await Press(go);
            if (Focus.At.Same(before)) shut.Add((before.Kind, before.Index, go));
        }
        return Focus.At.Is(kind, index);
    }

    /// <summary>What costs or gives something away: confirm only asks, the question begins on no, and a yes pressed many times sends once.</summary>
    async Task AskedOnce(string what, Func<int> sent, Enum spot, int index = 0)
    {
        int before = sent();
        var window = Focus.Window;
        await On(spot, index);
        await Press(South);
        await Seconds(0.6);
        Check(Questioned && sent() == before, $"{what} is asked: {Where}");
        await Shot(what.Replace(' ', '-') + "-question");
        await Press(South);
        await Seconds(0.6);
        Check(!Questioned && sent() == before && Focus.Window == window, $"{what}: the question begins on no: {Where}");
        if (!Focus.At.Is(Convert.ToInt32(spot), index)) await On(spot, index);
        await Press(South);
        await Seconds(0.6);
        Check(Questioned, $"{what} is asked again: {Where}");
        if (Focus.Window is MessageBoxWindowHost)
        {
            // terms are read and ticked first
            var parts = new PadParts();
            Focus.Window.ListPlaces(parts);
            if (parts.Find((int)BoxSpot.Check, 0) >= 0) { await On(BoxSpot.Check); await Press(South); await Shot(what.Replace(' ', '-') + "-terms"); }
            await On(BoxSpot.Button);
        }
        else await Press(Down);
        await Press(South, South, South);
        await Until(() => sent() != before, 2);
        Check(sent() == before + 1, $"{what} is sent once: {sent() - before}");
        await Seconds(0.4);
        if (Questioned) { Check(false, $"{what}: no second question: {Where}"); await Press(East); }
    }

    Item Goods(long uid, int id, uint count, int rank)
    {
        var item = Item.Create(Field<UiModel>("hudModel").Tables.Items.Get(id) ?? new ItemData { Id = id, SlotMax = 1000 }, rank);
        (item.Uid, item.Count) = (uid, count);
        return item;
    }

    // ---- trade

    async Task Trade()
    {
        var sent = new List<IOutPacket>();
        var book = new TradeBook { Send = sent.Add };
        SetStatic("offlineTrades", book);
        book.Begin(77, "Wanderer", "");
        Call("OpenTrade");
        var c = Field<TradeDialogController>("trade");
        c.OwnedMeso = () => 500_000;
        c.SummaryEnabled = () => false;
        c.OnStatus(StatusEvent.Meso);
        int[] ids = { 20000004, 11400003, 30000001 };
        for (int i = 0; i < 3; i++) c.SetTradeSlotItem(true, i, Goods(11 + i, ids[i], i == 0 ? 120u : 1, 1 + i));
        c.SetTradeSlotItem(false, 0, Goods(21, 11300009, 1, 4));
        // the trade opens the bag beside it, where its items come from; the right stick goes from one to the other
        Check(await Until(In<BagWindowHost>), "the bag beside the trade has the focus: " + Where);
        await Seconds(1);
        Check(Labels.Contains("Window: "), "labels: " + Labels);
        await Press(JoyButton.RightStick);
        Check(await Until(In<TradeWindowHost>), "and the trade is one press away: " + Where);
        if (Focus.Window is not TradeWindowHost host) return;
        await Seconds(1);
        await Shot("trade");
        await On(TradeSpot.Slot, TradeState.MySlots);
        Check(Labels.Contains("Confirm: "), "an own item: " + Labels);
        sent.Clear();
        await Press(South, South);
        await Seconds(0.3);
        Check(sent.Count == 1, "it is taken back once: " + string.Join("; ", sent));
        await On(TradeSpot.Meso);
        sent.Clear();
        await Press(Right, Right);
        await Shot("trade-mesos");
        Check(sent.Count == 0, "stepping sends nothing yet");
        await Press(Down);
        await Until(() => sent.Count > 0, 2);
        Check(sent.Count == 1, "the mesos go out when the focus leaves them: " + string.Join("; ", sent));
        await Sweep("trade");
        await On(TradeSpot.Lock);
        sent.Clear();
        await Press(South, South);
        await Seconds(0.3);
        Check(sent.Count == 1, "the lock is sent once: " + string.Join("; ", sent));
        c.SetLatch(true, true);
        c.SetLatch(false, true);
        await Seconds(1.2);
        await AskedOnce("trade yes", () => sent.Count, TradeSpot.Confirm);
        // the way out is the window's own: the partner is told
        sent.Clear();
        await Press(East);
        await Seconds(0.6);
        Check(sent.Count == 1 || Questioned, $"cancel ends the trade by the window's own way: {string.Join("; ", sent)} {Where}");
        if (Questioned) await Press(East);
        c.Close();
        Check(await Until(() => Focus.Window is not TradeWindowHost), "closed: " + Where);
        await Seconds(0.6);
        for (int i = 0; i < 3 && Focus.Window != null; i++) { await Press(East); await Seconds(0.6); }     // the bag it opened
        SetStatic("offlineTrades", null);
    }

    // ---- black market

    async Task Market()
    {
        var model = Field<UiModel>("hudModel");
        var told = new List<string>();
        var market = new MarketFixture(model.Tables.Items, 24, 6) { Told = told.Add };
        int Bids(string kind) => told.Count(t => t.StartsWith("sent BlackMarket" + kind, StringComparison.Ordinal));
        model.Player.Mesos = 5_000_000_000;
        Call("UseOfflineMarket", market.Book, market.Mesos);
        Call("OpenBlackMarket");
        Check(await Until(In<BlackMarketWindowHost>), "the market has the focus: " + Where);
        if (Focus.Window is not BlackMarketWindowHost host) return;
        market.Answer();
        await Seconds(1.5);
        await Shot("market");
        await On(MarketSpot.Box, (int)MarketList.Kind);
        await Press(South);
        await Seconds(0.4);
        Check(Focus.At.Kind == (int)MarketSpot.Choice, "a list of choices has the focus: " + Where);
        await Shot("market-choices");
        await Press(East);
        Check((MarketSpot)Focus.At.Kind == MarketSpot.Box && In<BlackMarketWindowHost>(), "and gives it back: " + Where);
        await On(MarketSpot.Search);
        await Press(South);
        await Until(() => market.Asked.Count > 0, 2);
        await Seconds(0.2);
        Check(!Labels.Contains("Confirm: "), "nothing to confirm before the answer: " + Labels);
        market.Answer();
        await Seconds(1.2);
        Check(Focus.At.Is((int)MarketSpot.Search, 0) && Labels.Contains("Confirm: "), $"the answer brings the button's label back: {Where} {Labels}");
        Check(host.Window.RowCount > 0, $"found {host.Window.RowCount}: " + string.Join("; ", told.TakeLast(2)));
        await Sweep("market");
        await AskedOnce("market purchase", () => Bids("Buy"), MarketSpot.Row, 0);
        market.Answer();
        await Seconds(1.2);
        for (int i = 0; i < 3 && Questioned; i++) { await Press(South); await Seconds(0.6); }
        await Press(JoyButton.RightShoulder);
        await Seconds(0.4);
        market.Answer();
        await Seconds(1.2);
        Check(host.Window.RowCount > 0, "the shoulders go to the own listings: " + Where);
        await Shot("market-own");
        // an item of the bag, as its confirm there lays it out
        var item = market.Book.FindItem?.Invoke(1002);
        if (item != null)
        {
            var slot = new List<(string Name, object Value)>();
            ItemSlot.Build(slot, item, true, 0x4415, model, model.ItemSlotSources);
            var c = Field<BlackMarketDialogController>("blackMarket");
            c.RegisterFromBag(item, c.Host.ToAs(slot.ToDictionary(s => s.Name, s => s.Value)));
            market.Answer();
            await Seconds(0.8);
            Check(host.Window.Sale != null, "an item on the counter: " + Where);
            await On(MarketSpot.Field, (int)MarketField.Price);
            await Press(Right, Right, Right);
            await Shot("market-price");
            await Sweep("market counter");
            await AskedOnce("market listing", () => Bids("Register"), MarketSpot.Register);
            market.Answer();
            await Seconds(1.2);
            for (int i = 0; i < 3 && Questioned; i++) { await Press(South); await Seconds(0.6); }
        }
        else Check(false, "no item to list");
        await AskedOnce("market take back", () => Bids("Cancel"), MarketSpot.Row, 1);
        market.Answer();
        await Seconds(1.2);
        for (int i = 0; i < 3 && Questioned; i++) { await Press(South); await Seconds(0.6); }
        await Trigger(JoyAxis.TriggerRight);
        await Seconds(0.6);
        await Shot("market-mesos");
        await Sweep("market mesos");
        await Closed("the market");
    }

    // ---- guild

    async Task Guild()
    {
        var sent = new List<IOutPacket>();
        var book = new GuildBook { Send = sent.Add };
        SetStatic("offlineGuild", book);
        Call("GuildState");
        Call("OpenGuild");
        GuildFixture.Search(book);
        Field<UiModel>("hudModel").Player.Mesos = 5_000_000;
        Check(await Until(In<GuildWindowHost>), "the guild window has the focus: " + Where);
        await Seconds(1);
        await Shot("guild-search");
        await Sweep("guild search");
        await Closed("the guild window");
        GuildFixture.Fill(book, book.PlayerName() ?? "Me", true, 0);
        Call("OpenGuild");
        var c = Field<GuildDialogController>("guild");
        c.PlayerCharId = () => 12;
        Check(await Until(In<GuildWindowHost>), "and that of the own guild: " + Where);
        if (Focus.Window is not GuildWindowHost host) return;
        await Seconds(1);
        var w = host.Window;
        var pages = new HashSet<GuildPage>();
        for (int i = 0; i < w.Tabs.Count; i++)
        {
            pages.Add(w.Page);
            if (w.Page == GuildPage.History) GuildFixture.History(book);
            await Seconds(0.4);
            await Shot("guild-" + w.Page.ToString().ToLowerInvariant());
            int inner = GuildWindowState.InnerTabs(w.Page).Count;
            for (int n = 1; n < inner; n++) { await Press(JoyButton.RightShoulder); await Seconds(0.3); await Shot($"guild-{w.Page.ToString().ToLowerInvariant()}-{n}"); }
            await Sweep("guild " + w.Page);
            await Trigger(JoyAxis.TriggerRight);
        }
        Check(pages.Count == w.Tabs.Count, "the triggers go through all tabs: " + string.Join(", ", pages));
        sent.Clear();
        await On(GuildSpot.Donate);
        await Press(South);
        await Seconds(0.4);
        Check(w.Popup == GuildPopup.Donate, "donating opens its window: " + Where);
        await Press(Right);
        await Shot("guild-donation");
        await AskedOnce("guild donation", () => sent.OfType<GuildDonateRequest>().Count(), GuildSpot.PopupOk);
        Check(In<GuildWindowHost>() && w.Popup == GuildPopup.None, "and the focus is back: " + Where);
        for (int i = 0; i < w.Tabs.Count && w.Page != GuildPage.Manage; i++) await Trigger(JoyAxis.TriggerRight);
        await On(GuildSpot.EditGrades);
        await Press(South);
        await Seconds(0.4);
        Check(w.Popup == GuildPopup.Grades, "the rights: " + Where);
        await Press(JoyButton.RightShoulder, JoyButton.RightShoulder);
        await Sweep("guild rights");
        await Shot("guild-rights");
        await Press(East);
        await Seconds(0.4);
        Check(w.Popup == GuildPopup.None && In<GuildWindowHost>(), "cancel closes the inner window only: " + Where);
        await Closed("the guild window");
        Call("ToggleGuildHouseUpgrade");
        Check(await Until(In<GuildHouseWindowHost>), "the house window has the focus: " + Where);
        if (Focus.Window is GuildHouseWindowHost)
        {
            await Seconds(1);
            await Shot("guild-house");
            await Sweep("guild house");
            for (int i = 0; i < 4 && Focus.Window != null; i++) { await Press(East); await Seconds(0.6); }
            Check(Focus.Window == null, "and closes: " + Where);
        }
        SetStatic("offlineGuild", null);
    }

    // ---- enchanting and changing attributes

    async Task Enchant()
    {
        Call("PrepareEnchantArt");
        if (Field<Task>("enchantArtStarted") is { } art) await art;
        bool gms2 = Field<UiModel>("hudModel").Tables.Locale == "NA";
        var bag = new Dictionary<long, Item>();
        var tables = Field<UiModel>("hudModel").Tables;
        var gear = new[] { 150, 130, 114, 153, 115, 113, 117, 116 }.SelectMany(static kind => Enumerable.Range(kind * 100000, 5000))
            .Where(id => tables.Items.Get(id) is { } && tables.ItemOptions.InEnchantLimit(Goods(1, id, 1, 4)) && !string.IsNullOrEmpty(tables.ItemName(id))).Take(6).ToArray();
        for (int i = 0; i < gear.Length; i++)
        {
            var item = Goods(1 + i, gear[i], 1, 4);
            item.EnchantLevel = i;
            item.Record = new EquipItem { Id = item.ItemId, Uid = item.Uid, Rarity = 4 };
            (item.Record.Enchant.Level, item.Record.Enchant.Version) = (i, 1);
            foreach (int stat in new[] { 1, 26, 27, 28 }) item.Record.Options.Stat[0][stat] = 200;
            foreach (int stat in new[] { 1, 3, 26, 27 }) item.Record.Options.Stat[2][stat] = 10 + 3 * stat;
            bag[item.Uid] = item;
        }
        var sent = new List<IOutPacket>();
        int closed = 0;
        var book = new ItemEnchantBook { Find = u => bag.GetValueOrDefault(u), CanEnchantItem = _ => true, IsGms2 = gms2, Send = sent.Add };
        book.AskSign = () => () => true;
        book.SetModeByName("");
        Call("ShowItemEnchant", book, (Func<int, IEnumerable<Item>>)(cat => cat == 0 ? bag.Values.ToArray() : Array.Empty<Item>()), (Func<int, int>)(_ => 12),
            (Func<long>)(() => 0), (Action)(() => closed++), null, gms2, null, null);
        Check(await Until(In<EnchantWindowHost>), "the enchant window has the focus: " + Where);
        if (Focus.Window is not EnchantWindowHost) return;
        await Seconds(1);
        await Shot("enchant");
        sent.Clear();
        await On(EnchantPart.Item, 1);
        await Press(South);
        await Seconds(0.4);
        Check(sent.OfType<ItemEnchantSelectRequest>().Count() == 1, "an item is chosen: " + string.Join("; ", sent));
        if (sent.OfType<ItemEnchantSelectRequest>().LastOrDefault() is { } chosen)
            book.Apply(new ItemEnchantMessage.Info((short)book.ExpMode, chosen.Uid, Materials(), 0, new[] { 1, 26, 27, 28 }.ToDictionary(s => s, s => 40 + s),
                new EnchantRates(30, 0, 0, 0, 0), 0, 0, 0, gear[1], 1, 0) { OptionRates = new[] { 1, 26, 27, 28 }.ToDictionary(s => s, _ => .1f) });
        await Seconds(1.5);
        await Shot("enchant-item");
        await Sweep("enchant");
        await AskedOnce("enchanting", () => sent.OfType<ItemEnchantRequest>().Count(), EnchantPart.Enchant);
        await Shot("enchant-sent");
        if (sent.OfType<ItemEnchantSelectRequest>().LastOrDefault() is { } on)
        {
            var after = new EquipItem { Id = bag[on.Uid].ItemId, Uid = on.Uid, Rarity = 4 };
            (after.Enchant.Version, after.Enchant.Level) = (1, 2);
            foreach (int stat in new[] { 1, 26, 27, 28 }) after.Options.Stat[0][stat] = 200;
            book.Apply(new ItemEnchantMessage.Success(on.Uid, after, new Dictionary<int, int> { [1] = 60 }));
            await Seconds(3);
            await Shot("enchant-result");
        }
        await CancelBesideAnInvitation();
        // cancel ends the talk that opened it, and there is none here
        Field<ItemEnchantDialogController>("itemEnchant").Close();
        Check(await Until(() => Focus.Window == null) && closed == 1, $"the enchant window closes once: {closed} {Where}");
        await Seconds(0.6);
        await Change(bag, gms2);
    }

    /// <summary>The enchant window's cancel goes out as an Escape, for the talk it belongs to: an invitation beside the window is not turned down by it.</summary>
    async Task CancelBesideAnInvitation()
    {
        var c = MessageBoxLayer.Instance.Controller;
        var before = c.AnswerPartyInvite;
        int answers = 0;
        try
        {
            c.AnswerPartyInvite = _ => answers++;
            PartyInviteBox.OnInvite(new PartyInvite("Wanderer", 3), false, false, _ => { });
            await Seconds(0.8);
            Check(!c.IsIdle && In<EnchantWindowHost>(), "an invitation beside the enchant window: " + Where);
            await Press(East);
            await Seconds(0.6);
            Check(!c.IsIdle && answers == 0, $"cancel is the window's, the invitation stays: {answers} {Where}");
            c.ProcessKey("escape");
            await Seconds(0.6);
            Check(c.IsIdle, "the invitation is gone");
        }
        finally { c.AnswerPartyInvite = before; }
    }

    async Task Change(Dictionary<long, Item> bag, bool gms2)
    {
        var sent = new List<IOutPacket>();
        bag.Clear();
        var tables = Field<UiModel>("hudModel").Tables;
        foreach (int id in ChangeGear())
        {
            if (bag.Count == 6) break;
            if (tables.Items.Get(id) is not { LevelLimit: >= 50 and <= 99, RemakeDisable: false }) continue;
            var item = Goods(41 + bag.Count, id, 1, 4);
            item.Record = Rolled(id, item.Uid, 0);
            bag[item.Uid] = item;
        }
        var c = new ItemRemakeOptionDialogController
        {
            Gms2 = gms2, Send = sent.Add, FindItem = uid => bag.GetValueOrDefault(uid), BagItems = cat => cat == 0 ? bag.Values.ToArray() : Array.Empty<Item>(),
            WornItems = () => Array.Empty<Item>(), CountByTag = (_, _) => 5000, Meso = () => 9_000_000, Store = item => bag[item.Uid] = item,
        };
        int closed = 0;
        c.Closed += () => closed++;
        Call("ShowItemRemake", c, (Action<ItemRemakeOptionDialogController.Paid, long>)((_, _) => { }));
        Check(await Until(In<RemakeWindowHost>), "the attributes' window has the focus: " + Where);
        if (Focus.Window is not RemakeWindowHost host) return;
        await Seconds(1);
        // the answer to its opening: no earlier result is left
        c.OnPacket(new ChangeAttributesPacket(6) { IsGms2 = gms2, Result = 0 }, null);
        sent.Clear();
        await Seconds(0.3);
        await On(RemakePart.Item, 0);
        await Press(South);
        await Seconds(0.5);
        // GMS2 names the materials itself, so nothing is asked there; else the answer brings the item
        long uid = sent.OfType<ChangeAttributesRequest>().LastOrDefault()?.Uid ?? c.Cur?.Uid ?? 0;
        Check(uid != 0 && sent.Count == (gms2 ? 0 : 1), $"an item is chosen: {uid} {string.Join("; ", sent)}");
        if (!gms2)
            c.OnPacket(new ChangeAttributesPacket(4) { Uid = uid, Ingredients = Materials() }, null);
        await Seconds(1.5);
        await Shot("attributes");
        await Sweep("attributes");
        await AskedOnce("changing attributes", () => sent.OfType<ChangeAttributesRequest>().Count(r => r.Mode == 0), RemakePart.Change);
        c.OnPacket(new ChangeAttributesPacket(1) { IsGms2 = gms2, ApplyUid = uid, HasBody = true }, held => Rolled(held.Id, held.Uid, 7));
        await Until(() => host.Window.Phase == RemakePhase.Choice, 8);
        await Seconds(0.6);
        await Shot("attributes-choice");
        await Sweep("attributes choice");
        await On(RemakePart.Set, 1);
        await Press(South);
        await Seconds(0.4);
        sent.Clear();
        await AskedOnce("keeping a set", () => sent.OfType<ChangeAttributesRequest>().Count(r => r.Mode is 2 or 3), RemakePart.Change);
        GD.Print("pad windows: sent for the set: ", string.Join("; ", sent));
        for (int i = 0; i < 4 && Focus.Window != null; i++) { await Press(East); await Seconds(0.8); if (Questioned) { await Press(Focus.Menu.Open ? Down : Left); await Press(South); await Seconds(0.8); } }
        if (closed == 0) c.Close();
        Check(await Until(() => Focus.Window == null), "closed: " + Where);
        await Seconds(0.6);
    }

    List<EnchantIngredient> Materials()
    {
        return new[] { "Onix", "ChaosOnix", "CrystalPiece" }.Select(tag => (Tag: ItemTags.ByName(tag), Id: EnchantWindowDriver.FirstTagged(Field<UiModel>("hudModel").Tables, tag)))
            .Where(t => t.Id > 0).Select((t, i) => new EnchantIngredient(t.Id, t.Tag, 4 + 5 * i)).ToList();
    }

    static IEnumerable<int> ChangeGear() => new[] { 112, 113, 118, 119, 120, 121, 114, 116, 117 }.SelectMany(static kind => Enumerable.Range(kind * 100000, 5000));

    static EquipItem Rolled(int id, long uid, int shift)
    {
        var e = new EquipItem { Id = id, Uid = uid, Rarity = 4, RemakeCount = shift > 0 ? 1 : 0 };
        foreach (int stat in new[] { 1, 26, 27, 28 }) e.Options.Stat[0][stat] = 200;
        foreach (int stat in new[] { 1, 3, 26, 27 }) e.Options.Stat[2][stat] = 10 + 3 * stat + shift;
        return e;
    }

    // ---- party search

    async Task Party()
    {
        var sent = new List<IOutPacket>();
        var book = new PartyBook();
        Set("partyBook", book);
        Call("OpenPartySearch");
        book.Send = sent.Add;
        Check(await Until(In<PartySearchWindowHost>), "the party search has the focus: " + Where);
        if (Focus.Window is not PartySearchWindowHost) return;
        async Task Answer(int count)
        {
            Check(await Until(() => sent.Any(p => p is PartySearchRequest), 5), "a search goes out: " + string.Join("; ", sent));
            sent.Clear();
            book.Apply(new PartySearchResults(Enumerable.Range(0, count).Select(i => new PartyRecruit
            {
                Id = 100 + i, PartyId = 10 + i, Title = "Balrog, normal, all welcome", AutoJoin = i % 3 != 1, MemberCount = 1 + i % 4, MaxMembers = i % 2 == 0 ? 4 : 10,
                LeaderAccountId = 200 + i, LeaderCharacterId = 300 + i, LeaderName = "Leader" + (i + 1), Created = 1_700_000_000 + i * 60,
            }).ToArray()));
            await Seconds(0.6);
        }
        if (!sent.Any(p => p is PartySearchRequest)) { await On(PartySpot.Refresh); await Press(South); }
        await Answer(12);
        await On(PartySpot.Row, 1);
        await Shot("party");
        await Press(South);
        Check(Focus.Menu.Open && Focus.Menu.Lines.Count > 1 && Focus.Menu.Lines.Select(static l => l.Label).Distinct().Count() == Focus.Menu.Lines.Count, "a listing's list: " + string.Join(", ", Focus.Menu.Lines.Select(l => l.Label)));
        await Shot("party-list");
        await Press(South, South);
        await Seconds(0.5);
        Check(sent.Count <= 1, "asked once: " + string.Join("; ", sent));
        for (int i = 0; i < 3 && Questioned; i++) { await Press(East); await Seconds(0.5); }
        await Sweep("party search");
        await Invitations();
        await On(PartySpot.Register);
        await Press(South);
        Check(await Until(In<PartyRegisterWindowHost>), "the window for the own listing: " + Where);
        await Seconds(0.8);
        await Shot("party-register");
        await Sweep("party register");
        await On(RegisterSpot.Title);
        await Press(South);
        Check(await Until(() => OskShown), "the title is typed with the keyboard on the screen: " + Where);
        await Shot("party-title");
        for (int i = 0; i < 6 && Focus.Window != null; i++) { await Press(East); await Seconds(0.6); }
        Check(Focus.Window == null, "closed: " + Where);
    }

    bool OskShown => FrontEndPadLayer.VirtualKeyboardShown || Focus.Window is PartyRegisterWindowHost { Window.Input.Focused: true };

    /// <summary>What another player asks while a window has the focus: the window keeps it, the right stick
    /// goes to the question, which begins on no and is answered once; then the focus is back.</summary>
    async Task Invitations()
    {
        var under = Focus.Window;
        var trades = new List<IOutPacket>();
        var trade = new TradeBook { Send = trades.Add };
        async Task Asked(string what, Func<int> answered)
        {
            await Seconds(0.8);
            Check(Focus.Window == under && Labels.Contains("Window: "), $"{what} comes beside the window, which keeps the focus and names the button for it: {Labels}");
            await Press(JoyButton.RightStick);
            Check(await Until(In<MessageBoxWindowHost>) && Focus.At.Index != 0, $"{what} is one press away and begins on no: {Where}");
            await Seconds(0.6);
            await Shot(what.Replace(' ', '-'));
            Check(Labels.Contains("Confirm: "), "labels: " + Labels);
            await On(BoxSpot.Button, 0);
            await Press(South);
            await Seconds(0.6);
            Check(!Questioned && Focus.Window == under, $"{what} is answered and the focus is back: {Where}");
            Check(answered() == 1, $"{what}: {answered()} yes");
        }
        var c = MessageBoxLayer.Instance.Controller;
        int yes = 0, no = 0;
        void Count(int button) { if (button == 0) yes++; else no++; }
        var party = c.AnswerPartyInvite;
        var guild = c.AnswerGuildInvite;
        var asked = c.RequestTradeAnswer;
        try
        {
            c.AnswerPartyInvite = answer => Count(answer == PartyInviteAnswer.Accept ? 0 : 1);
            PartyInviteBox.OnInvite(new PartyInvite("Wanderer", 3), false, false, _ => { });
            await Asked("party invitation", () => yes);
            yes = 0;
            c.AnswerGuildInvite = a => Count(a ? 0 : 1);
            GuildInviteBox.Show(new GuildInviteInfo { GuildName = "Knights", Inviter = "Wanderer" });
            await Asked("guild invitation", () => yes);
            yes = 0;
            c.RequestTradeAnswer = (_, a) => Count(a ? 0 : 1);
            trade.Common = id => Field<UiModel>("hudModel").Tables.Common(id) ?? "";
            trade.OnTrade(new TradeMessage(0) { Name = "Wanderer", Id = 77 });
            await Asked("trade request", () => yes);
            Check(no == 0, "and nothing else was answered");
        }
        finally { (c.AnswerPartyInvite, c.AnswerGuildInvite, c.RequestTradeAnswer) = (party, guild, asked); }
    }
}
