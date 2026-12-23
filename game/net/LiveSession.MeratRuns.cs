#if MS2_TESTHOOKS
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Ms2Godot.Net;

/// <summary>
/// The live harness's product tooltip step (among the combat steps of MS2_LIVE_MOVES); it only looks, nothing is bought.
/// merattip  the merat market opened on the first tab with products. The mouse goes over its rows until three of them showed a tooltip;
///           then two products with different slots are tried on and the mouse goes on their icons. One shot each; the market is closed again.
/// </summary>
public partial class LiveSession
{
    internal async Task<bool> MeratTipStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until, Action<string> shot, Action<string, bool> check)
    {
        if (step != "merattip") return false;
        check("merattip: the market opens", hud.OpenWindowScripted("meratmarket"));
        if (hud.MeratMarketDialog is not { IsClosed: false } market) return true;
        await frames(120);
        for (int tab = 1; tab <= 3 && MeratHeld.Premium.Count == 0; tab++)
        {
            market.ChangeTab(tab);
            await until(() => MeratHeld.Premium.Count > 0, 60 * 5);
        }
        await frames(60);
        var items = market.Model.Tables;
        foreach (var p in MeratHeld.Premium)
            GD.Print($"live: merattip product {p.Key}: kind {p.Kind} item {p.Premium?.ItemId ?? p.Ugc?.ItemId} limit {p.Premium?.BuyLimit}/{p.Premium?.BuyLimitMax}");
        shot("merattip_rows.png");

        var size = hud.GetViewport().GetVisibleRect().Size;
        async Task<bool> Hover(Vector2 at)
        {
            hud.SendMouseScripted(new Vector2(2, size.Y - 2), null, false); await frames(20);
            hud.SendMouseScripted(at - new Vector2(3, 0), null, false); await frames(3);
            hud.SendMouseScripted(at, null, false); await frames(45);
            return Ui.HudScene.OpenTooltipsScripted() > 0;
        }
        int seen = 0;
        for (float y = 0.3f; y < 0.8f && seen < 3; y += 0.12f)
            for (float x = 0.25f; x < 0.75f && seen < 3; x += 0.1f)
                if (await Hover(size * new Vector2(x, y))) shot($"merattip_row{++seen}.png");
        check("merattip: rows show a tooltip", seen > 0);

        var slots = new HashSet<int>();
        bool Wearable(int item) => items.Items.Get(item) is { IsEquipItem: true, HasSkinType: false, DoNotPreview: 0, GenderLimit: 2 };
        var tried = MeratHeld.Premium.Where(p => p.Premium is { } m && Wearable(m.ItemId)).ToList();
        int listed = tried.Count;
        if (listed < 2)      // a server may list no premium equip: stand-in products, said in the log
            tried.AddRange(items.ItemNameIds().Where(i => i / 100000 is 113 or 114 or 115 or 116 or 117).Order().Where(Wearable).GroupBy(i => i / 100000).Select(g => g.First()).Select((i, n) => new Ms2.Net.Packets.MeratProduct
            {
                Kind = 0, Key = new Ms2.Net.Packets.MeratKey(90_000_201 + n, 0),
                Premium = new Ms2.Net.Packets.MeratPremiumProduct { Id = 90_000_201 + n, Type = 8, ItemId = i, Grade = 1, Currency = 1, Price = 100, SalePrice = 100, Quantity = 1, JobFlags = 0xfff },
            }));
        GD.Print($"live: merattip: {listed} listed premium equips, {tried.Count - listed} stand-ins");
        foreach (var p in tried)
        {
            int slot = (int)(items.ItemModels.Get(items.Items.Get(p.Premium.ItemId).ItemPreset)?.FirstSlotType ?? 0);
            if (slots.Count >= 2 || !slots.Add(slot)) continue;
            market.PreviewProduct(p);
            await frames(90);
        }
        var icons = hud.MeratIconPointsScripted();
        check($"merattip: {slots.Count} products tried on, {icons.Count} icons", slots.Count > 0 && icons.Count > 0);
        for (int i = 0; i < icons.Count; i++)
        {
            check($"merattip: icon {i} shows a tooltip", await Hover(icons[i]));
            shot($"merattip_icon{i}.png");
        }
        market.CloseAtOnce();   // the next step opens it anew
        await frames(20);
        return true;
    }
}
#endif
