using Godot;
using Ms2.Formats.Options;
using Ms2.Ui;
using Ms2.Ui.Accessibility;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>The pictures of the options window, one set for the field's dialog and the one before it.</summary>
static class OptionArt
{
    static UiAssets source;
    static Native.NativeWindowArt art;                 // kept from the first open for the next ones
    static Task<Native.NativeWindowArt> started;
    static bool broken;
    static Task<Native.NativePictures> pages;           // the movie's layout alone, for the window that draws none of its pictures

    static void For(UiAssets assets)
    {
        if (assets == source) return;
        art?.EndReads();
        (source, art, started, broken, pages) = (assets, null, null, false, null);
    }

    /// <summary>Lays the pictures out on a worker, so the first open only draws.</summary>
    public static void Prepare(UiAssets assets, bool phone)
    {
        if (assets == null || Settings.OriginalInventory) return;
        For(assets);
        if (phone) { pages ??= ReadPages(assets); return; }
        if (art == null && started == null && !broken) started = Native.NativeWindowArt.Start(assets, Native.OptionCanvas.Movie, Native.OptionCanvas.Ask);
    }

    /// <summary>Null when the movie's window is to open.</summary>
    public static Native.NativeWindowArt Finish(UiAssets assets)
    {
        For(assets);
        if (Settings.OriginalInventory || broken) return null;
        try { art ??= Native.NativeWindowArt.Finish(started, assets, Native.OptionCanvas.Movie, Native.OptionCanvas.Ask); }
        catch (Exception e) { Refuse(e.Message); }
        started = null;
        if (art?.Pictures.Broken is { } what) Refuse(what);
        return art;
    }

    static Task<Native.NativePictures> ReadPages(UiAssets assets) => AheadTask.Run(() =>
    {
        var p = new Native.NativePictures(new Native.NativeArt(assets), Native.OptionCanvas.Movie);
        p.PlaceOf(Native.OptionCanvas.Body, "");
        return p;
    });

    /// <summary>Which controls the pages of the player's movie have.</summary>
    public static Native.NativePictures Pages(UiAssets assets)
    {
        For(assets);
        return AheadTask.Take(pages ??= ReadPages(assets));
    }

    public static void Refuse(string what)
    {
        GD.PushWarning($"options: the original window opens, the UI packs lack a part of the new one ({what})");
        art?.EndReads();
        art = null;
        broken = true;
    }
}

/// <summary>
/// The options dialog on the screen, in a field and before one: the window drawn natively, or the movie's with the option "Original
/// windows" and when the player's UI packs lack a part. What is not saved yet lives in the controller's <see cref="OptionForm"/>, so a
/// window made anew for another screen keeps it.
/// </summary>
sealed class OptionView(UiAssets assets, GameOptionHost host, GameOptionDialog dialog)
{
    /// <summary>The dialog's stage from its open until its close has ended, null else.</summary>
    public MovieDialog Movie { get; private set; }
    UiModel model;

    static Vector2 Pixels(Node n) => ScreenMode.PixelSize(n.GetWindow());

    /// <summary>The window for a phone cannot be drawn; the desktop's opens in its place.</summary>
    bool phoneBroken;

    PhoneSet PhoneArt(Node by) =>
        !phoneBroken && PhoneUi.Chosen(by.GetWindow()) ? PhoneUi.For(assets, by.GetWindow(), PhoneOptionWindow.LayoutWidth) : null;

    /// <summary>The window for a phone while it is open.</summary>
    public PhoneOptionWindow Phone => Movie?.View?.Native is Native.PhoneOptionCanvas c ? c.Window : null;

    /// <summary>CUIService::OpenDialog(0x4ef3) once the dialog is closed.</summary>
    public void Open(UiModel model, CanvasLayer layer)
    {
        this.model = model;
        bool asked = dialog.Tab != 1;        // where every close leaves it
        Movie = Make(layer);
        layer.AddChild(Movie);
        Phone?.Opened(asked);
    }

    /// <summary>The letters a row's length is measured with; a phone's window wraps its rows itself.</summary>
    Native.NativeWindowArt drawnWith;
    /// <summary>The form of the window that is just being replaced.</summary>
    OptionForm kept;

