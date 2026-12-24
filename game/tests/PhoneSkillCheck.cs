using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Maple2.PacketLib.Tools;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using Ms2.Ui.Skills;
using Ms2.Ui.Touch;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/phone_skills.tscn; args after `--`: --size WxH, --text PERCENT, --job SUBJOB, --left, --full, --jobs, --shot-dir DIR; the
/// density and the safe edges come from MS2_TOUCH_DPI and MS2_TOUCH_SAFE): the skill window of a HudScene without a session in its layout for
/// a phone, over a book with one skill per state, taken through its states with real presses. Each picture is measured
/// (<see cref="PhoneMeasure"/>), and the round slots by their own rules: where the touch controls have them, apart, large enough,
/// their icons inside. What goes to the server is counted. --left: for the left hand; --full: with "Compact controls" off; --jobs:
/// the trees of every job and the details of every skill instead. Quits with 0 when every state holds.
/// </summary>
public partial class PhoneSkillCheck : Node
{
    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        var size = new Vector2I(3120, 1440);
        foreach (var a in args.SkipWhile(a => a != "--size").Skip(1).Take(1))
            if (a.Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        Settings.TextSize = int.Parse(args.SkipWhile(a => a != "--text").Skip(1).FirstOrDefault() ?? "100");
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new PhoneSkillDriver { Name = "PhoneSkillDriver", Wanted = size });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class PhoneSkillDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const int PlayerLevel = 45;

    public Vector2I Wanted;
    readonly List<string> fails = new();
    readonly List<IOutPacket> sent = new();
    readonly List<string> calls = new();
    string shotDir;
    int shot, subJob = 100;
    HudScene hud;
    UiModel model;

