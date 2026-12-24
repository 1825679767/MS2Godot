using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Net.Packets;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// res://tests/merat_market_look.tscn -- --out DIR: pictures of the merat market with products made here instead of a server's: the
/// home rows (sale text, extra button), the limited rows (period, purchase limit, level), an equip and a ride tried on with their
/// icons, and the icon's tooltip. Quits with 0 when every picture was made, else 1.
/// </summary>
public partial class MeratMarketLookCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new MeratMarketLookDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class MeratMarketLookDriver : Node
{
    string outDir = "";
    int made, failed;

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--out") outDir = args[i + 1];
        DirAccess.MakeDirRecursiveAbsolute(outDir);
        Run();
    }

    async System.Threading.Tasks.Task Wait(double seconds) => await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);

    async System.Threading.Tasks.Task Picture(string name)
    {
        await Wait(1.5);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        if (image.SavePng(outDir + "/" + name + ".png") == Error.Ok) made++; else failed++;
    }

    static MeratProduct Product(int id, int item, Action<MeratPremiumProduct> set = null)
    {
        var m = new MeratPremiumProduct { Id = id, Type = 1, ItemId = item, Grade = 1, JobFlags = 0xfff, Currency = 1, Price = 1200, SalePrice = 1200, Quantity = 1, CategoryId = 1 };
        set?.Invoke(m);
        return new MeratProduct { Kind = 0, Key = new MeratKey(id, 0), Premium = m };
    }

    async void Run()
    {
        try
        {
            while (GetTree().CurrentScene is not HudScene) await Wait(0.2);
            var hud = (HudScene)GetTree().CurrentScene;
            var session = new LiveSession { Name = "LiveSession" };
            typeof(LiveSession).GetProperty("Instance")!.SetValue(null, session);
            await Wait(2);
            var c = hud.OpenMeratMarket();
            await Wait(3);
            var tables = c.Host.Model.Tables;
            int First(Func<ItemData, bool> pick) => tables.ItemNameIds().Order().FirstOrDefault(i => tables.Items.Get(i) is { } d && pick(d));
            int box = First(d => d.OpenGachaBoxParam0 != 0 && tables.GachaBoxes.Coin(d.OpenGachaBoxParam0) is { ItemId: > 0 });
            int hat = First(d => d.Id >= 11300000 && d.IsEquipItem && !d.HasSkinType && d.GenderLimit == 2 && d.DoNotPreview == 0), ride = First(d => d.IsRideItem && d.DoNotPreview == 0);
            int plain = First(d => d.Type == 2 && d.IconPath.Length != 0);
            long now = session.ServerTime, day = 86400;
            void Dates(MeratPremiumProduct m) => (m.StartDate, m.EndDate) = (Math.Max(1, now - day), now + 7 * day);
            void Named(MeratPremiumProduct m, int item) => m.Name = tables.ItemName(item);

            session.MeratHeld.Apply(new MeretMarketBrowse
            {
                Mode = 0x65, Page = 0, HomeGroups = new List<MeratProduct>[] { new(), new(), new() },
                Products =
                {
                    Product(501, box, m => { m.Type = 7; Named(m, box); }),
                    Product(502, plain, m => { m.Type = 7; m.Flag168 = true; Dates(m); Named(m, plain); }),
                    Product(503, plain, m => { m.Type = 7; m.Value158 = 2; m.Text160 = "https://example.invalid/"; Named(m, plain); }),
                },
            });
            c.BuildItemList(0);
            await Picture("home");

            MeratProduct Set(int id, Action<MeratPremiumProduct> set) => Product(id, plain, m =>
            {
                (m.Type, m.Name, m.FlagF0, m.BannerTag) = (3, "Set " + id, true, 1);   // for every buyer
                Dates(m);
                m.LimitProducts.Add(new MeratPremiumProduct { Id = id * 10, ItemId = hat, Grade = 1, Quantity = 1 });
                set(m);
            });
            c.CloseAtOnce();
            await Wait(1);
            c = hud.OpenMeratMarket(7);
            await Wait(3);
            void Answer()
            {
                session.MeratHeld.RequestAds(2);
                session.MeratHeld.Apply(new MeretMarketBrowse
                {
                    Mode = 0x67,
                    Products = { Set(601, m => m.LimitCount = 40), Set(602, m => { m.LimitCount = 40; (m.BuyLimit, m.BuyLimitReset, m.BuyLimitMax) = (2, 1, 3); (m.MinLevel, m.MaxLevel) = (10, 50); }) },
                });
                c.RefreshLimitedTab(false);
            }
            Answer();
            await Wait(2);
            c.Host.Invoke(c.Host.Entity, "changeTab", 7);
            await Wait(2);   // the tab makes its page and asks again
            Answer();
            if (c.Tab != 7) throw new InvalidOperationException("the limited tab did not open");
            await Picture("limited");

            c.PreviewProduct(Product(701, hat, m => (m.BuyLimit, m.BuyLimitMax) = (1, 2)));
            await Picture("icon_equip");
            if (ride != 0) c.PreviewProduct(Product(702, ride));
            await Picture("icons_equip_ride");
            var icons = hud.MeratIconPointsScripted();
            if (icons.Count == 0) throw new InvalidOperationException("no icon to point at");
            hud.SendMouseScripted(icons[0] - new Vector2(3, 0), null, false);
            await Wait(0.2);
            hud.SendMouseScripted(icons[0], null, false);
            await Picture("icon_tooltip");
            GD.Print($"merat market look: {HudScene.OpenTooltipsScripted()} tooltip(s) open on the icon");
            GD.Print($"merat market look: tab {c.Tab}, {session.MeratHeld.AdProducts.Count} limited products");
            GD.Print($"merat market look: icons {string.Join(",", c.PreviewEquip.Keys)}");

            typeof(LiveSession).GetProperty("Instance")!.SetValue(null, null);
            session.QueueFree();
        }
        catch (Exception e) { failed++; GD.PrintErr("merat market look: FAIL " + e); }
        GD.Print($"merat market look: {made} pictures, {failed} failed");
        GetTree().Quit(failed == 0 && made > 0 ? 0 : 1);
    }
}
