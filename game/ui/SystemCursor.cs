using Godot;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui;

namespace Ms2Godot.Ui;

/// <summary>
/// The system cursor option's shapes (<see cref="SystemCursorShapes"/>): a second copy of the cursor movie
/// (CommonMouseCursor.gfx) in an offscreen viewport draws each cursor type once, at the screen scale the shown cursor movie
/// has, and each drawing is read back into an image cut to its art (at most 256 pixels on a side) with the clip's origin, the
/// point the movie puts at the mouse, as the hotspot. The copy is freed once the twelve images are read; the drawing runs
/// again when the screen scale changes. The copy has its own controller, kept out of <see cref="UiHost.MouseCursor"/>.
/// Each type is drawn as its frame shows after <see cref="SettleFrames"/> movie frames: the press's "down" and the animated
/// talk art are one still image.
/// </summary>
public partial class SystemCursor : SubViewport
{
    /// <summary>The stage point the copy's clip is moved to (stage units), with art room above and left of it.</summary>
    const float Pad = 64;
    /// <summary>The viewport's side and where the hotspot lands in it (pixels).</summary>
    const int Side = 640, Hot = 320;
    /// <summary>Movie frames each type plays before it is drawn (the hand's "default" runs to frame 10).</summary>
    public const int SettleFrames = 12;
    /// <summary>Tries per type while the drawing comes back empty (no art drawn yet).</summary>
    const int Tries = 4;

    readonly UiAssets assets;
    readonly Vector2 window;
    readonly float screenScale, cursorScale;
    MouseCursorController copy;
    MovieDialog movie;
    int type, wait, tries;
    bool drawn;

    /// <summary>The images by cursor type (null where nothing was drawn) and each one's hotspot.</summary>
    public Image[] Shapes { get; } = new Image[SystemCursorShapes.Count];
    public Vector2[] Hotspots { get; } = new Vector2[SystemCursorShapes.Count];
    /// <summary>The screen scale the shapes were drawn at.</summary>
    public float ScreenScale => screenScale;
    /// <summary>The cursor size option's clip scale the shapes were drawn at (<see cref="MouseCursorController.Scale"/>).</summary>
    public float CursorScale => cursorScale;
    /// <summary>All the types were drawn (or given up).</summary>
    public bool Done { get; private set; }
    /// <summary>Raised once when <see cref="Done"/>.</summary>
    public event System.Action Finished;

    public SystemCursor(UiAssets assets, Vector2 window, float screenScale, float cursorScale = 1f)
    {
        this.assets = assets;
        this.window = window;
        this.screenScale = screenScale;
        this.cursorScale = cursorScale;
        Name = "SystemCursorShapes";
        Size = new Vector2I(Side, Side);
        TransparentBg = true;
        Disable3D = true;
        GuiDisableInput = true;
        HandleInputLocally = false;
        RenderTargetUpdateMode = UpdateMode.Disabled;
        ProcessMode = ProcessModeEnum.Always;
    }

    public override void _Ready()
    {
        copy = new MouseCursorController { Scale = cursorScale };   // drawn at the shown clip's size, hotspot included
        movie = new MovieDialog(assets, copy, StreamerView.Model(new UiModel(GameTables.Shared(assets.Packs, assets.Language))), window) { OwnMovie = true };
        AddChild(movie);
        // stepped here only (Begin): no frames, clicks or mouse samples of its own (set after the view's _Ready)
        if (movie.View is { } v) { v.AutoPlay = false; v.SetProcessUnhandledInput(false); v.SetProcess(false); }
        if (!copy.Ready || movie.View == null) { Finish(); return; }
        // the copy's view is drawn at the shown movie's screen scale, with the clip's origin at the viewport's (Hot, Hot)
        movie.Scale = Vector2.One * (screenScale / Mathf.Max(1e-4f, movie.View.StageScale));
        movie.Player.MouseMove(Pad, Pad);
        Begin(0);
    }

    /// <summary>The copy shows <paramref name="t"/>, steps its frames, and the viewport draws once.</summary>
    void Begin(int t)
    {
        type = t;
        copy.ChangeType(t);
        movie.Step(SettleFrames);
        HideHint();
        movie.Position = Vector2.Zero;
        var at = movie.View.GetGlobalTransform() * new Vector2(Pad, Pad);
        movie.Position = new Vector2(Hot, Hot) - at;
        movie.View.Sync();
        RenderTargetUpdateMode = UpdateMode.Once;
        wait = 2;
    }

    /// <summary>The talk cursor's hint (m_talk's bg and textField) is the movie's, not the shape's.</summary>
    void HideHint()
    {
        if (!SystemCursorShapes.KeepsMovie(type)) return;
        foreach (var name in HintParts)
            if (MouseCursorLayer.Find(movie.Player.Stage, name) is { } o) o.visible = false;
    }

    /// <summary>The children of m_talk that hold the hint beside the talk and interact cursors.</summary>
    public static readonly string[] HintParts = { "bg", "textField" };

    public override void _Process(double delta)
    {
        if (Done || movie == null || --wait > 0) return;
        if (!Read() && ++tries < Tries) { Begin(type); return; }
        tries = 0;
        if (type + 1 < SystemCursorShapes.Count) Begin(type + 1);
        else Finish();
    }

    void Finish()
    {
        Done = true;
        SetProcess(false);
        RenderTargetUpdateMode = UpdateMode.Disabled;
        movie?.QueueFree();
        movie = null;
        Finished?.Invoke();
    }

    /// <summary>Reads the drawn type back: the pixels with any alpha bound the art, cut with the hotspot
    /// (<see cref="SystemCursorShapes.Crop"/>). False when nothing was drawn.</summary>
    bool Read()
    {
        using var tex = GetTexture();
        using var img = tex?.GetImage();
        if (img == null || img.IsEmpty()) return false;
        if (img.GetFormat() != Image.Format.Rgba8) img.Convert(Image.Format.Rgba8);
        int w = img.GetWidth(), h = img.GetHeight();
        var px = img.GetData();
        int minX = w, minY = h, maxX = -1, maxY = -1;
        for (int y = 0; y < h; y++)
        {
            int row = y * w * 4;
            for (int x = 0; x < w; x++)
                if (px[row + x * 4 + 3] != 0)
                {
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
        }
        if (maxX < 0) return false;
        var c = SystemCursorShapes.Crop(minX, minY, maxX, maxY, Hot, Hot);
        var cut = new byte[c.W * c.H * 4];
        for (int y = 0; y < c.H; y++)
        {
            int sy = c.Y + y;
            if (sy < 0 || sy >= h) continue;
            for (int x = 0; x < c.W; x++)
            {
                int sx = c.X + x;
                if (sx < 0 || sx >= w) continue;
                int s = (sy * w + sx) * 4, d = (y * c.W + x) * 4;
                Unpremultiply(px, s, cut, d);
            }
        }
        Shapes[type] = Image.CreateFromData(c.W, c.H, false, Image.Format.Rgba8, cut);
        Hotspots[type] = new Vector2(c.HotX, c.HotY);
        return true;
    }

    /// <summary>A transparent viewport keeps colour multiplied by its alpha (mix blending over clear black): divided back
    /// for the OS, which takes straight alpha.</summary>
    static void Unpremultiply(byte[] src, int s, byte[] dst, int d)
    {
        byte a = src[s + 3];
        dst[d + 3] = a;
        if (a == 0) return;
        for (int i = 0; i < 3; i++) dst[d + i] = (byte)System.Math.Min(255, src[s + i] * 255 / a);
    }
}
