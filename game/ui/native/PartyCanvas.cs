using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The party's frames, drawn from <see cref="NativeParty"/>. Each member has items of its own: a row that comes or goes only moves
/// and fades its root, a hit only sets how much of the drawn HP bar shows, and the sleeper's letters are played by the renderer.
/// The pictures, their places and the text formats come from the player's own movie files.
/// </summary>
public sealed partial class PartyCanvas : NativeWindowCanvas
{
    public const string Movie = "uipartydialog";

    const string RowClip = "party_ani_member", Member = "party_entity_member", Popup = "party_dialog_popup", JobIcon = "export_job_icon_dps_meter",
        Back = "m_bg", Hp = "m_hp", Medal = "m_jobicon", Back2 = "m_returnIcon", CameraIcon = "m_camera", Tomb = "m_tombIcon", Chief = "m_chief",
        Sleep = "m_sleepIcon", Ready = "m_readyState", Offline = "m_offline", DungeonName = "m_dungeonName", Vote = "m_partyVote",
        PlainButton = "export_btn_type_d_b", YesButton = "export_btn_type_b_148", NoButton = "export_btn_type_a_156";
    /// <summary>The movie sets the width of the HP bar's mask: from here on, this much for a full bar, never less than a pixel.</summary>
    const float HpX = 35, HpY = 0, HpWidth = 209, HpHigh = 36, HpLeast = 1;
    /// <summary>The movie puts the job's icon here on the medal.</summary>
    const float JobX = 5, JobY = 6;
    /// <summary>What the movie shows of a member on another map.</summary>
    const float ElsewhereAlpha = 0.25f;
    const double PlainWidth = 70, PlainHeight = 31, NoWidth = 156, NoHeight = 42;
    static readonly Rect2 NoText = new(3, 8.9f, 142, 0);
    /// <summary>The medals' levels; below the first one the plain medal.</summary>
    const int FirstMedal = 50, LastMedal = 90;

    static readonly StringName NodeName = "PartyFrames";
    static readonly string[] States = { "up", "over", "down" }, SelectedStates = { "selected_up", "selected_over", "selected_down" };

    /// <summary>A member's items. A free one waits for the next member.</summary>
    sealed class Look
    {
        public NativeParty.Row Row;
        public DrawLayer Root, Back, Hp, Front, Sleep;
        public Rid HpCut;
        public Part Camera;
        public bool Sleeps;
        public BarLook Bar;
    }

    readonly NativeParty party;
    readonly List<Look> looks = new();
    readonly (Transform2D Place, float Alpha)[] steps = new (Transform2D, float)[NativeParty.HideEnd];
    readonly Part[] buttons = new Part[4];
    Part yes, no;
    DrawLayer below;
    NativeSweep sleep;
    Vector2 sleepAt;
    PictureText nameText, levelText, channelText;

