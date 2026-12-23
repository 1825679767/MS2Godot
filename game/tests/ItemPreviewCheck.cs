using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2.Ui.Items;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Scene check (res://tests/item_preview.tscn, needs the game data and a display) of the picture or film under an item's tooltip,
/// for the client's own tooltips and, with --window-ui=classic, for the tooltip movie's:
/// <list type="bullet">
/// <item>a picture stands in its box at its own size; a worker decodes it at the first open, and the second open shows it at once
/// and decodes nothing;</item>
/// <item>a tooltip closed before its picture is there lets it go;</item>
/// <item>a film runs, a closed tooltip's player holds nothing, and of a compared pair one film runs;</item>
/// <item>an item whose file the packs lack opens no box.</item>
/// </list>
/// Prints what a picture costs at the first and the second open. MS2_PREVIEW_SHOTS=&lt;dir&gt; saves the screens. Quits with 0 when
/// it holds, else 1.
/// </summary>
public partial class ItemPreviewCheck : Node
{
    const int Named = 70300006, Film = 34000016, OtherFilm = 20210001, Lacking = 70700019;
    static readonly int[] Closed = { 70300001, 70300002, 70300003, 70300004, 70300005, 70300007, 70300008, 70300009 };

    readonly List<string> fails = new();
    readonly Dictionary<string, object> rect = new() { ["x"] = 300.0, ["y"] = 60.0, ["width"] = 40.0, ["height"] = 40.0 };
    TooltipLayer layer;
    UiAssets assets;
    UiModel model;
    int next = 100;

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception e) { GD.PrintErr($"item preview: FAIL {e}"); GetTree().Quit(1); }
    }

    void Is(bool ok, string what) { if (!ok) fails.Add(what); }
    async System.Threading.Tasks.Task Frame(int n = 1) { while (n-- > 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    bool Native => layer.Items.Tips.Shown.Count > 0;
    int Waiting => layer.PicturesWaiting + layer.Items.PicturesWaiting;
    IEnumerable<VideoPlayerNode> Players => layer.Films.Select(f => f.Player).Concat(layer.Items.Films);

    Dictionary<string, object> Data(int id)
    {
        var t = new ItemTooltip(model, 0) { Localize = k => k };
        return t.FillById(id, 1) ? new Dictionary<string, object>(t.Data) : null;
    }

    int Open(object data)
    {
        UiHost.Tooltips.Call("createTooltip", new[] { ++next, data, rect });
        return next;
    }

    static void Close(int id) => UiHost.Tooltips.Call("destroyTooltip", new object[] { id });

    async System.Threading.Tasks.Task<Image> Shot(string name)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var img = GetViewport().GetTexture().GetImage();
        img.Convert(Image.Format.Rgba8);
        if (System.Environment.GetEnvironmentVariable("MS2_PREVIEW_SHOTS") is { Length: > 0 } dir)
            img.SavePng($"{dir}/{name}.png");
        return img;
    }

    async System.Threading.Tasks.Task<bool> Until(Func<bool> done, int frames = 1200)
    {
        for (int i = 0; i < frames && !done(); i++) await Frame();
        return done();
    }

    async System.Threading.Tasks.Task Run()
    {
        layer = TooltipLayer.Ensure(this);
        if (layer == null) { GD.PrintErr("item preview: no data"); GetTree().Quit(1); return; }
        var packs = PackSet.Shared(Settings.DataDir);
        assets = UiAssets.Shared(packs);
        model = new UiModel(GameTables.Shared(packs, assets.Language));
        layer.PrepareItems();

        // the tooltip's own art, texts and icon first, so the opens below differ by the preview only
        var plain = Data(Named);
        string file = plain?["itemMovie"] as string;
        string entry = As3View.PackImage("img://icon:" + file);
        Is(!string.IsNullOrEmpty(entry), $"item {Named} names a picture (\"{file}\")");
        plain["itemMovie"] = "";
        bool wantNative = !Settings.OriginalInventory;
        await Until(() =>
        {
            int id = Open(plain);
            bool up = wantNative ? Native : layer.Controller.Open.Count > 0;
            Close(id);
            return up;
        });
        int first = Open(plain);
        await Frame(20);
        Is(Native == wantNative, $"the tooltips are drawn by the {(wantNative ? "client" : "movie")}");
        Close(first);
        await Frame(5);

        // what the read and decode cost when the main thread did them
        var watch = Stopwatch.StartNew();
        using var source = Pixels(new UiAssets(packs).ImageFile(entry));
        double decodeMs = watch.Elapsed.TotalMilliseconds;
        Is(source != null, $"{entry} decodes");

        await Pictures(source, decodeMs);
        await ClosedEarly();
        await Films();

        int lacking = Open(Data(Lacking));
        await Frame(10);
        Is(!Players.Any(p => p.MovieName != null && p.Playing) && !HasBox(Data(Lacking)), $"item {Lacking} opens a box for a file the packs lack");
        await Shot("lacking");
        Close(lacking);

        GD.Print($"item preview: {(fails.Count == 0 ? "ok" : "FAIL " + string.Join("; ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static bool HasBox(Dictionary<string, object> data) => data["itemMovie"] is string { Length: > 0 };

    static Image Pixels(Texture2D tex)
    {
        var img = tex?.GetImage();
        img?.Convert(Image.Format.Rgba8);
        return img;
    }

    async System.Threading.Tasks.Task Pictures(Image source, double decodeMs)
    {
        double[] call = new double[2], shown = new double[2], frame = new double[2];
        Vector2I?[] at = new Vector2I?[2];
        for (int i = 0; i < 2; i++)
        {
            var data = Data(Named);
            int soon = assets.ImagesSoon, decodes = assets.ImageDecodes;
            await Frame();
            var watch = Stopwatch.StartNew();
            int id = Open(data);
            call[i] = watch.Elapsed.TotalMilliseconds;
            await Frame();
            frame[i] = watch.Elapsed.TotalMilliseconds;
            if (i == 1) Is(Waiting == 0, "the second open waits for its picture");
            // the movie asks for its picture in the frame after it is made
            if (i == 0) Is(await Until(() => assets.ImagesSoon > soon && Waiting == 0), "the picture never came");
            shown[i] = watch.Elapsed.TotalMilliseconds;
            await Frame(3);
            using var shot = await Shot($"picture{i + 1}");
            at[i] = Find(shot, source);
            Is(assets.ImagesSoon - soon == (i == 0 ? 1 : 0), $"open {i + 1}: {assets.ImagesSoon - soon} pictures read by a worker");
            Is(assets.ImageDecodes == decodes, $"open {i + 1}: {assets.ImageDecodes - decodes} pictures decoded on the main thread");
            Is(at[i] != null, $"open {i + 1}: the picture is not on the screen at its own size");
            Close(id);
            await Frame(5);
        }
        Is(at[0] == at[1], $"the picture stands at {at[0]} and then at {at[1]}");
        using var after = await Shot("closed");
        Is(Find(after, source) == null, "the picture stays after its tooltip closed");
        GD.Print($"item preview: picture {source.GetWidth()}x{source.GetHeight()} at {at[0]} in scale {layer.Items.GetGlobalTransformWithCanvas().Scale.X:F3}; read and decode {decodeMs:F2} ms, on a worker; " +
                 $"first open: call {call[0]:F2} ms, there after {shown[0]:F1} ms; second open: call {call[1]:F2} ms, with its frame {frame[1]:F1} ms");
    }

    async System.Threading.Tasks.Task ClosedEarly()
    {
        int tried = 0;
        foreach (int item in Closed)
        {
            if (Data(item) is not { } data || !HasBox(data)) continue;
            // its icon first: that one is no preview
            int bare = Open(new Dictionary<string, object>(data) { ["itemMovie"] = "" });
            await Frame(5);
            Close(bare);
            await Frame(2);
            int soon = assets.ImagesSoon, decodes = assets.ImageDecodes;
            Close(Open(data));      // in one frame: the movie's loader asks for the picture in the next one
            await Frame(5);
            // no worker decodes while this thread has the gate, so the picture cannot be there before the close
            System.Threading.Monitor.Enter(EngineCalls.Gate);
            bool waited;
            try
            {
                int id = Open(data);
                for (int i = 0; i < 5 && Waiting == 0; i++) await Frame();
                waited = Waiting > 0;
                Close(id);
                Is(Waiting == 0, $"item {item}: its picture is waited for after the tooltip closed");
            }
            finally { System.Threading.Monitor.Exit(EngineCalls.Gate); }
            await Frame(30);
            Is(waited, $"item {item}: no picture was waited for");
            tried++;
            Is(assets.ImagesSoon == soon, $"item {item}: a picture nobody waits for arrived");
            Is(assets.ImageDecodes == decodes, $"item {item}: its picture was decoded on the main thread after the tooltip closed");
        }
        Is(tried > 0, "no item to close early");
    }

    async System.Threading.Tasks.Task Films()
    {
        int id = Open(Data(Film));
        Is(await Until(() => Players.Any(p => p.HasFrame)), $"the film of item {Film} never showed");
        var player = Players.FirstOrDefault(p => p.HasFrame);
        if (player != null)
        {
            double t = player.Time;
            using var one = await Shot("film1");
            Is(await Until(() => player.Time > t + 0.3), "the film stands");
            using var two = await Shot("film2");
            Is(!one.GetData().AsSpan().SequenceEqual(two.GetData()), "the film's picture does not change");
            Is(!player.SoundPlaying, "a tooltip's film has a sound");
            Close(id);
            await Frame(2);
            Is(!player.HasFrame && !player.Playing && player.Video == null, "a closed tooltip's player keeps its film");
        }
        else Close(id);

        // the hovered item's film runs, the other's stands at its first picture
        var hovered = new ItemTooltip(model, 0) { Localize = k => k };
        Item Of(int item) => Item.Create(model.Tables.Items, item, 1);
        if (!hovered.FillCompare(Of(Film), Of(OtherFilm))) { fails.Add("no compare tooltip"); return; }
        id = Open(hovered.Data);
        Is(await Until(() => Players.Count(p => p.HasFrame) == 2), $"{Players.Count(p => p.HasFrame)} films of a compared pair show");
        await Frame(30);
        var running = Players.Where(p => p.HasFrame && !p.Hold).ToList();
        Is(running.Count == 1, $"{running.Count} films run at once");
        Is(running.All(p => p.MovieName?.Contains($"{OtherFilm}") == true), $"{string.Join(", ", running.Select(p => p.MovieName))} runs, not the hovered item's film");
        foreach (var held in Players.Where(p => p.HasFrame && p.Hold))
        {
            double t = held.Time;
            await Frame(10);
            Is(held.Time == t, "a held film runs");
        }
        GD.Print($"item preview: compared pair runs {string.Join(", ", running.Select(p => p.MovieName))}");
        await Shot("pair");
        Close(id);
        await Frame(2);
        Is(!Players.Any(p => p.HasFrame || p.Playing), "a film goes on after its tooltip closed");
    }

    /// <summary>Where the picture stands on the screen at its own size (in the tooltip layer's scale), or null: the place where
    /// sample points of it match best, half of them from its coloured part, if nearly all of them do.</summary>
    Vector2I? Find(Image shot, Image picture)
    {
        using var scaled = (Image)picture.Duplicate();
        var scale = layer.Items.GetGlobalTransformWithCanvas().Scale;
        scaled.Resize((int)Math.Round(picture.GetWidth() * scale.X), (int)Math.Round(picture.GetHeight() * scale.Y), Image.Interpolation.Bilinear);
        byte[] s = shot.GetData(), p = scaled.GetData();
        int sw = shot.GetWidth(), sh = shot.GetHeight(), pw = scaled.GetWidth(), ph = scaled.GetHeight();
        var plain = new List<(int X, int Y, int At)>();
        var coloured = new List<(int X, int Y, int At)>();
        for (int i = 0; i < 40000 && plain.Count + coloured.Count < 60; i++)
        {
            int x = 8 + (int)(i * 7919L % (pw - 16)), y = 8 + (int)(i * 104729L % (ph - 16)), at = (y * pw + x) * 4;
            if (p[at + 3] != 255) continue;
            int spread = Math.Max(p[at], Math.Max(p[at + 1], p[at + 2])) - Math.Min(p[at], Math.Min(p[at + 1], p[at + 2]));
            var into = spread > 60 ? coloured : plain;
            if (into.Count < 30) into.Add((x, y, at));
        }
        if (coloured.Count < 30) { fails.Add("the picture has too little colour to look for"); return null; }
        var points = coloured.Concat(plain).ToArray();
        int best = int.MaxValue;
        Vector2I? found = null;
        for (int y = 0; y + ph <= sh; y++)
            for (int x = 0; x + pw <= sw; x++)
            {
                int bad = 0, off = 0;
                foreach (var q in points)
                {
                    int at = ((y + q.Y) * sw + x + q.X) * 4;
                    int d = Math.Abs(s[at] - p[q.At]) + Math.Abs(s[at + 1] - p[q.At + 1]) + Math.Abs(s[at + 2] - p[q.At + 2]);
                    off += d;
                    if (d > 90 && ++bad > 10 || off >= best) { bad = 99; break; }
                }
                if (bad <= 10) (best, found) = (off, new Vector2I(x, y));
            }
        return found;
    }
}
