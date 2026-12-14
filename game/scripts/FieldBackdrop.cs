using System.Xml.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;

namespace Ms2Godot;

/// <summary>
/// The field's backdrop picture: mapxblock &lt;clientProperty bgDay&gt; names one or more images (comma separated; the
/// client picks one at random, CUIService::LoadBackgroundMovie uiservice.cpp:520-522; this takes the first) in Image.m2d bg/.
/// The client shows it through its background movie (Background.gfx, GFxMovieBackground) behind the 3D scene; here it is a
/// picture on a canvas layer the environment draws as its background, sized and moved as that movie does
/// (<see cref="FieldBackground"/>): with &lt;ui vscroll&gt; twice the window high and slid up and down with the camera's
/// pitch, with &lt;ui hscroll&gt; slid sideways with the player's place on the minimap.
/// STILL-OPEN: the random pick among several names; without a local player the client projects
/// WorldService::FUN_141bd3dc0 (gfxmoviebackground.cpp:513), not ported, so the picture keeps its x then.
/// </summary>
public sealed class FieldBackdrop
{
    public const string Archive = "Resource/Image";
    const int Layer = -10;

    readonly CanvasLayer layer;
    readonly TextureRect rect;
    readonly bool scroll, posFlag;
    readonly MinimapInfo minimap;     // null: no minimap, so vfunc_8 moves nothing (m_n98 == 0)
    Vector2 content;                  // bitmap's current width and height (Background.onResizeNoScroll reads a1.width / height)
    Vector2 stage = new(-1, -1);
    Vector2 pos;
    Vector2 appliedPos = new(float.NaN, float.NaN);
    readonly float pictureHeight;     // the picture's own height in texels (the moon's radius is given in them)

    FieldBackdrop(CanvasLayer layer, TextureRect rect, Vector2 content, bool scroll, bool posFlag, MinimapInfo minimap)
    {
        this.layer = layer; this.rect = rect; this.content = content; this.scroll = scroll; this.posFlag = posFlag; this.minimap = minimap;
        pictureHeight = content.Y;
    }

    /// <summary>
    /// The field's own backdrop: CUIService::LoadBackgroundMovie (uiservice.cpp:504, @0x141ad9650) on the field load, with the
    /// fielddata &lt;ui vscroll&gt; and &lt;ui hscroll&gt; flags. Adds it under parent and switches env to a canvas background; null
    /// when there is none.
    /// </summary>
    public static FieldBackdrop Add(Node parent, Godot.Environment env, PackSet packs, XDocument mapxblock, FieldData fd)
    {
        var names = (string)mapxblock?.Root?.Element("clientProperty")?.Attribute("bgDay");
        var name = names?.Split(',')[0].Trim();
        if (string.IsNullOrEmpty(name)) return null;
        return Load(parent, env, packs, name, (fd?.VScroll ?? 1) != 0, (fd?.HScroll ?? 1) != 0, mapxblock);
    }

    /// <summary>The picture of Image.m2d's <paramref name="entry"/> (a .png or .dds), read into a pooled buffer that goes back
    /// once the engine has its copy (<see cref="PackSet.ReadRented"/>); null when the engine cannot load it.</summary>
    internal static Image LoadImage(PackSet packs, string entry) => LoadImage(packs, Archive, entry);

    /// <summary>The picture of <paramref name="archive"/>'s <paramref name="entry"/>, as <see cref="LoadImage(PackSet, string)"/>.</summary>
    internal static Image LoadImage(PackSet packs, string archive, string entry)
    {
        var bytes = packs.ReadRented(archive, entry, out int length, out bool rented);
        try
        {
            var img = new Image();
            // an image that loads empty comes back as FileCorrupt (PackedBytes.LoadTexture)
            var err = PackedBytes.LoadTexture(img, bytes.AsSpan(0, length));
            if (err == Error.Ok) return img;
            EngineCalls.WarnOnce($"{archive}/{entry}", $"image {archive}/{entry}: {err}");
            img.Dispose();
            return null;
        }
        finally { if (rented) PackSet.Return(bytes); }
    }

