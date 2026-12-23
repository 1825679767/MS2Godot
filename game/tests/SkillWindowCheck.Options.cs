using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>--options: another font or text size while the window is open and while it is closed, and UI packs that lack a part.</summary>
public partial class SkillWindowDriver
{
    async Task Reopen()
    {
        Book?.CloseAtOnce(); await Frames(3);
        typeof(HudScene).GetMethod("OpenSkillBook", Private)!.Invoke(hud, null);
        Move(new Vector2(3, 3));
        await Seconds(1);
    }

    /// <summary>The pixels of the window's texts that stand still: tabs, level labels, buttons with the points.</summary>
    async Task<byte[][]> Texts()
    {
        await Frames(3);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        return new[] { (13, 62, 430, 26), (160, 112, 80, 690), (24, 890, 880, 30) }.Select(r =>
        {
            Vector2 a = At(r.Item1, r.Item2), b = At(r.Item1 + r.Item3, r.Item2 + r.Item4);
            using var part = image.GetRegion(new Rect2I((Vector2I)a, (Vector2I)(b - a)));
            return part.GetData();
        }).ToArray();
    }

    /// <summary>The world moves behind the buttons that let it through: a colour a few steps off is no other text.</summary>
    static bool Same(byte[] a, byte[] b)
    {
        for (int i = 0; i < a.Length; i++) if (Math.Abs(a[i] - b[i]) > 8) return false;
        return true;
    }

    static bool Same(byte[][] a, byte[][] b) => a.Zip(b).All(p => Same(p.First, p.Second));

    async Task CheckOptions(bool native)
    {
        bool font = Settings.ReadableFont;
        int size = Settings.TextSize;
        foreach (var (name, change, back) in new (string, Action, Action)[]
        {
            ("font", () => Settings.ReadableFont = !font, () => Settings.ReadableFont = font),
            ("text-size", () => Settings.TextSize = size == 125 ? 100 : 125, () => Settings.TextSize = size),
        })
        {
            await Reopen();
            var before = await Texts();
            change(); await Seconds(0.5);
            var idle = await Texts();
            await Shot(name);
            await Reopen();
            await Shot(name + "-fresh");
            if (!native) { back(); continue; }
            var fresh = await Texts();
            if (name == "font") Check(before.Zip(idle).All(p => !Same(p.First, p.Second)), "another font: every text of the open window changes");
            Check(Same(fresh, idle), $"another {name}: the open window looks as a newly opened one");
            Book.CloseAtOnce(); await Frames(3);
            back();
            await Reopen();
            Check(Same(await Texts(), before), $"the {name} set back while the window was closed counts at its next open");
        }
        if (native) await CheckDamagedPack();
    }

    /// <summary>UI packs that lack a part of the native window: the original window opens, never an empty one.</summary>
    async Task CheckDamagedPack()
    {
        var assets = Field<UiAssets>("assets");
        void Set(string name, object value) => typeof(HudScene).GetField(name, Private)!.SetValue(hud, value);
        void Forget(Task<NativeWindowArt> art) { Set("skillArt", null); Set("skillArtBroken", false); Set("skillArtStarted", art); }
        Task<NativeWindowArt> Art(Action<NativePictures> more, string movie = SkillCanvas.Movie) => NativeWindowArt.Start(assets, movie, p => { SkillCanvas.Ask(p); more(p); });
        async Task Opens(string what)
        {
            await Reopen(); await Shot("damaged");
            Check(Book is { Native: null } && Dialog is { Loaded: true }, what + ": the original window opens");
            Book?.CloseAtOnce(); await Frames(3);
        }
        Book?.CloseAtOnce(); await Frames(3);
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
        var good = Art(_ => { });       // an atlas that is there and cannot be read shows only when its first picture is drawn
        string file = (await good).Pictures.AtlasFiles()[0];
        var pages = (Dictionary<string, WeakReference<Texture2D>>)typeof(UiAssets).GetProperty("SharedAtlases", Private)!.GetValue(assets)!;
        WeakReference<Texture2D> was;
        lock (pages) { pages.TryGetValue(file, out was); pages[file] = null; }
        Forget(good);
        await Opens("an atlas cannot be read");
        lock (pages) { if (was == null) pages.Remove(file); else pages[file] = was; }
        Forget(null);
    }
}
