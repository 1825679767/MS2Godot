using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// A group chat's window drawn natively: the picture of <see cref="GroupChatWindowHost"/>'s window (<see cref="NativeWindowCanvas"/>).
/// The boxes are pictures of the movie stretched through their own grids; the messages are drawn from those in sight only, cut
/// at the list's room.
/// </summary>
public sealed partial class GroupChatCanvas : NativeWindowCanvas
{
    public const string Movie = "uigroupmessenger";

    const string Dialog = "groupmessenger_dialog", Input = "groupmessenger_input_text", Thumb10 = "groupmessenger_thumb";
    const string Balloon = "groupmessenger_msgballoon", Message = "groupmessenger_component_renderer", User = "groupmessenger_renderer_user";
    const string Close = "groupmessenger_btn_close", List = "groupmessenger_btn_grouplist", Minimize = "groupmessenger_btn_minimize";
    const string Config = "groupmessenger_btn_config", Resize = "groupmessenger_btn_resize", Invite = "groupmessenger_btn_invite", Emoticon = "groupmessenger_btn_chat_emoticon";
    const string Preview = "groupmessenger_chat_emoticon_preview", Favorite = "groupmessenger_chat_emoticon_preview_favorite_button", Push = "groupmessenger_btn_push_chat_emoticon";
    static readonly string[] Buttons = { Close, List, Minimize, Config, Resize, Emoticon, Push, Thumb10 }, States = { "up", "over", "down" };

    const int StateStep = 10, OtherFrame = 10, MineFrame = 20, MembersOpen = 10, InputFocused = 40, FavoriteOn = 40;
    const double LateStep = 0.5;
    const float LineAlpha = 0.7f, LineWidth = 223;   // the darkness of a line between two members; the head's is full

    static readonly StringName NodeName = "GroupChatCanvas";
    static readonly Func<string, string, bool> Unnamed = (name, _) => string.IsNullOrEmpty(name);
    // where a profile picture lies in its ground, and how large it is
    static readonly Rect2 IconPlace = new(2, 2, 40, 40), UserIconPlace = new(8, 7, 36, 36);
    // a member's row is stretched to the list's width, which moves its texts
    static readonly Vector2 UserTextShift = new(1.2f, 0);
    // the shade over a member who is away is a plain filled shape, which is no picture; the portrait below it is darker still
    static readonly Rect2 AwayRect = new(0, 1, LineWidth, 46);
    static readonly Color AwayShade = new(0, 0, 0, 0.2f), AwayPortrait = new(0.625f, 0.625f, 0.625f);

    readonly GroupChatWindow win;
    readonly Func<HtmlImage, TextNode.ImageBox> box;

    DrawLayer frame, log, scroll, buttons, inviteLight, members, input, preview, previewImage;
    Part invite;
    NativeFieldView field;
    PictureText groupName, userCount, inputText, senderName, memberName, memberJob, inviteText;
    readonly PictureText[] talkText = new PictureText[2];   // a notice's, a message's
    readonly PaintStyle[] talkStyle = new PaintStyle[2];
    double lateTime;
    bool imageLate, logLate, membersLate, inputLit;

