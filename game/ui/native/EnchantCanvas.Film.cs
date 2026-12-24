using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>The enchant panel's own clip: its motions between empty, chosen and the result, and the result's film.</summary>
public sealed partial class EnchantCanvas
{
    const string Smoke = Ani + "/m_aniSmog/*", Smog = Ani + "/m_smog/*", Notice = Ani + "/m_selectNotice", Holder = Ani + "/enchantSlot",
        ResultInfo = Ani + "/resultInfo", Grade = ResultInfo + "/gradeMovie", Failed = ResultInfo + "/failInfo", Chain = Ani + "/resultSlotChain",
        ResultSlot = Ani + "/resultSlot", Shield = ResultSlot + "/protectEffect";
    /// <summary>The panel's hole: its clip is far larger than what is seen of it.</summary>
    static readonly Rect2 PanelHole = new(0, 15.95f, (float)EnchantWindow.PanelWidth, (float)EnchantWindow.PanelHeight);
    static readonly StringName CurveName = "curve";
    /// <summary>The result's grade ends this far before its name, which stands in the middle.</summary>
    const float GradeGap = 6.5f, NameLower = 3;
    const int LightEnd = 59;

    static Shader pulse;
    ShaderMaterial pulseMaterial;

    readonly List<LayerTrack> panel = new(), resultInfo = new(), grade = new(), failed = new(), chain = new(), resultStills = new();
    /// <summary>The pictures of the result's slot that run on their own or show through its mask: drawn anew with each frame.</summary>
    readonly List<(DrawLayer Layer, NativeSweep.Part Part, int Born)> resultLights = new();
    DrawLayer grid, resultName, gradeRoot, gradeLower, gradeUpper, failText, failDesc, shield;
    readonly DrawLayer[] stats = new DrawLayer[2];

    static void AskFilm(NativePictures pics)
    {
        foreach (var s in new[] { Ani, Notice, Holder, ResultInfo, Grade, Failed, Chain, ResultSlot }) pics.Tracks(s);
        foreach (var s in new[] { Smoke, Smog, Holder, ResultSlot, Shield }) pics.Sweep(s);
        pics.Get(Ani + "/fire1"); pics.Get(Ani + "/fire2");
        pics.Get(Notice + "/m_text"); pics.Get(Grade + "/gradeLower"); pics.Get(Grade + "/gradeUpper"); pics.Get(Failed + "/m_text");
        foreach (var s in ResultFields) FieldOf(pics, s);
    }

    static readonly string[] ResultFields = { "itemName", "enchantStat1", "enchantStat2" };
    static NativePicture FieldOf(NativePictures pics, string name) => Only(pics, ResultInfo, name);

    /// <summary>A layer for each child of a clip, in the clip's order; <paramref name="own"/> fills those with a name.</summary>
    void MakeClip(List<LayerTrack> tracks, string symbol, DrawLayer inside, Func<NativeSweep.Part, DrawLayer> parent, Action<NativeSweep.Part, DrawLayer> own)
    {
        foreach (var part in pics.Tracks(symbol).Parts.OrderBy(static p => p.Depth))
        {
            var l = NewLayer(parent?.Invoke(part) ?? inside, part.Add);
            tracks.Add(new LayerTrack(l, part));
            if (part.Pictures != null) DrawPicture(l, part.Pictures[0], Vector2.Zero);
            else own(part, l);
        }
    }

    static void Step(List<LayerTrack> tracks, int frame) { foreach (var t in tracks) t.Show(frame); }

