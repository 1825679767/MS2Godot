using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The attribute page's clip: its motions between empty and chosen, the result with the two sets to choose from, and the slot's way
/// to the middle when one is kept. Stepped by <see cref="RemakeWindowState"/>, for the PC and the phone window.
/// </summary>
sealed class RemakeFilm : PanelFilm
{
    const string Ani = "UIItemEnchantDialog_ani_remake", Named = Ani + "/resultText", KeptBox = Ani + "/finalSelectedOption", Fire = "blue";
    /// <summary>The last frames of the result slot's two parts, and where the second begins.</summary>
    const int ResultEnd = 119, KeptFrom = 120, ChainEnd = 9;

    readonly RemakeWindowState win;
    readonly List<LayerTrack> named = new();
    DrawLayer name, count;

    /// <summary>The clips that carry the two sets and the kept one: their owner draws in them.</summary>
    public DrawLayer Sets { get; private set; }
    public DrawLayer Final { get; private set; }

    public RemakeFilm(NativeWindowCanvas canvas, NativePictures pics, Func<string, string> words, RemakeWindowState win)
        : base(canvas, pics, words, Ani, "$s_itemremake_item_select", Fire) => this.win = win;

    /// <summary>Names every picture of the clip, so that they are read ahead off the main thread.</summary>
    public static void Ask(NativePictures pics)
    {
        AskPanel(pics, Ani, Fire);
        pics.Tracks(Named);
        pics.Tracks(KeptBox);
        foreach (var s in new[] { "itemName", "remakeCount" }) NativeWindowCanvas.Only(pics, Named, s);
    }

    protected override void Own(NativeSweep.Part part, DrawLayer layer)
    {
        switch (part.Name)
        {
            case "remakeOptionInfo": Grid = layer; break;
            case "resultInfoRemake": Sets = layer; break;
            case "finalSelectedOption": Final = layer; break;
            case "resultText": MakeClip(named, Named, layer, null, (p, own) => { if (p.Name == "itemName") name = own; else if (p.Name == "remakeCount") count = own; }); break;
        }
    }

    /// <summary>The light over a box of attributes, which breathes.</summary>
    public void MakeBoxLight(DrawLayer inside)
    {
        if (pics.Tracks(KeptBox).Parts.Find(static p => p.Add) is not { Pictures: { } } light) return;
        var l = canvas.NewLayer(inside, true);
        Breathe(l, light);
        NativeWindowCanvas.DrawPicture(l, light.Pictures[0], light.Frames[0].Xf.Origin);
    }

    public override void Step()
    {
        StepPanel(win.Frame);
        if (win.Film < 0) return;
        Step(named, 0);
        Step(chain, Math.Min(win.Film, ChainEnd));
        int frame = Math.Min(win.Film, ResultEnd) + (win.Phase == RemakePhase.Applied ? KeptFrom : 0);
        StepResultSlot(frame, part => Math.Max(0, frame - part.First) % part.Pictures.Length);
    }

    /// <summary>What stands under the result's slot; the slot is the owner's to draw.</summary>
    public override void DrawResult()
    {
        name?.Clear();
        count?.Clear();
        if (win.Outcome is not { } o) return;
        Rich(name, NativeWindowCanvas.Only(pics, Named, "itemName"), o.ItemName, true);
        Rich(count, NativeWindowCanvas.Only(pics, Named, "remakeCount"), o.Count, true);
    }
}