    /// <summary>
    /// A background movie for one name (GFxMovieBackground(name, camera flag, pos flag), gfxmoviebackground.cpp:390): the
    /// picture <see cref="FieldBackground.ImageEntry"/> names, sized and moved by the two flags, on a canvas layer under parent
    /// that env draws as its background. Null when the name names no picture in Image.m2d.
    /// STILL-OPEN: a name that is not a .png or .dds goes to loadBG unchanged (a movie of its own); no data uses one.
    /// </summary>
    public static FieldBackdrop Load(Node parent, Godot.Environment env, PackSet packs, string name, bool scroll, bool posFlag, XDocument mapxblock)
    {
        string entry = FieldBackground.ImageEntry(name);
        if (entry == null) { GD.PushWarning($"backdrop {name}: not a picture name"); return null; }
        if (!packs.Exists(Archive, entry)) { GD.PushWarning($"backdrop {entry} not found"); return null; }
        var img = LoadImage(packs, entry);
        if (img == null) return null;
        var layer = new CanvasLayer { Name = "Backdrop", Layer = Layer };
        var rect = new TextureRect
        {
            Texture = ImageTexture.CreateFromImage(img),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/backdrop.gdshader") },
        };
        layer.AddChild(rect);
        parent.AddChild(layer);
        env.BackgroundMode = Godot.Environment.BGMode.Canvas;
        env.BackgroundCanvasMaxLayer = Layer;
        // InitFromFieldMinimap: a minimap with an image rectangle of positive width (minimapviewport.cpp:42-66)
        var mm = mapxblock != null ? MinimapInfo.Parse(mapxblock) : null;
        if (mm != null && mm.ImgRight - mm.ImgLeft <= 0) mm = null;
        var b = new FieldBackdrop(layer, rect, new Vector2(img.GetWidth(), img.GetHeight()), scroll, posFlag, mm) { Entry = entry };
        b.Resize(rect.GetViewportRect().Size);
        return b;
    }

    /// <summary>The picture's entry in Image.m2d.</summary>
    public string Entry { get; private init; }

    /// <summary>Multiplies the picture's linear colour (the day and night cycle's sky tint, Field.DayNight); white leaves it as is.</summary>
    public void Tint(Color c)
    {
        if (GodotObject.IsInstanceValid(rect)) rect.SelfModulate = c;
    }

    /// <summary>The star layer's strength the picture's material holds; the star shader is put on at the first non-zero value.</summary>
    float starsShown;

    /// <summary>The day and night cycle's stars over the picture's sky (Field.DayNight; DayNight.Stars), set only when the value
    /// changes. The picture keeps the plain shader until the first night: with the option off it is drawn as before.</summary>
    public void Stars(float strength)
    {
        if (strength == starsShown || !GodotObject.IsInstanceValid(rect) || rect.Material is not ShaderMaterial m) return;
        if (starsShown == 0f && m.Shader != StarShader) m.Shader = StarShader;
        starsShown = strength;
        m.SetShaderParameter(StarsName, strength);
    }

    /// <summary>The star layer's strength now (for checks).</summary>
    public float StarsShown => starsShown;

    /// <summary>The moon disc's strength (DayNight.MoonDisc) and the direction towards the moon (Godot space), as the day and
    /// night cycle last set them; the disc's place follows the camera in <see cref="Update"/>.</summary>
    float moonStrength;
    Vector3 moonTowards;
    Vector4 moonShown;

    /// <summary>The moon disc's radius on screen at a 720 high window (pixels); it scales with the picture.</summary>
    const float MoonRadius = 34f;

    /// <summary>The day and night cycle's moon disc over the picture's sky (Field.DayNight; DayNight.MoonDisc), set only when
    /// the value changes: <paramref name="towards"/> the moon (Godot space), its <paramref name="strength"/>, and the texture
    /// it is drawn from (needed only with a non-zero strength). Like the stars, nothing changes until the first night.</summary>
    public void Moon(Vector3 towards, float strength, Texture2D texture)
    {
        if (strength == moonStrength && towards == moonTowards) return;
        if (!GodotObject.IsInstanceValid(rect) || rect.Material is not ShaderMaterial m) return;
        if (strength > 0f && moonStrength == 0f)
        {
            if (m.Shader != StarShader) m.Shader = StarShader;
            if (texture != null) m.SetShaderParameter(MoonTextureName, texture);
        }
        moonStrength = strength; moonTowards = towards;
        if (strength == 0f) SetMoon(m, default);
    }

    /// <summary>The moon disc's shader value now: centre in picture UV, radius in picture texels, strength (for checks).</summary>
    public Vector4 MoonShown => moonShown;

    void SetMoon(ShaderMaterial m, Vector4 v)
    {
        if (v == moonShown) return;
        moonShown = v;
        m.SetShaderParameter(MoonName, v);
    }

