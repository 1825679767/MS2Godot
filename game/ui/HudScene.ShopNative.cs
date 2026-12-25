using Godot;
using Ms2.Ui.Shop;

namespace Ms2Godot.Ui;

/// <summary>The npc shop's own drawing (<see cref="Native.ShopCanvas"/>) and when the movie's window opens instead: with the option
/// "Original windows", or when the player's UI packs lack a part.</summary>
public partial class HudScene
{
    Native.NativeWindowArt shopArt;
    Task<Native.NativeWindowArt> shopArtStarted;
    bool shopArtBroken;

    /// <summary>The pictures of all forms are flattened on a worker, so the first open only draws.</summary>
    void PrepareShopArt()
    {
        if (!Settings.OriginalInventory && !shopArtBroken && assets != null && (shopPhoneBroken || !PhoneUi.Chosen(GetWindow())))
            shopArtStarted = Native.NativeWindowArt.Start(assets, Native.ShopCanvas.Movie, Native.ShopCanvas.Ask);
    }

    Native.NativeWindowArt ShopArt()
    {
        if (Settings.OriginalInventory || shopArtBroken) return null;
        try { shopArt ??= Native.NativeWindowArt.Finish(shopArtStarted, assets, Native.ShopCanvas.Movie, Native.ShopCanvas.Ask); }
        catch (Exception e) { RefuseShopArt(e.Message); }
        shopArtStarted = null;
        if (shopArt?.Pictures.Broken is { } what) RefuseShopArt(what);
        return shopArt;
    }

    void RefuseShopArt(string what)
    {
        GD.PushWarning($"shop: the original window opens, the UI packs lack a part of the new one ({what})");
        shopArt?.EndReads();
        shopArt = null;
        shopArtBroken = true;
    }

    /// <summary>The shop's view: drawn natively, else the movie. <paramref name="again"/> opens the shop once more when a part turns
    /// out to be missing while it is drawn. The session's controller outlives its windows, so the last one is taken off it.</summary>
    MovieDialog NewShopView(ShopController c, Action again)
    {
        c.Native = null;
        if (PhoneShopSet() is { } set) return NewPhoneShopView(c, set, again);
        var art = ShopArt();
        var native = art != null ? new ShopWindowHost(c) : null;
        if (c.Native != null) c.Native.OwnCoinIcon = Native.ShopCanvas.HasCoinIcon(art.Pictures);
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: native);
        if (native != null)
            m.View.ShowNative(new Native.ShopCanvas(native, native.Window.Form, Native.ShopCanvas.AvatarUrl(m.Host.Id), assets, art, m.View.ResolveImage, what =>
            {
                RefuseShopArt(what);
                if (shopMovie == m && IsInsideTree()) again();
            }));
        return m;
    }

    /// <summary>The open shop gets the view that is the one to open now; what it holds stays.</summary>
    void ReplaceShopView()
    {
        if (!ShopOpen || shopMovie is not { } shown) return;
        var c = shop;
        ReleaseShopAvatar();
        shopMovie = shown.ReplacedBy(() =>
        {
            var next = NewShopView(c, ReplaceShopView);
            HookShopAvatar(next, c);
            return next;
        });
    }

    ShopWindow NativeShop => shop?.Native as ShopWindow;

    /// <summary>Scripted runs: a window point on the first shown product of a kind in the native shop; null when none shows.</summary>
    Vector2? NativeShopPoint(ShopWindow w, int kind)
    {
        for (int i = 0; i < ShopLayout.Cells; i++)
        {
            if (w.Shown(i) is not { } row || row.Kind != kind || shopMovie.Host.Entity is not Ms2.Avm2.Flash.AsDisplayObject e) continue;
            var b = w.Layout.CellAt(i);
            return shopMovie.View.GetGlobalTransformWithCanvas() * new Vector2((float)(e.x + b.X + b.Width / 2), (float)(e.y + b.Y + 60));
        }
        return null;
    }

    static string NativeShopKinds(ShopWindow w) =>
        string.Join(" ", Enumerable.Range(0, ShopLayout.Cells).Where(i => w.Shown(i) != null).Select(i => $"cell{i}:native:{w.Shown(i).Kind}"));
}
