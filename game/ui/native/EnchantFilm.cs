using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The enchant panel's own clip: its motions between empty, chosen and the result, and the result's film. The PC window has it in its
/// panel, the phone window over its left half: one film, stepped by the same <see cref="EnchantWindowState"/>.
/// </summary>
sealed class EnchantFilm : PanelFilm
{
    const string Ani = "UIItemEnchantDialog_ani_enchant_reformation",
        ResultInfo = Ani + "/resultInfo", Grade = ResultInfo + "/gradeMovie", Failed = ResultInfo + "/failInfo", Shield = Ani + "/resultSlot/protectEffect", Fire = "yellow";
    /// <summary>The result's grade ends this far before its name, which stands in the middle.</summary>
    const float GradeGap = 6.5f, NameLower = 3;
    const int LightEnd = 59;

    readonly EnchantWindowState win;
    readonly Func<NativeSweep.Part, int> lightOfSuccess, lightOfFailure;
    readonly List<LayerTrack> resultInfo = new(), grade = new(), failed = new();
    DrawLayer resultName, gradeRoot, gradeLower, gradeUpper, failText, failDesc, shield;
    readonly DrawLayer[] stats = new DrawLayer[2];

    public EnchantFilm(NativeWindowCanvas canvas, NativePictures pics, Func<string, string> words, EnchantWindowState win)
        : base(canvas, pics, words, Ani, "$s_enchant_item_select", Fire)
    {
        this.win = win;
        (lightOfSuccess, lightOfFailure) = (part => win.LightFrame(part.First, LightEnd), _ => win.LightFrame(0, LightEnd));
    }

    /// <summary>Names every picture of the clip, so that they are read ahead off the main thread.</summary>
    public static void Ask(NativePictures pics)
    {
        AskPanel(pics, Ani, Fire);
        foreach (var s in new[] { ResultInfo, Grade, Failed }) pics.Tracks(s);
        pics.Sweep(Shield);
        pics.Get(Grade + "/gradeLower"); pics.Get(Grade + "/gradeUpper"); pics.Get(Failed + "/m_text");
        foreach (var s in ResultFields) FieldOf(pics, s);
    }

    static readonly string[] ResultFields = { "itemName", "enchantStat1", "enchantStat2" };
    static NativePicture FieldOf(NativePictures pics, string name) => NativeWindowCanvas.Only(pics, ResultInfo, name);

    protected override void Own(NativeSweep.Part part, DrawLayer layer)
    {
        if (part.Name == "enchantListSelected") Grid = layer;
        else if (part.Name == "resultInfo") MakeResultInfo(layer);
    }

    protected override bool OwnInResult(NativeSweep.Part part, DrawLayer layer)
    {
        if (part.Name != "protectEffect") return false;
        shield = canvas.NewLayer(layer);
        pics.Sweep(Shield).Draw(canvas.NewLayer(shield, true));
        return true;
    }

    void MakeResultInfo(DrawLayer l) => MakeClip(resultInfo, ResultInfo, l, null, (p, own) =>
    {
        switch (p.Name)
        {
            case "itemName": resultName = own; break;
            case "enchantStat1": stats[0] = own; break;
            case "enchantStat2": stats[1] = own; break;
            case "gradeMovie":
                gradeRoot = canvas.NewLayer(own);
                MakeClip(grade, Grade, gradeRoot, null, (g, on) => { if (g.Name == "gradeLower") gradeLower = on; else if (g.Name == "gradeUpper") gradeUpper = on; });
                break;
            case "failInfo":
                MakeClip(failed, Failed, own, null, (f, on) => { if (f.Name == "m_text") { failText = canvas.NewLayer(on); failDesc = canvas.NewLayer(on); } });
                break;
        }
    });

    // ---- stepping

    public override void Step()
    {
        StepPanel(win.Frame);
        if (win.Phase is not (EnchantPhase.Film or EnchantPhase.Done) || win.Outcome is not { } o) return;
        bool good = o.Success;
        Step(resultInfo, good ? win.ResultFrame(0, 9) : win.ResultFrame(10, 69));
        Step(grade, good ? win.ResultFrame(0, 59) : win.ResultFrame(118, 119));
        Step(failed, 0);
        Step(chain, good ? win.ResultFrame(0, 9) : win.ResultFrame(10, 129));
        StepResultSlot(good ? win.ResultFrame(0, 119) : win.ResultFrame(120, 239), good ? lightOfSuccess : lightOfFailure);
    }

    /// <summary>What the result says; its slot is the owner's to draw.</summary>
    public override void DrawResult()
    {
        foreach (var l in new[] { resultName, gradeLower, gradeUpper, stats[0], stats[1], failText, failDesc }) l?.Clear();
        if (win.Outcome is not { } o) return;
        var line = FieldOf(pics, "itemName");
        Rich(resultName, line, o.ItemName, true, NameLower);
        if (line.Texts.Count > 0)
        {
            var name = line.Texts[0];
            float wide = Math.Min(canvas.BlockOf(name, o.ItemName ?? "").Width, name.Rect.Size.X - 2 * TextPainter.Gutter);
            var to = pics.Get(Grade + "/gradeUpper").Texts[0];
            var place = pics.Tracks(ResultInfo).Parts.Find(static p => p.Name == "itemName").Frames[0].Xf.Origin;
            Put(gradeRoot, new Vector2(place.X + (name.Rect.Size.X - wide) / 2 - GradeGap - to.Rect.End.X, 0));
        }
        Rich(gradeLower, pics.Get(Grade + "/gradeLower"), o.PrevLevel);
        Rich(gradeUpper, pics.Get(Grade + "/gradeUpper"), o.CurLevel);
        for (int i = 0; i < stats.Length; i++) Rich(stats[i], FieldOf(pics, ResultFields[i + 1]), i < (o.Stats?.Count ?? 0) ? o.Stats[i] : null, true);
        var fail = pics.Get(Failed + "/m_text").Texts;
        if (!o.Success && fail.Find(static t => t.Name == "textField") is { } what) canvas.DrawRich(failText, what, words("$s_enchant_fail"), Vector2.Zero);
        if (!o.Success && fail.Find(static t => t.Name == "damaged") is { } why) canvas.DrawRich(failDesc, why, o.FailDesc ?? "", Vector2.Zero);
        RenderingServer.CanvasItemSetVisible(shield.Id, o.Protect);
    }
}
