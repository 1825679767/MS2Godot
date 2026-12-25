using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/option_native.tscn, with --options-file and a user folder of its own, XDG_DATA_HOME; args after `--`: --part pages|align|window|phone, several with a comma, --plant UNITS,
/// --window-ui=native|classic, --size WxH, --text PERCENT, --shot-dir DIR): the options window of a HudScene without a session.
/// pages: every page opens and is drawn, from its top to its end; with --shot-dir a picture of each view.
/// align: where the texts of the native window stand, measured by their pixels at three interface sizes; with --plant every place it
/// measures at is moved, and it must fail.
/// window: the option "Original windows", close and reopen, an open list and larger texts while the window is open, and the cost of opening.
/// phone: the same in the layout for a phone (its density and safe edges from MS2_TOUCH_DPI and MS2_TOUCH_SAFE), taken through what
/// fingers do there. Each picture is measured (<see cref="PhoneMeasure"/>): what is not in the middle, not in line, cut, too near or
/// too small fails the check by its name.
/// align and phone run once for each size of the texts (--text 100,150). Quits with 0 when every step holds.
/// </summary>
public partial class OptionNativeCheck : Node
{
    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        if (Array.IndexOf(args, "--options-file") < 0)
        {
            GD.Print("option native: FAIL no --options-file after \"--\": the check would write the shared user option file");
            GetTree().Quit(2);
            return;
        }
        if (OS.GetName() == "Linux" && string.IsNullOrEmpty(OS.GetEnvironment("XDG_DATA_HOME")))
        {
            GD.Print("option native: FAIL no user folder of its own (XDG_DATA_HOME): the check presses Apply, which would write the shared settings");
            GetTree().Quit(2);
            return;
        }
        var size = new Vector2I(1280, 720);
        foreach (var a in args.SkipWhile(a => a != "--size").Skip(1).Take(1))
            if (a.Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        int[] texts = (args.SkipWhile(a => a != "--text").Skip(1).FirstOrDefault() ?? "100").Split(',').Select(int.Parse).ToArray();
        Settings.TextSize = texts[0];
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new OptionNativeDriver { Name = "OptionNativeDriver", Wanted = size, Texts = texts });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class OptionNativeDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    readonly List<string> fails = new();
    string shotDir, part = "pages";
    public Vector2I Wanted;
    public int[] Texts;
    readonly List<Task> saves = new();
    HudScene hud;
    int shot;

    void Check(bool ok, string what)
    {
        if (ok) return;
        fails.Add(what);
        GD.Print("option native FAIL: " + what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task<bool> Until(Func<bool> cond, int frames)
    {
        for (int i = 0; i < frames && !cond(); i++) await Frames(1);
        return cond();
    }

    T Field<T>(string name) where T : class => typeof(HudScene).GetField(name, Private)?.GetValue(hud) as T;
    OptionView View => Field<OptionView>("optionView");
    GameOptionHost Host => Field<GameOptionHost>("optionHost");
    OptionWindow Window => Host?.Movie?.Native as OptionWindow;
    static bool Native => !Settings.OriginalInventory;

    async Task Open()
    {
        typeof(HudScene).GetMethod("OpenGameOption", Private)!.Invoke(hud, new object[] { 0 });
        Check(await Until(() => View?.Movie != null && Host is { IsClosed: false }, 60), "the dialog opens");
        await Frames(40);
        Check(Window != null == Native, $"the {(Native ? "native" : "original")} window is the one that opens");
    }

    async Task Shot(string name)
    {
        await Frames(4);
        if (shotDir == null) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        Save(image, $"{++shot:00}-{name}");
    }

    /// <summary>Writes the picture beside the run: packing a large one takes longer than the step it shows.</summary>
    void Save(Image image, string name)
    {
        if (image == null || shotDir == null) return;
        int w = image.GetWidth(), h = image.GetHeight();
        var (format, bytes, path) = (image.GetFormat(), image.GetData(), Path.Combine(shotDir, name + ".png"));
        saves.Add(Task.Run(() =>
        {
            using var copy = Image.CreateFromData(w, h, false, format, bytes);
            if (copy.SavePng(path) != Error.Ok) throw new IOException("no picture " + path);
        }));
    }

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--shot-dir") shotDir = args[i + 1];
            if (args[i] == "--part") part = args[i + 1];
            if (args[i] == "--plant") plant = double.Parse(args[i + 1], System.Globalization.CultureInfo.InvariantCulture);
        }
        if (shotDir != null) DirAccess.MakeDirRecursiveAbsolute(shotDir);
        _ = Guarded();
    }

    async Task Guarded()
    {
        try
        {
            await Until(() => GetTree().CurrentScene is HudScene, 600);
            hud = GetTree().CurrentScene as HudScene;
            Check(hud != null, "the HUD is up");
            await Frames(60);
            if (hud == null) return;
            GetViewport().Disable3D = true;      // nothing here looks at the field
            foreach (string one in part.Split(','))
                foreach (int text in one is "align" or "phone" ? Texts : Texts[..1])
                {
                    Settings.TextSize = text;
                    GD.Print($"option native: {one}, texts {text}");
                    await (one switch { "pages" => Pages(), "phone" => Phone(), "align" => Align(), "window" => Switching(), _ => throw new ArgumentException("no part " + one) });
                    await Frames(10);
                }
            await Task.WhenAll(saves);
        }
        catch (Exception e) { Check(false, e.ToString()); }
        finally
        {
            GD.Print($"option native {part}: " + (fails.Count == 0 ? "OK" : $"FAIL {fails.Count}"));
            GetTree().Quit(fails.Count == 0 ? 0 : 1);
        }
    }

    /// <summary>The pages' numbers: those of both windows are the same.</summary>
    IEnumerable<int> Numbers()
    {
        if (Window is { } w) return w.Form.Groups.SelectMany(g => g.Sheets).Where(s => s.Listed).Select(s => s.Index).ToArray();
        return Enumerable.Range(1, 64).Where(i => i != 0).ToArray();
    }

    double Range()
    {
        if (Window is { } w) return w.Scroll.Last;
        var h = View.Movie.Host;
        return Ms2.Avm2.Rt.ToNumber(h.Get(h.Get(h.Entity, "m_scrollBar"), "maxPosition")) is > 0 and var last ? last : 0;
    }

    void ScrollTo(double y)
    {
        if (Window is { } w) { w.Scroll.MoveTo((int)y); return; }
        var h = View.Movie.Host;
        h.Set(h.Get(h.Entity, "m_scrollBar"), "position", y);
    }

    async Task Pages()
    {
        await Open();
        int pages = 0;
        foreach (int n in Numbers())
        {
            if (!Host.ShowTab(n)) continue;
            pages++;
            await Frames(6);
            if (shotDir == null) continue;
            await Shot($"page{n}");
            double last = Range();
            if (Window is { OnKeys: true } || last <= 0) continue;
            for (double y = 460; y < last + 460; y += 460)
            {
                ScrollTo(Math.Min(y, last));
                await Shot($"page{n}-{Math.Min(y, last):0}");
            }
        }
        Check(pages >= 14, $"{pages} pages open");
        if (Native) Check(Window != null, "every page was drawn by the native window");
        Host.Movie.Close();
        Check(await Until(() => View.Movie == null, 200), "the dialog closes");
    }
}
