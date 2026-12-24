using System.Reflection;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// The exp bar and the prestige bar drawn natively beside the movies' (res://tests/exp_bar_look.tscn): the offline HUD gets the same
/// exp in both modes, and both are held at the same frame of the edge's light and of the part still to come. At several window,
/// interface and text sizes, with the readable font and without the percent. <c>-- --out DIR</c> gets a picture per case (the
/// movies', ours, the difference). Quits with 1 when more than <c>--allow N</c> pixels (60) of a case differ clearly (<c>--only
/// a,b</c>: those cases), when a switch loses a bar's place among the display's parts or its values, when the mouse meets something
/// else over ours, or when a still bar keeps running. A data set without prestige levels has the exp bar alone.
/// </summary>
public partial class ExpBarLookCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new ExpBarLookDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class ExpBarLookDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    readonly ulong startMs = Time.GetTicksMsec();
    HudScene hud;
    Ms2.Ui.UiModel model;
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

    void Fail(string what) { failures++; GD.Print("exp bar look: FAIL " + what); }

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
        GD.Print($"exp bar look: {(failures == 0 ? "PASS" : "FAIL")} ({failures} failure(s))");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    bool HasPrestige => model.IsFeatureEnabled(AdventureLevelExpBarController.Feature);
    MovieDialog Dialog(bool prestige) => (MovieDialog)Get(hud, prestige ? "adventureBarMovie" : "expBarMovie");
    IEnumerable<bool> Kinds => HasPrestige ? new[] { false, true } : new[] { false };
    NativeExpBar Native(bool prestige) => Dialog(prestige).Host.Controller switch
    {
        ExpBarController e => e.Native,
        AdventureLevelExpBarController a => a.Native,
        _ => null,
    };

    async Task Mode(bool classic)
    {
        Settings.OriginalInventory = classic;
        hud.GetType().GetMethod("ShowNativeParts", Private).Invoke(hud, null);
        for (int i = 0; i < 300 && Kinds.Any(k => !Dialog(k).Loaded); i++) await Frames(1);
        await Frames(2);
        foreach (bool k in Kinds)
            if ((Native(k) == null) != classic) Fail($"the mode did not change (original {classic}, prestige {k})");
    }

    /// <summary>The bars' part of the screen: the window's lower edge.</summary>
    Rect2I Part()
    {
        var window = GetWindow().Size;
        float unit = Dialog(false).View.GetGlobalTransformWithCanvas().Scale.X;
        int high = (int)(80 * unit);
        return new Rect2I(0, window.Y - high, window.X, high);
    }

    /// <summary>Only the two bars: the rest of the interface blinks and changes by itself.</summary>
    void Alone()
    {
        var keep = new HashSet<Node>();
        foreach (bool k in Kinds)
            for (Node n = Dialog(k).View; n != null && n != hud; n = n.GetParent()) keep.Add(n);
        var views = Kinds.Select(k => (Node)Dialog(k).View).ToHashSet();
        foreach (var above in keep.Select(n => n.GetParent()).Where(n => n != null && !views.Contains(n)).Distinct().ToList())
            foreach (var n in above.GetChildren())
                if (keep.Contains(n)) continue;
                else if (n is CanvasItem item && item.Modulate.A > 0) item.Modulate = Colors.Transparent;
                else if (n is CanvasLayer layer) layer.Visible = false;
    }

    async Task<Image> Drawn()
    {
        Alone();
        await Frames(2);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var all = GetViewport().GetTexture().GetImage();
        var part = all.GetRegion(Part());
        part.Convert(Image.Format.Rgb8);
        return part;
    }

    void Judge(string name, Image a, Image b)
    {
        int allow = int.TryParse(Arg("--allow"), out int n) ? n : 60;
        var (apart, lines, picture) = a.GetSize() == b.GetSize() ? TargetBarLookDriver.Compare(a, b) : (int.MaxValue, 0, a);
        GD.Print($"exp bar look: {name}: {apart} pixels differ clearly, {lines} in lines one pixel wide");
        if (apart > allow) Fail($"{name}: {apart} pixels differ");
        if (Arg("--out") is { } dir) picture.SavePng($"{dir}/{name}.png");
        picture.Dispose();
    }

    /// <summary>The exp in percent of a level, how much more comes with the rest exp, and how far the prestige level goes.</summary>
    void Values(double cur, double rest, double next)
    {
        var p = model.Player;
        p.Level = 50;
        long max = model.NextLevelExp;
        p.Exp = (long)(max * cur / 100);
        p.RestExp = (long)(max * rest / 100);
        ((ExpBarController)Dialog(false).Host.Controller).UpdateExp(3);
        if (!HasPrestige) return;
        long per = model.Tables.AdventureLevelLvUpExp;
        (p.AdventureLevel, p.AdventureFilledLevel) = (11, 10);
        p.AdventureExp = (long)(per * cur / 100);
        p.AdventureNextExp = (long)(per * next / 100);
        ((AdventureLevelExpBarController)Dialog(true).Host.Controller).SetPoint(0);
    }

    /// <summary>Holds what runs on both forms at one frame, counted from 0.</summary>
    void Hold(int light, int pulse)
    {
        foreach (bool k in Kinds)
        {
            if (Native(k) is { } bar)
            {
                ((Reel)Get(bar, "edge")).Stop(light);
                ((Reel)Get(bar, "pulse")).Stop(pulse);
                bar.MarkAll();
                continue;
            }
            var h = Dialog(k).Host;
            Dialog(k).View.AutoPlay = false;
            h.Invoke(h.Get(h.Entity, "m_eff"), "gotoAndStop", light + 1);
            // the bubble runs once at the load and never again in the game: the new bar has none
            if (k) ((AsDisplayObject)h.Get(h.Entity, "m_tooltipPoint")).visible = false;
            string kind = k ? "m_notPenalty" : "m_rest";
            foreach (string part in new[] { "Bg", "Bar", "Pin" }) h.Invoke(h.Get(h.Entity, kind + part), "gotoAndStop", pulse + 1);
        }
    }

    sealed record Shape(string Name, double Cur, double Rest = 0, double Next = 0, int Light = 59, int Pulse = 0);

    async Task Case(Shape s)
    {
        if (!Asked(s.Name)) return;
        var seen = new List<Image>();
        foreach (bool classic in new[] { true, false })
        {
            // a bar of the mode as it is after its load
            await Mode(!classic);
            await Mode(classic);
            Values(s.Cur, s.Rest, s.Next);
            await Frames(3);
            Hold(s.Light, s.Pulse);
            seen.Add(await Drawn());
        }
        Judge(s.Name, seen[0], seen[1]);
        foreach (var p in seen) p.Dispose();
    }

    /// <summary>The switch under shown values: each bar stays at its place among the display's parts, with its values and mouse.</summary>
    async Task Switch()
    {
        if (!Asked("switch")) return;
        await Mode(true);
        Values(40, 0, 0);
        await Frames(80);
        foreach (bool k in Kinds)
        {
            await Mode(true);
            int slot = Dialog(k).GetIndex();
            var parent = Dialog(k).GetParent();
            var met = new List<string>();
            var fills = new List<double>();
            for (int turn = 0; turn < 3; turn++)
            {
                bool classic = turn % 2 == 0;
                if (turn > 0) { await Mode(classic); await Frames(80); }
                var d = Dialog(k);
                if (d.GetParent() != parent || d.GetIndex() != slot) Fail($"switch {turn}: the bar stands at {d.GetIndex()}, not {slot}");
                var h = d.Host;
                var place = (AsDisplayObject)h.Entity;
                var under = d.Player.MouseTarget(d.Player.StageW / 2, place.y + 10) as AsDisplayObject;
                met.Add(under is null or AsStage ? "nothing" : "a part");
                fills.Add(Math.Round(Native(k)?.Fill ?? Ms2.Avm2.Rt.ToNumber(h.Get(h.Get(h.Get(h.Entity, "m_bar"), "m_mask"), "width")), 1));
                var canvas = d.View.FindChild(k ? "PrestigeBarCanvas" : "ExpBarCanvas", true, false);
                GD.Print($"exp bar look: switch {turn} (original {classic}, prestige {k}): at {place.x:0.##}, {place.y:0.##}, fill {fills[^1]}, the mouse meets {under?.name ?? "nothing"}");
                if (canvas != null == classic) Fail($"switch {turn}: canvas {canvas != null} (original {classic})");
                if (canvas != null && canvas.IsProcessing()) Fail("the still bar runs every frame");
            }
            if (met.Distinct().Count() != 1) Fail("the mouse meets something else over the two bars");
            if (fills.Distinct().Count() != 1) Fail("a switch changes the fill");
        }
    }

    async Task Run()
    {
        model = (Ms2.Ui.UiModel)Get(hud, "hudModel");
        AddChild(new CanvasLayer { Layer = 9 });
        GetChild<CanvasLayer>(0).AddChild(new ColorRect { Color = new Color(0.45f, 0.55f, 0.4f), Size = new Vector2(4000, 3000), MouseFilter = Control.MouseFilterEnum.Ignore });
        if (!HasPrestige) GD.Print("exp bar look: this data set has no prestige bar");

        bool original = Settings.OriginalInventory, font = Settings.ReadableFont;
        (int text, int scale) = (Settings.TextSize, Settings.UiScale);
        void Scale(int percent) { Settings.UiScale = percent; UiScale.SetExtraScale(percent); }
        Shape plain = new("plain", 40), rest = new("rest", 33.3, 25, 70, Light: 6, Pulse: 30);

        await Switch();
        foreach (var s in new[] { plain, rest, new("empty", 0), new("full", 100), new("little", 1.2, 0.4, 1.5, 12, 60), new("past", 90, 40, 100, 20, 90), new("light", 60, Light: 30) })
            await Case(s);
        async Task All(string how) { foreach (var s in new[] { plain, rest }) await Case(s with { Name = $"{s.Name}-{how}" }); }
        void Percent(bool shown) { foreach (bool k in Kinds) if (k) ((AdventureLevelExpBarController)Dialog(k).Host.Controller).SetPointVisible(shown); else ((ExpBarController)Dialog(k).Host.Controller).SetPointVisible(shown); }
        bool percent = ((ExpBarController)Dialog(false).Host.Controller).ShowPoint;
        Percent(!percent);
        await All(percent ? "nopercent" : "percent");
        Percent(percent);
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
        foreach (var size in new[] { new Vector2I(1920, 1080), new Vector2I(3840, 2160) })
        {
            GetWindow().Size = size;
            await Frames(10);
            await All($"window{size.Y}");
        }
        await Mode(original);
    }
}
