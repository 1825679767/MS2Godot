using System.Globalization;
using Godot;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;
using System.Reflection;

namespace Ms2Godot.Tests;

public partial class ItemTooltipLookCheck
{
    int nextId = 20000;
    readonly List<string> wrong = new();
    TooltipLayer tips;

    void Expect(bool ok, string what)
    {
        if (ok) return;
        wrong.Add(what);
        if (wrong.Count <= 60) GD.Print("item tooltip same: FAIL " + what);
    }

    int Put(IDictionary<string, object> data, int align, (double X, double Y, double W, double H) owner, bool close = false)
    {
        var d = new Dictionary<string, object>(data);
        if (align >= 0) d["tooltipAlign"] = align; else d.Remove("tooltipAlign");
        if (close) d["closeButton"] = true;
        UiHost.Tooltips.Call("createTooltip", new object[] { ++nextId, d, new Dictionary<string, object> { ["x"] = owner.X, ["y"] = owner.Y, ["width"] = owner.W, ["height"] = owner.H } });
        return nextId;
    }

    /// <summary>Where a pinned tooltip lies after a drag of its middle by 60, 40 with the left button.</summary>
    async Task<(double X, double Y, double W, double H)?> Dragged(int id)
    {
        if (Lies(id) is not { } b) return null;
        // the click point in the window's pixels
        var stage = tips.GetViewport().GetFinalTransform() * tips.Items.GetGlobalTransformWithCanvas();
        Vector2 from = stage * new Vector2((float)(b.X + b.W / 2), (float)(b.Y + b.H / 2));
        for (int i = 0; i <= 6; i++)
        {
            var at = from + new Vector2(10 * i, 40f / 6 * i);
            Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at, Relative = new Vector2(10, 40f / 6), ButtonMask = i > 0 ? MouseButtonMask.Left : 0 });
            if (i == 0) Input.ParseInputEvent(new InputEventMouseButton { Position = at, GlobalPosition = at, ButtonIndex = MouseButton.Left, Pressed = true });
            await Frames(2);
        }
        var to = from + new Vector2(60, 40);
        Input.ParseInputEvent(new InputEventMouseButton { Position = to, GlobalPosition = to, ButtonIndex = MouseButton.Left, Pressed = false });
        await Frames(2);
        return Lies(id);
    }

    /// <summary>The pixels that differ clearly.</summary>
    static int Apart(Image a, Image b)
    {
        if (a.GetSize() != b.GetSize()) return int.MaxValue / 8;
        a.Convert(Image.Format.Rgb8); b.Convert(Image.Format.Rgb8);
        byte[] p = a.GetData(), q = b.GetData();
        int apart = 0;
        for (int i = 0; i + 2 < p.Length; i += 3)
            if (Math.Abs(p[i] - q[i]) > 16 || Math.Abs(p[i + 1] - q[i + 1]) > 16 || Math.Abs(p[i + 2] - q[i + 2]) > 16) apart++;
        return apart;
    }

    static void Take(int id) => UiHost.Tooltips.Call("destroyTooltip", new object[] { id });

    /// <summary>Where a shown tooltip lies and its size, whoever draws it.</summary>
    (double X, double Y, double W, double H)? Lies(int id)
    {
        if (tips.Items.Tips.Find(id) is { } own) return (own.X, own.Y, own.Layout.Width, own.Layout.Height);
        if (tips.Controller.TooltipById(id) is not AsDisplayObject o) return null;
        double Num(string m) => Rt.ToNumber(tips.Controller.Host.Invoke(o, m));
        return (o.x, o.y, Num("getRealW"), Num("getRealH"));
    }

    static bool Near((double X, double Y, double W, double H)? a, (double X, double Y, double W, double H)? b, double by) =>
        a is { } p && b is { } q && Math.Abs(p.X - q.X) <= by && Math.Abs(p.Y - q.Y) <= by && Math.Abs(p.W - q.W) <= by && Math.Abs(p.H - q.H) <= by;

    /// <summary>The differences that are meant: ours keeps the top of a tall tooltip on the stage; the original loses the last box
    /// under a long panel, and counts the last of its extra texts as one line; its readable font breaks a text a line earlier or later than it measures it.
    /// The line with a design's own item name keeps the room of one line in the original: where all_parts' text wraps there, as the Korean
    /// one does, the original cuts its second line and ours shows it.</summary>
    static bool Known(string sample, (double X, double Y, double W, double H)? theirs, (double X, double Y, double W, double H)? ours)
    {
        if (theirs is not { } t || ours is not { } o) return false;
        const double HintBox = 81.8, Line = 25, NameLine = 18;
        if (t.Y < 0 && o.Y == 0 && Near(t with { Y = 0 }, o, 1.01)) return true;
        if (sample is "extra_texts_long_last" or "product_limit_day" or "product_beside_worn") return o.H > t.H && Math.Abs(o.W - t.W) < 1.01;
        if (sample == "all_parts" && Math.Abs(o.H - t.H - NameLine) < 1.01 && Math.Abs(o.W - t.W) < 1.01) return true;
        if (sample.StartsWith("fill_") || sample == "compare_many")
            return Math.Abs(o.H - t.H - HintBox) < 1.01 && Math.Abs(o.W - t.W) < 1.01 || Math.Abs(o.H - t.H) < 1.01 && o.W > t.W;
        return Settings.ReadableFont && Math.Abs(o.H - t.H) <= Line && Math.Abs(o.Y - t.Y) <= Line && Math.Abs(o.X - t.X) < 1.01 && Math.Abs(o.W - t.W) < 1.01;
    }

    static string Text((double X, double Y, double W, double H)? r) => r is { } b
        ? string.Create(CultureInfo.InvariantCulture, $"{b.X:0.#},{b.Y:0.#} {b.W:0.#}x{b.H:0.#}") : "none";

    /// <summary>--same: the original tooltip and ours lie at the same place with the same size, for every sample at one place and for
    /// some at every align and owner place; an open one follows the font, the text size, the interface size and the window; a pinned one
    /// goes with its button and changes hands with the option; nothing is drawn again while nothing changes.</summary>
    async Task Same(TooltipLayer layer, string only)
    {
        tips = layer;
        bool original = Settings.OriginalInventory;
        var stage = layer.Controller.Host.Player;
        int cases = 0, bad = 0, known = 0;
        void Pair(Sample s, int align, (double X, double Y, double W, double H) owner)
        {
            (double X, double Y, double W, double H)? At(bool movie)
            {
                Settings.OriginalInventory = movie;
                int id = Put(s.Data, align, owner);
                Expect(layer.Items.Tips.Shown.Count == (movie ? 0 : 1), $"{s.Name}: drawn by the wrong side (original {movie})");
                var at = Lies(id);
                Take(id);
                return at;
            }
            var (theirs, ours) = (At(true), At(false));
            cases++;
            if (Near(theirs, ours, 1.01)) return;
            if (Known(s.Name, theirs, ours)) { known++; return; }
            bad++;
            Expect(false, $"{s.Name} align {align} owner {Text(owner)}: original {Text(theirs)}, ours {Text(ours)}");
        }
        foreach (var s in samples)
        {
            if (!only.Split(',').Any(s.Name.Contains)) continue;
            // the original gives these long texts, which no item has, less room than they need, and measures two lines as one
            if (s.Name is "long_designOrgItemName" or "long_itemCreateTime" or "long_notExchange" or "item_emoticon"
                or "fill_02" or "fill_04") continue;       // the movie loses the one box that has to go to the second column
            Pair(s, 3, (300, 200, 40, 40));
            if (cases % 8 == 0) await Frames(1);
        }
        GD.Print($"item tooltip same: {cases} samples, {bad} apart, {known} apart as known");
        (cases, bad, known) = (0, 0, 0);
        double[] xs = { 0, 0.3, 0.5, 0.7, 1 }, ys = { 0, 0.35, 0.7, 1 };
        foreach (var name in new[] { "bare", "bag_gear", "all_parts", "box_many", "compare", "item_package" })
        {
            if (samples.FirstOrDefault(s => s.Name == name) is not { } s) { Expect(false, "no sample " + name); continue; }
            for (int align = -1; align <= 9; align++)
            {
                foreach (double x in xs)
                    foreach (double y in ys) Pair(s, align, (Math.Round(x * (stage.StageW - 60)), Math.Round(y * (stage.StageH - 50)), 60, 50));
                await Frames(1);
            }
        }
        GD.Print($"item tooltip same: {cases} places, {bad} apart, {known} apart as known");

        // an open one follows what changes under it
        Settings.OriginalInventory = false;
        var gear = samples.First(s => s.Name == "bag_gear");
        var window = GetWindow().Size;
        (int size, bool font, int scale) = (Settings.TextSize, Settings.ReadableFont, Settings.UiScale);
        void Scale(int percent) { Settings.UiScale = percent; Ms2Godot.Ui.UiScale.SetExtraScale(percent); }
        foreach (var (what, change, back) in new (string, Action, Action)[]
                 {
                     ("text size", () => Settings.TextSize = 150, () => Settings.TextSize = size),
                     ("font", () => Settings.ReadableFont = !font, () => Settings.ReadableFont = font),
                     ("interface size", () => Scale(130), () => Scale(scale)),
                     ("window", () => GetWindow().Size = new Vector2I(1024, 768), () => GetWindow().Size = window),
                 })
            foreach (bool restore in new[] { false, true })
            {
                var owner = (stage.StageW - 60.0, stage.StageH - 50.0, 60.0, 50.0);
                int open = Put(gear.Data, 5, owner);
                await Frames(3);
                if (restore) back(); else change();
                await Frames(12);
                var kept = Lies(open);
                int fresh = Put(gear.Data, 5, owner);
                var made = Lies(fresh);
                Expect(Near(kept, made, 0.01), $"{what} (back {restore}): the open tooltip lies at {Text(kept)}, a new one at {Text(made)}");
                Expect(kept is { } k && k.X >= 0 && k.Y >= 0 && k.X + k.W <= stage.StageW + 0.5 && (k.Y + k.H <= stage.StageH + 0.5 || k.H > stage.StageH),
                    $"{what} (back {restore}): {Text(kept)} is not on the stage {stage.StageW:0}x{stage.StageH}");
                Take(open); Take(fresh);
                await Frames(2);
            }

        // more screen pixels per unit while one is open, as a larger window gives: the texts are drawn again with finer glyphs, as the movie's
        var root = GetViewport();
        float before = root.OversamplingOverride;
        float twice = Math.Max(2, root.GetFinalTransform().Scale.X * 1.5f);      // finer than this window draws by itself
        async Task<Image> Look(bool movie, float finer)
        {
            root.OversamplingOverride = before;
            Settings.OriginalInventory = movie;
            int id = Put(gear.Data, 5, (300, 200, 40, 40));
            await Frames(6);
            root.OversamplingOverride = finer;
            await Frames(6);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            var seen = root.GetTexture().GetImage();
            Take(id);
            await Frames(2);
            return seen;
        }
        using (var coarse = await Look(false, before))
        using (var fine = await Look(false, twice))
        using (var theirs = await Look(true, twice))
        {
            int changed = Apart(coarse, fine), left = Apart(fine, theirs);
            Expect(changed > 200, $"finer glyphs changed only {changed} pixels of an open tooltip");
            // a window that is fine already has little left to change
            if (GetViewport().GetFinalTransform().Scale.X < 1.25f) Expect(left * 4 < changed, $"with finer glyphs {left} pixels differ from the movie's, {changed} from the coarse ones");
            GD.Print($"item tooltip same: finer glyphs change {changed} pixels, {left} differ from the movie's");
        }
        root.OversamplingOverride = before;
        Settings.OriginalInventory = false;
        await Frames(2);

        // still: nothing is laid out, filled or run
        int still = Put(gear.Data, 5, (300, 200, 40, 40));
        await Frames(4);
        int fills = layer.Items.Fills;
        await Frames(60);
        Expect(layer.Items.Fills == fills, $"a still tooltip was drawn {layer.Items.Fills - fills} times in 60 frames");
        Expect(!layer.Items.IsProcessing(), "a still tooltip runs every frame");
        Take(still);
        Expect(layer.Items.Tips.Shown.Count == 0, "the tooltip stays after its owner took it away");

        // a player's picture that is still on its way: looked for again, but the tooltip is drawn anew only when it came
        int waiting = Put(new Dictionary<string, object>(gear.Data) { ["iconPath"] = "custom/none.png" }, 5, (300, 200, 40, 40));
        await Frames(2);
        fills = layer.Items.Fills;
        Expect(layer.Items.IsProcessing(), "a tooltip that waits for a player's picture does not look for it again");
        await Frames(90);
        Expect(layer.Items.Fills == fills, $"a tooltip that waits for a player's picture was drawn {layer.Items.Fills - fills} times in 90 frames");
        Take(waiting);

        // a pinned one: its button, and the option
        int pin = Put(gear.Data, 5, (300, 200, 40, 40), true);
        await Frames(2);
        Settings.OriginalInventory = true; TooltipLayer.OriginalWindowsChanged();
        await Frames(2);
        Expect(layer.Items.Tips.Shown.Count == 0 && Lies(pin) != null, "a pinned tooltip did not go to the movie with the option");
        var classicMoved = await Dragged(pin);
        Take(pin);
        Settings.OriginalInventory = false; TooltipLayer.OriginalWindowsChanged();
        pin = Put(gear.Data, 5, (300, 200, 40, 40), true);
        await Frames(2);
        var moved = await Dragged(pin);
        Expect(Near(classicMoved, moved, 1), $"a drag on a pinned tooltip leaves it at {Text(moved)}, the movie's at {Text(classicMoved)}");
        if (layer.CloseButtonPoint() is { } point)
        {
            var at = GetViewport().GetFinalTransform() * point;
            foreach (bool down in new[] { true, false })
            {
                Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at });
                Input.ParseInputEvent(new InputEventMouseButton { Position = at, GlobalPosition = at, ButtonIndex = MouseButton.Left, Pressed = down });
                await Frames(2);
            }
            Expect(Lies(pin) == null, "the pinned tooltip's button did not close it");
        }
        else Expect(false, "a pinned tooltip has no button");
        await DamagedPack(gear.Data);
        Settings.OriginalInventory = original;
        GD.Print($"item tooltip same: {(wrong.Count == 0 ? "ok" : wrong.Count + " failed")}");
        GetTree().Quit(wrong.Count == 0 ? 0 : 1);
    }

    /// <summary>UI packs that lack a part of our tooltip (a player's own or damaged ones): the original tooltip shows, never an
    /// empty one or one without that part.</summary>
    async Task DamagedPack(IDictionary<string, object> data)
    {
        const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
        FieldInfo Of(object o, string name) => o.GetType().GetField(name, Private) ?? throw new MissingFieldException(name);
        var assets = (UiAssets)Of(tips, "layerAssets").GetValue(tips);
        void Forget(Task<NativeWindowArt> art)
        {
            Of(tips, "itemArt").SetValue(tips, null);
            Of(tips, "itemArtBroken").SetValue(tips, false);
            Of(tips, "itemArtStarted").SetValue(tips, art);
        }
        Task<NativeWindowArt> Art(Action<NativePictures> more, string movie = "CommonTooltip") => NativeWindowArt.Start(assets, movie, p => { ItemTooltipCanvas.Ask(p); more(p); });
        async Task Opens(string what)
        {
            int id = Put(data, 5, (300, 200, 40, 40));
            await Frames(3);
            Expect(tips.Items.Tips.Shown.Count == 0 && Lies(id) is { H: > 40 }, what + ": the original tooltip does not show");
            Take(id);
            await Frames(1);
        }
        Forget(Art(p => p.Get("no_such_symbol")));
        await Opens("a symbol is missing");
        Forget(Art(_ => { }, "no_such_movie"));
        await Opens("the layout is missing");
        Forget(Art(p =>
        {
            var quads = p.Made.First(m => m.Picture.Quads.Count > 0).Picture.Quads;
            quads[0] = quads[0] with { File = "no_such_atlas.dds" };
        }));
        await Opens("an atlas is missing");
        // one that is there and cannot be read shows only when it is drawn: in a still part, and in the moving shine
        foreach (bool shine in new[] { false, true })
        {
            var art = Art(_ => { });
            var pics = (await art).Pictures;
            var quads = shine
                ? ((Dictionary<string, NativeSweep>)Of(pics, "sweeps").GetValue(pics))!.Values.First().Parts[0].Pictures[0].Quads
                : pics.Made.First(m => m.Picture.Quads.Count > 0).Picture.Quads;
            for (int i = 0; i < quads.Count; i++) quads[i] = quads[i] with { File = "no_such_atlas.dds" };
            Forget(art);
            await Opens(shine ? "the shine's atlas cannot be read" : "an atlas cannot be read");
        }
        Forget(null);
        int whole = Put(data, 5, (300, 200, 40, 40));
        await Frames(2);
        Expect(tips.Items.Tips.Find(whole) != null, "with whole packs again the original tooltip stays");
        Take(whole);
    }
}