    void MakePanel()
    {
        var hole = NewLayer();
        Put(hole, PanelAt);
        RenderingServer.CanvasItemSetCustomRect(hole.Id, true, PanelHole);
        RenderingServer.CanvasItemSetClip(hole.Id, true);
        var over = NewLayer();
        Put(over, PanelAt);
        MakeClip(panel, Ani, hole, p => p.Name == "m_smog" ? over : hole, (p, l) =>
        {
            switch (p.Name)
            {
                case "m_aniSmog": pics.Sweep(Smoke).Draw(NewLayer(l, true)); break;
                case "m_smog": pics.Sweep(Smog).Draw(NewLayer(l, true)); break;
                case "fire1" or "fire2": DrawPicture(l, pics.Get(Ani + "/" + p.Name), Vector2.Zero); break;
                case "m_selectNotice": MakeNotice(l); break;
                case "enchantListSelected": grid = NewLayer(l); MakeList(l); break;
                case "enchantSlot": MakeHolder(l); break;
                case "resultInfo": MakeResultInfo(l); break;
                case "resultSlotChain": MakeClip(chain, Chain, l, null, static (_, _) => { }); break;
                case "resultSlot": MakeResultSlot(l); break;
            }
        });
    }

    /// <summary>"Choose an item" breathes: the clip's own fading, played by the renderer.</summary>
    void MakeNotice(DrawLayer l)
    {
        var part = pics.Tracks(Notice).Parts.Find(static p => p.Name == "m_text");
        var text = pics.Get(Notice + "/m_text").Texts[0];
        var curve = new float[60];
        for (int i = 0; i < curve.Length; i++) curve[i] = part.Frames[Math.Min(i, part.Frames.Length - 1)].Mul.A;
        pulse ??= new Shader { Code = "shader_type canvas_item; uniform float curve[60]; void fragment() { COLOR.a *= curve[int(mod(TIME * 60.0, 60.0))]; }" };
        pulseMaterial = new ShaderMaterial { Shader = pulse };
        pulseMaterial.SetShaderParameter(CurveName, curve);
        var own = NewLayer(l);
        RenderingServer.CanvasItemSetMaterial(own.Id, pulseMaterial.GetRid());
        DrawAllLines(own, text, assets.Str("$s_enchant_item_select"), part.Frames[0].Xf.Origin);
    }

    /// <summary>The chosen item's slot with its running lights.</summary>
    void MakeHolder(DrawLayer l)
    {
        var parts = pics.Tracks(Holder).Parts;
        var frame = NewLayer(l);
        if (parts.Find(static p => p.Name == null && p.Pictures != null) is { } still)
            DrawPicture(frame, still.Pictures[0], still.Frames[0].Xf.Origin);
        slots[ChosenSlot] = NewLayer(l);
        if (parts.Find(static p => p.Name == "enchantItem") is { } item) Put(slots[ChosenSlot], item.Frames[0].Xf.Origin);
        var lights = pics.Sweep(Holder);
        lights.Draw(NewLayer(l), child: "eff2");
        lights.Draw(NewLayer(l, true), child: "eff1");
    }

    void MakeResultInfo(DrawLayer l) => MakeClip(resultInfo, ResultInfo, l, null, (p, own) =>
    {
        switch (p.Name)
        {
            case "itemName": resultName = own; break;
            case "enchantStat1": stats[0] = own; break;
            case "enchantStat2": stats[1] = own; break;
            case "gradeMovie":
                gradeRoot = NewLayer(own);
                MakeClip(grade, Grade, gradeRoot, null, (g, on) => { if (g.Name == "gradeLower") gradeLower = on; else if (g.Name == "gradeUpper") gradeUpper = on; });
                break;
            case "failInfo":
                MakeClip(failed, Failed, own, null, (f, on) => { if (f.Name == "m_text") { failText = NewLayer(on); failDesc = NewLayer(on); } });
                break;
        }
    });

    void MakeResultSlot(DrawLayer l)
    {
        foreach (var part in pics.Sweep(ResultSlot).Parts.OrderBy(static p => p.Depth))
        {
            var own = NewLayer(l, part.Add);
            if (part.Name == "slot") { slots[OutcomeSlot] = own; resultStills.Add(new LayerTrack(own, part)); }
            else if (part.Name == "protectEffect")
            {
                shield = NewLayer(own);
                resultStills.Add(new LayerTrack(own, part));
                pics.Sweep(Shield).Draw(NewLayer(shield, true));
            }
            else if (part.Pictures.Length > 1 || part.Mask != null) resultLights.Add((own, part, part.First));
            else { DrawPicture(own, part.Pictures[0], Vector2.Zero); resultStills.Add(new LayerTrack(own, part)); }
        }
    }

