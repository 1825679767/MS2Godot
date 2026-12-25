using System.Reflection;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// The main bar drawn natively beside the movie's (res://tests/main_bar_look.tscn): the offline HUD gets the same calls in both
/// modes, and both run the same number of frames after them. HP, SP, EP, the job, the name line, the mount's part and the news, at
/// several window, interface and text sizes and with the readable font. <c>-- --out DIR</c> gets a picture per case (the movie's,
/// ours, the difference). The keys on the small slots and the page's number stand between two pixels in the movie, which blurs them,
/// and on a pixel here; a buff's clock begins at another moment, and so do the lights over the gamepad's sticks and over the slot under the mouse. Quits with
/// 1 when more than <c>--allow N</c> pixels (600; 1400 and 2000 with those lights) of a case differ clearly (<c>--only a,b</c>: those cases), when a
/// switch loses the bar's place among the display's parts, or when the still bar runs every frame.
/// </summary>
public partial class MainBarLookCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new MainBarLookDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class MainBarLookDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    readonly ulong startMs = Time.GetTicksMsec();
    HudScene hud;
    UiModel model;
    MainPlayerInfoController bar;
    int wait, failures;
    bool started;

    static object Get(object o, string name) => o.GetType().GetField(name, Private)?.GetValue(o);
    static string Arg(string name)
    {
        var a = OS.GetCmdlineUserArgs();
        int i = Array.IndexOf(a, name);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }
    static bool Asked(string name) => Arg("--only") is not { } only || only.Split(',').Contains(name);

    void Fail(string what) { failures++; GD.Print("main bar look: FAIL " + what); }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 900_000) { Fail("timed out"); GetTree().Quit(1); SetProcess(false); return; }
        if (started || GetTree().CurrentScene is not HudScene h || !Field.LoadComplete || ++wait < 30) return;
        hud = h;
        started = true;
        _ = Guarded();
    }

    async Task Guarded()
    {
        try { await Run(); }
        catch (Exception e) { Fail(e.ToString()); }
        GD.Print($"main bar look: {(failures == 0 ? "PASS" : "FAIL")} ({failures} failure(s))");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    MovieDialog Dialog => (MovieDialog)Get(hud, "playerInfoMovie");

    async Task Mode(bool classic)
    {
        hud.SetProcess(true);
        Settings.OriginalInventory = classic;
        hud.GetType().GetMethod("ShowNativeParts", Private).Invoke(hud, null);
        for (int i = 0; i < 300 && !Dialog.Loaded; i++) await Frames(1);
        await ToSignal(GetTree().CreateTimer(0.7), SceneTreeTimer.SignalName.Timeout);      // the buffs appear for half a second
        if ((bar.Native == null) != classic) Fail($"the mode did not change (original {classic})");
        now = Dialog.Player.Clock();
        Dialog.Player.Clock = () => now;                    // the movie's fills and icons move by the clock, not by the frame
    }

    /// <summary>The bar's part of the screen: the window's lower edge.</summary>
    Rect2I Part()
    {
        var window = GetWindow().Size;
        float unit = Dialog.View.GetGlobalTransformWithCanvas().Scale.X;
        int high = Math.Min(window.Y, (int)(420 * unit)), wide = Math.Min(window.X, (int)(1900 * unit));
        return new Rect2I((window.X - wide) / 2, window.Y - high, wide, high);
    }

    /// <summary>Only the bar: the rest of the interface blinks and changes by itself.</summary>
    void Alone()
    {
        var keep = new HashSet<Node>();
        for (Node n = Dialog.View; n != null && n != hud; n = n.GetParent()) keep.Add(n);
        foreach (var above in keep.Select(n => n.GetParent()).Where(n => n != null && n != Dialog.View).ToList())
            foreach (var n in above.GetChildren())
                if (keep.Contains(n)) continue;
                else if (n is CanvasItem item && item.Modulate.A > 0) item.Modulate = Colors.Transparent;
                else if (n is CanvasLayer layer) layer.Visible = false;
    }

    async Task<Image> Drawn()
    {
        Alone();
        await Frames(3);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var all = GetViewport().GetTexture().GetImage();
        var part = all.GetRegion(Part());
        part.Convert(Image.Format.Rgb8);
        return part;
    }

    void Judge(string name, Image a, Image b)
    {
        // the numbers are for the bar as the small window shows it (0.7 of its own size); a larger one has as many more pixels as its area
        int allow = int.TryParse(Arg("--allow"), out int n) ? n : name.StartsWith("pad") ? 2000 : name is "slotover" or "slotdrag" ? 2000 : 600;
        double scale = Math.Max(1, Dialog.View.GetGlobalTransformWithCanvas().Scale.X / 0.7);
        allow = (int)(allow * scale * scale);
        var (apart, lines, picture) = a.GetSize() == b.GetSize() ? TargetBarLookDriver.Compare(a, b) : (int.MaxValue, 0, a);
        GD.Print($"main bar look: {name}: {apart} pixels differ clearly, {lines} in lines one pixel wide");
        if (apart > allow) Fail($"{name}: {apart} pixels differ");
        if (Arg("--out") is { } dir) picture.SavePng($"{dir}/{name}.png");
        picture.Dispose();
    }

    /// <summary>The movie's clock, the time <see cref="Run(int)"/> has run, and when in that the second slot's cooldown began, in ms.</summary>
    double now, ran, began;

    /// <summary>Frames of the bar's own time, for the form that is there.</summary>
    void Run(int frames)
    {
        for (int i = 0; i < frames; i++, now += 1000 / 60.0, ran += 1000 / 60.0)
        {
            bar.Native?.Step(1000 / 60.0);
            Dialog.Player.Advance(1000 / 60.0, 1);
        }
    }

    sealed record Values(long Hp = 1000, long Sp = 100, long Ep = 60, bool Battle = false, uint Job = 10, int Level = 50);

    /// <summary>One state of the bar: its values at the load, what happens then, and the frame of the warning's light.</summary>
    sealed record Shape(string Name, Values V, Action Then = null, int After = 0, int Warning = 0);

    void Set(Values v)
    {
        var p = model.Player;
        (p.HpCur, p.HpMax, p.SpCur, p.SpMax, p.EpCur, p.EpMax, p.Battle) = ((int)v.Hp, 1000, (int)v.Sp, 100, (int)v.Ep, 60, v.Battle);
        (p.SubJob, p.Level) = ((int)v.Job, v.Level);
    }

    async Task Case(Shape s)
    {
        if (!Asked(s.Name)) return;
        var seen = new List<Image>();
        foreach (bool classic in new[] { true, false })
        {
            (model.Player.Riding, model.Player.Ridee) = (false, null);
            Set(s.V);
            bar.SetGamePadMode(false);
            bar.MessageLift = 0;
            await Mode(!classic);
            if (filled) { bar.DropPredictions(); Fill(true); }      // a drop of the case before moved the slots, and no server answers it
            await Mode(classic);
            hud.SetProcess(false);
            began = ran;
            if (filled) bar.OnShortkeyPageNotify(-1, 0);            // the load took its own time: the cooldown starts here
            Dialog.View.AutoPlay = false;
            Run(120);
            s.Then?.Invoke();
            Run(s.After);
            // the light pauses while it is hidden, so its frame depends on what was before
            if (bar.Native is { } own) { ((Reel)Get(own.Info, "warning")).Stop(s.Warning); own.Info.MarkAll(); }
            else
            {
                var h = Dialog.Host;
                h.Invoke(h.Child("m_hpWarning", h.Child("m_stat", h.Child("m_playerInfo"))), "gotoAndStop", s.Warning + 1);
            }
            seen.Add(await Drawn());
            Dialog.Player.MouseButton(false);
            Dialog.Player.MouseMove(2, 2);
            Run(2);
            hud.SetProcess(true);
        }
        Judge(s.Name, seen[0], seen[1]);
        foreach (var p in seen) p.Dispose();
    }

    /// <summary>The switch under shown values: the bar stays at its place among the display's parts, with its values.</summary>
    async Task Switch()
    {
        if (!Asked("switch")) return;
        Set(new Values(400, 30));
        await Mode(true);
        // the other parts change their form too and may bring nodes of their own: what counts is which parts lie under and over the
        // bar. The controller of a part stays the same one
        var parent = Dialog.GetParent();
        List<UiController> Beside(bool over)
        {
            var parts = Dialog.GetParent().GetChildren().OfType<MovieDialog>().ToList();
            int at = parts.IndexOf(Dialog);
            return (over ? parts.Skip(at + 1) : parts.Take(at)).Select(m => m.Host?.Controller).Where(c => c != null).ToList();
        }
        var (under, above) = (Beside(false), Beside(true));
        if (under.Count == 0 || above.Count == 0) Fail($"switch: {under.Count} parts under the bar and {above.Count} over it to compare the order with");
        for (int turn = 0; turn < 3; turn++)
        {
            bool classic = turn % 2 == 0;
            if (turn > 0) await Mode(classic);
            await Frames(90);
            if (Dialog.GetParent() != parent || Beside(false).Intersect(above).Any() || Beside(true).Intersect(under).Any()) Fail($"switch {turn}: the bar stands at another place among the parts");
            var place = (AsDisplayObject)Dialog.Host.Entity;
            GD.Print($"main bar look: switch {turn} (original {classic}): at {place.x:0.##}, {place.y:0.##}, slots {bar.VisibleSlotMask()}");
            var canvases = new[] { "MainInfoCanvas", "SlotRow" }.Select(n => Dialog.View.FindChild(n, true, false)).ToArray();
            if (canvases.Any(c => c == null != classic)) Fail($"switch {turn}: canvases {string.Join(", ", canvases.Select(c => c != null))} (original {classic})");
            if (canvases.Any(c => c?.IsProcessing() == true)) Fail("the still bar runs every frame");
        }
    }

    RideeRow Mount(bool leave)
    {
        int id = Enumerable.Range(50600001, 400).FirstOrDefault(i => !string.IsNullOrEmpty(model.Tables.StringTableText(0x31, i)));
        return new RideeRow(id, 0, true, leave, false, false, false);
    }

    void Ride(bool on, bool leave = true)
    {
        (model.Player.Riding, model.Player.Ridee) = (on, on ? Mount(leave) : null);
        model.Notify(StatusEvent.Riding);
    }

    /// <summary>Quick slots with skills, one of them cooling down and one that recharges, and a stack of an item.</summary>
    void Fill(bool on)
    {
        filled = on;
        if (!on) { (model.ServerKeys, bar.SlotWorld) = (keys, world); bar.OnShortkeyPageNotify(-1, 0); return; }
        var skills = model.Tables.Skills;
        var jobs = new JobSystem(skills);
        int job = new[] { 10, 100 }.First(g => skills.Jobs.GetJobData(g) != null);
        var all = ((SortedDictionary<uint, JobSkillData>)Get(skills.Jobs.GetJobData(job), "skills")).Keys.Where(k => !string.IsNullOrEmpty(skills.GetSkillData(k)?.Icon)).ToArray();
        jobs.Read(1, job, all.Select(id => new BookSkill((int)id, 1, false, true, false)));
        var was = world();
        int item = Enumerable.Range(20000001, 400).FirstOrDefault(i => !string.IsNullOrEmpty(was.ItemData(i)?.IconPath));
        uint cooling = 0;
        var full = new SlotWorld
        {
            Tables = skills, ItemData = was.ItemData, ItemIcon = was.ItemIcon, HasPc = true, Jobs = jobs, Level = 50,
            Hp = 1000, Sp = 100, Ep = 60, Inventory = new[] { new EquipItem { Id = item, Uid = 55, Amount = 57 } }, CanUseItem = _ => true, Field = new SlotField(),
            CooldownRemain = (id, _) => id == cooling ? (float)Math.Max(0, 7 - (ran - began) / 1000) : 0, CooldownTotal = id => (id == cooling ? 10 : 0, true),
        };
        // the skills that can be used first, and one that shows its cooldown in the second slot
        var ids = all.OrderBy(id => SkillSlotState.DisableReasonOf(full, id, 0, 0, 0) != SlotDisableReason.None).Take(10).ToList();
        if (ids.Count < 10 || item == 0) Fail($"only {ids.Count} skills with a picture, item {item}");
        int shows = ids.FindIndex(id => skills.GetSkillData(id).Condition.UseCoolDownShowUI);
        if (shows >= 0) { (ids[1], ids[shows]) = (ids[shows], ids[1]); cooling = ids[1]; }
        if (!told) GD.Print($"main bar look: {ids.Count(id => SkillSlotState.DisableReasonOf(full, id, 0, 0, 0) == SlotDisableReason.None)} of {ids.Count} skills usable ({SkillSlotState.DisableReasonOf(full, ids[0], 0, 0, 1)} {CastGate.Why(full, CastGate.LevelData(full, ids[0]), castAllowed: true)}), cooling {cooling}, item {item}");
        told = true;
        var slots = ids.Select((id, i) => (i < 6 ? i : i + 6, new QuickSlotEntry((int)id, 0, 0))).Append((9, new QuickSlotEntry(0, item, 55))).ToArray();
        var table = new ServerKeyTable();
        table.Apply(new Maple2.PacketLib.Tools.ByteReader(ServerKeyTable.Write(0, false, Array.Empty<KeyBinding>(), 0,
            new IReadOnlyList<(int, QuickSlotEntry)>[] { slots })));
        (model.ServerKeys, bar.SlotWorld) = (table, () => full);
        bar.OnShortkeyPageNotify(-1, 0);
    }

    bool filled, told;
    ServerKeyTable keys;
    Func<SlotWorld> world;

    void Mouse((double X, double Y) at) => Dialog.Player.MouseMove(at.X, at.Y);

    void Click((double X, double Y) at)
    {
        Mouse(at);
        Dialog.Player.MouseButton(true);
        Run(2);
        Dialog.Player.MouseButton(false);
    }

    /// <summary>The middle of a button of the bar, from where slot 0 stands.</summary>
    (double X, double Y) Button(double x, double y)
    {
        var all = (AsDisplayObject)Dialog.Host.Child("m_slot");
        return all.LocalToGlobal(x + 13, y + 13);
    }

    (double X, double Y) Slot(int i) => ((AsDisplayObject)bar.SlotObject(i)).LocalToGlobal(24, 24);

    void Hold(int i, bool down)
    {
        if (model.Keys.FindKeyByActionAndPriority(800001 + i, 2) == 0) model.Keys.LoadDefaultPadKeys(1);
        bar.ShowModifiedKeySelect(model.Keys.FindKeyByActionAndPriority(800001 + i, 2), down);
    }

    async Task Run()
    {
        (keys, world) = (((UiModel)Get(hud, "hudModel")).ServerKeys, ((MainPlayerInfoController)Get(hud, "playerInfo")).SlotWorld);
        model = (UiModel)Get(hud, "hudModel");
        bar = (MainPlayerInfoController)Get(hud, "playerInfo");
        AddChild(new CanvasLayer { Layer = 9 });
        GetChild<CanvasLayer>(0).AddChild(new ColorRect { Color = new Color(0.45f, 0.55f, 0.4f), Size = new Vector2(4000, 3000), MouseFilter = Control.MouseFilterEnum.Ignore });

        bool original = Settings.OriginalInventory, font = Settings.ReadableFont;
        (int text, int scale) = (Settings.TextSize, Settings.UiScale);
        void Scale(int percent) { Settings.UiScale = percent; UiScale.SetExtraScale(percent); }
        var part = new Values(620, 45, 30);
        Shape plain = new("plain", new Values()), fight = new("fight", part with { Battle = true }), ride = new("ride", part, () => Ride(true), 60);

        await Switch();
        foreach (var s in new[]
        {
            plain, fight, ride,
            new("low", new Values(120, 5, 0), Warning: 12), new("low2", new Values(300, 0, 5), Warning: 30), new("none", new Values(0, 0, 0)),
            new("hit", part, () => bar.PlayHit(), 5), new("hit2", part, () => bar.PlayHit(), 12),
            new("infinity", part, () => bar.SetInfinity(false, true), 20), new("infinity0", part, () => bar.SetInfinity(false, true), 3), new("infinity1", part, () => bar.SetInfinity(false, true), 9), new("infinity2", part, () => bar.SetInfinity(false, true), 100),
            new("fall", new Values(), () => { Set(part); foreach (var e in new[] { StatusEvent.Hp, StatusEvent.Sp, StatusEvent.Ep }) model.Notify(e); }, 12),
            new("ridein", part, () => Ride(true), 8), new("ridein2", part, () => Ride(true), 20), new("rideout", part, () => { Ride(true); Run(60); Ride(false); }, 20),
            new("noleave", part, () => Ride(true, false), 60),
            new("news", part, () => bar.AppendMessage("A quest is done", "quest"), 30),
            new("newsup", part, () => { bar.MessageLift = 60; bar.AppendMessage("A quest is done", "quest"); }, 30),
            new("news2", part, () => { bar.AppendMessage("First", "guide"); Run(200); bar.AppendMessage("Then the second", "achieve"); }, 8),
            new("pad", part, () => bar.SetGamePadMode(true), 120),
        })
            await Case(s);
        // the buttons of the skill row, the common row and the pages, in the slots' own space
        var (rowButton, commonButton, nextButton) = (Button(686, 61), Button(-105, 61), Button(-105, 100));
        foreach (var s in new Shape[]
        {
            new("over", part, () => Mouse(rowButton), 6), new("down", part, () => { Mouse(nextButton); Dialog.Player.MouseButton(true); }, 6),
            new("folded", part, () => Rows(true), 30), new("unfolded", part, () => Rows(false), 30),
        })
            await Case(s);
        void Rows(bool fold)
        {
            if (bar.SkillMinimize != fold) Click(rowButton);
            if (bar.CommonMinimize != fold) Click(commonButton);
            Mouse((2, 2));
            if (bar.SkillMinimize != fold || bar.CommonMinimize != fold) Fail("the rows did not fold");
        }
        var kind = bar.PadKind;
        Fill(true);
        foreach (var s in new Shape[]
        {
            new("slots", part, null, 60), new("slotover", part, () => Mouse(Slot(0)), 6),
            new("slotdrag", part, () => { Mouse(Slot(0)); Run(2); Dialog.Player.MouseButton(true); Run(2); Mouse(Slot(4)); }, 6),
            new("slotsride", part, () => Ride(true), 60),
            new("padslots", part, () => { bar.SetGamePadMode(true); Run(120); Hold(0, true); }, 60),
            new("paddual", part, () => { bar.PadKind = () => PadKinds.Dual; bar.SetGamePadMode(true); bar.PadKind = kind; Run(180); }),
            new("padslots3", part, () => { bar.SetGamePadMode(true); Run(120); Hold(2, true); }, 60),
        })
            await Case(s);
        var pad = new Shape("pad", part, () => { bar.SetGamePadMode(true); Run(120); Hold(0, true); }, 60);
        async Task All(string how) { foreach (var s in new[] { plain, fight, ride, pad }) await Case(s with { Name = $"{s.Name}-{how}" }); }
        Settings.TextSize = 150;
        await All("text150");
        Settings.TextSize = text;
        Settings.ReadableFont = !font;
        await All("font");
        Settings.ReadableFont = font;
        Scale(150);
        await Frames(10);
        await All("scale150");
        Scale(scale);
        foreach (var size in new[] { new Vector2I(1024, 768), new Vector2I(960, 1080), new Vector2I(1920, 1080), new Vector2I(3840, 2160) })
        {
            GetWindow().Size = size;
            await Frames(10);
            await All(size.X < 1280 ? $"window{size.X}" : $"window{size.Y}");
        }
        Scale(200);
        await Frames(10);
        await All("scale200");
        Scale(scale);
        Fill(false);
        await Mode(original);
    }
}
