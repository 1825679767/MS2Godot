using System.Globalization;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// The skill window drawn natively: the picture of <see cref="SkillWindowHost"/>'s window (<see cref="NativeWindowCanvas"/>).
/// </summary>
public sealed partial class SkillCanvas : NativeWindowCanvas
{
    /// <summary>The movie the pictures come from: the window with the rank 2 tree.</summary>
    public const string Movie = "uiskillbooktreedialog_jobchange01";

    const string Fla = "UISkillBookTreeDialog_jobchange01_fla.";
    const string Dialog = "skillbooktree_dialog", Slot = "skillbooktree_dialog_skillslot", Exit = "export_btn_exit";
    const string Minus = "skillbooktree_dialog_minus_button", Plus = "skillbooktree_dialog_plus_button";
    const string TabButton = "skillbooktree_dialog_tabButton", AddButton = "skillbooktree_dialog_addButton", Lapenshard = "skillbooktree_dialog_lapenshardbtn";
    const string Body = Fla + "skillbooktree_dialog_body_2", Rank2 = Body + "/job1", JobIcon = Fla + "jobicon_skilltree_4", JobBack = Fla + "bg_job_bg_6";
    const string Points = Fla + "SkillPoint_12", Line = Fla + "skilltree_line_14", Level = Fla + "currentSkillLevel_34";
    const string BurstPassive = Fla + "efc_skillpassive_43", BurstActive = Fla + "efc_skillactive_47", Highlight = Fla + "skill_slot_highlight_2_48";
    const string New = Slot + "/m_effectNew";
    /// <summary>The new skill's badge, which the slot places by its file name.</summary>
    const string NewIcon = "icon_new.png";
    static readonly string[] RankButtons = { "skillbooktree_dialog_subjobbtn0", "skillbooktree_dialog_subjobbtn1" };

    static readonly string[] RankTexts = { "$s_skillbook_subjob_0", "$s_skillbook_subjob_1" };
    static readonly string[] PointTexts = { "$s_skillbook_remain_point", "$s_skillbook_remain_point_subjob_1" };
    static readonly string[][] LevelTexts =
    {
        new[] { "$s_skillbook_level_1", "$s_skillbook_level_10", "$s_skillbook_level_20", "$s_skillbook_level_30", "$s_skillbook_level_40", "$s_skillbook_level_50" },
        new[] { "$s_skillbook_level_60", "$s_skillbook_level_62", "$s_skillbook_level_64", "$s_skillbook_level_66", "$s_skillbook_level_68", "$s_skillbook_level_70" },
    };

    /// <summary>More skills than a rank's tree of either data set has.</summary>
    const int MaxSkills = 32;
    const int MaxBursts = 8, BurstFrames = 80, GlowFrames = 380;

    static readonly StringName NodeName = "SkillCanvas";
    const float LightY = 13;
    static readonly Vector2 BodyAt = new(222, 94), LineAt = new(277, 114), BurstAt = new(-6, -5), NewAt = new(26, 30), NewIconAt = new(-6, 8), HighlightAt = new(36.25f, 43.1f);
    static readonly Vector2 LevelAt = new(14, 84.25f);
    /// <summary>The buttons under the tree are a little higher than their symbols.</summary>
    const float Tall = 1.008f, WideTab = 1.179f;
    static readonly Transform2D PointsPlace = new(new Vector2(1, 0), new Vector2(0, Tall), new Vector2((float)SkillWindow.PointX, (float)SkillWindow.PointY));

    /// <summary>The light over a skill that took a level.</summary>
    sealed class Burst
    {
        public DrawLayer Normal, Add;
        public string Symbol;
        public uint Skill;
        public int Frame = -1;
        public double Time;
    }

    readonly SkillWindowHost host;
    readonly SkillWindow win;
    readonly Part[] slots = new Part[MaxSkills], prevs = new Part[MaxSkills], nexts = new Part[MaxSkills];
    readonly DrawLayer[] lights = new DrawLayer[MaxSkills];
    readonly uint[] playedSkill = new uint[MaxSkills];
    readonly int[] played = new int[MaxSkills];
    readonly Burst[] bursts = new Burst[MaxBursts];
    readonly Part[] ranks = new Part[2], tabs = new Part[SkillWindow.MaxTabs];
    DrawLayer back, body, glow, points, levels, line, marks, sweep, front;
    Part distribute, reset, apply, currentTab, useTab, lapenshard, addTab, close;
    string jobFrame = "_1";

