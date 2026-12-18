using System;
using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The page renderer's game-thread half: each frame its events are handled and the pages' new frames go into their
/// textures; mouse and key events over a page go to it (UIWebBrowserBase::vfunc_74 -> FUN_141b78910, which forwards and
/// returns false: the dialog still gets every event). A key typed into a page's editable node is marked handled (Escape
/// excepted, the dialog's close), so nothing else reads it; the game's hotkeys are off meanwhile anyway
/// (<see cref="WebHostPages.AnyEditing"/> feeds InputBlock.TextFieldFocused).
/// </summary>
public partial class WebHostNode : Node
{
    readonly WebHostPages pages;
    static readonly PageTexture[] textures = new PageTexture[WebBrowserService.MaxBrowsers];
    readonly bool[] hovered = new bool[WebBrowserService.MaxBrowsers];

    public WebHostNode(WebHostPages pages) { this.pages = pages; Name = "WebHost"; }

    /// <summary>UIWebBrowserBase's render target image ("img://&lt;movie id&gt;:webBrowser/&lt;w&gt;/&lt;h&gt;", the size of
    /// m_textureSize over the movie scale): browser <paramref name="id"/>'s page, for the movie's views.</summary>
    public static void Attach(MovieDialog movie, int id)
    {
        if ((uint)id >= WebBrowserService.MaxBrowsers) return;
        string prefix = "img://" + movie.Host.Id + ":webBrowser/";
        if (movie.View is { } v) v.ImageLookup = url => url.StartsWith(prefix, StringComparison.Ordinal) ? TextureFor(id, url[prefix.Length..], v) : null;
    }

    static PageTexture TextureFor(int id, string size, As3View view)
    {
        int slash = size.IndexOf('/');
        if (slash < 0 || !int.TryParse(size.AsSpan(0, slash), out int w) || !int.TryParse(size.AsSpan(slash + 1), out int h)
            || w <= 0 || h <= 0) return null;
        if (textures[id] is { } t && t.View == view && t.Width == w && t.Height == h) return t;
        textures[id]?.Release();
        return textures[id] = new PageTexture(w, h, view);
    }

    public override void _Process(double delta)
    {
        pages.Poll();
        for (int id = 0; id < textures.Length; id++)
        {
            if (textures[id] is not { } t) continue;
            if (!IsInstanceValid(t.View)) { t.Release(); textures[id] = null; continue; }
            if (!pages.IsOpen(id)) { t.FreePixels(); continue; }   // a closed page keeps no pixels; a reopen makes them again
            if (pages.PeekFrame(id, out int w, out int h) && w > 0 && h > 0) t.Upload(pages, id, w, h);
        }
    }

    public override void _ExitTree() => pages.Shutdown();

    // ---- input ---------------------------------------------------------------------------------------------------------

    const int Shift = 2, Ctrl = 4, Alt = 8, Left = 16, Middle = 32, Right = 64;   // cef_event_flags_t

    static int Mods(InputEventWithModifiers e, MouseButtonMask buttons)
    {
        int m = (e.ShiftPressed ? Shift : 0) | (e.CtrlPressed ? Ctrl : 0) | (e.AltPressed ? Alt : 0);
        if ((buttons & MouseButtonMask.Left) != 0) m |= Left;
        if ((buttons & MouseButtonMask.Middle) != 0) m |= Middle;
        if ((buttons & MouseButtonMask.Right) != 0) m |= Right;
        return m;
    }