    public PartyCanvas(NativeParty party, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(Movie, null, party, assets, art, image, missing)
    {
        this.party = party;
        Name = NodeName;
    }

    /// <summary>The pictures of every state, flattened before the party is drawn.</summary>
    public static void Ask(NativePictures pics)
    {
        foreach (string part in new[] { Back, Back2, Chief, Offline }) Only(pics, Member, part);
        Bar(pics);
        Texts(pics);
        SleepOf(pics);
        foreach (var label in pics.Timeline(Member + "/" + Medal).Labels.Keys) MedalFor(pics, label);
        foreach (string clip in new[] { Tomb, Ready })
            foreach (var label in pics.Timeline(Member + "/" + clip).Labels.Keys) Labelled(pics, clip, label);
        foreach (int frame in pics.Timeline(JobIcon).Labels.Values) pics.Get(JobIcon, frame);
        Rests(pics, Member + "/" + CameraIcon, f => CameraFace(pics, f));
        Rests(pics, PlainButton, f => { PlainFace(pics, f); pics.Get(PlainButton, f); });
        Rests(pics, YesButton);
        Rests(pics, NoButton, f => NoFace(pics, f));
        pics.Get(Popup + "/" + DungeonName, 0);
        VotePage(pics);
    }

    // ---- the pictures

    static Vector2 At(double x, double y) => new((float)x, (float)y);
    static Transform2D Scaled(double x, double y) => new(new Vector2((float)x, 0), new Vector2(0, (float)y), Vector2.Zero);

    static NativePicture Texts(NativePictures pics) => pics.Part(Member, "texts", static (n, _) => n is "m_name" or "m_level" or "m_ch", 0, Transform2D.Identity);

    /// <summary>The vote's page without its two buttons, which are parts of their own and go once the player has voted.</summary>
    static NativePicture VotePage(NativePictures pics) =>
        pics.Part(Popup + "/" + Vote, "page", static (n, _) => n is not ("m_yesButton" or "m_noButton"), 0, Transform2D.Identity);

    /// <summary>The whole HP bar: neither its mask nor the light of a loss, which the client never plays here.</summary>
    static NativePicture Bar(NativePictures pics) =>
        pics.Part(Member + "/" + Hp, "bar", static (n, _) => string.IsNullOrEmpty(n), 0, pics.TransformOf(Member, Hp) ?? Transform2D.Identity);

    /// <summary>A clip of the member's at one of its labels, where it stands.</summary>
    static NativePicture Labelled(NativePictures pics, string clip, string label)
    {
        string path = Member + "/" + clip;
        return pics.Get(path, pics.FrameOf(path, label), pics.TransformOf(Member, clip) ?? Transform2D.Identity);
    }

    /// <summary>The level's medal without the job icon that stands in the clip.</summary>
    static NativePicture MedalFor(NativePictures pics, string label)
    {
        string path = Member + "/" + Medal;
        return pics.Part(path, "medal", static (n, _) => string.IsNullOrEmpty(n), pics.FrameOf(path, label), pics.TransformOf(Member, Medal) ?? Transform2D.Identity);
    }

    static NativePicture CameraFace(NativePictures pics, int frame) =>
        pics.Get(Member + "/" + CameraIcon, frame, pics.TransformOf(Member, CameraIcon) ?? Transform2D.Identity);

    static NativePicture PlainFace(NativePictures pics, int frame, double wide = NativeParty.ButtonWidth, double high = NativeParty.ButtonHeight) =>
        pics.Get(PlainButton, frame, Scaled(wide / PlainWidth, high / PlainHeight));

    static NativePicture NoFace(NativePictures pics, int frame) =>
        pics.Get(NoButton, frame, Scaled(NativeParty.AnswerWidth / NoWidth, NativeParty.AnswerHeight / NoHeight));

    static NativeSweep SleepOf(NativePictures pics) => pics.Sweep(Member + "/" + Sleep);

    PictureText Field(NativePicture p, string name)
    {
        foreach (var t in p.Texts) if (t.Name == name) return t;
        pics.Fail("no text field " + name);
        return null;
    }

    // ---- drawing

    protected override void Make()
    {
        for (int i = 0; i < steps.Length; i++)
            steps[i] = (pics.TransformAt(RowClip, "object", i) ?? Transform2D.Identity, pics.ColorAt(RowClip, "object", i)?.A ?? 1);
        var texts = Texts(pics);
        (nameText, levelText, channelText) = (Field(texts, "m_name"), Field(texts, "m_level"), Field(texts, "m_ch"));
        sleep = SleepOf(pics);
        sleepAt = pics.PlaceOf(Member, Sleep) ?? Vector2.Zero;
        below = NewLayer();
        for (int i = 0; i < buttons.Length; i++) buttons[i] = NewPart(PlainButton, i, DrawButton);
        (yes, no) = (NewPart(YesButton, 1, DrawAnswer), NewPart(NoButton, 0, DrawAnswer));
    }

    protected override void Fill()
    {
        var what = party.TakeMarks();
        if ((what & NativeParty.Marks.Rows) != 0) FillRows();
        if ((what & NativeParty.Marks.Below) != 0) FillBelow();
        party.Drawn();
    }

    void FillRows()
    {
        foreach (var look in looks)
            if (look.Row != null && !Has(look.Row)) Free(look);
        for (int i = 0; i < party.Rows.Count; i++)
        {
            var row = party.Rows[i];
            var mark = row.TakeMarks();
            if (LookOf(row) is not { } look)
            {
                look = LookOf(null) ?? NewLook();
                look.Row = row;
                RenderingServer.CanvasItemSetVisible(look.Root.Id, true);
                look.Sleeps = false;
                mark = NativeParty.RowMarks.All;
            }
            if (mark != NativeParty.RowMarks.None) Draw(look, row, mark);
        }
    }

    bool Has(NativeParty.Row row)
    {
        for (int i = 0; i < party.Rows.Count; i++) if (ReferenceEquals(party.Rows[i], row)) return true;
        return false;
    }

    Look LookOf(NativeParty.Row row)
    {
        foreach (var l in looks) if (ReferenceEquals(l.Row, row)) return l;
        return null;
    }

    Look NewLook()
    {
        var root = NewLayer();
        var look = new Look { Root = root, Back = NewLayer(root), Hp = NewLayer(root), Front = NewLayer(root), Sleep = NewLayer(root) };
        look.Camera = NewPart(Member + "/" + CameraIcon, looks.Count, DrawCamera, NewLayer(root));
        looks.Add(look);
        DrawPicture(look.Back, Only(pics, Member, Back), Vector2.Zero);
        look.HpCut = look.Hp.Cut(default);
        var bar = Bar(pics);
        bar.Draw(look.HpCut, Vector2.Zero);
        return look;
    }

    void Free(Look look)
    {
        look.Row = null;
        RenderingServer.CanvasItemSetVisible(look.Root.Id, false);
        look.Front.Clear();
        look.Sleep.Clear();
        look.Sleeps = false;
        Hide(look.Camera);
    }

    void Draw(Look look, NativeParty.Row row, NativeParty.RowMarks mark)
    {
        var m = row.Member;
        var root = look.Root.Id;
        if ((mark & (NativeParty.RowMarks.Place | NativeParty.RowMarks.Body)) != 0)
        {
            var (place, alpha) = steps[Math.Clamp(row.Frame, 1, steps.Length) - 1];
            RenderingServer.CanvasItemSetTransform(root, new Transform2D(place.X, place.Y, place.Origin + At(row.X, row.Y)));
            RenderingServer.CanvasItemSetModulate(root, new Color(1, 1, 1, m.Elsewhere ? alpha * ElsewhereAlpha : alpha));
        }
        if ((mark & NativeParty.RowMarks.Hp) != 0)
        {
            float wide = Math.Max(HpLeast, (float)(HpWidth * m.HpShare));
            RenderingServer.CanvasItemSetCustomRect(look.HpCut, true, new Rect2(HpX, HpY, wide, HpHigh));
            look.Bar?.Hp(wide);
        }
        if ((mark & NativeParty.RowMarks.Body) != 0) DrawAs(look, row);
        if ((mark & NativeParty.RowMarks.Camera) != 0)
        {
            if (m.Observe is 1 or 2) Show(look.Camera, (m.Observe == 2 ? SelectedStates : States)[party.LookOf(row.Camera)]);
            else if (look.Camera.State != null) Hide(look.Camera);
        }
    }

    void DrawBody(Look look, PartyFrameMember m)
    {
        var l = look.Front;
        RenderingServer.CanvasItemSetVisible(look.Hp.Id, !m.Offline);
        l.Clear();
        DrawMedal(l, m);
        DrawText(l, nameText, m.Name, Vector2.Zero);
        DrawText(l, levelText, m.Level.ToString(System.Globalization.CultureInfo.InvariantCulture), Vector2.Zero);
        if (m.Tomb is 1 or 2) DrawPicture(l, TombMark(m), Vector2.Zero);
        if (!m.Offline) DrawText(l, channelText, m.Channel, Vector2.Zero);
        if (m.Chief) DrawPicture(l, Only(pics, Member, Chief), Vector2.Zero);
        if (m.Ready is 1 or 2 or 3) DrawPicture(l, ReadyMark(m), Vector2.Zero);
        if (m.Offline) DrawPicture(l, Only(pics, Member, Offline), Vector2.Zero);
        bool sleeps = m.State == 2;
        if (sleeps == look.Sleeps) return;
        look.Sleeps = sleeps;
        look.Sleep.Clear();
        if (sleeps) sleep.Draw(look.Sleep, sleepAt);
    }

    /// <summary>The level's medal with the job, and the badge of a player who is back.</summary>
    void DrawMedal(DrawLayer l, PartyFrameMember m)
    {
        DrawPicture(l, MedalFor(pics, MedalOf(m.Level)), Vector2.Zero);
        if (JobFrame(m.Job) is >= 0 and var job) DrawPicture(l, pics.Get(JobIcon, job), new Vector2(JobX, JobY));
        if (m.Returned) DrawPicture(l, Only(pics, Member, Back2), Vector2.Zero);
    }

    NativePicture TombMark(PartyFrameMember m) => Labelled(pics, Tomb, m.Tomb == 1 ? "tomb1" : "tomb2");

    NativePicture ReadyMark(PartyFrameMember m) => Labelled(pics, Ready, m.Ready switch { 1 => "notYet", 2 => "yes", _ => "no" });

    static string MedalOf(int level) => level < FirstMedal ? "_0" : Math.Min(level / 10 * 10, LastMedal) switch { 50 => "_50", 60 => "_60", 70 => "_70", 80 => "_80", _ => "_90" };

    int JobFrame(int job) => pics.Timeline(JobIcon).Labels.TryGetValue("_" + job.ToString(System.Globalization.CultureInfo.InvariantCulture), out int f) ? f : 0;

    void DrawCamera(Part p) => DrawPicture(p.Layer, CameraFace(pics, p.Frame), Vector2.Zero);

    // ---- below the rows

    void FillBelow()
    {
        for (int i = 0; i < buttons.Length; i++) Fill(buttons[i], party.Buttons[i]);
        Fill(yes, party.Yes);
        Fill(no, party.No);
        below.Clear();
        var shows = party.Shows;
        if (shows.DungeonName is { } name && party.BelowShown)
        {
            var plate = pics.Get(Popup + "/" + DungeonName, 0);
            var at = At(NativeParty.NameX, party.NameY);
            DrawPicture(below, plate, at);
            DrawText(below, Field(plate, "textField"), name, at);
        }
        if (!shows.VoteShown) return;
        var page = VotePage(pics);
        var to = At(0, party.VoteY);
        DrawPicture(below, page, to);
        foreach (var t in page.Texts)
            switch (t.Name)
            {
                case "m_title": DrawRich(below, t, shows.VoteTitle, to, middle: true); break;
                case "m_yesCount": DrawText(below, t, Count(shows.VoteYes), to); break;
                case "m_noCount": DrawText(below, t, Count(shows.VoteNo), to); break;
                case "m_votedText": if (shows.Voted) DrawText(below, t, assets.Str("$s_party_already_voted"), to); break;
                default: DrawText(below, t, t.Initial, to); break;
            }
    }

    static string Count(int n) => n.ToString(System.Globalization.CultureInfo.InvariantCulture);

    void Fill(Part p, NativeParty.Button b)
    {
        if (b.Shown) Show(p, States[party.LookOf(b)]);
        else if (p.State != null) Hide(p);
    }

    void DrawButton(Part p)
    {
        var b = party.Buttons[p.Index];
        var place = party.PlaceOf(b);
        var at = At(place.X, place.Y);
        DrawPicture(p.Layer, PlainFace(pics, p.Frame, place.W, place.H), at);
        if (Caption(PlainButton, p.Frame, new Rect2(1, 5 + (float)(place.H - NativeParty.ButtonHeight) / 2, (float)place.W - 2, 0)) is not { } t) return;
        DrawText(p.Layer, t, assets.Str(b.Which switch
        {
            PartyButtons.Recall => "$s_party_recall_button",
            PartyButtons.EnterDungeon => "$s_party_enterDungeon_button",
            PartyButtons.CreateClub => "$s_party_createclub_button",
            _ => "$s_party_giveUpDungeon_button",
        }), at);
    }

    /// <summary>The text of a stretched button, which is not stretched itself; it goes down with the button.</summary>
    PictureText Caption(string button, int frame, Rect2 place)
    {
        var up = Field(pics.Get(button, pics.FrameOf(button, "up")), "textField");
        var t = Field(pics.Get(button, frame), "textField");
        if (t == null || up == null) return null;
        place.Position += t.Rect.Position - up.Rect.Position;
        return t with { Rect = new Rect2(place.Position, new Vector2(place.Size.X, t.Rect.Size.Y)), Scale = Vector2.One };
    }

    void DrawAnswer(Part p)
    {
        bool approve = p.Index == 1;
        var place = party.PlaceOf(approve ? party.Yes : party.No);
        var face = approve ? pics.Get(YesButton, p.Frame) : NoFace(pics, p.Frame);
        DrawPicture(p.Layer, face, At(place.X, place.Y));
        var t = approve ? Field(face, "textField") : Caption(NoButton, p.Frame, NoText);
        if (t != null) DrawText(p.Layer, t, assets.Str(approve ? "$s_party_vote_approve" : "$s_party_vote_reject"), At(place.X, place.Y));
    }
}