    /// <summary><paramref name="missing"/> hears once, after the frame, of a picture the player's UI packs do not have.</summary>
    public SkillCanvas(SkillWindowHost host, UiAssets assets, NativeWindowArt art, Func<string, Texture2D> image, Action<string> missing)
        : base(Movie, host, host.Window, assets, art, image, missing)
    {
        (this.host, win) = (host, host.Window);
        Name = NodeName;
    }

    protected override void Make()
    {
        back = NewLayer(); body = NewLayer(); glow = NewLayer(true); points = NewLayer(); levels = NewLayer(); line = NewLayer();
        for (int i = 0; i < MaxSkills; i++)
        {
            slots[i] = NewPart(Slot, i, DrawFace);
            lights[i] = NewLayer(true);
            prevs[i] = NewPart(Minus, i, DrawPrev);
            nexts[i] = NewPart(Plus, i, DrawNext);
        }
        marks = NewLayer();
        for (int i = 0; i < MaxBursts; i++) bursts[i] = new Burst { Normal = NewLayer(), Add = NewLayer(true) };
        distribute = NewPart(ButtonOf(pics, "m_autoDistribute"), 294, DrawButton);
        reset = NewPart(ButtonOf(pics, "m_skillReset"), 400, DrawButton);
        apply = NewPart(ButtonOf(pics, "m_applySkill"), 506, DrawButton);
        currentTab = NewPart(ButtonOf(pics, "m_currentTab"), 825, DrawButton);
        useTab = NewPart(ButtonOf(pics, "m_useCurrentTab"), 825, DrawButton);
        for (int i = 0; i < ranks.Length; i++) ranks[i] = NewPart(RankButtons[i], i, DrawRank);
        lapenshard = NewPart(Lapenshard, 0, DrawLapenshard);
        sweep = NewLayer(true);
        front = NewLayer();
        for (int i = 0; i < tabs.Length; i++) tabs[i] = NewPart(TabButton, i, DrawTab);
        addTab = NewPart(AddButton, 0, DrawAddTab);
        close = NewPart(Exit, 0, DrawClose);
    }

    // ---- states

    string StateOf(SkillWindowHit hit, bool enabled = true) => !enabled ? "disabled" : win.Hover != hit ? "up" : win.Pressed == hit ? "down" : "over";
    string SelectedStateOf(SkillWindowHit hit) => win.Hover != hit ? "selected_up" : win.Pressed == hit ? "selected_down" : "selected_over";

    protected override void Move(double delta)
    {
        foreach (var b in bursts)
        {
            if (b.Frame < 0) continue;
            b.Time += delta;
            int frame = 1 + (int)(b.Time * Fps);
            if (frame == b.Frame) continue;
            int at = frame < BurstFrames ? win.IndexOf(b.Skill) : -1;
            if (at < 0) End(b); else DrawBurst(b, frame, at);
        }
    }

    protected override bool Moves { get { foreach (var b in bursts) if (b.Frame >= 0) return true; return false; } }

    static void End(Burst b)
    {
        b.Normal.Clear(); b.Add.Clear();
        b.Frame = -1;
    }

    void Start(uint skill, bool passive, int at)
    {
        // the skill's own light starts over; else a free one, else the oldest
        var b = bursts[0];
        foreach (var o in bursts)
        {
            if (o.Frame >= 0 && o.Skill == skill) { b = o; break; }
            if (o.Frame < 0 ? b.Frame >= 0 : b.Frame >= 0 && o.Time > b.Time) b = o;
        }
        (b.Skill, b.Symbol, b.Time) = (skill, passive ? BurstPassive : BurstActive, 0);
        DrawBurst(b, 1, at);
    }

    void DrawBurst(Burst b, int frame, int index)
    {
        b.Frame = frame;
        b.Normal.Clear(); b.Add.Clear();
        var at = PlaceOf(index) + BurstAt;
        var pic = pics.Get(b.Symbol, frame, Transform2D.Identity, frame);
        DrawPicture(b.Normal, pic, at);
        DrawPicture(b.Add, pic, at, true);
    }