    public override void _Input(InputEvent ev)
    {
        switch (ev)
        {
            case InputEventMouseMotion mm:
                for (int id = 0; id < textures.Length; id++)
                {
                    if (!PagePoint(id, mm.Position, out var p, out bool inside)) { hovered[id] = false; continue; }
                    int mods = Mods(mm, mm.ButtonMask);
                    if (inside) pages.MouseMove(id, p.X, p.Y, mods);
                    else if (hovered[id]) pages.MouseLeave(id, p.X, p.Y, mods);
                    hovered[id] = inside;
                }
                return;
            case InputEventMouseButton mb:
                for (int id = 0; id < textures.Length; id++)
                {
                    if (!PagePoint(id, mb.Position, out var p, out bool inside) || !inside) continue;
                    int mods = Mods(mb, mb.ButtonMask);
                    switch (mb.ButtonIndex)
                    {
                        case MouseButton.Left: pages.MouseButton(id, p.X, p.Y, 0, !mb.Pressed, mb.DoubleClick ? 2 : 1, mods); break;
                        case MouseButton.Middle: pages.MouseButton(id, p.X, p.Y, 1, !mb.Pressed, mb.DoubleClick ? 2 : 1, mods); break;
                        case MouseButton.Right: pages.MouseButton(id, p.X, p.Y, 2, !mb.Pressed, mb.DoubleClick ? 2 : 1, mods); break;
                        case MouseButton.WheelUp or MouseButton.WheelDown or MouseButton.WheelLeft or MouseButton.WheelRight when mb.Pressed:
                            // OnMouseEvent: 120 a notch, on x while Shift is held
                            int d = (int)(120 * (mb.Factor > 0 ? mb.Factor : 1));
                            bool x = mb.ButtonIndex is MouseButton.WheelLeft or MouseButton.WheelRight || mb.ShiftPressed;
                            if (mb.ButtonIndex is MouseButton.WheelDown or MouseButton.WheelRight) d = -d;
                            pages.MouseWheel(id, p.X, p.Y, x ? d : 0, x ? 0 : d, mods);
                            break;
                    }
                    return;
                }
                return;
            case InputEventKey k:
                bool typed = false;
                for (int id = 0; id < textures.Length; id++)
                {
                    if (!pages.IsFocused(id) || !pages.TakesKeys(id) || textures[id] is not { } t || !t.Shown) continue;
                    typed |= pages.IsEditing(id);
                    int mods = (k.ShiftPressed ? Shift : 0) | (k.CtrlPressed ? Ctrl : 0) | (k.AltPressed ? Alt : 0);
                    int code = (int)As3View.FlashKeyCode(k.Keycode);   // the Windows virtual key codes
                    if (!k.Pressed) { pages.Key(id, 1, code, 0, mods); continue; }
                    pages.Key(id, 0, code, 0, mods);
                    // the WM_CHAR a key down makes: the character, or Enter/Tab/Backspace/Escape's control character
                    int ch = k.Unicode >= 32 ? (int)k.Unicode : k.Keycode switch
                    {
                        Key.Enter or Key.KpEnter => 13, Key.Tab => 9, Key.Backspace => 8, Key.Escape => 27, _ => 0,
                    };
                    if (ch != 0 && !k.CtrlPressed) pages.Key(id, 2, code, ch, mods);
                }
                if (typed && k.Keycode != Key.Escape) GetViewport().SetInputAsHandled();
                return;
        }
    }

    /// <summary>UIWebBrowserBase::vfunc_90's mapping: the viewport point in the page's pixels (the render target's own
    /// coordinates; one target pixel is one page pixel) and whether it is on the page (0 &lt;= x &lt;= width and the same
    /// for y). False when the page is not open or not shown.</summary>
    bool PagePoint(int id, Vector2 viewport, out Vector2I point, out bool inside)
    {
        point = default;
        inside = false;
        if (textures[id] is not { } t || !pages.IsOpen(id) || !t.Shown || t.Sprite() is not { } s) return false;
        var local = s.GetGlobalTransformWithCanvas().AffineInverse() * viewport;
        point = new Vector2I((int)MathF.Floor(local.X), (int)MathF.Floor(local.Y));
        inside = local.X >= 0 && local.Y >= 0 && local.X <= Math.Min(t.PageWidth, t.Width) && local.Y <= Math.Min(t.PageHeight, t.Height);
        return true;
    }
}

/// <summary>
/// A browser's render target as the movie sees it: <see cref="Width"/> x <see cref="Height"/> (the movie stretches it to its
/// texture size), with the page's pixels at the top left one to one and nothing elsewhere. Only the page part is drawn, from
/// a texture the page's size, so a frame uploads the page and not the whole target.
/// </summary>
public partial class PageTexture : Texture2D
{
    public int Width { get; }
    public int Height { get; }
    public int PageWidth { get; private set; }
    public int PageHeight { get; private set; }
    public As3View View { get; }

    ImageTexture page;
    Image image;
    byte[] pixels;
    Sprite2D sprite;
    ulong walked = ulong.MaxValue;   // the process frame of the last walk for the sprite

