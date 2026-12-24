using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The sounds of the shop's own parts: the native window asks for what the movie asks for, at the same mouse step. The movie
/// opens slowly, so only a plain shop (0) and a wooden one with a figure (4) are compared, on one data set; 1 to 3 pass as well.</summary>
public partial class ShopTests
{
    static PressGestures.Side SoundSide(bool native, int type) => SoundSide(native, type, out _);

    /// <summary>A shop of 32 products with one sold out and one on sale, at rest.</summary>
    static PressGestures.Side SoundSide(bool native, int type, out ShopWindow window)
    {
        var side = HostSide(native, type, out var n);
        window = n?.Window;
        return side;
    }

    static PressGestures.Side HostSide(bool native, int type, out ShopWindowHost host)
    {
        UiHost h; ShopController c; ShopWindowHost n = null;
        if (native) (h, c, n) = LoadNativeHost(type, ThirtyTwo()); else (h, c) = Load(NewModel(), shopType: type, products: ThirtyTwo());
        host = n;
        var p = h.Player;
        double now = 60000;
        p.Clock = () => now;
        void Wait(int ticks) { for (int i = 0; i < ticks; i++) { now += 1000.0 / 60; p.Tick(); c.Process(); if (n?.Running == true) n.Advance(1 / 60.0); } }
        Wait(40);
        return new(p, (AsDisplayObject)c.Dialog, () => Wait(2), h, Wait);
    }

    /// <summary>The check box is as wide as its text, which the canvas measures.</summary>
    static void MeasureUsable(ShopWindow w, int type)
    {
        var movie = SoundSide(false, type);
        var (x, y) = movie.E.LocalToGlobal(w.Layout.Usable.Right - 20, w.Layout.Usable.Y + 15);
        w.UsableWidth = movie.P.MouseTarget(x, y).GetBounds(movie.E).W;
    }

    static List<(string What, double X, double Y)> SoundPlaces(ShopWindow w)
    {
        var all = PressGestures.Places(w.HitTest, -520, -150, w.Right + 20, w.Bottom + 200);
        bool First(ShopHit h) => !all.Any(o => o.Hit.Part == h.Part && o.Hit.Index < h.Index);
        // the free places are compared by the grid
        return all.Where(p => p.Hit.Part is not (ShopPart.None or ShopPart.Body) && (p.Hit.OnProduct || p.Hit.Part == ShopPart.Tab || p.Hit.Part == ShopPart.Category && p.Hit.Index < 3 || First(p.Hit)))
            .OrderBy(p => (int)p.Hit.Part).ThenBy(p => p.Hit.Index).Select(p => ($"{p.Hit.Part} {p.Hit.Index}", p.X, p.Y)).ToList();
    }

    [Test, GameData("kms"), NonParallelizable]
    public void TheNativeShopSoundsLikeTheMovie([Values(0, 4)] int type)
    {
        Packs();
        SoundSide(true, type, out var window);
        MeasureUsable(window, type);
        var places = SoundPlaces(window);
        places.AddRange(places.Where(p => p.What.StartsWith("ScrollDown")).ToList());
        places.AddRange(places.Where(p => p.What.StartsWith("ScrollUp")).ToList());
        var bar = window.Layout.Bar;
        var own = PressGestures.CompareClicks(n => SoundSide(n, type), places, bar.X + 200, bar.Y + 20,
            w => w.StartsWith("Close") || w.StartsWith("Tab") || w.StartsWith("Category") || w.StartsWith("Usable") || w.StartsWith("Preview"), twice: "Buy");
        foreach (var part in new[] { "Buy", "Tab 1", "Category 1", "ScrollDown", "Thumb", "SearchGo" })
            Assert.That(own, Has.Some.Matches<string>(l => l.StartsWith(part) && l.Contains($"over [] down [{UiSound.ButtonClick}")), part);
    }

    [Test, GameData("kms"), NonParallelizable]
    public void EveryWayToPressTheNativeShopSoundsLikeTheMovie()
    {
        Packs();
        SoundSide(true, 0, out var window);
        var first = new[] { "Close 0", "Tab 1", "ScrollUp 0", "Thumb 0", "Buy 0" };
        var bar = window.Layout.Bar;
        PressGestures.Compare(n => SoundSide(n, 0), SoundPlaces(window).Where(p => first.Contains(p.What)).ToList(), bar.X + 200, bar.Y + 20, twice: "Buy");
    }

    [Test, GameData("kms"), NonParallelizable]
    public void EveryPlaceOfTheNativeShopSoundsLikeTheMovie([Values(0, 4)] int type)
    {
        Packs();
        SoundSide(true, type, out var w);
        MeasureUsable(w, type);
        var panel = w.Layout.Panel;
        PressGestures.ComparePresses(() => SoundSide(false, type), w, PressGestures.Grid(panel.X + 1, panel.Y + 1, w.Right, w.Bottom, 9),
            (x, y) => $"{w.HitTest(x, y).Part} {w.HitTest(x, y).Index}", (x, y) => PressGestures.AtAnEdge(w.HitTest, x, y, 3),
            // the empty rest of the movie's row of tabs clicks and does nothing, ours is silent; it lies over the check box and the
            // top of the list too and keeps the mouse from them,
            // and the text of the coins over the last pixels of a wooden frame
            (part, on) => on.StartsWith("m_tab ") && (part.StartsWith("Body") || part.StartsWith("Usable") || part.StartsWith("Cell")) || on.StartsWith("m_coinInfo.") && part.StartsWith("Cell"));
    }
}