    // ---- stepping

    void StepPanel()
    {
        Step(panel, win.Frame);
        if (win.Phase is not (EnchantPhase.Film or EnchantPhase.Done) || win.Outcome is not { } o) return;
        bool good = o.Success;
        Step(resultInfo, good ? win.ResultFrame(0, 9) : win.ResultFrame(10, 69));
        Step(grade, good ? win.ResultFrame(0, 59) : win.ResultFrame(118, 119));
        Step(failed, 0);
        Step(chain, good ? win.ResultFrame(0, 9) : win.ResultFrame(10, 129));
        int frame = good ? win.ResultFrame(0, 119) : win.ResultFrame(120, 239);
        Step(resultStills, frame);
        foreach (var (layer, part, born) in resultLights)
        {
            layer.Clear();
            if (frame >= part.Frames.Length || part.Frames[frame].Mul.A <= 0) continue;
            int light = part.Pictures.Length == 1 ? 0 : Math.Min(win.LightFrame(good ? born : 0, LightEnd), part.Pictures.Length - 1);
            NativeSweep.DrawPart(layer, part, frame, part.Pictures[light]);
        }
    }

    void DrawResult()
    {
        DrawSlot(OutcomeSlot);
        foreach (var l in new[] { resultName, gradeLower, gradeUpper, stats[0], stats[1], failText, failDesc }) l?.Clear();
        if (win.Outcome is not { } o) return;
        var line = FieldOf(pics, "itemName");
        Rich(resultName, line, o.ItemName, true, NameLower);
        if (line.Texts.Count > 0)
        {
            var name = line.Texts[0];
            float wide = Math.Min(BlockOf(name, o.ItemName ?? "").Width, name.Rect.Size.X - 2 * TextPainter.Gutter);
            var to = pics.Get(Grade + "/gradeUpper").Texts[0];
            var place = pics.Tracks(ResultInfo).Parts.Find(static p => p.Name == "itemName").Frames[0].Xf.Origin;
            Put(gradeRoot, new Vector2(place.X + (name.Rect.Size.X - wide) / 2 - GradeGap - to.Rect.End.X, 0));
        }
        Rich(gradeLower, pics.Get(Grade + "/gradeLower"), o.PrevLevel);
        Rich(gradeUpper, pics.Get(Grade + "/gradeUpper"), o.CurLevel);
        for (int i = 0; i < stats.Length; i++) Rich(stats[i], FieldOf(pics, ResultFields[i + 1]), i < (o.Stats?.Count ?? 0) ? o.Stats[i] : null, true);
        var fail = pics.Get(Failed + "/m_text").Texts;
        if (!o.Success && fail.Find(static t => t.Name == "textField") is { } what) DrawRich(failText, what, assets.Str("$s_enchant_fail"), Vector2.Zero);
        if (!o.Success && fail.Find(static t => t.Name == "damaged") is { } why) DrawRich(failDesc, why, o.FailDesc ?? "", Vector2.Zero);
        RenderingServer.CanvasItemSetVisible(shield.Id, o.Protect);
    }

    /// <summary>A field of the result; <paramref name="placed"/> when the layer already carries the field's place in its clip.</summary>
    void Rich(DrawLayer l, NativePicture field, string html, bool placed = false, float lower = 0)
    {
        if (l == null || string.IsNullOrEmpty(html) || field.Texts.Count == 0) return;
        var t = field.Texts[0];
        DrawRich(l, t, html, placed ? To(t, -2, -2 + lower) : Vector2.Zero);
    }
}
