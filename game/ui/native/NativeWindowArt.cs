using Godot;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// What a native window draws with, kept over its opens: the movie's pictures and the text's glyph runs.
/// The pictures are flattened on a worker once the first field has loaded (<see cref="Start"/>); the window's first open makes
/// their textures and draws. An open before that waits for the whole work.
/// </summary>
public sealed class NativeWindowArt
{
    public readonly NativePictures Pictures;
    public readonly TextPainter Text;
    /// <summary>The canvas's script. Without a holder the engine drops it with the last window and describes the class (every
    /// method, in dictionaries) again at each open.</summary>
    public GodotObject Script;

    readonly UiAssets assets;
    readonly string movie;
    readonly List<string> files;

    NativeWindowArt(UiAssets assets, string movie, Action<NativePictures> ask)
    {
        (this.assets, this.movie) = (assets, movie);
        var layouts = new NativeArt(assets);
        Pictures = new NativePictures(layouts, movie);
        Text = new TextPainter(assets);
        Pictures.Prepare(ask);
        files = Pictures.AtlasFiles();      // the pictures of the shared symbols lie in other movies' atlases
    }

    /// <summary>Makes the art of <paramref name="movie"/>'s window on a worker.</summary>
    public static Task<NativeWindowArt> Start(UiAssets assets, string movie, Action<NativePictures> ask) =>
        Task.Run(() => new NativeWindowArt(assets, movie, ask));

    /// <summary>The art for the window that opens now: the worker's (waited for, or run here when none took it yet). What kept it
    /// from being made is thrown; what it lacks is <see cref="NativePictures.Broken"/>.</summary>
    public static NativeWindowArt Finish(Task<NativeWindowArt> started, UiAssets assets, string movie, Action<NativePictures> ask)
    {
        var art = (started ?? Start(assets, movie, ask)).GetAwaiter().GetResult();
        foreach (var f in art.files)
            if (assets.Packs.FindByFileName("Resource/Gfx", f) == null) art.Pictures.Fail("no atlas " + f);
        art.reads = assets.ReadAtlases(art.files, movie);
        return art;
    }

    // the movie's atlases, read on the shared readers between the key press and the first frame that draws them
    UiAssets.AtlasReads reads;

    /// <summary>The first window is drawn: an atlas no picture took is let go.</summary>
    public void EndReads()
    {
        UiAssets.DropAtlasReads(reads);
        reads = null;
    }
}