    // ---- what changed

    protected override void Fill()
    {
        var d = win.TakeDirty();
        ulong changed = win.TakeSkills();
        if (!Filled) DrawBack();
        if (d == SkillDirty.All) DrawFront();
        if ((d & (SkillDirty.Body | SkillDirty.Ranks)) != 0) jobFrame = "_" + win.Job.ToString(CultureInfo.InvariantCulture);
        if ((d & SkillDirty.Body) != 0) DrawBody();
        if ((d & SkillDirty.Points) != 0) DrawPoints();
        if ((d & SkillDirty.Buttons) != 0) DrawButtons();
        if ((d & SkillDirty.Ranks) != 0) DrawRanks();
        if ((d & SkillDirty.Tabs) != 0) DrawTabs();
        if ((d & SkillDirty.Close) != 0) Show(close, StateOf(new(SkillPart.Close)));
        int count = Math.Min(win.Skills.Count, MaxSkills);
        if ((d & SkillDirty.Tree) != 0)
        {
            for (int i = count; i < MaxSkills; i++) HideSkill(i);
            foreach (var b in bursts) if (b.Frame >= 0 && win.IndexOf(b.Skill) < 0) End(b);
        }
        for (int i = 0; i < count; i++) if ((changed & 1UL << i) != 0) DrawSkill(i);
        if (changed != 0 || (d & SkillDirty.Tree) != 0) DrawMarks(count);
    }

    void DrawText(DrawLayer l, NativePicture p, string s, Vector2 at, Color? color = null) { if (p.Texts.Count > 0) DrawText(l, p.Texts[0], s, at, color); }

    // ---- the pictures

    static NativePicture Back(NativePictures pics) =>
        pics.Part(Dialog, "back", static (n, c) => c != Efc && (n == null || !n.StartsWith("m_", StringComparison.Ordinal)), 0, Transform2D.Identity);
    static NativePicture LevelFields(NativePictures pics) =>
        pics.Part(Dialog, "levels", static (n, _) => n != null && n.StartsWith("m_levelText", StringComparison.Ordinal), 0, Transform2D.Identity);
    static NativePicture Base(NativePictures pics, int frame, bool passive) => passive
        ? pics.Part(Slot, "passive", static (n, _) => n is null or "m_passiveBG", frame, Transform2D.Identity)
        : pics.Part(Slot, "base", static (n, _) => n == null, frame, Transform2D.Identity);
    static string ButtonOf(NativePictures pics, string child) => pics.ClassOf(Dialog, child);
    static Transform2D ButtonPlace(bool wide) => new(new Vector2(wide ? WideTab : 1, 0), new Vector2(0, Tall), Vector2.Zero);
    static readonly Transform2D TabPlace = new(new Vector2((float)(SkillWindow.TabWidth / SkillWindow.AddWidth), 0), new Vector2(0, 1), Vector2.Zero);
    static NativePicture BodyOf(NativePictures pics, int rank, string job) => rank == 2
        ? pics.Get(Rank2, 0, Transform2D.Identity, pics.FrameOf(JobBack, job))
        : pics.Get(Body, 0, Transform2D.Identity, pics.FrameOf(JobIcon, job));
    static NativePicture RankFace(NativePictures pics, int i, int frame, string job) =>
        pics.Get(RankButtons[i], frame, Transform2D.Identity, pics.FrameOf(i == 0 ? JobIcon : JobBack, job));

