using System.Reflection;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// The target bar drawn natively beside the movie's (res://tests/target_bar_look.tscn): the offline HUD gets the same target in both
/// modes, at rest, in the middle of a hit (ours is moved on until its fill stands where the movie's stood in the picture) and dead,
/// in every form, with effects, at several window, interface and text sizes and with the readable font. <c>-- --out DIR</c> gets a
/// picture per case (the movie's, ours, the difference). Quits with 1 when more than <c>--allow N</c> pixels (60) of a case differ
/// clearly (<c>--only a,b</c>: those cases), when a switch loses the target or its place among the display's parts, when the mouse
/// meets something else over ours, or when a still bar keeps running.
/// </summary>
public partial class TargetBarLookCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new TargetBarLookDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class TargetBarLookDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const int Self = 1, Target = 30;
    readonly ulong startMs = Time.GetTicksMsec();
    readonly List<AdditionalLevelData> effects = new();
    HudScene hud;
    UpperHpBarController bar;
    AdditionalTable table;
    uint tick = 1_000_000;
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

    void Fail(string what) { failures++; GD.Print("target bar look: FAIL " + what); }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 240_000) { Fail("timed out"); GetTree().Quit(1); SetProcess(false); return; }
        if (started || GetTree().CurrentScene is not HudScene h || !Field.LoadComplete || ++wait < 30) return;
        hud = h;
        started = true;
        _ = Guarded();
    }

    async Task Guarded()
    {
        try { await Run(); }
        catch (Exception e) { Fail(e.ToString()); }
        GD.Print($"target bar look: {(failures == 0 ? "PASS" : "FAIL")} ({failures} failure(s))");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    MovieDialog Dialog => (MovieDialog)Get(hud, "targetBar");
    NativeTargetBar Native => bar.Bars.FirstOrDefault(b => b.Clip == bar.ShownClip);

    void Mode(bool classic)
    {
        Settings.OriginalInventory = classic;
        hud.GetType().GetMethod("ShowNativeParts", Private).Invoke(hud, null);
        if ((bar.PartHost == null) != classic) Fail($"the mode did not change (original {classic})");
    }

    /// <summary>No target, and a bar of the mode as it is after the load.</summary>
    async Task Fresh(bool classic)
    {
        bar.UntrackAll();
        Mode(!classic);
        Mode(classic);
        await Frames(2);
    }

    /// <summary>The bar's part of the screen, with the strip under it.</summary>
    Rect2I Part()
    {
        var window = GetWindow().Size;
        float unit = Dialog.View.GetGlobalTransformWithCanvas().Scale.X;
        var half = new Vector2(430 * unit, 0);
        return new Rect2I((Vector2I)(new Vector2(window.X / 2f, 0) - half), (Vector2I)new Vector2(half.X * 2, 215 * unit)).Intersection(new Rect2I(Vector2I.Zero, window));
    }

    /// <summary>The rest of the interface blinks and changes by itself (the start's banner, quest buttons, the map's marks).</summary>
    void Alone()
    {
        Node own = Dialog.View;
        while (own.GetParent() is { } above && own != hud)
        {
            foreach (var n in above.GetChildren())
                if (n != own && n is CanvasItem item && item.Modulate.A > 0) item.Modulate = Colors.Transparent;
                else if (n != own && n is CanvasLayer layer) layer.Visible = false;
            own = above;
        }
    }

    async Task<Image> Drawn()
    {
        Alone();
        await Frames(1);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var all = GetViewport().GetTexture().GetImage();
        var part = all.GetRegion(Part());
        part.Convert(Image.Format.Rgb8);
        return part;
    }

    /// <summary>A line one pixel wide counts apart: a picture's edge at a part of a pixel.</summary>
    internal static (int Apart, int Lines, Image Picture) Compare(Image a, Image b)
    {
        var size = a.GetSize();
        byte[] p = a.GetData(), q = b.GetData(), d = new byte[p.Length];
        int apart = 0, lines = 0;
        var far = new bool[p.Length / 3 + 1];
        for (int i = 0; i + 2 < p.Length; i += 3)
        {
            int m = 0;
            for (int k = 0; k < 3; k++)
            {
                int by = Math.Abs(p[i + k] - q[i + k]);
                m = Math.Max(m, by);
                d[i + k] = (byte)Math.Min(255, by * 4);
            }
            far[i / 3] = m > 16;
        }
        for (int i = 0; i < far.Length - 1; i++)
            if (far[i]) if (i > 0 && far[i - 1] || far[i + 1]) apart++; else lines++;
        using var diff = Image.CreateFromData(size.X, size.Y, false, Image.Format.Rgb8, d);
        var sheet = Image.CreateEmpty(size.X, size.Y * 3 + 8, false, Image.Format.Rgb8);
        sheet.Fill(Colors.Magenta);
        var whole = new Rect2I(Vector2I.Zero, size);
        sheet.BlitRect(a, whole, Vector2I.Zero);
        sheet.BlitRect(b, whole, new Vector2I(0, size.Y + 4));
        sheet.BlitRect(diff, whole, new Vector2I(0, size.Y * 2 + 8));
        return (apart, lines, sheet);
    }

    void Judge(string name, Image a, Image b)
    {
        int allow = int.TryParse(Arg("--allow"), out int n) ? n : 60;
        if (name.StartsWith("level0")) allow += 200;    // the light under the question mark runs on by itself, each form's at its own time
        var (apart, lines, picture) = a.GetSize() == b.GetSize() ? Compare(a, b) : (int.MaxValue, 0, a);
        GD.Print($"target bar look: {name}: {apart} pixels differ clearly, {lines} in lines one pixel wide");
        if (apart > allow) Fail($"{name}: {apart} pixels differ");
        if (Arg("--out") is { } dir) picture.SavePng($"{dir}/{name}.png");
        picture.Dispose();
    }

    /// <summary>The movie's time passes by itself, ours and the effects' by the tick: both at once, as in the game.</summary>
    async Task Pass(uint ms)
    {
        uint start = tick;
        for (ulong from = Time.GetTicksMsec(); tick - start < ms;)
        {
            await Frames(1);
            tick = start + (uint)Math.Min(ms, Time.GetTicksMsec() - from);
        }
        await Frames(2);
    }

    /// <summary>Where the two masks of the movie's fill end.</summary>
    (double Front, double Trail) MovieFill()
    {
        var h = bar.Host;
        object fill = h.Get(h.Get(bar.ShownClip, "m_gauge"), "m_progressBar");
        double Wide(int i) => Ms2.Avm2.Rt.ToNumber(h.Get(h.Invoke(fill, "getChildAt", i), "width"));
        return (Wide(2), Wide(0));
    }

    /// <summary>In a growing fill the movie's front light stands where the front was a frame ago (in a falling one at the front); ours is
    /// always at the front. The rest of the picture is to be the same.</summary>
    void LightOnTheFront(double front)
    {
        var h = bar.Host;
        object fill = h.Get(h.Get(bar.ShownClip, "m_gauge"), "m_progressBar");
        h.Set(h.Get(fill, "m_light"), "x", front + 1);
    }

    sealed record Shape(string Name, int Class, string Who, long Hit = 350, int Level = 50, int Race = 1, int Job = 0, long Damage = -1, int Effects = 0, bool Tag4 = false);

    void Attack(UpperHpBarController.Actor a, long hp, long damage)
    {
        a.PrevHp = a.Hp;
        a.Hp = hp;
        if (a.Tag5) a.AccumDamage = damage;
        bar.Damaged(Target, Self, Self);
    }


    /// <summary>One target in both modes: at rest, in a hit, dead.</summary>
    async Task Case(Shape s, bool onlyRest = false)
    {
        if (!Asked(s.Name)) return;
        var seen = new List<Image>();
        (double Front, double Trail) hit = default;
        foreach (bool classic in new[] { true, false })
        {
            await Fresh(classic);
            var a = bar.Track(Target);
            (a.IsPc, a.IsNpc) = (s.Job != 0, s.Job == 0);
            (a.NpcId, a.NpcClass, a.IsBoss, a.Tag4, a.Tag5) = (21000001, s.Class, s.Class >= 3, s.Tag4, s.Damage >= 0);
            (a.Name, a.Level, a.Race, a.SubJob, a.MaxHp, a.Hp) = (s.Who, s.Level, s.Race, s.Job, 1_234_567, 1_234_567);
            Attack(a, 987_654, Math.Max(0, s.Damage));
            var list = new AdditionalBuffList(table.GetLevel) { OwnerIsNpc = !a.IsPc, OwnerIsBoss = true, UpperBar = () => bar, UpperTargetId = Self, ServerTick = () => tick };
            for (int i = 0; i < s.Effects; i++)
                list.Apply(new BuffPacket(BuffPacket.Add, Target, 700 + i, Self, 0, new BuffState(0, 0, effects[i % effects.Count].Parent.Id, effects[i % effects.Count].Level, 1 + i % 3, 1), 0));
            await Pass(1300);
            seen.Add(await Drawn());
            if (s.Effects > 2 * RowMax && bar.StripOf(Target) is not { BuffOverflow: > 0, DebuffOverflow: > 0 }) Fail($"{s.Name}: no effect is hidden");
            if (onlyRest) continue;

            // one movie frame a picture: after a long one the movie's trail stands at its end already, where ours never is with that front
            Dialog.View.MaxAdvanceDelta = 1 / 60.0;
            Attack(a, 1_234_567 * s.Hit / 1000, Math.Max(0, s.Damage) + 400_000);
            if (classic)
            {
                double from = MovieFill().Front;
                for (int f = 0; f < 60 && Math.Abs(MovieFill().Front - from) < 40; f++) await Frames(1);
                // the movie stands still for its picture
                Dialog.View.AutoPlay = false;
                await Frames(2);
                hit = MovieFill();
                LightOnTheFront(hit.Front);
                await Frames(1);
                seen.Add(await Drawn());
                Dialog.View.AutoPlay = true;
            }
            else
            {
                var fill = Native.Fill;
                double to = fill.Front;
                // to where both ends are nearest to the movie's: within a pixel is not enough, an edge a pixel off counts as a difference
                double Off() => Math.Max(Math.Abs(fill.Front - hit.Front), Math.Abs(fill.Trail - hit.Trail));
                for (int i = 0; i < 4000 && Off() > 0.1; i++)
                {
                    double before = Off();
                    Native.Step(0.1);
                    if (Off() > before) break;
                }
                if (Math.Abs(fill.Front - hit.Front) > 3 || Math.Abs(fill.Trail - hit.Trail) > 3)
                    Fail($"{s.Name}: the fill never stands as the movie's ({hit.Front:0.#}, {hit.Trail:0.#}), from {to:0.#}, now {fill.Front:0.#}, {fill.Trail:0.#}");
                await Frames(2);
                seen.Add(await Drawn());
            }
            Dialog.View.MaxAdvanceDelta = 0;
            await Pass(600);
            a.Dead = true;
            Attack(a, 0, Math.Max(0, s.Damage) + 500_000);
            await Pass(350);
            seen.Add(await Drawn());
        }
        string[] times = { "rest", "hit", "dead" };
        for (int i = 0; i < seen.Count / 2; i++) Judge($"{s.Name}-{times[i]}", seen[i], seen[i + seen.Count / 2]);
        foreach (var p in seen) p.Dispose();
    }

    /// <summary>The bar shows this many buffs, and as many debuffs; the number of the others stands behind them.</summary>
    const int RowMax = 15;

    void ChooseEffects(int wanted)
    {
        for (uint id = 10000001; id < 90000000 && effects.Count < wanted; id = id % 100000 < 1200 ? id + 1 : (id / 100000 + 1) * 100000 + 1)
            if (table.GetLevel(id, 1) is { Icon.Length: > 0, IsHideBuffIcon: false } l && effects.All(e => e.Icon != l.Icon)) effects.Add(l);
        if (effects.Count < wanted) Fail("the data has too few effects with an icon in the searched ids");
    }

    /// <summary>The switch under a shown target: it stays, at the same place among the display's parts, and what the mouse meets there.</summary>
    async Task Switch()
    {
        if (!Asked("switch")) return;
        await Fresh(true);
        var a = bar.Track(Target);
        (a.IsNpc, a.NpcClass, a.IsBoss, a.Name, a.Level, a.MaxHp, a.Hp) = (true, 4, true, "Balrog", 60, 1000, 1000);
        Attack(a, 700, 0);
        await Pass(1300);
        int slot = Dialog.GetIndex();
        var parent = Dialog.GetParent();
        var met = new List<string>();
        for (int turn = 0; turn < 3; turn++)
        {
            bool classic = turn % 2 == 0;
            if (turn > 0) { Mode(classic); await Pass(1300); }
            if (bar.CurrentId != Target || !bar.BossBarShown) Fail($"switch {turn}: the target is gone");
            if (Dialog.GetParent() != parent || Dialog.GetIndex() != slot) Fail($"switch {turn}: the bar stands at {Dialog.GetIndex()}, not {slot}");
            var under = Dialog.Player.MouseTarget(960, 90) as AsDisplayObject;
            met.Add(under == null || under is AsStage ? "nothing" : "a part");
            GD.Print($"target bar look: switch {turn} (original {classic}): the mouse meets {under?.GetType().Name ?? "nothing"} {under?.name}, bottom {bar.BossBarBottom}");
            var canvas = Dialog.View.FindChild("TargetBarBoss", true, false);
            if (canvas != null == classic) Fail($"switch {turn}: canvas {canvas != null} (original {classic})");
            if (canvas != null && canvas.IsProcessing()) Fail("the still bar runs every frame");
        }
        if (met.Distinct().Count() != 1) Fail("the mouse meets something else over the two bars");
    }

    async Task Run()
    {
        bar = hud.TargetBar;
        table = ((Ms2.Ui.UiModel)Get(hud, "hudModel")).Tables.Additional;
        bar.LocalTargetId = Self;
        bar.TickMs = () => tick;
        ChooseEffects(18);
        AddChild(new CanvasLayer { Layer = 9 });
        GetChild<CanvasLayer>(0).AddChild(new ColorRect { Color = new Color(0.45f, 0.55f, 0.4f), Size = new Vector2(4000, 3000), MouseFilter = Control.MouseFilterEnum.Ignore });

        bool original = Settings.OriginalInventory, font = Settings.ReadableFont;
        (int text, int scale) = (Settings.TextSize, Settings.UiScale);
        var format = Settings.BossHpFormat;
        void Scale(int percent) { Settings.UiScale = percent; UiScale.SetExtraScale(percent); }
        const string Long = "The Very Long Name Of A Monster That Does Not Fit Its Field Anywhere At All";
        Shape normal = new("normal", 1, "Slime"), elite = new("elite", 3, "Elite Slime"), boss = new("boss", 4, "Balrog", Effects: 5),
            stages = new("stages", 4, "Balrog", Damage: 200_000);

        await Switch();
        foreach (var s in new[] { normal, elite, boss, stages }) await Case(s);
        await Case(new("player", 0, "Somebody", Job: 10, Level: 7));
        await Case(new("stage3", 4, "Balrog", Damage: 1_234_567 * 2 + 700_000));
        await Case(new("stage9", 4, "Balrog", Damage: 1_234_567 * 8 + 300_000), onlyRest: true);
        foreach (var s in new[] { normal, elite, boss }) await Case(s with { Name = s.Name + "-long", Who = Long }, onlyRest: true);
        await Case(normal with { Name = "level0", Level = 0, Who = "\uC2AC\uB77C\uC784" }, onlyRest: true);
        await Case(boss with { Name = "many", Tag4 = true, Effects = 14 }, onlyRest: true);
        await Case(boss with { Name = "overflow", Tag4 = true, Effects = 18 }, onlyRest: true);
        await Case(boss with { Name = "hidden", Tag4 = true, Effects = 66 }, onlyRest: true);
        await Case(stages with { Name = "stages-many", Effects = 14 }, onlyRest: true);
        Settings.BossHpFormat = BossHpFormat.Raw;
        await Case(boss with { Name = "raw", Effects = 0 }, onlyRest: true);
        Settings.BossHpFormat = format;
        async Task All(string how) { foreach (var s in new[] { normal, elite, boss, stages }) await Case(s with { Name = $"{s.Name}-{how}" }, onlyRest: true); }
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
        GetWindow().Size = new Vector2I(1920, 1080);
        await Frames(10);
        await All("window1080");
        Mode(original);
    }
}
