using System.Text.Json.Nodes;
using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>The small friend window drawn natively: the picture of <see cref="CommunityQueryWindowHost"/>'s window. The two texts are
/// the runtime's own fields.</summary>
public sealed partial class CommunityQueryCanvas : NativeWindowCanvas
{
    public const string Movie = "uicommunityquerydialog";

    const string Dialog = "buddy_dialog_msgbox", Button = "export_btn_type_a", Outer = "export_bg_06", Inner = "export_bg_goods";
    const string NameChild = "m_inputID", MemoChild = "m_inputMemo", NameBox = "export_input_name", MemoBox = "export_input_text";
    const float NameRoom = 28;      // the highest line of the name's box
    static readonly string[] States = { "up", "over", "down", "disabled" };
    static readonly Color HintColor = Color.Color8(0xaa, 0xaa, 0xaa);

    readonly CommunityQueryWindowHost host;
    readonly CommunityQueryWindow win;
    PictureText titleText, warningText, nameText, memoText;
    DrawLayer back, boxes, boxLight, words;
    Part ok, cancel;

    public CommunityQueryCanvas(CommunityQueryWindowHost host, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(Movie, host, host.Window, assets, art, image, missing) => (this.host, win) = (host, host.Window);

    /// <summary>What the window shows, flattened on the worker that prepares the art.</summary>
    public static void Ask(NativePictures pics)
    {
        pics.Part(Dialog, "ground", Unnamed, 0, Transform2D.Identity);
        pics.Stretch(Outer, 358, 280);
        pics.Stretch(Inner, 344, 177);
        Only(pics, Dialog, "m_title");
        foreach (var (child, symbol) in new[] { (NameChild, NameBox), (MemoChild, MemoBox) })
        {
            var place = pics.TransformOf(Dialog, child) ?? Transform2D.Identity;
            foreach (string state in new[] { "default", "over", "focused", "disabled" }) pics.Get(symbol, pics.State(symbol, state).End, place);
        }
        Warning(pics);
        Rests(pics, Button);
    }

    static readonly Func<string, string, bool> Unnamed = static (n, _) => string.IsNullOrEmpty(n);

    // the question that blocks a player is the one with a warning
    static NativePicture Warning(NativePictures pics) => pics.Part(Dialog, "m_errormsg", static (n, _) => n == "m_errormsg", pics.FrameOf(Dialog, "addBan"), Transform2D.Identity);

    PictureText TextOf(string child, NativePicture p)
    {
        if (p.Texts.Count > 0) return p.Texts[0];
        pics.Fail("no text in " + child);
        return new PictureText(child, new Rect2(0, 0, 1, 1), default, Vector2.One, new PaintStyle(null, null), "");
    }

    protected override void Make()
    {
        (titleText, warningText) = (TextOf("m_title", Only(pics, Dialog, "m_title")), TextOf("m_errormsg", Warning(pics)));
        (nameText, memoText) = (TextOf(NameChild, pics.Get(NameBox)), TextOf(MemoChild, pics.Get(MemoBox)));
        back = NewLayer();
        boxes = NewLayer();
        boxLight = NewLayer(true);
        ok = NewPart(Button, 0, p => DrawButton(p, win.Ok, "$s_buddy_btn_ok"));
        cancel = NewPart(Button, 1, p => DrawButton(p, win.Cancel, "$s_buddy_btn_cancel"));
        words = NewLayer();
        SetTexts();
    }

    float memoLines;

    /// <summary>The fields write as the movie's boxes do, in the size the text option asks for.</summary>
    void SetTexts()
    {
        var (name, memo) = (StyleOf(nameText), StyleOf(memoText));
        float ratio = assets.LineRatios(name.FontClass).Height, nameSize = Math.Min(name.Size, NameRoom / ratio);
        memoLines = 2 * assets.LineRatios(memo.FontClass).Height * memo.Size;
        host.SetTexts(nameSize, ratio * nameSize, memo.Size, 0, name.Shadow ? Shade(name) : null);
    }

    static JsonArray Shade(PaintStyle s) => new(new JsonObject
    {
        ["type"] = "dropShadow", ["color"] = "#" + s.ShadowColor.ToHtml(false), ["blurX"] = (double)s.Blur, ["blurY"] = (double)s.Blur,
        ["angle"] = (double)s.ShadowOffset.Angle(), ["distance"] = (double)s.ShadowOffset.Length(), ["strength"] = (double)s.Strength,
    });

    public override void TextChanged()
    {
        base.TextChanged();
        if (Filled) SetTexts();
    }

    protected override void Fill()
    {
        if (!win.TakeDirty() && Filled) return;
        string warning = win.Model.WarningKey is { } key ? assets.Str(key) : null;
        win.Fit(memoLines, warning == null ? 0 : WrappedHeight(warningText, warning) + 4);
        back.Clear();
        if (win.Extra == 0 && win.Warning == 0) DrawPicture(back, pics.Part(Dialog, "ground", Unnamed, 0, Transform2D.Identity), Vector2.Zero);
        else
            foreach (var (symbol, r) in new[] { (Outer, win.Ground), (Inner, win.Inside) })
                DrawPicture(back, pics.Stretch(symbol, (float)r.W, (float)r.H), new Vector2((float)r.X, (float)r.Y));
        DrawBoxes();
        words.Clear();
        DrawTextWithin(words, titleText, assets.Str(win.Model.TitleKey), Vector2.Zero, titleText.Rect.Size.X - 4);
        if (warning != null)
        {
            var field = new Rect2(warningText.Rect.Position.X, (float)win.WarningY, warningText.Rect.Size.X, (float)win.Warning);
            DrawWrapped(words, warningText with { Rect = field }, warning, Vector2.Zero);
        }
        if (win.Model.NameTyped && win.Focused != CommunityQueryPart.Name && win.Model.Name.Length == 0)
        {
            var f = win.Model.NameField;
            var line = nameText with { Rect = new Rect2((float)f.x, (float)f.y, (float)f.width, (float)f.height), Scale = Vector2.One, Start = Vector2.Zero };
            DrawTextWithin(words, line, assets.Str(win.Model.NameHintKey), Vector2.Zero, line.Rect.Size.X - 4, HintColor, true);
        }
        Show(ok, States[win.StateOf(CommunityQueryPart.Ok)]);
        Show(cancel, States[win.StateOf(CommunityQueryPart.Cancel)]);
    }

    void DrawBoxes()
    {
        boxes.Clear();
        boxLight.Clear();
        // the box with the light comes last: its frames hold for all that follows in the layer
        bool nameLast = win.Focused == CommunityQueryPart.Name;
        if (nameLast) DrawMemoBox();
        DrawBox(NameBox, CommunityQueryPart.Name, pics.TransformOf(Dialog, NameChild) ?? Transform2D.Identity);
        if (!nameLast) DrawMemoBox();
    }

    void DrawMemoBox()
    {
        var place = pics.TransformOf(Dialog, MemoChild) ?? Transform2D.Identity;
        place.Y *= (float)(win.MemoBox.H / CommunityQueryWindow.MemoHeight);
        DrawBox(MemoBox, CommunityQueryPart.Memo, place);
    }

    void DrawBox(string symbol, CommunityQueryPart part, Transform2D place)
    {
        if (win.Focused == part) { DrawPulse(boxes, boxLight, symbol, place, Vector2.Zero); return; }
        string state = part == CommunityQueryPart.Name && !win.Model.NameTyped ? "disabled" : win.Hover == part ? "over" : "default";
        DrawPicture(boxes, pics.Get(symbol, pics.State(symbol, state).End, place), Vector2.Zero);
    }

    void DrawButton(Part p, in ChatRect r, string label)
    {
        var picture = pics.Get(Button, p.Frame);
        var at = new Vector2((float)r.X, (float)r.Y);
        DrawPicture(p.Layer, picture, at);
        if (picture.Texts.Count == 0) { pics.Fail("no text in " + Button); return; }
        var t = picture.Texts[0];
        DrawTextWithin(p.Layer, LargeText ? Beside(t, 0, r.H) : t, assets.Str(label), at, t.Rect.Size.X - 4);
    }
}