    MovieDialog Make(Node by)
    {
        var phone = PhoneArt(by);
        var art = phone == null ? OptionArt.Finish(assets) : null;
        bool drawn = phone != null || art != null;
        if (!drawn && !UiCode.Load(Settings.DataDir)) GD.PushWarning("UI code is not built for this data: the options dialog runs interpreted");
        var c = new GameOptionController { Dialog = dialog };
        host.Movie = c;
        c.Unloaded += () =>
        {
            if (host.Movie == c) host.Movie = null;
            if (Movie?.Host?.Controller != c) return;
            var m = Movie;
            Movie = null;
            m.Host.Unload();
            m.QueueFree();
        };
        if (!drawn) return new MovieDialog(assets, c, model, Pixels(by));
        drawnWith = art;
        if (kept is { } form)
        {
            c.Continue(form);
            form.Relayout();
        }
        else
        {
            var pages = art?.Pictures ?? OptionArt.Pages(assets);
            c.Form = new OptionForm(dialog, assets.Str, s => drawnWith is { } a ? Native.OptionCanvas.RowWidth(a, assets, s) : 0, (symbol, name) => pages.PlaceOf(symbol, name) != null);
        }
        return phone != null ? Draw(by, c, phone) : Draw(by, c, art);
    }

    /// <summary>The size of the interface the window for a phone was laid on its stage with.</summary>
    float phoneScale;

    MovieDialog Draw(Node by, GameOptionController c, PhoneSet set)
    {
        phoneScale = UiScale.For(Pixels(by));
        var native = new PhoneOptionHost(c, new PhoneOptionWindow(set.Kit(), c.Form));
        var m = new MovieDialog(assets, c, model, Pixels(by), native: native);
        m.View?.ShowNative(new Native.PhoneOptionCanvas(native, assets, set, m.View.ResolveImage, what =>
        {
            GD.PushWarning($"options: the desktop's window opens, the phone's lacks {what}");
            phoneBroken = true;
            if (Movie == m) Replace();
        }));
        return m;
    }

    /// <summary>The screen is another one, or the size of the texts or of the interface: a window for a phone is laid out for one screen
    /// and one stage, so it is made anew with the page, the place in it and everything not saved yet.</summary>
    public void ScreenChanged()
    {
        if (Movie is not { } m || !m.IsInsideTree() || host.Movie?.Form == null) return;
        var open = Phone;
        if (open == null ? PhoneArt(m) != null : PhoneArt(m) is not { } set || !set.Metrics.Same(open.M) || phoneScale != UiScale.For(Pixels(m))) Replace();
    }

    MovieDialog Draw(Node by, GameOptionController c, Native.NativeWindowArt art)
    {
        var native = new OptionWindowHost(c, Native.OptionCanvas.BarWidth(art));
        var m = new MovieDialog(assets, c, model, Pixels(by), native: native);
        m.View?.ShowNative(new Native.OptionCanvas(native, assets, art, m.View.ResolveImage, what =>
        {
            OptionArt.Refuse(what);
            if (Movie == m) Replace();
        }));
        return m;
    }

    double wait;
    const double ScreenSeconds = 0.5;

    /// <summary>Follows the edges of the screen, which can change while its size stays (a device turned round), and the size of the texts.
    /// </summary>
    public void Watch(double delta)
    {
        if ((wait -= delta) > 0) return;
        wait = ScreenSeconds;
        if (Phone != null) ScreenChanged();
    }

    /// <summary>The option "Original windows" was saved: the open dialog changes its window in the next frame, when the save is over.</summary>
    public void DrawingChanged() => Callable.From(() =>
    {
        if (Movie != null && host.Movie is { } c && (c.Form == null) != Settings.OriginalInventory) Replace();
    }).CallDeferred();

    /// <summary>The open dialog in the window that is chosen now, on the page it shows.</summary>
    void Replace()
    {
        if (host.IsClosed || Movie is not { } m || !m.IsInsideTree()) return;
        kept = host.Movie?.Form;
        try { Movie = m.ReplacedBy(() => Make(m)); }
        finally { kept = null; }
        Phone?.Opened(true);
    }

    /// <summary>UIGameOptionDialog::vfunc_13's Escape: first what is open inside the window, then the dialog.</summary>
    public bool Escape() => host.Movie?.StepBack() == true || dialog.OnKey(true);
}