    /// <summary>Places the moon disc for this frame's camera: across the screen by the moon's direction against the camera's
    /// facing, up the picture by its elevation (so it slides with the picture as the camera pitches). Sets the shader value
    /// only when the disc moves by half a pixel or more.</summary>
    void PlaceMoon(Camera3D camera)
    {
        if (rect.Material is not ShaderMaterial m || content.X <= 0f || content.Y <= 0f) return;
        var b = camera.GlobalBasis;
        float tanX = Mathf.Tan(Mathf.DegToRad(camera.Fov) * 0.5f) * stage.X / stage.Y;
        if (!DayNight.MoonScreenX(ToNum(moonTowards), ToNum(b.X), ToNum(-b.Z), tanX, out float sx))
        {
            SetMoon(m, default);
            return;
        }
        float u = (sx * stage.X - pos.X) / content.X;
        float v = DayNight.MoonPictureV(Mathf.Asin(Mathf.Clamp(moonTowards.Y, -1f, 1f)));
        var next = new Vector4(u, v, MoonRadius * stage.Y / 720f * pictureHeight / content.Y, moonStrength);
        var o = moonShown;
        if (o.W == next.W && Mathf.Abs(o.X - next.X) * content.X < 0.5f && Mathf.Abs(o.Y - next.Y) * content.Y < 0.5f && Mathf.Abs(o.Z - next.Z) < 0.5f) return;
        SetMoon(m, next);
    }

    static System.Numerics.Vector3 ToNum(Vector3 v) => new(v.X, v.Y, v.Z);

    static Shader starShader;
    static Shader StarShader => starShader ??= GD.Load<Shader>("res://shaders/backdrop_stars.gdshader");
    static readonly StringName StarsName = "stars", MoonName = "moon", MoonTextureName = "moon_tex";

    /// <summary>Frees the layer: the movie m_mapMovies slot 4 held is replaced (GFxManager::LoadBackgroundMovie, gfxmanager.cpp:174).</summary>
    public void Free()
    {
        if (GodotObject.IsInstanceValid(layer)) layer.QueueFree();
    }

    /// <summary>Background.onResize: on load and whenever the window size changes (GFxMovieBackground::vfunc_16 on WM_SIZE).</summary>
    void Resize(Vector2 size)
    {
        uint w = (uint)size.X, h = (uint)size.Y;
        if (w == 0 || h == 0) return;
        stage = size;
        if (scroll)
        {
            var (cw, ch) = FieldBackground.ResizeScroll(w, h);
            content = new Vector2((float)cw, (float)ch);     // onResizeScroll sets the size only
        }
        else
        {
            var (x, y, cw, ch) = FieldBackground.ResizeNoScroll(content.X, content.Y, w, h);
            content = new Vector2((float)cw, (float)ch);
            pos = new Vector2((float)x, (float)y);
        }
        rect.Size = content;
        ApplyPosition();
    }

    void ApplyPosition()
    {
        if (pos == appliedPos) return;
        appliedPos = pos;
        rect.Position = pos;
    }

    /// <summary>
    /// GFxMovieBackground::vfunc_8 (@0x14127a070) for this frame: the camera's world up vector (Godot y-up turned back to the
    /// client's z-up axes: client x = Godot x) and the local player's position.
    /// </summary>
    public void Update(Camera3D camera, Node3D player)
    {
        if (!GodotObject.IsInstanceValid(rect)) return;
        var size = rect.GetViewportRect().Size;
        if (size != stage) Resize(size);
        if (stage.X <= 0 || stage.Y <= 0) return;
        if (minimap != null)
        {
            uint w = (uint)stage.X, h = (uint)stage.Y;
            if (scroll && camera != null)
            {
                var up = camera.GlobalBasis.Y.Normalized();
                pos.Y = (float)FieldBackground.CameraY(content.Y, h, FieldBackground.CameraAngle(up.X));
            }
            if (posFlag && player != null)
            {
                var g = player.GlobalPosition;     // FieldBuilder.ToGodotPoint: (x, y, z) -> (x, z, -y)
                if (minimap.ToScreenX(new Vec3(g.X, -g.Z, g.Y), out var sx))
                    pos.X = (float)FieldBackground.PosX(content.X, w, sx);
            }
            ApplyPosition();
        }
        if (moonStrength > 0f && camera != null) PlaceMoon(camera);
    }
}