    public GroupChatCanvas(GroupChatWindowHost host, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(Movie, host, host.Window, assets, art, image, missing)
    {
        Name = NodeName;
        win = host.Window;
        string home = pics.MovieOf(Dialog);
        box = im => TextNode.BoxOf(this.assets, home, Movie, im);
    }

    /// <summary>What the window shows at its first size, flattened on the worker that prepares the art.</summary>
    public static void Ask(NativePictures pics)
    {
        pics.Fitted(Dialog, "m_panel1", 0, new Vector2((float)GroupChatWindow.BaseWidth, (float)GroupChatWindow.BaseHeight));
        foreach (string symbol in Buttons)
            for (int state = 0; state < 3; state++) pics.Part(symbol, "ground", Unnamed, state * StateStep, Transform2D.Identity);
        foreach (string state in States)
        {
            var (first, end) = pics.State(Invite, state);
            for (int f = first; f <= end; f++) { pics.Part(Invite, "ground", Unnamed, f, Transform2D.Identity); pics.Get(Invite, f); }
        }
        pics.Part(Input, "ground", Unnamed, 0, Transform2D.Identity);
        pics.Part(Input, "ground", Unnamed, InputFocused, Transform2D.Identity);
        foreach (int f in new[] { 0, OtherFrame, MineFrame }) pics.Get(Balloon, f);
        pics.Part(Message, "ground", Unnamed, OtherFrame, Transform2D.Identity);
        pics.Part(User, "ground", static (n, _) => n == "m_background", 0, Transform2D.Identity);
        pics.Part(Preview, "box", Unnamed, 0, Transform2D.Identity);
        pics.Get(Favorite);
        pics.Get(Favorite, FavoriteOn);
    }

    // ---- layers, back to front

    protected override void Make()
    {
        groupName = Only(pics, Dialog, "m_groupName").Texts[0];
        userCount = Only(pics, Dialog, "m_userCount").Texts[0];
        inputText = Only(pics, Input, "textField").Texts[0];
        senderName = pics.Part(Message, "m_name", static (n, _) => n == "m_name", OtherFrame, Transform2D.Identity).Texts[0];
        memberName = Only(pics, User, "m_characterName").Texts[0];
        memberJob = Only(pics, User, "m_levelAndJobName").Texts[0];
        inviteText = pics.Get(Invite).Texts[0];
        for (int i = 0; i < talkText.Length; i++) talkText[i] = pics.Get(Balloon, i * StateStep).Texts[0];

        frame = NewLayer();
        log = NewLayer();
        scroll = NewLayer();
        input = NewLayer();
        buttons = NewLayer();
        invite = NewPart(Invite, 0, DrawInvite);
        inviteLight = NewLayer(true);
        members = NewLayer();
        field = new NativeFieldView(this, NewLayer().Id, 0, text, win.Field);
        preview = NewLayer();
        previewImage = NewLayer();
    }

    protected override void Fill()
    {
        var dirty = win.TakeDirty();
        if (dirty == GroupDirty.All) dirty |= Styles();
        if ((dirty & GroupDirty.Frame) != 0) DrawFrame();
        if ((dirty & GroupDirty.Log) != 0) DrawLog();
        if ((dirty & (GroupDirty.Scroll | GroupDirty.Log)) != 0) DrawScroll();
        if ((dirty & (GroupDirty.Buttons | GroupDirty.Frame)) != 0) { DrawButtons(); DrawInput(); }
        if ((dirty & (GroupDirty.Members | GroupDirty.Frame)) != 0) DrawMembers();
        if ((dirty & GroupDirty.Preview) != 0) DrawPreview();
    }

    /// <summary>Everything is drawn again: also what the text's size and font place.</summary>
    GroupDirty Styles()
    {
        for (int i = 0; i < talkStyle.Length; i++) talkStyle[i] = StyleOf(talkText[i]);
        win.Log.LayWith(Lay);
        var style = StyleOf(inputText);
        field.Place(style, R(win.FieldRect), assets.LineRatios(style.FontClass).Height * style.Size);
        field.Again();
        return win.TakeDirty();
    }

    /// <summary>A message's text and the size its field has.</summary>
    LaidTalk Lay(string html, double room)
    {
        var laid = text.Rich(talkStyle[room == GroupTalkLog.NoticeRoom ? 0 : 1], html, (float)room, box);
        return new LaidTalk(laid, laid.Width + GroupTalkLog.FieldPad, laid.Height + 5);
    }

    static Rect2 R(in ChatRect r) => new((float)r.X, (float)r.Y, (float)r.W, (float)r.H);
    static Vector2 At(in ChatRect r) => new((float)r.X, (float)r.Y);
    static Vector2 Size(in ChatRect r) => new((float)r.W, (float)r.H);

    int Frame(GroupPart part, int index = 0) => win.StateOf(part, index) * StateStep;
    NativePicture Ground(string symbol, int at) => pics.Part(symbol, "ground", Unnamed, at, Transform2D.Identity);

    // a box of the dialog as large as its place
    void Box(DrawLayer l, string child, in ChatRect r, int at = 0) => DrawPicture(l, pics.Fitted(Dialog, child, at, Size(r)), At(r));

    void Line(DrawLayer l, in ChatRect r, float alpha = 1)
    {
        var line = pics.Fitted(User, "m_splitLine", 0, Size(r));
        // the darkness replaces the one the picture is placed with
        float own = line.Quads.Count > 0 && line.Quads[0].Mul.A > 0 ? line.Quads[0].Mul.A : 1;
        line.Draw(l.Id, At(r), new Color(1, 1, 1, alpha / own));
    }

    // ---- the window

    void DrawFrame()
    {
        frame.Clear();
        Box(frame, "m_panel1", win.Panel);
        Box(frame, "m_panel2", win.Paper);
        // the line runs on over the ground of the members
        if (win.Header.Members) Box(frame, "m_panel3", win.MemberGround, MembersOpen);
        Line(frame, win.SplitLine);
        DrawWrapped(frame, groupName with { Rect = R(win.NameRect) }, win.Header.Name, Vector2.Zero);
        DrawText(frame, userCount with { Rect = R(win.CountRect) }, win.Header.UserCount, Vector2.Zero);
        Box(frame, "m_scrollbg1", win.ScrollGround);
        if (!win.Header.Members) return;
        Box(frame, "m_scrollbg2", win.MemberScrollGround, MembersOpen);
        Box(frame, "m_splitLine", win.MemberLine, MembersOpen);
    }

    void DrawButtons()
    {
        buttons.Clear();
        Button(Resize, GroupPart.Resize, win.ResizeRect);
        Button(Close, GroupPart.Close, win.CloseRect);
        Button(List, GroupPart.List, win.ListButtonRect);
        Button(Minimize, GroupPart.Minimize, win.MinimizeRect);
        if (win.EmoticonOffered) Button(Emoticon, GroupPart.Emoticon, win.EmoticonRect);
        if (!win.Header.Members) { Hide(invite); inviteLight.Clear(); return; }
        Button(Config, GroupPart.Config, win.ConfigRect);
        Show(invite, States[win.StateOf(GroupPart.Invite)]);
    }

    /// <summary>The invite button: its lit ground comes up over some frames, its caption changes at once.</summary>
    void DrawInvite(Part p)
    {
        var at = At(win.InviteRect);
        var ground = Ground(Invite, p.Frame);
        DrawPicture(p.Layer, ground, at);
        inviteLight.Clear();
        DrawPicture(inviteLight, ground, at, add: true);
        DrawText(p.Layer, pics.Get(Invite, p.Frame).Texts is { Count: > 0 } texts ? texts[0] : inviteText, win.InviteLabel, at);
    }

    void Button(string symbol, GroupPart part, in ChatRect r) => DrawPicture(buttons, Ground(symbol, Frame(part)), At(r));

    void DrawInput()
    {
        input.Clear();
        inputLit = win.InputFocused;
        var r = win.InputRect;
        DrawPicture(input, pics.Stretch(Input, (float)r.W, (float)r.H, "ground", Unnamed, inputLit ? InputFocused : 0), At(r));
    }

    // ---- the messages

    void DrawLog()
    {
        log.Clear();
        logLate = false;
        var list = win.Log;
        if (list.Lay == null || list.Entries.Count == 0) return;
        var r = win.LogRect;
        var cut = log.Cut(R(r));
        double end = list.Offset + list.Room;
        var from = new Vector2((float)r.X, (float)(r.Y - list.Offset));
        for (int i = list.FirstSeen; i < list.Entries.Count && list.Entries[i].Top < end; i++)
        {
            var e = list.Entries[i];
            int kind = e.Notice ? 0 : e.Mine ? 2 : 1;
            if (!e.Notice && !e.Mine)
            {
                var icon = from + At(e.Icon);
                Ground(Message, OtherFrame).Draw(cut, icon);
                logLate |= !DrawIcon(log, cut, icon, IconPlace, e.Line.Icon, Colors.White);
                if (!string.IsNullOrEmpty(e.Line.Name))
                {
                    var style = StyleOf(senderName);
                    var name = text.Rich(style, e.Line.Name, senderName.Rect.Size.X, box);
                    text.Draw(cut, style, name, new Rect2(from + At(e.Name), Size(e.Name)), Vector2.Zero, style.Color, log.Pages);
                }
            }
            if (e.Line.Ground) pics.Fitted(Balloon, "m_background", kind * StateStep, Size(e.Balloon)).Draw(cut, from + At(e.Balloon));
            if (e.Text is RichText line)
            {
                ref readonly var style = ref talkStyle[e.Notice ? 0 : 1];
                text.Draw(cut, style, line, new Rect2(from + At(e.Field), Size(e.Field)), Vector2.Zero, style.Color, log.Pages);
            }
        }
    }

    /// <summary>A profile picture in its ground at a place; false while it is still being fetched.</summary>
    bool DrawIcon(DrawLayer l, Rid into, Vector2 at, in Rect2 place, string path, Color tint)
    {
        if (string.IsNullOrEmpty(path)) return true;
        if (image(path) is not { } picture) return false;
        RenderingServer.CanvasItemAddTextureRect(into, new Rect2(at + place.Position, place.Size), picture.GetRid(), modulate: tint);
        l.Pages.Add(picture);
        return true;
    }

    void DrawScroll()
    {
        scroll.Clear();
        ThumbOf(win.Log.Scroll, win.ScrollGround, GroupPart.ScrollThumb);
        if (win.Header.Members) ThumbOf(win.MemberScroll, win.MemberScrollGround, GroupPart.MemberThumb);
    }

    void ThumbOf(ListScroll bar, in ChatRect ground, GroupPart part)
    {
        if (bar.Last > 0) DrawPicture(scroll, Ground(Thumb10, Frame(part)), new Vector2((float)ground.X + 4, (float)bar.ThumbY));
    }

    // ---- the members

    void DrawMembers()
    {
        members.Clear();
        membersLate = false;
        if (!win.Header.Members) return;
        var ground = pics.Part(User, "ground", static (n, _) => n == "m_background", 0, Transform2D.Identity);
        for (int i = win.MemberScroll.First; i < win.MemberEnd; i++)
        {
            var row = win.Members[i];
            var r = win.MemberRect(i);
            var at = At(r);
            Line(members, new ChatRect(r.X, r.Y, LineWidth, 2), LineAlpha);
            DrawPicture(members, ground, at);
            membersLate |= !DrawIcon(members, members.Id, at, UserIconPlace, row.Icon, row.Joined ? Colors.White : AwayPortrait);
            DrawText(members, memberName, row.Name, at + UserTextShift);
            DrawText(members, memberJob, row.LevelAndJob, at + UserTextShift);
            if (!row.Joined) RenderingServer.CanvasItemAddRect(members.Id, new Rect2(at + AwayRect.Position, AwayRect.Size), AwayShade);
        }
    }

    // ---- the emoticon that is about to be sent

    void DrawPreview()
    {
        preview.Clear();
        previewImage.Clear();
        imageLate = false;
        if (!win.EmoticonPreviewOpen) return;
        DrawPicture(preview, pics.Part(Preview, "box", Unnamed, 0, Transform2D.Identity), At(win.PreviewRect));
        DrawPicture(preview, pics.Get(Favorite, win.Emoticon.Favorite ? FavoriteOn : 0), At(win.PreviewFavorite));
        // its shape lies 3 units inside the symbol
        DrawPicture(preview, Ground(Push, Frame(GroupPart.PreviewPush)), At(win.PreviewPush) - new Vector2(3, 3));
        DrawPreviewImage();
    }

    void DrawPreviewImage()
    {
        if (win.Emoticon.ImagePath is not { Length: > 0 } path) return;
        var icon = image(path);
        imageLate = icon == null;
        if (imageLate) return;
        RenderingServer.CanvasItemAddTextureRect(previewImage.Id, R(win.PreviewImage), icon.GetRid());
        previewImage.Pages.Add(icon);
    }

    // ---- every frame

    protected override bool Moves => true;      // the caret, and what the input method composes

    protected override void Move(double delta)
    {
        field.Frame(delta);
        if (inputLit != win.InputFocused) DrawInput();
        if (!(imageLate || logLate || membersLate) || (lateTime += delta) < LateStep) return;
        lateTime = 0;
        if (imageLate) DrawPreviewImage();
        if (logLate) DrawLog();
        if (membersLate) DrawMembers();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationPredelete) { field?.Free(); field = null; }
        base._Notification(what);
    }

    /// <summary>The window's place for its field, for the checks.</summary>
    public NativeFieldView FieldView => this.field;
}