    public PageTexture() { }   // for the engine; not used
    public PageTexture(int width, int height, As3View view) { Width = width; Height = height; View = view; }

    public override int _GetWidth() => Width;
    public override int _GetHeight() => Height;
    public override bool _HasAlpha() => true;

    /// <summary>Its sprite in the movie's view is on screen (a released dialog's view is not, though its nodes still are
    /// visible in the tree while the release queue frees them).</summary>
    public bool Shown => IsInstanceValid(View) && !View.Retired && Sprite() is { } s && s.IsVisibleInTree();

    /// <summary>The view's sprite that draws this texture, found by a walk of the view and kept while it lives. While
    /// there is none the walk runs at most once a frame, however many input events ask.</summary>
    public Sprite2D Sprite()
    {
        if (sprite != null && IsInstanceValid(sprite) && sprite.Texture == this && sprite.IsInsideTree()) return sprite;
        sprite = null;
        ulong frame = Engine.GetProcessFrames();
        if (walked == frame || !IsInstanceValid(View)) return null;
        walked = frame;
        sprite = Find(View);
        return sprite;
    }

    Sprite2D Find(Node n)
    {
        int count = n.GetChildCount();
        for (int i = 0; i < count; i++)
        {
            var c = n.GetChild(i);
            if (c is Sprite2D s && s.Texture == this) return s;
            if (Find(c) is { } found) return found;
        }
        return null;
    }

    /// <summary>The page's new frame (<paramref name="w"/> x <paramref name="h"/>) into the page texture; a new size makes a
    /// new image and redraws the sprite.</summary>
    public void Upload(WebHostPages pages, int id, int w, int h)
    {
        int bytes = w * h * 4;
        if (pixels == null || pixels.Length != bytes) pixels = new byte[bytes];   // perf-ok: only when the page size changes
        if (!pages.TakeFrame(id, pixels)) return;
        if (image == null || PageWidth != w || PageHeight != h)
        {
            image?.Dispose();
            image = Image.CreateFromData(w, h, false, Image.Format.Rgba8, pixels);
            if (page == null) page = ImageTexture.CreateFromImage(image);
            else page.SetImage(image);
            PageWidth = w;
            PageHeight = h;
            EmitChanged();
            return;
        }
        image.SetData(w, h, false, Image.Format.Rgba8, pixels);
        page.Update(image);
    }

    public override void _Draw(Rid toCanvasItem, Vector2 pos, Color modulate, bool transpose) =>
        _DrawRectRegion(toCanvasItem, new Rect2(pos, Width, Height), new Rect2(0, 0, Width, Height), modulate, transpose, false);

    public override void _DrawRect(Rid toCanvasItem, Rect2 rect, bool tile, Color modulate, bool transpose) =>
        _DrawRectRegion(toCanvasItem, rect, new Rect2(0, 0, Width, Height), modulate, transpose, false);

    /// <summary>The part of <paramref name="srcRect"/> the page covers, drawn where it falls in <paramref name="rect"/>.</summary>
    public override void _DrawRectRegion(Rid toCanvasItem, Rect2 rect, Rect2 srcRect, Color modulate, bool transpose, bool clipUV)
    {
        if (page == null || srcRect.Size.X <= 0 || srcRect.Size.Y <= 0) return;
        var on = srcRect.Intersection(new Rect2(0, 0, Math.Min(PageWidth, Width), Math.Min(PageHeight, Height)));
        if (on.Size.X <= 0 || on.Size.Y <= 0) return;
        var scale = rect.Size / srcRect.Size;
        var dst = new Rect2(rect.Position + (on.Position - srcRect.Position) * scale, on.Size * scale);
        RenderingServer.CanvasItemAddTextureRectRegion(toCanvasItem, dst, page.GetRid(), on, modulate, transpose, clipUV);
    }

    /// <summary>The page texture freed (its view went).</summary>
    public void Release()
    {
        sprite = null;
        FreePixels();
    }

    /// <summary>The page's pixels freed (the page closed): nothing is drawn until the next frame comes.</summary>
    public void FreePixels()
    {
        if (page == null && image == null && pixels == null) return;
        image?.Dispose();
        image = null;
        page?.Dispose();
        page = null;
        pixels = null;
        PageWidth = PageHeight = 0;
        EmitChanged();
    }
}
