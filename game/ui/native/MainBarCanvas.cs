using System.Globalization;
using Godot;
using Ms2.Ui.Hud;
using Marks = Ms2.Ui.Hud.NativeBarControls.Marks;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The main bar's buttons and the number of its page, drawn by the engine: the two that fold the rows and the page's two. Each state
/// of a button is one still picture, so a button is drawn again only when its state changes.
/// </summary>
public sealed partial class MainBarCanvas : NativeWindowCanvas
{
    const string List = NativeBarSlots.KeyList, PageClip = List + "/m_page", Number = "m_pageNum";
    /// <summary>A button's states are ten frames apart.</summary>
    const int StateFrames = 10;

    readonly NativeBarControls state;
    (NativeBarControls.Button Button, string Path, Marks Mark, DrawLayer Layer)[] buttons;
    DrawLayer number;

    public MainBarCanvas(NativeBarControls state, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(MainInfoCanvas.Movie, null, state, assets, art, image, missing)
    {
        this.state = state;
        Name = "MainBarButtons";
    }

    static readonly string[] Paths = { List + "/m_skillExpansion/m_toggle", List + "/m_commonExpansion/m_toggle", PageClip + "/m_prev", PageClip + "/m_next" };

    /// <summary>The pictures of the whole bar: they lie in one movie and are made together.</summary>
    public static void AskBar(NativePictures pics)
    {
        MainInfoCanvas.Ask(pics);
        SlotRow.Ask(pics);
        Ask(pics);
        PadCanvas.Ask(pics);
    }

    /// <summary>Has the pictures made ready beside the load.</summary>
    public static void Ask(NativePictures pics)
    {
        foreach (string path in Paths)
            for (int f = 0, n = pics.Timeline(path).Frames; f < n; f += StateFrames) pics.Get(path, f);
        PageText(pics);
    }

    static NativePicture PageText(NativePictures pics) => pics.Part(PageClip, "number", (name, _) => name == Number, 0, Transform2D.Identity);

    protected override void Make()
    {
        buttons = new[]
        {
            (state.Skills, Paths[0], Marks.Skills, NewLayer()), (state.Common, Paths[1], Marks.Common, NewLayer()),
            (state.Previous, Paths[2], Marks.Previous, NewLayer()), (state.Next, Paths[3], Marks.Next, NewLayer()),
        };
        number = NewLayer();
    }

    protected override void Fill()
    {
        var what = state.TakeMarks();
        foreach (var b in buttons)
        {
            if ((what & Marks.Places) != 0) Put(b.Layer, b.Button.Place);
            if ((what & b.Mark) == 0) continue;
            b.Layer.Clear();
            DrawPicture(b.Layer, pics.Get(b.Path, b.Button.Frame), Vector2.Zero);
        }
        if ((what & Marks.Places) != 0) Put(number, state.NumberPlace);
        if ((what & Marks.Number) != 0)
        {
            number.Clear();
            DrawText(number, PageText(pics).Texts[0], state.Page.ToString(CultureInfo.InvariantCulture), Vector2.Zero);
        }
        state.Drawn();
    }
}
