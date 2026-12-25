using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The upgrade panel's clip as every page of the enchant movie has it: the fire behind it, the sign that asks for an item, the chosen
/// item's slot, and the slot on its golden chain in which the result comes down. What a page tells beside that is its own
/// (<see cref="EnchantFilm"/>, <see cref="RemakeFilm"/>).
/// </summary>
abstract class PanelFilm
{
    /// <summary>The panel's hole: its clip is far larger than what is seen of it.</summary>
    public static readonly Rect2 PanelHole = new(0, 15.95f, (float)EnchantWindow.PanelWidth, (float)EnchantWindow.PanelHeight);
    static readonly StringName CurveName = "curve", CountName = "count";
    const int LongestCurve = 128;

    protected readonly NativeWindowCanvas canvas;
    protected readonly NativePictures pics;
    protected readonly Func<string, string> words;
    readonly string ani, notice, fire;

    /// <summary>The slots of the chosen item and of the result's, and the clip that carries the list: their owner draws in them.</summary>
    public DrawLayer Chosen { get; private set; }
    public DrawLayer Outcome { get; private set; }
    public DrawLayer Grid { get; protected set; }

    readonly List<LayerTrack> panel = new(), resultStills = new();
    protected readonly List<LayerTrack> chain = new();
    /// <summary>The pictures of the result's slot that run on their own or show through its mask: drawn anew with each frame.</summary>
    protected readonly List<(DrawLayer Layer, NativeSweep.Part Part)> resultLights = new();
    static Shader pulse, pulseAdded;
    readonly List<ShaderMaterial> pulses = new();

    /// <summary><paramref name="canvas"/> gives the layers, <paramref name="pics"/> are the enchant movie's, whatever the canvas draws
    /// besides; <paramref name="notice"/> is the text that asks for an item, <paramref name="fire"/> the label of the fire's colour.</summary>
    protected PanelFilm(NativeWindowCanvas canvas, NativePictures pics, Func<string, string> words, string ani, string notice, string fire) =>
        (this.canvas, this.pics, this.words, this.ani, this.notice, this.fire) = (canvas, pics, words, ani, notice, fire);

    /// <summary>Names the clip's common pictures, so that they are read ahead off the main thread.</summary>
    protected static void AskPanel(NativePictures pics, string ani, string fire)
    {
        foreach (var s in new[] { "", "/m_selectNotice", "/enchantSlot", "/resultSlotChain", "/resultSlot" }) pics.Tracks(ani + s);
        foreach (var s in new[] { "/m_aniSmog/*" + fire, "/m_smog/*" + fire, "/enchantSlot", "/resultSlot" }) pics.Sweep(ani + s);
        foreach (var s in new[] { "/fire1", "/fire2", "/m_selectNotice/m_text" }) pics.Get(ani + s);
    }

    /// <summary>A layer for each child of a clip, in the clip's order; <paramref name="own"/> fills those with a name.</summary>
    protected void MakeClip(List<LayerTrack> tracks, string symbol, DrawLayer inside, Func<NativeSweep.Part, DrawLayer> parent, Action<NativeSweep.Part, DrawLayer> own)
    {
        foreach (var part in pics.Tracks(symbol).Parts.OrderBy(static p => p.Depth))
        {
            var l = canvas.NewLayer(parent?.Invoke(part) ?? inside, part.Add);
            tracks.Add(new LayerTrack(l, part));
            if (part.Pictures != null) NativeWindowCanvas.DrawPicture(l, part.Pictures[0], Vector2.Zero);
            else own(part, l);
        }
    }

    protected static void Step(List<LayerTrack> tracks, int frame) { foreach (var t in tracks) t.Show(frame); }

    /// <summary>Builds the clip with its corner at a place of a layer, or of the canvas.</summary>
    public void Make(DrawLayer inside, Vector2 at)
    {
        var hole = canvas.NewLayer(false, inside);
        Put(hole, at);
        RenderingServer.CanvasItemSetCustomRect(hole.Id, true, PanelHole);
        RenderingServer.CanvasItemSetClip(hole.Id, true);
        var over = canvas.NewLayer(false, inside);
        Put(over, at);
        MakeClip(panel, ani, hole, p => p.Name == "m_smog" ? over : hole, (p, l) =>
        {
            switch (p.Name)
            {
                case "m_aniSmog" or "m_smog": pics.Sweep($"{ani}/{p.Name}/*{fire}").Draw(canvas.NewLayer(l, true)); break;
                case "fire1" or "fire2": NativeWindowCanvas.DrawPicture(l, pics.Get(ani + "/" + p.Name), Vector2.Zero); break;
                case "m_selectNotice": MakeNotice(l); break;
                case "enchantSlot": MakeHolder(l); break;
                case "resultSlotChain": MakeClip(chain, ani + "/resultSlotChain", l, null, static (_, _) => { }); break;
                case "resultSlot": MakeResultSlot(l); break;
                default: Own(p, l); break;
            }
        });
    }

