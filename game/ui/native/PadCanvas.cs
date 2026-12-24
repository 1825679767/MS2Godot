using Godot;
using Ms2.Ui.Hud;
using Marks = Ms2.Ui.Hud.NativePad.Marks;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The pictures around the quick slots in the gamepad's arrangement (<see cref="NativePad"/>), drawn by the engine: one canvas for
/// what lies under the slots and one for what lies over them. The pictures, their places and how they come in are those of the
/// player's movie file. The light that runs over the sticks is played by the renderer from its own clock.
/// </summary>
public sealed partial class PadCanvas : NativeWindowCanvas
{
    const string List = NativeBarSlots.PadList, Extra = List + "/m_skillExpansion", Signs = "m_dualPad", LettersPad = "m_xboxPad", Cross = "m_dpad";
    /// <summary>A stick's clip in the list, and the part of it with the light.</summary>
    const string Stick = List + "/" + NativeArt.Running, StickLight = Stick + "/" + NativeArt.Running;
    /// <summary>The frame a modifier's ground stands still in, and the last ones of the keys and of the names.</summary>
    const int GroundStand = 13, KeysLast = 12, NamesLast = 51;
    static readonly string[] Sides = { "m_left", "m_right" };
    /// <summary>The skill named by each text (m_desc1 to m_desc4) of the left and of the right group, for the first two modifiers and
    /// for the third, -1 for none.</summary>
    static readonly int[][] FirstNames = { new[] { 0, 1, 2, 3 }, new[] { 4, 5, 6, 7 } }, LastNames = { new[] { -1, 0, -1, 3 }, new[] { 4, 1, 2, 5 } };

    readonly NativePad pad;
    readonly NativePad.Side side;
    DrawLayer body;
    // where a frame of the list has each layer
    readonly List<(DrawLayer Layer, string Part, int Index)> placed = new();
    readonly DrawLayer[] grounds = new DrawLayer[NativePad.Modifiers], captions = new DrawLayer[NativePad.Modifiers];
    readonly List<(DrawLayer Layer, string Path, bool? Letters)> keys = new();
    readonly List<DrawLayer> sticks = new();
    readonly Description[] descriptions = new Description[NativePad.Modifiers];

    sealed class Description
    {
        public string Path;
        public DrawLayer Under, Ground;
        public readonly DrawLayer[] Names = new DrawLayer[2];
    }

