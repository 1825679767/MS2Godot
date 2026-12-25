using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui;
using FlashPlayer = Ms2.Avm2.Flash.Player;

namespace Ms2Godot.Ui;

/// <summary>
/// The preview pictures of the tooltip movie's own item tooltips (VideoTooltip.playImage: an imgLoader of "img://icon:&lt;path&gt;",
/// placed by its "complete"). The player's loader reads and decodes an image in the frame it is asked for, on the main thread. Here a
/// VideoTooltip's picture that is not known yet is refused at first (the movie listens to no error, its box stays as the client's is
/// before the load), a worker reads and decodes it (<see cref="UiAssets.ImageSoon"/>), and the same loader is asked again once it is
/// there. A tooltip that closes before lets its picture go.
/// </summary>
sealed class MoviePreviews
{
    readonly FlashPlayer player;
    readonly TooltipController controller;
    readonly UiAssets assets;
    readonly List<(AsLoader Loader, UiAssets.ImageLoad Load)> waiting = new();
    // the picture loaders of the tooltips opened so far: one whose tooltip closed in the frame before its load is still known
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<AsLoader, object> previews = new();
    AsLoader loading;       // the loader the player asks an image for now

    public MoviePreviews(FlashPlayer player, TooltipController controller, UiAssets assets)
    {
        (this.player, this.controller, this.assets) = (player, controller, assets);
        // the player calls LoadUrl and then ImageSize for the same load
        player.LoadUrl += (loader, _) => loading = loader;
        var read = player.ImageSize;
        player.ImageSize = url =>
        {
            var loader = loading;
            loading = null;
            return Later(loader, url) ? null : read(url);
        };
        controller.MovieTooltipsChanged += Changed;
    }

    /// <summary>The pictures still on their way.</summary>
    public int Waiting => waiting.Count;

    // true when the main thread is not to read the picture: a worker does, or its tooltip is gone
    bool Later(AsLoader loader, string url)
    {
        if (loader == null || As3View.PackImage(url) is not { } entry) return false;
        if (!Stands(loader)) return previews.TryGetValue(loader, out _);
        UiAssets.ImageLoad load = null;
        assets.ImageSoon(entry, tex =>
        {
            waiting.RemoveAll(w => w.Load == load);
            if (tex != null) loader.load(player.RT.GetClass("flash.net.URLRequest").Construct(url) as AsObject);
        }, out load);
        if (load == null) return false;
        waiting.Add((loader, load));
        return true;
    }

    /// <summary>The loader is the picture of a tooltip on the screen.</summary>
    bool Stands(AsLoader loader) => controller.Root is { } root && Holds(root, loader);

    // the VideoTooltip keeps its loader in m_imageLoader, a private member: found among the object's slots
    static bool Holds(AsContainer c, AsLoader loader)
    {
        foreach (var child in c.Children)
            if (child is AsContainer sub && (IsPreview(sub) ? Array.IndexOf(sub.Slots, loader) >= 0 : Holds(sub, loader))) return true;
        return false;
    }

    void Remember(AsContainer c)
    {
        foreach (var child in c.Children)
        {
            if (child is not AsContainer sub) continue;
            if (!IsPreview(sub)) { Remember(sub); continue; }
            foreach (var slot in sub.Slots)
                if (slot is AsLoader loader) previews.AddOrUpdate(loader, null);
        }
    }

    // a VideoTooltip, or a symbol whose class extends it (the item tooltip's is export_common_tooltip_video)
    static bool IsPreview(AsContainer c)
    {
        for (var k = c.Class; k != null; k = k.Super)
            if (k.LocalName == "VideoTooltip") return true;
        return false;
    }

    void Changed()
    {
        if (controller.Root is { } root) Remember(root);
        for (int i = waiting.Count - 1; i >= 0; i--)
            if (!Stands(waiting[i].Loader))
            {
                UiAssets.DropImage(waiting[i].Load);
                waiting.RemoveAt(i);
            }
    }

    public void Drop()
    {
        controller.MovieTooltipsChanged -= Changed;
        foreach (var w in waiting) UiAssets.DropImage(w.Load);
        waiting.Clear();
    }
}
