using System.Collections.Concurrent;
using System.Diagnostics;
using Godot;
using Ms2.Ui;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// What a native window draws with, kept over its opens: the movie's pictures and the text's glyph runs.
/// The pictures are flattened on a worker once the first field has loaded (<see cref="Start"/>); the window's first open makes
/// their textures and draws. An open before that waits for the work, or does it when no worker has begun
/// (<see cref="AheadTask"/>).
/// The atlas pages are let go when the last window that draws with them is freed (<see cref="Closed"/>), as the original window's
/// go with its movie; the next open reads the ones the last open drew first ahead again.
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
        long bytes = GC.GetAllocatedBytesForCurrentThread(), from = Stopwatch.GetTimestamp();
        var layouts = new NativeArt(assets);
        Pictures = new NativePictures(layouts, movie);
        Text = new TextPainter(assets);
        Pictures.Prepare(ask);
        files = Pictures.AtlasFiles();      // the pictures of the shared symbols lie in other movies' atlases
        work.Enqueue((movie, Pictures.MadeCount, GC.GetAllocatedBytesForCurrentThread() - bytes, Stopwatch.GetElapsedTime(from).TotalMilliseconds));
    }

    /// <summary>Makes the art of <paramref name="movie"/>'s window on a worker.</summary>
    public static Task<NativeWindowArt> Start(UiAssets assets, string movie, Action<NativePictures> ask)
    {
        CountWindow();
        return StartPart(assets, movie, ask);
    }

    /// <summary>The same for the page before the login, which opens as soon as it can: its atlases are read at once too. It is no
    /// window of the field, so it is not counted as one.</summary>
    internal static Task<NativeWindowArt> StartPage(UiAssets assets, string movie, Action<NativePictures> ask) => AheadTask.Run(() =>
    {
        var art = new NativeWindowArt(assets, movie, ask);
        art.reads = assets.ReadAtlases(art.files, movie);
        return art;
    });

    /// <summary>The same for a part of the HUD: it is on the screen with the first frame, so its art belongs to the field load.
    /// The parts are listed in NativeArtSiteTests.</summary>
    public static Task<NativeWindowArt> StartPart(UiAssets assets, string movie, Action<NativePictures> ask) =>
        AheadTask.Run(() => new NativeWindowArt(assets, movie, ask));

    static int windowsStarted;

    /// <summary>Counts a window whose art is made in another way (<see cref="PhoneArt"/>).</summary>
    internal static void CountWindow() => Interlocked.Increment(ref windowsStarted);

    static readonly ConcurrentQueue<(string Movie, int Pictures, long Bytes, double Ms)> work = new();

    /// <summary>The windows (not the parts of the HUD) whose art was started so far. The perf gate's field.*.window_arts.</summary>
    public static int WindowsStarted => Volatile.Read(ref windowsStarted);

    /// <summary>What each finished art took on its worker.</summary>
    public static (string Movie, int Pictures, long Bytes, double Ms)[] Work => work.ToArray();

    /// <summary>The art for the window that opens now: the worker's (waited for, or made here when none has begun it). What kept
    /// it from being made is thrown; what it lacks is <see cref="NativePictures.Broken"/>.</summary>
    public static NativeWindowArt Finish(Task<NativeWindowArt> started, UiAssets assets, string movie, Action<NativePictures> ask)
    {
        var art = AheadTask.Take(started ?? Start(assets, movie, ask));
        foreach (var f in art.files)
            if (assets.Packs.FindByFileName("Resource/Gfx", f) == null) art.Pictures.Fail("no atlas " + f);
        art.reads ??= assets.ReadAtlases(art.files, movie);
        return art;
    }

    // the movie's atlases, read on the shared readers between the key press and the first frame that draws them
    UiAssets.AtlasReads reads;

    int windows;                // the open ones: a window opened again is made before the one it replaces is freed
    List<string> firstDrawn;    // the pages the last open drew first: not those of a tab nobody looks at

    /// <summary>A window that draws with this is made. The pages a closed one let go are read ahead for it.</summary>
    internal void Opened()
    {
        if (windows++ == 0 && firstDrawn != null) reads ??= assets.ReadAtlases(firstDrawn, movie);
    }

    /// <summary>The window is drawn for the first time.</summary>
    internal void Drawn()
    {
        firstDrawn = Pictures.HeldFiles();
        EndReads();
    }

    /// <summary>A window that draws with this is freed, drawn or not. With the last one go the pages.</summary>
    internal void Closed()
    {
        if (--windows > 0) return;
        EndReads();
        Pictures.LetGoPages();
    }

    /// <summary>An atlas read ahead that no picture took is let go.</summary>
    public void EndReads()
    {
        UiAssets.DropAtlasReads(reads);
        reads = null;
    }
}