    public PadCanvas(NativePad pad, bool over, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(MainInfoCanvas.Movie, null, over ? pad.Over : pad.Under, assets, art, image, missing)
    {
        this.pad = pad;
        side = over ? pad.Over : pad.Under;
        Name = over ? "MainBarPadOver" : "MainBarPadUnder";
    }

    static string Numbered(string name, int i) => name + (char)('1' + i);
    static string GroundOf(int i) => List + "/" + Numbered("m_gamePadSelected", i);
    static string CaptionOf(int i) => List + "/" + Numbered("m_modifiedKey", i);
    static string DescriptionOf(int i) => List + "/" + Numbered("m_skillDesc", i);
    static NativePicture DescriptionGround(NativePictures pics, string path, int frame) =>
        pics.Part(path, "ground", (name, _) => string.IsNullOrEmpty(name), frame, Transform2D.Identity);

    /// <summary>Has the pictures made ready beside the load.</summary>
    public static void Ask(NativePictures pics)
    {
        for (int i = 0; i < NativePad.Modifiers; i++)
        {
            pics.Get(GroundOf(i), GroundStand);
            pics.Get(CaptionOf(i));
            for (int f = NamesLast; f > 0; f--) DescriptionGround(pics, DescriptionOf(i), f);
            foreach (string half in Sides) pics.Get(DescriptionOf(i) + "/" + half);
        }
        for (int f = KeysLast; f >= 0; f--)
        {
            for (int i = 0; i < 2; i++) foreach (string kind in new[] { Signs, LettersPad }) pics.Get(List + "/" + Numbered(kind, i), f);
            pics.Get(Extra + "/" + Signs, f);
            pics.Get(Extra + "/" + LettersPad, f);
        }
        Unnamed(pics, StickLight, "stick", 0);
        pics.Sweep(StickLight);
    }

    DrawLayer Placed(string part, int index = 0)
    {
        var l = NewLayer(body);
        placed.Add((l, part, index));
        return l;
    }

    protected override void Make()
    {
        body = NewLayer();
        Put(body, pics.PlaceAt(NativeBarSlots.Body, NativeBarSlots.PadPart, 0));
        if (side == pad.Under)
        {
            for (int i = 0; i < NativePad.Modifiers; i++)
            {
                grounds[i] = NewLayer(Placed(Numbered("m_gamePadSelected", i)));
                DrawPicture(grounds[i], pics.Get(GroundOf(i), GroundStand), Vector2.Zero);
            }
            for (int i = 0; i < NativePad.Modifiers; i++) captions[i] = Placed(Numbered("m_modifiedKey", i));
            return;
        }
        var extra = Placed("m_skillExpansion");
        KeysIn(extra, Signs, null);
        KeysIn(extra, LettersPad, true);
        var cross = NewLayer(extra);
        Put(cross, pics.PlaceAt(Extra, Cross, 0));
        StickIn(cross);
        for (int i = 0; i < 2; i++) keys.Add((Placed(Numbered(Signs, i)), List + "/" + Numbered(Signs, i), false));
        for (int i = 0; i < 2; i++) StickIn(Placed(null, i));
        for (int i = 1; i >= 0; i--) keys.Add((Placed(Numbered(LettersPad, i)), List + "/" + Numbered(LettersPad, i), true));
        for (int i = 0; i < NativePad.Modifiers; i++)
        {
            var d = descriptions[i] = new Description { Path = DescriptionOf(i), Under = NewLayer(Placed(Numbered("m_skillDesc", i))) };
            d.Ground = NewLayer(d.Under);
            for (int half = 0; half < Sides.Length; half++) d.Names[half] = NewLayer(d.Under);
        }
    }

    void KeysIn(DrawLayer extra, string part, bool? letters)
    {
        var l = NewLayer(extra);
        Put(l, pics.PlaceAt(Extra, part, 0));
        keys.Add((l, Extra + "/" + part, letters));
    }

    void StickIn(DrawLayer place)
    {
        var l = NewLayer(place);
        sticks.Add(l);
        DrawPicture(l, Unnamed(pics, StickLight, "stick", 0), Vector2.Zero);
        pics.Sweep(StickLight).Draw(NewLayer(l, true), Vector2.Zero, true);
    }

    protected override void Fill()
    {
        var what = side.TakeMarks();
        if ((what & Marks.Places) != 0) foreach (var p in placed) Put(p.Layer, pics.PlaceAt(List, p.Part, pad.Frame, p.Index));
        if (side == pad.Under)
        {
            for (int i = 0; i < NativePad.Modifiers; i++)
            {
                if ((what & Marks.Chosen) != 0)
                {
                    float alpha = pics.PlaceAt(GroundOf(i), null, pad.GroundFrame(i))?.Alpha ?? 0;
                    Put(grounds[i], (Transform2D.Identity, alpha));
                }
                if ((what & Marks.Captions) == 0) continue;
                captions[i].Clear();
                DrawText(captions[i], pics.Get(CaptionOf(i)).Texts[0], pad.Captions[i], Vector2.Zero);
            }
        }
        else
        {
            if ((what & Marks.Keys) != 0) DrawKeys();
            for (int i = 0; i < NativePad.Modifiers; i++) DrawNames(descriptions[i], i, what);
        }
        side.Drawn();
    }

    void DrawKeys()
    {
        foreach (var (layer, path, letters) in keys)
        {
            layer.Clear();
            if (letters == null || letters == pad.Letters) DrawPicture(layer, pics.Get(path, letters is { } kind ? pad.KindFrame(kind) : pad.KeysFrame), Vector2.Zero);
        }
        var stick = pics.PlaceAt(Stick, null, pad.KeysFrame);
        foreach (var l in sticks) Put(l, stick);
    }

    void DrawNames(Description d, int i, Marks what)
    {
        if ((what & (Marks.Names | Marks.NamesMove)) == 0) return;
        bool shown = pad.NamesShown(i);
        RenderingServer.CanvasItemSetVisible(d.Under.Id, shown);
        if (!shown) return;
        int frame = pad.NamesFrame(i);
        d.Ground.Clear();
        DrawPicture(d.Ground, DescriptionGround(pics, d.Path, frame), Vector2.Zero);
        for (int half = 0; half < Sides.Length; half++)
        {
            Put(d.Names[half], pics.PlaceAt(d.Path, Sides[half], frame));
            if ((what & Marks.Names) == 0) continue;
            d.Names[half].Clear();
            var names = (i == NativePad.Modifiers - 1 ? LastNames : FirstNames)[half];
            var texts = pics.Get(d.Path + "/" + Sides[half]).Texts;
            for (int n = 0; n < names.Length; n++)
                if (names[n] >= 0 && names[n] < pad.Names.Count && texts.Find(t => t.Name == Numbered("m_desc", n)) is { } text)
                    DrawText(d.Names[half], text, pad.Names[names[n]] ?? "", Vector2.Zero);
        }
    }
}