    void Check(bool ok, string what)
    {
        if (ok) return;
        fails.Add(what);
        GD.Print("phone skills FAIL: " + what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);

    T Field<T>(string name) where T : class => typeof(HudScene).GetField(name, Private)?.GetValue(hud) as T;
    object Call(string name, params object[] args) => typeof(HudScene).GetMethod(name, Private | BindingFlags.Public)!.Invoke(hud, args);
    MovieDialog Movie => Field<MovieDialog>("skillBookMovie");
    SkillBookTreeController Book => Field<SkillBookTreeController>("skillBook");
    MainPlayerInfoController Bar => Field<MainPlayerInfoController>("playerInfo");
    TouchLayout Layout => Field<TouchLayout>("touchLayout");
    PhoneSkillCanvas Canvas => Movie?.View?.Native as PhoneSkillCanvas;
    PhoneSkillWindow Win => Canvas?.Window;

    void Button(Vector2 at, bool down) => Input.ParseInputEvent(new InputEventMouseButton
    {
        Position = at, GlobalPosition = at, ButtonIndex = MouseButton.Left, Pressed = down, ButtonMask = down ? MouseButtonMask.Left : 0,
    });
    async Task Move(Vector2 at)
    {
        GetViewport().WarpMouse(at);
        Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at, Relative = Vector2.One });
        await Frames(2);
    }

    async Task TapAt(Vector2 pixel)
    {
        var at = GetWindow().GetFinalTransform().AffineInverse() * pixel;
        await Move(at);
        Button(at, true); await Frames(2);
        Button(at, false); await Frames(2);
    }

    /// <summary>Presses a part of the window where it stands on the screen.</summary>
    async Task Tap(PhoneArea area, string name)
    {
        Win.Settle();
        if (area.Find(name) is not { } p) { Check(false, name + " is not there"); return; }
        bool still = area.Parts.Contains(p);
        if (!still) { area.List.Show(p); Win.Mark(area); await Frames(2); }
        var b = still ? p.Box : p.Box.Moved(area.List.View.X, area.List.View.Y - area.List.Scroll.Offset);
        await TapAt(new Vector2(b.X + b.W / 2f, b.Y + b.H / 2f));
    }

    async Task Look(string name)
    {
        await Move(GetWindow().GetFinalTransform().AffineInverse() * new Vector2(Wanted.X / 2f, Wanted.Y - 1));       // the hand is drawn below the screen
        await Seconds(0.15);
        for (int i = 0; i < 300 && Win.Counting && Win.Note.Hidden; i++) await Frames(1);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        if (shotDir != null) image.SavePng(Path.Combine(shotDir, $"{++shot:00}-{name}.png"));
        var set = Canvas.Set;
        if (Canvas is Node2D canvas && canvas.GetGlobalTransformWithCanvas() is var t
            && (t.Origin.Length() > 0.05f || Math.Abs(t.X.X - 1) > 0.0001f || Math.Abs(t.Y.Y - 1) > 0.0001f))
            Check(false, $"{name}: the window's corner lies at {t.Origin} of the screen, a unit is {t.X.X} by {t.Y.Y} pixels");
        var c = PhoneMeasure.Of(Win, set.Ink, set.Art, image);
        GD.Print($"phone skills {name}: {c.Buttons} buttons, {c.Texts} texts, {c.Pictures} pictures, {c.Rows} rows, {c.Faults.Count} faults");
        foreach (var f in c.Faults) Check(false, $"{name}: {f}");
        Rounds(name);
        Names(name);
    }

    // ---- the round slots

    static double Between(PhoneRect a, PhoneRect b)
    {
        double dx = a.X + a.W / 2.0 - b.X - b.W / 2.0, dy = a.Y + a.H / 2.0 - b.Y - b.H / 2.0;
        return Math.Sqrt(dx * dx + dy * dy) - a.W / 2.0 - b.W / 2.0;
    }

    /// <summary>The slots are circles a finger hits, apart from one another and from everything else in their area, their icons inside them,
    /// and with the room for it arranged as the touch controls draw them.</summary>
    void Rounds(string name)
    {
        var arc = Win.Arc;
        var m = Win.M;
        var slots = arc.Parts.Where(p => p.Round).ToList();
        var boxes = Win.Discs.Select(d => d.Box).ToList();
        Check(slots.Count > 0, name + ": no slot is there");
        var room = new PhoneRect(arc.Box.X, arc.Box.Y, arc.Box.W, arc.Box.H).Less(m.Gap / 2);
        for (int i = 0; i < boxes.Count; i++)
        {
            var b = boxes[i];
            Check(b.W == b.H && room.Has(b), $"{name}: the slot at {b} is a circle in its area {room}");
            for (int k = i + 1; k < boxes.Count; k++) Check(Between(b, boxes[k]) >= 1, $"{name}: the slots at {b} and {boxes[k]} are apart");
            foreach (var p in arc.Parts.Where(p => !p.Round && p.Kind != PhoneKind.Picture))
                Check(!p.Box.Less(-m.Gap / 2).Meets(b), $"{name}: {p.Name} {p.Box} is too near the slot at {b}");
        }
        foreach (var p in slots)
        {
            Check(p.Box.W >= m.Tap, $"{name}: {p.Name} is {p.Box.W} wide, 7 mm are {m.Tap}");
            foreach (var i in p.Icons)
            {
                double half = Math.Sqrt(i.Box.W * i.Box.W + i.Box.H * i.Box.H) / 2;
                Check(half <= p.Box.W / 2.0, $"{name}: the icon of {p.Name} stands out of its circle");
                Check(Math.Abs(2 * i.Box.X + i.Box.W - 2 * p.Box.X - p.Box.W) <= 1 && Math.Abs(2 * i.Box.Y + i.Box.H - 2 * p.Box.Y - p.Box.H) <= 1, $"{name}: the icon of {p.Name} is in its middle");
            }
            if (!Win.AsInPlay) continue;
            var b = (TouchButton)(int.Parse(p.Name.AsSpan(p.Name.IndexOf(' ') + 1)) - 1);
            float k = Wanted.X / Layout.Width;
            var at = new Vector2(p.Box.X + p.Box.W / 2f - Win.Shift.X, p.Box.Y + p.Box.H / 2f - Win.Shift.Y);
            Check(at.DistanceTo(new Vector2(Layout.X(b), Layout.Y(b)) * k) <= 1.5f && Math.Abs(p.Box.W / 2f - Layout.Radius(b) * k) <= 1, $"{name}: {p.Name} is at {at}, in play it is at {Layout.X(b)}, {Layout.Y(b)}");
        }
    }

    /// <summary>Every name of the tree is whole, in its cell and off its neighbours' texts and pictures.</summary>
    void Names(string name)
    {
        var ink = Canvas.Set.Ink;
        foreach (var p in Win.Tree.List.Parts)
        {
            string drawn = string.Join(' ', p.Texts.Skip(1).Select(t => t.Text.Trim())), want = p.Label.Trim();
            Check(drawn.Replace(" ", "").Replace("-", "") == want.Replace(" ", "").Replace("-", ""), $"{name}: {p.Name} \"{want}\" is drawn as \"{drawn}\"");
            foreach (var t in p.Texts)
            {
                var (l, r) = ink.Ink(t.Text, t.Size);
                double left = t.Align == PhoneAlign.Middle ? t.X - (r - l) / 2 : t.X, right = left + r - l, high = ink.Cap(t.Size) / 2;
                Check(left >= p.Box.X && right <= p.Box.Right && t.Y - high >= p.Box.Y && t.Y + high <= p.Box.Bottom, $"{name}: \"{t.Text}\" of {p.Name} is in its cell");
                foreach (var i in p.Icons) Check(!(left < i.Box.Right && right > i.Box.X && t.Y - high < i.Box.Bottom && t.Y + high > i.Box.Y), $"{name}: \"{t.Text}\" of {p.Name} lies on its picture");
            }
        }
    }

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
            switch (args[i])
            {
                case "--shot-dir": shotDir = args[i + 1]; break;
                case "--job": subJob = int.Parse(args[i + 1]); break;
            }
        if (shotDir != null) DirAccess.MakeDirRecursiveAbsolute(shotDir);
        _ = Guarded();
    }

    async Task Guarded()
    {
        try { await Run(); }
        catch (Exception e) { Check(false, e.ToString()); }
        GD.Print("phone skills: " + (fails.Count == 0 ? "OK" : $"FAIL {fails.Count}"));
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async Task Run()
    {
        await Frames(3);
        for (int i = 0; i < 1200 && (hud = GetTree().CurrentScene as HudScene) == null; i++) await Frames(1);
        for (int i = 0; i < 1200 && Field<UiModel>("hudModel")?.ItemSlotSources == null; i++) await Frames(1);
        await Seconds(1.5);
        var have = ScreenMode.PixelSize(GetWindow());
        Check((int)have.X == Wanted.X && (int)have.Y == Wanted.Y, $"the window is {have}, not {Wanted}");
        model = Field<UiModel>("hudModel");
        GetViewport().Disable3D = true;
        var args = OS.GetCmdlineUserArgs();
        var (original, touch, compact, left) = (Settings.OriginalInventory, Settings.TouchWindows, Settings.TouchCompactControls, Settings.TouchLeftHanded);
        try
        {
            (Settings.OriginalInventory, Settings.TouchWindows) = (false, TouchOptions.Mode.On);
            Settings.TouchCompactControls = args.Contains("--full") ? TouchOptions.Mode.Off : TouchOptions.Mode.On;
            Settings.TouchLeftHanded = args.Contains("--left");
            typeof(HudScene).GetField("touchSize", Private)!.SetValue(hud, Vector2.Zero);      // the options are read again
            if (args.Contains("--jobs")) await Jobs(); else await Walk();
        }
        finally { (Settings.OriginalInventory, Settings.TouchWindows, Settings.TouchCompactControls, Settings.TouchLeftHanded) = (original, touch, compact, left); }
    }

    /// <summary>A book of the job at the second rank with the states mixed.</summary>
    SkillBook Mixed(bool all = false)
    {
        int n = 0;
        var jobs = model.Tables.Skills.Jobs;
        return new SkillBook
        {
            Rank = 2, JobGroup = subJob / 10,
            Skills = jobs.GetJobData(subJob / 10).Skills.Select(r =>
            {
                n++;
                int max = Math.Max(1, (int)jobs.GetSkillMaxLevel(r.SkillId));
                // what asks for another skill is not learnt: that one's level could not go down again
                bool learnt = r.IsLearn || all || r.RequireSkillIds.Count == 0 && r.GetRequireLevel(1) <= PlayerLevel && n % 3 != 0;
                return new BookSkill((int)r.SkillId, learnt ? Math.Min(max, n % 4 == 0 ? max : n % 4 == 1 ? 3 : 1) : 1, false, learnt, false);
            }).ToList(),
        };
    }

    async Task Open(bool all = false)
    {
        model.Player.SubJob = subJob;
        model.Player.Level = PlayerLevel;
        ulong t = Time.GetTicksUsec();
        var compiled = System.Runtime.JitInfo.GetCompilationTime(true);
        Call("OpenSkillBook");
        GD.Print($"phone skills: open call {(Time.GetTicksUsec() - t) / 1000.0:F2} ms, {(System.Runtime.JitInfo.GetCompilationTime(true) - compiled).TotalMilliseconds:F2} ms of it compiling");
        await Frames(3);
        Check(Win != null, "the phone's window opens");
        var c = Book;
        for (int r = 1; r <= 3; r++)
        {
            if (!c.Points.BySource.TryGetValue(0, out var g)) c.Points.BySource[0] = g = new();
            g[r] = c.Points.ByRank[r] = 90;
        }
        c.OnJob(1, Mixed(all));
        SkillTreeTab Tab(long id, string name) => new(id, name, new List<(int, int)>());
        c.OnSkillBookTree(SkillBookTreePacket.Read(new ByteReader(SkillBookTreePacket.WriteTabs(2, 1, new[] { Tab(1, "Boss"), Tab(2, "Field 2") }))));
        var client = Movie.Host.Player.External;
        Movie.Host.Player.External = (ev, args) => { if (args.Length > 0 && args[0] is string s && s != "OnTopMostLayer") calls.Add(s); return client(ev, args); };
        await Seconds(0.8);
    }

    /// <summary>A key table with skills in the first slots, an item, and free ones.</summary>
    void FillBar(IReadOnlyList<int> skills)
    {
        var entries = skills.Select((id, i) => (i, new QuickSlotEntry(id, 0, 0))).ToList();
        if (new[] { 20000028, 20000022, 20000027 }.FirstOrDefault(id => model.Tables.Items.Get(id) != null) is > 0 and var item) entries.Add((10, new QuickSlotEntry(0, item, 0)));
        var keys = new ServerKeyTable();
        keys.Apply(new ByteReader(ServerKeyTable.Write(0, true, null, 0, null)));
        keys.Apply(new ByteReader(ServerKeyTable.Write(7, false, null, 0, new IReadOnlyList<(int, QuickSlotEntry)>[] { entries })));
        model.ServerKeys = keys;
        var fields = (QuickSlotEntry[])typeof(MainPlayerInfoController).GetField("slotFields", Private)!.GetValue(Bar);
        Array.Clear(fields);
        foreach (var (i, e) in entries) fields[i] = e;
        Bar.Send = pk => sent.Add(pk);
    }

    string Took() { string s = string.Join(" ", sent); sent.Clear(); return s; }
    string Called() { string s = string.Join(" ", calls); calls.Clear(); return s; }
    static string PlaceOf(int slot, TouchLayout l) => "place " + (slot % l.PagePlaces + 1);

    async Task Walk()
    {
        var jobs = model.Tables.Skills.Jobs;
        var active = jobs.GetJobData(subJob / 10).Skills.Where(r => r.IsLearn || r.GetRequireLevel(1) <= PlayerLevel)
            .Select(r => (int)r.SkillId).Where(id => model.Tables.Skills.GetSkillData((uint)id) is { IsPassive: false }).ToList();
        FillBar(active.Take(4).ToList());
        await Open();
        foreach (var name in Canvas.Set.Art.Missing) Check(false, "no picture for " + name);
        Check(Field<object>("skillArt") == null, "the desktop's pictures are made only for its own window");
        var l = Layout;
        GD.Print($"phone skills: {l.PagePlaces} slots x {l.PageCount} pages, as in play {Win.AsInPlay}, moved {Win.Shift}, slots {Win.Arc.Box}, tree {Win.Tree.Box}, details {Win.Detail.Box}");
        await Seconds(4);       // the field's name is drawn over the title at first
        await Look("open");
        await Texts();

        // levels
        var w = Win.Skills;
        int up = Enumerable.Range(0, w.SkillCount).FirstOrDefault(i => w.Skill(i).CanNext && w.Skill(i).Learn, -1);
        if (up >= 0)
        {
            uint id = w.Skill(up).Id;
            await Tap(Win.Tree, "skill " + id);
            Check(Win.Chosen == id, "a tap chooses the skill");
            string before = w.Skill(up).Level;
            Called();
            await Tap(Win.Detail, "raise");
            string did = Called();
            Check(did == "onSkillPointUp" && w.Skill(up).Level != before, $"one tap gives one level: {did}, {before}, {w.Skill(up).Level}");
            await Look("raised");
            await Tap(Win.Detail, "lower");
            did = Called();
            Check(did == "onSkillPointDown" && w.Skill(up).Level == before, $"one tap takes it back: {did}, {w.Skill(up).Level}");
            await Look("lowered");
        }
        else Check(false, "no skill can be raised");
        int shut = Enumerable.Range(0, w.SkillCount).FirstOrDefault(i => !w.Skill(i).Learn && !w.Skill(i).CanNext && Win.SlotOf(w.Skill(i).Id) < 0, -1);
        if (shut >= 0)
        {
            await Tap(Win.Tree, "skill " + w.Skill(shut).Id);
            await Look("locked");
            await Tap(Win.Detail, "raise");
            Check(!Win.Note.Hidden, "a button that is off says why");
            await Look("locked-why");
            await Tap(Win.Detail, "put");
            Check(!Win.IsPlacing, "a skill without a level goes to no slot");
            await Seconds(3.2);
        }
        await Tap(Win.Bar, "points"); await Look("points");
        Win.Back();
        await Tap(Win.Bar, "build"); await Look("builds");
        await Tap(Win.Popup, "build 2"); await Look("build-2");
        Win.Back(); Check(Win.Popup.Hidden && Movie != null, "the way back shuts the popup alone");
        await Tap(Win.Bar, "build"); await Tap(Win.Popup, "build 1"); Win.Back();
        await Tap(Win.Tree, "rank 2"); await Look("rank-2");
        await Tap(Win.Tree, "rank 1"); await Seconds(0.5);
        await Slots();
        await Drawn();
        if (up >= 0) await Turned(w.Skill(up).Id);
        await Tap(Win.Bar, "close");
        await Seconds(0.6);
        Check(Movie == null, "the close button closes it");
    }

    /// <summary>The skills with the longest name, the longest text and the most needs.</summary>
    async Task Texts()
    {
        var w = Win.Skills;
        var all = Enumerable.Range(0, w.SkillCount).Select(i => w.Skill(i).Id).ToList();
        foreach (var (what, id) in new[]
        {
            ("long-name", all.MaxBy(id => Win.SkillName(id).Length)),
            ("long-text", all.MaxBy(id => ((Win.Tip(id, 0) ?? new Dictionary<string, object>()).GetValueOrDefault("skillDescription") as string)?.Length ?? 0)),
        })
        {
            await Tap(Win.Tree, "skill " + id);
            await Look(what);
            var scroll = Win.Detail.List.Scroll;
            if (scroll.Max > 0) { scroll.Jump(scroll.Max); Win.Mark(Win.Detail); await Look(what + "-end"); }
        }
        if (Win.Tree.List.Scroll.Max > 0) { Win.Tree.List.Scroll.Jump(Win.Tree.List.Scroll.Max); Win.Mark(Win.Tree); await Look("tree-end"); Win.Tree.List.Scroll.Jump(0); Win.Mark(Win.Tree); }
    }

    /// <summary>Putting a skill in a slot, moving it, taking it out: one packet for each, and none for a tap that only looks.</summary>
    async Task Slots()
    {
        Bar.NowMs = static () => 0;      // no server answers here, and the bar takes an edit back that waits too long
        var w = Win.Skills;
        var l = Layout;
        int on = Enumerable.Range(0, w.SkillCount).FirstOrDefault(i => w.CanPutOnBar(i) && Win.SlotOf(w.Skill(i).Id) < 0 && Book.Jobs.IsLearned(w.Skill(i).Id), -1);
        if (on < 0) { Check(false, "no learnt skill is off the slots"); return; }
        uint id = w.Skill(on).Id;
        Took(); Called();
        await Tap(Win.Tree, "skill " + id);
        await Tap(Win.Detail, "put");
        Check(Win.IsPlacing && Win.Arc.Parts.Count(p => p.Lit) == l.PagePlaces, $"every slot of the page glows: {Win.Arc.Parts.Count(p => p.Lit)}");
        await Look("placing");
        GetTree().Root.PropagateNotification((int)NotificationWMGoBackRequest); await Frames(3);
        Check(Win is { IsPlacing: false } && Took() == "", "the back gesture ends the wait and nothing else");
        await Tap(Win.Detail, "put");
        await TapAt(new Vector2(Win.Tree.Box.X + Win.Tree.Box.W / 2f, Win.Tree.List.View.Y + 40));
        Check(!Win.IsPlacing && Took() == "" && Win.Chosen == id, "a tap elsewhere ends it, and does nothing more");
        await Seconds(0.4);
        await Tap(Win.Detail, "put");
        await Tap(Win.Arc, "page 2");
        Check(Win.IsPlacing && Win.Page == 1 && Win.Arc.Parts.Any(p => p.Lit), "a page is turned while the skill waits");
        await Look("placing-page-2");
        int to = l.SlotOf(1, 1);
        await Tap(Win.Arc, "place 2");
        string put = Took();
        Check(put == new KeyTableSetQuickSlotRequest(0, (int)id, 0, 0, to).ToString(), $"one packet puts it there: {put}");
        await Frames(3);
        Check(Win.SlotOf(id) == to, $"the slot holds it: {Win.SlotOf(id)}, not {to}");
        await Look("put");

        // move to a filled slot: the two change places
        long other = Win.QuickId(0);
        await Tap(Win.Detail, "put");
        await Look("moving");
        await Tap(Win.Arc, "page 1"); await Tap(Win.Arc, "place 1");
        string moved = Took();
        Check(moved == new KeyTableSetQuickSlotRequest(0, (int)id, 0, 0, 0).ToString(), $"one packet moves it: {moved}");
        await Frames(3);
        Check(Win.SlotOf(id) == 0 && Win.QuickId(to) == other, $"the two slots change places: {Win.QuickId(0)}, {Win.QuickId(to)}");
        Check(Win.Detail.Find("take out") == null, "a skill chosen in the tree is not removed by a button beside it");

        // a filled slot shows its skill; only then it can be emptied
        await Seconds(0.5);      // a second tap at once on the same place would be the first one's
        await Tap(Win.Arc, "place 1");
        Check(Win.ChosenSlot == 0 && Win.Chosen == id && Took() == "", "a tap on a slot shows its skill and sends nothing");
        await Look("slot");
        await Tap(Win.Detail, "take out");
        string taken = Took();
        Check(taken.StartsWith("KeyTableRemoveQuickSlotRequest", StringComparison.Ordinal) && sent.Count == 0, $"one packet empties it: {taken}");
        await Frames(3);
        Check(Win.QuickId(0) == 0, "the slot is empty");
        await Look("taken-out");
        await Tap(Win.Arc, "place 1");
        Check(!Win.Note.Hidden && Took() == "", "an empty slot says how it is filled");
        await Look("empty-slot");
        await Seconds(3.2);
        if (Win.QuickId(10) < 0)
        {
            await Tap(Win.Arc, "page " + (10 / l.PagePlaces + 1));
            await Tap(Win.Arc, PlaceOf(10, l));
            await Look("item");
        }
        for (int p = 1; p <= l.PageCount; p++) { await Tap(Win.Arc, "page " + p); await Look("page-" + p); }
        await Tap(Win.Tree, "skill " + id);
    }

    /// <summary>The screen's edges change: the window is laid out for them, with the level that is not saved yet.</summary>
    async Task Turned(uint id)
    {
        await Tap(Win.Tree, "skill " + id);
        await Tap(Win.Detail, "raise");
        await Tap(Win.Arc, "page 2");
        var (was, book, side) = (Win, Book, TouchDisplay.TestSafe);
        string Level() => Enumerable.Range(0, Win.Skills.SkillCount).Select(i => Win.Skills.Skill(i)).First(s => s.Id == id).Level;
        string level = Level();
        Took();
        TouchDisplay.TestSafe = side + new Vector4(side.X > 0 ? 12 : 48, 0, 0, 0);
        await Seconds(1);
        Check(Win != null && Win != was && Book == book && Win.M.Screen != was.M.Screen, "wider edges lay the window out again over the same skill book");
        void Kept(string when) => Check(Level() == level && Win.Skills.CanApply && Win.Chosen == id && Win.Page == 1, $"{when} the window shows what was not saved: {Level()} of {level}, skill {Win.Chosen} of {id}, page {Win.Page}");
        Kept("after that");
        was = Win;
        TouchDisplay.TestSafe = new Vector4(TouchDisplay.TestSafe.Z, 0, TouchDisplay.TestSafe.X, 0);
        await Seconds(1);
        Check(Win == was, "a phone turned upside down has the same edges on both sides: nothing moves");
        Kept("and then");
        Check(Took() == "", "none of it sends anything");
        await Look("turned");
        TouchDisplay.TestSafe = side;
        await Seconds(1);
        await Tap(Win.Detail, "lower");
    }

    /// <summary>An open window that nobody touches marks nothing to be drawn.</summary>
    async Task Drawn()
    {
        await Seconds(0.5);
        int marked = 0;
        for (int i = 0; i < 60; i++) { await Frames(1); if (Win.Dirty || Win.Counting) marked++; }
        Check(marked == 0, $"{marked} of 60 frames draw though nothing changes");
    }

    /// <summary>The trees of every job of the players, drawn, and the details of each of their skills, laid out.</summary>
    async Task Jobs()
    {
        FillBar(Array.Empty<int>());
        await Seconds(4);
        foreach (int group in model.Tables.Skills.Jobs.AllJobs.Select(j => j.JobGroupId).Where(g => g is > 1 and < 999).Distinct().OrderBy(g => g).ToList())
        {
            subJob = group * 10 + 1;
            await Open(all: true);
            for (int rank = 1; rank <= (Win.Skills.RankButtons ? 2 : 1); rank++)
            {
                if (rank == 2) { await Tap(Win.Tree, "rank 2"); await Seconds(0.3); }
                if (Win.Skills.SkillCount == 0) { GD.Print($"phone skills: job {group} has no tree of rank {rank}"); continue; }
                await Look($"job{group}-rank{rank}");
                (string Name, uint Id) longest = ("", 0);
                double most = 0;
                for (int i = 0; i < Win.Skills.SkillCount; i++)
                {
                    uint id = Win.Skills.Skill(i).Id;
                    Win.Choose(id);
                    Win.Settle();
                    Details($"job{group} skill {id}");
                    if (Win.Detail.List.Content > most) (most, longest) = (Win.Detail.List.Content, (Win.SkillName(id), id));
                }
                Win.Choose(longest.Id);
                await Look($"job{group}-rank{rank}-longest");
            }
        }
    }

    /// <summary>The details as laid out: no text is a key or markup, none leaves its area or is cut.</summary>
    void Details(string name)
    {
        var ink = Canvas.Set.Ink;
        var a = Win.Detail;
        foreach (var p in a.Parts.Concat(a.List.Parts))
        {
            bool still = a.Parts.Contains(p);
            foreach (var t in p.Texts)
            {
                if (t.Text.Contains("$s_") || t.Text.Contains("</") || t.Text.Contains("{0}") || t.Text.Contains("\\n")) Check(false, $"{name}: \"{t.Text}\" is a key or markup");
                if (t.Text.EndsWith("...", StringComparison.Ordinal) && p.Label != t.Text) Check(false, $"{name}: \"{t.Text}\" is cut");
                var (l, r) = ink.Ink(t.Text, t.Size);
                double left = (t.Align switch { PhoneAlign.Middle => t.X - (r - l) / 2, PhoneAlign.Right => t.X - (r - l), _ => t.X }) + (still ? 0 : a.List.View.X), right = left + r - l;
                Check(left >= a.Box.X + Win.M.Gap && right <= a.Box.Right - Win.M.Gap, $"{name}: \"{t.Text}\" goes from {left:0} to {right:0}, its area from {a.Box.X} to {a.Box.Right}");
            }
        }
    }
}
