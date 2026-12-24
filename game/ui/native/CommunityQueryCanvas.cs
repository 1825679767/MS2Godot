using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>The small friend window drawn natively: the picture of <see cref="CommunityQueryWindowHost"/>'s window.</summary>
public sealed partial class CommunityQueryCanvas : NativeWindowCanvas
{
    public const string Movie = "uicommunityquerydialog";

    const string Dialog = "buddy_dialog_msgbox", Button = "export_btn_type_a";
    static readonly string[] States = { "up", "over", "down", "disabled" };

    readonly CommunityQueryWindow win;
    PictureText titleText, warningText, nameText, memoText;
    DrawLayer back, words;
    Part ok, cancel;
    NativeFieldView nameField, memoField;

    public CommunityQueryCanvas(CommunityQueryWindowHost host, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(Movie, host, host.Window, assets, art, image, missing) => win = host.Window;

    /// <summary>What the window shows, flattened on the worker that prepares the art.</summary>
    public static void Ask(NativePictures pics)
    {
        pics.Part(Dialog, "ground", Unnamed, 0, Transform2D.Identity);
        foreach (string child in new[] { "m_title", "m_inputID", "m_inputMemo" }) Only(pics, Dialog, child);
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

    PictureText TextOf(string child) => TextOf(child, Only(pics, Dialog, child));

    protected override void Make()
    {
        (titleText, warningText, nameText, memoText) = (TextOf("m_title"), TextOf("m_errormsg", Warning(pics)), TextOf("m_inputID"), TextOf("m_inputMemo"));
        back = NewLayer();
        ok = NewPart(Button, 0, p => DrawButton(p, CommunityQueryWindow.Ok, "$s_buddy_btn_ok"));
        cancel = NewPart(Button, 1, p => DrawButton(p, CommunityQueryWindow.Cancel, "$s_buddy_btn_cancel"));
        words = NewLayer();
        nameField = new NativeFieldView(this, NewLayer().Id, 0, text, win.Model.NameField);
        memoField = new NativeFieldView(this, NewLayer().Id, 0, text, win.Model.MemoField);
    }

    protected override void Fill()
    {
        if (!win.TakeDirty() && Filled) return;
        back.Clear();
        DrawPicture(back, pics.Part(Dialog, "ground", Unnamed, 0, Transform2D.Identity), Vector2.Zero);
        DrawPicture(back, Only(pics, Dialog, "m_inputID"), Vector2.Zero);
        DrawPicture(back, Only(pics, Dialog, "m_inputMemo"), Vector2.Zero);
        words.Clear();
        DrawTextWithin(words, titleText, assets.Str(win.Model.TitleKey), Vector2.Zero, titleText.Rect.Size.X - 4);
        if (win.Model.WarningKey is { } warning) DrawWrapped(words, warningText, assets.Str(warning), Vector2.Zero);
        Show(ok, States[win.StateOf(CommunityQueryPart.Ok)]);
        Show(cancel, States[win.StateOf(CommunityQueryPart.Cancel)]);
        Place(nameField, nameText, CommunityQueryWindow.NameBox, assets.Str(win.Model.NameHintKey));
        Place(memoField, memoText, CommunityQueryWindow.MemoBox, "");
    }

    void Place(NativeFieldView view, PictureText t, in ChatRect box, string hint)
    {
        var style = StyleOf(t);
        var r = CommunityQueryWindow.LineOf(box);
        view.Place(style, new Rect2((float)r.X, (float)r.Y, (float)r.W, (float)r.H), assets.LineRatios(style.FontClass).Height * style.Size);
        view.Hint(hint, new Color(style.Color, 0.5f));
        view.Again();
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

    protected override bool Moves => true;      // the carets, and what the input method composes

    protected override void Move(double delta)
    {
        nameField.Frame(delta);
        memoField.Frame(delta);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationPredelete) { nameField?.Free(); memoField?.Free(); nameField = memoField = null; }
        base._Notification(what);
    }
}