    /// <summary>Fills a child only this page's clip has.</summary>
    protected abstract void Own(NativeSweep.Part part, DrawLayer layer);
    /// <summary>Fills a child only this page's result slot has, and tells whether it did.</summary>
    protected virtual bool OwnInResult(NativeSweep.Part part, DrawLayer layer) => false;

    /// <summary>"Choose an item" breathes.</summary>
    void MakeNotice(DrawLayer l)
    {
        var part = pics.Tracks(ani + "/m_selectNotice").Parts.Find(static p => p.Name == "m_text");
        var own = canvas.NewLayer(l);
        Breathe(own, part);
        canvas.DrawAllLines(own, pics.Get(ani + "/m_selectNotice/m_text").Texts[0], words(notice), part.Frames[0].Xf.Origin);
    }

    /// <summary>A clip that only fades, over and over: its own fading, played by the renderer.</summary>
    protected void Breathe(DrawLayer l, NativeSweep.Part part)
    {
        var curve = new float[LongestCurve];
        int count = Math.Min(part.Frames.Length, LongestCurve);
        for (int i = 0; i < count; i++) curve[i] = part.Frames[i].Mul.A;
        ref Shader shader = ref part.Add ? ref pulseAdded : ref pulse;
        shader ??= new Shader
        {
            Code = "shader_type canvas_item; " + (part.Add ? "render_mode blend_add; " : "") + "uniform float curve[128]; uniform int count = 1;"
                + " void vertex() { COLOR.a *= curve[int(mod(TIME * 60.0, float(count)))]; }",
        };
        var material = new ShaderMaterial { Shader = shader };
        material.SetShaderParameter(CurveName, curve);
        material.SetShaderParameter(CountName, count);
        pulses.Add(material);
        RenderingServer.CanvasItemSetMaterial(l.Id, material.GetRid());
    }

    /// <summary>The chosen item's slot with its running lights.</summary>
    void MakeHolder(DrawLayer l)
    {
        var parts = pics.Tracks(ani + "/enchantSlot").Parts;
        var frame = canvas.NewLayer(l);
        if (parts.Find(static p => p.Name == null && p.Pictures != null) is { } still)
            NativeWindowCanvas.DrawPicture(frame, still.Pictures[0], still.Frames[0].Xf.Origin);
        Chosen = canvas.NewLayer(l);
        if (parts.Find(static p => p.Name == "enchantItem") is { } item) Put(Chosen, item.Frames[0].Xf.Origin);
        var lights = pics.Sweep(ani + "/enchantSlot");
        lights.Draw(canvas.NewLayer(l), child: "eff2");
        lights.Draw(canvas.NewLayer(l, true), child: "eff1");
    }

    void MakeResultSlot(DrawLayer l)
    {
        foreach (var part in pics.Sweep(ani + "/resultSlot").Parts.OrderBy(static p => p.Depth))
        {
            var own = canvas.NewLayer(l, part.Add);
            if (part.Name == "slot") Outcome = own;
            else if (OwnInResult(part, own)) { }
            else if (part.Pictures.Length > 1 || part.Mask != null) { resultLights.Add((own, part)); continue; }
            else NativeWindowCanvas.DrawPicture(own, part.Pictures[0], Vector2.Zero);
            resultStills.Add(new LayerTrack(own, part));
        }
    }

    // ---- stepping

    /// <summary>Stands at the window's present frame.</summary>
    public abstract void Step();
    /// <summary>The words of the result, when another one is shown.</summary>
    public abstract void DrawResult();

    protected void StepPanel(int frame) => Step(panel, frame);

    /// <summary>The result's slot in a frame of its clip; <paramref name="picture"/> is which of its own pictures a light shows.</summary>
    protected void StepResultSlot(int frame, Func<NativeSweep.Part, int> picture)
    {
        Step(resultStills, frame);
        foreach (var (layer, part) in resultLights)
        {
            layer.Clear();
            if (frame >= part.Frames.Length || part.Frames[frame].Mul.A <= 0) continue;
            NativeSweep.DrawPart(layer, part, frame, part.Pictures[part.Pictures.Length == 1 ? 0 : Math.Min(picture(part), part.Pictures.Length - 1)]);
        }
    }

    protected static void Put(DrawLayer l, Vector2 at) => RenderingServer.CanvasItemSetTransform(l.Id, new Transform2D(0, at));

    /// <summary>A field of the result; <paramref name="placed"/> when the layer already carries the field's place in its clip.</summary>
    protected void Rich(DrawLayer l, NativePicture field, string html, bool placed = false, float lower = 0)
    {
        if (l == null || string.IsNullOrEmpty(html) || field.Texts.Count == 0) return;
        var t = field.Texts[0];
        canvas.DrawRich(l, t, html, placed ? new Vector2(-2, -2 + lower) - t.Rect.Position : Vector2.Zero);
    }
}