    /// <summary>Everything the window draws, asked for before it opens (on a worker).</summary>
    public static void Ask(NativePictures pics)
    {
        Back(pics);
        LevelFields(pics);
        AskTitleLight(pics, LightY);
        foreach (var job in pics.Timeline(JobIcon).Labels.Keys)
        {
            BodyOf(pics, 1, job);
            pics.Get(Line, pics.FrameOf(Line, job));
            Rests(pics, RankButtons[0], frame => RankFace(pics, 0, frame, job));
        }
        foreach (var job in pics.Timeline(JobBack).Labels.Keys)
        {
            BodyOf(pics, 2, job);
            Rests(pics, RankButtons[1], frame => RankFace(pics, 1, frame, job));
        }
        for (int f = 0; f < GlowFrames; f++) pics.Get(Rank2, 0, Transform2D.Identity, f);
        Rests(pics, Points, frame => pics.Get(Points, frame, PointsPlace));
        foreach (var child in new[] { "m_applySkill", "m_autoDistribute", "m_skillReset", "m_useCurrentTab" })
            Rests(pics, ButtonOf(pics, child), frame => pics.Get(ButtonOf(pics, child), frame, ButtonPlace(false)));
        Rests(pics, ButtonOf(pics, "m_currentTab"), frame => pics.Get(ButtonOf(pics, "m_currentTab"), frame, ButtonPlace(true)));
        Rests(pics, TabButton, frame => { pics.Get(TabButton, frame, TabPlace); pics.Get(TabButton, frame); });
        foreach (var symbol in new[] { AddButton, Lapenshard, Exit, Minus, Plus, Level }) Rests(pics, symbol);
        Rests(pics, Slot, frame => { Base(pics, frame, false); Base(pics, frame, true); });
        foreach (var child in new[] { "m_effectDisable", "m_effectRequire" }) Only(pics, Slot, child);
        pics.Sweep(New);
        pics.Sweep(Highlight);
        for (int f = 1; f < BurstFrames; f++) { pics.Get(BurstPassive, f, Transform2D.Identity, f); pics.Get(BurstActive, f, Transform2D.Identity, f); }
    }

    /// <summary>What never changes: the panels and the light that runs along the title.</summary>
    void DrawBack()
    {
        back.Clear(); sweep.Clear();
        DrawQuads(back, Back(pics), 0, ^1);
        DrawTitleLight(back, sweep, LightY);
    }

    // some of a picture's pieces: the window's icon, its last one, lies over the light
    static void DrawQuads(DrawLayer l, NativePicture p, Index from, Index to)
    {
        for (int i = from.GetOffset(p.Quads.Count); i < to.GetOffset(p.Quads.Count); i++)
        {
            var q = p.Quads[i];
            if (q.Tex == null) { RenderingServer.CanvasItemAddRect(l.Id, q.Dst, q.Mul, false); continue; }
            if (q.Turned) RenderingServer.CanvasItemAddSetTransform(l.Id, q.Xf);
            q.Tex.DrawRectRegion(l.Id, q.Dst, q.Src, q.Mul);
            if (q.Turned) RenderingServer.CanvasItemAddSetTransform(l.Id, Transform2D.Identity);
        }
    }

    void DrawFront()
    {
        front.Clear();
        var pic = Back(pics);
        if (pic.Quads.Count > 0) DrawQuads(front, pic, ^1, ^0);
        DrawText(front, pic, assets.Str("$s_skill_title"), Vector2.Zero);
    }

    void DrawBody()
    {
        body.Clear(); glow.Clear(); levels.Clear(); line.Clear();
        // the first rank's panel stays under the second's, whose edge lets it through
        DrawPicture(body, BodyOf(pics, 1, jobFrame), BodyAt);
        if (win.Rank == 2) DrawPicture(body, BodyOf(pics, 2, jobFrame), BodyAt);
        if (win.Rank == 2)
            for (int f = 0; f < GlowFrames; f++)
            {
                RenderingServer.CanvasItemAddAnimationSlice(glow.Id, GlowFrames / Fps, f / Fps, (f + 1) / Fps);
                DrawPicture(glow, pics.Get(Rank2, 0, Transform2D.Identity, f), BodyAt, true);
            }
        else DrawPicture(line, pics.Get(Line, pics.FrameOf(Line, jobFrame)), LineAt);
        var fields = LevelFields(pics).Texts;
        var keys = LevelTexts[win.Rank == 2 ? 1 : 0];
        for (int i = 0; i < fields.Count && i < keys.Length; i++) DrawText(levels, fields[i], assets.Str(keys[i]), Vector2.Zero, whole: true);
    }

    void DrawPoints()
    {
        points.Clear();
        var pic = pics.Get(Points, pics.State(Points, win.RemainChanged ? "change" : "normal").End, PointsPlace);
        DrawPicture(points, pic, Vector2.Zero);
        foreach (var t in pic.Texts)
            DrawText(points, t, t.Name == "m_remainPointText" ? assets.Str(PointTexts[win.Rank == 2 ? 1 : 0]) : win.Remain.ToString(CultureInfo.InvariantCulture), Vector2.Zero);
    }

    // ---- buttons, ranks, tabs

    void DrawButtons()
    {
        ShowButton(distribute, SkillPart.Distribute);
        ShowButton(reset, SkillPart.Reset);
        ShowButton(apply, SkillPart.Apply);
        if (win.Current) { Hide(useTab); Show(currentTab, "disabled"); }
        else { Hide(currentTab); ShowButton(useTab, SkillPart.UseTab); }
    }

    void ShowButton(Part p, SkillPart part)
    {
        var hit = new SkillWindowHit(part);
        Show(p, StateOf(hit, win.Enabled(hit)));
    }

    void DrawButton(Part p)
    {
        var at = new Vector2(p.Index, (float)SkillWindow.ButtonY);
        var pic = pics.Get(p.Symbol, p.Frame, ButtonPlace(p == currentTab));
        DrawPicture(p.Layer, pic, at);
        DrawText(p.Layer, pic, assets.Str(p == distribute ? "$s_skillbook_auto_distribute" : p == reset ? "$s_skillbook_reset_skill"
            : p == apply ? "$s_skillbook_apply_skill" : p == currentTab ? "$s_skillbook_current_tab" : "$s_skillbook_use_current_tab"), at);
    }

    void DrawRanks()
    {
        for (int i = 0; i < ranks.Length; i++)
        {
            var hit = new SkillWindowHit(SkillPart.Rank, i);
            if (!win.RankButtons) Hide(ranks[i]);
            else Show(ranks[i], win.Rank == i + 1 ? SelectedStateOf(hit) : StateOf(hit));
        }
        Show(lapenshard, StateOf(new(SkillPart.Lapenshard)));
    }

    void DrawRank(Part p)
    {
        var at = new Vector2((float)SkillWindow.RankX, (float)SkillWindow.RankTop(p.Index));
        var pic = RankFace(pics, p.Index, p.Frame, jobFrame);
        DrawPicture(p.Layer, pic, at);
        DrawText(p.Layer, pic, assets.Str(RankTexts[p.Index]), at);
    }

    void DrawLapenshard(Part p)
    {
        var at = new Vector2((float)SkillWindow.RankX, (float)SkillWindow.LapenshardY);
        var pic = pics.Get(Lapenshard, p.Frame);
        DrawPicture(p.Layer, pic, at);
        DrawText(p.Layer, pic, assets.Str("$s_skillbook_lapenshard"), at);
    }

    void DrawTabs()
    {
        for (int i = 0; i < tabs.Length; i++)
        {
            var hit = new SkillWindowHit(SkillPart.Tab, i);
            if (i >= win.Tabs.Count) Hide(tabs[i]);
            else Show(tabs[i], i == win.SelectedTab ? SelectedStateOf(hit) : StateOf(hit));
        }
        if (win.CanAddTab) Show(addTab, StateOf(new(SkillPart.AddTab))); else Hide(addTab);
    }

    void DrawTab(Part p)
    {
        var at = new Vector2((float)(SkillWindow.TabX + p.Index * SkillWindow.TabStep), (float)SkillWindow.TabY);
        DrawPicture(p.Layer, pics.Get(TabButton, p.Frame, TabPlace), at);
        var own = pics.Get(TabButton, p.Frame);      // the name is not stretched with its button
        if (own.Texts.Count == 0) return;
        var t = own.Texts[0];
        DrawText(p.Layer, t with { Rect = new Rect2(t.Rect.Position, t.Rect.Size + new Vector2((float)(SkillWindow.TabWidth - SkillWindow.AddWidth), 0)) }, win.Tabs[p.Index].Name, at);
    }

    void DrawAddTab(Part p) => DrawPicture(p.Layer, pics.Get(AddButton, p.Frame), new Vector2((float)win.AddTabX, (float)SkillWindow.TabY));
    void DrawClose(Part p) => DrawPicture(p.Layer, pics.Get(Exit, p.Frame), new Vector2((float)SkillWindow.CloseX, (float)SkillWindow.CloseY));

    // ---- the tree

    Vector2 PlaceOf(int i)
    {
        var (x, y) = SkillWindow.SkillPlace(win.Skills[i]);
        return new Vector2((float)x, (float)y);
    }

    void HideSkill(int i)
    {
        Hide(slots[i]); Hide(prevs[i]); Hide(nexts[i]);
        if (playedSkill[i] != 0) lights[i].Clear();
        playedSkill[i] = 0;
    }

    void DrawSkill(int i)
    {
        var s = win.Skills[i];
        Show(slots[i], StateOf(new(SkillPart.Skill, i)));
        Show(prevs[i], StateOf(new(SkillPart.Prev, i), s.CanPrev));
        Show(nexts[i], StateOf(new(SkillPart.Next, i), s.CanNext));
        var at = PlaceOf(i);
        lights[i].Clear();
        if (s.New) pics.Sweep(New).Draw(lights[i], at + NewAt, true);
        if (s.Highlight) pics.Sweep(Highlight).Draw(lights[i], at + HighlightAt, true);
        int plays = win.Effect(s.Id);
        if (playedSkill[i] == s.Id && plays > played[i]) Start(s.Id, s.Passive, i);
        (playedSkill[i], played[i]) = (s.Id, plays);
    }

    void DrawMarks(int count)
    {
        marks.Clear();
        for (int i = 0; i < count; i++) if (win.Skills[i].Highlight) pics.Sweep(Highlight).Draw(marks, PlaceOf(i) + HighlightAt, false);
    }

    static readonly Color DraggedMul = new(0.5f, 0.5f, 0.5f);

    void DrawFace(Part p)
    {
        var s = win.Skills[p.Index];
        var (l, at) = (p.Layer, PlaceOf(p.Index));
        var plate = pics.Get(Level, pics.State(Level, s.Change ? "change" : "normal").End);
        DrawPicture(l, plate, at + LevelAt);
        DrawText(l, plate, s.Level, at + LevelAt, s.LevelColor >= 0 ? new Color((uint)s.LevelColor << 8 | 0xFF) : (Color?)null);
        DrawPicture(l, Base(pics, p.Frame, s.Passive), at);
        if (win.Look(p.Index).Icon is { } path && image(path) is { } icon)
        {
            l.Pages.Add(icon);
            var rect = new Rect2(at + new Vector2((float)SkillWindow.IconX, (float)SkillWindow.IconY), new Vector2((float)SkillWindow.IconSize, (float)SkillWindow.IconSize));
            RenderingServer.CanvasItemAddTextureRect(l.Id, rect, icon.GetRid(), false, win.Dragged == s.Id ? DraggedMul : Colors.White);
        }
        if (s.Disable) DrawPicture(l, Only(pics, Slot, "m_effectDisable"), at);
        if (win.Mark(s.Id) is { } need)
        {
            var mark = Only(pics, Slot, "m_effectRequire");
            DrawPicture(l, mark, at);
            DrawText(l, mark, need, at);
        }
        if (s.New && image(NewIcon) is { } badge)
        {
            l.Pages.Add(badge);
            RenderingServer.CanvasItemAddTextureRect(l.Id, new Rect2(at + NewIconAt, badge.GetSize()), badge.GetRid());
        }
    }

    void DrawPrev(Part p) => DrawPicture(p.Layer, pics.Get(Minus, p.Frame), PlaceOf(p.Index) + new Vector2((float)SkillWindow.PrevX, (float)SkillWindow.StepY));
    void DrawNext(Part p) => DrawPicture(p.Layer, pics.Get(Plus, p.Frame), PlaceOf(p.Index) + new Vector2((float)SkillWindow.NextX, (float)SkillWindow.StepY));

    // ---- the view

    protected override Node2D OwnContentOf(AsDisplayObject o)
    {
        if (!ReferenceEquals(o, host.DragSprite) || host.DragSkill == 0 || win.IndexOf(host.DragSkill) is not (>= 0 and var i)) return null;
        if (win.Look(i).Icon is not { } path || image(path) is not { } icon) return null;
        return new Sprite2D { Texture = icon, Centered = false, Scale = new Vector2((float)SkillWindow.IconSize, (float)SkillWindow.IconSize) / icon.GetSize() };
    }
}
