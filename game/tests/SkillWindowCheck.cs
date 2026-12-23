using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Maple2.PacketLib.Tools;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/skill_window.tscn; args after `--`: --window-ui=classic|native, --size WxH, --job SUBJOB, --level N, --text-size PERCENT,
/// --shot-dir DIR, --layout, --strings, --more, --options, --life, --pad, --held): the skill window of a HudScene without a session over a book with one skill per slot state (learnt,
/// open to learn, refused by the level, full, changed by the server, passive), three tabs and both trees, driven with real mouse
/// events. The same steps run in either window, each leaving a shot, so two runs give the pictures to compare. --layout prints
/// where the original window's display list has its parts, --strings only the window's texts in the string table. Every call the
/// window makes to the client is printed ("call NAME ARGS"), so two runs also give the lists to compare. Quits with 0 when every step holds, else 1.
/// </summary>
public partial class SkillWindowCheck : Node
{
    public override void _Ready()
    {
        var size = new Vector2I(1280, 720);
        foreach (var a in OS.GetCmdlineUserArgs().SkipWhile(a => a != "--size").Skip(1).Take(1))
            if (a.Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new SkillWindowDriver { Name = "SkillWindowDriver" });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class SkillWindowDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    readonly List<string> fails = new();
    string shotDir;
    bool layout;
    int subJob = 100, level = 45;
    HudScene hud;
    int shot;
    string step = "open";
    Vector2 mouse;

    void Check(bool ok, string what)
    {
        if (ok) return;
        fails.Add(what);
        GD.Print("skill window FAIL: " + what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);

    T Field<T>(string name) where T : class => typeof(HudScene).GetField(name, Private)?.GetValue(hud) as T;

    async Task Shot(string name)
    {
        await Frames(3);
        step = name;
        if (shotDir == null) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        image?.SavePng(Path.Combine(shotDir, $"{++shot:00}-{name}.png"));
    }

    MovieDialog Dialog => Field<MovieDialog>("skillBookMovie");
    SkillBookTreeController Book => Field<SkillBookTreeController>("skillBook");

    /// <summary>A point of the window (its own coordinates) on the screen.</summary>
    Vector2 At(double x, double y)
    {
        var e = (AsDisplayObject)Dialog.Host.Entity;
        return Dialog.View.GetGlobalTransformWithCanvas() * new Vector2((float)(e.x + x), (float)(e.y + y));
    }

    /// <summary>The corner of a skill's place in the tree.</summary>
    Vector2 SkillAt(JobSkill s, double x, double y) => At(290 + s.Data.UiX * 180 + x, 119 + s.Data.UiY * 128 + y);

    static string Said(object a) => a switch
    {
        null => "null",
        double d => d.ToString("0.##"),
        AsArray l => "[" + string.Join(",", Enumerable.Range(0, (int)Rt.ToNumber(l.GetPublic("length"))).Select(i => Said(l.GetPublic(i.ToString())))) + "]",
        AsObject o when o.GetPublic("width") is not Undefined and var w => $"({Said(o.GetPublic("x"))},{Said(o.GetPublic("y"))} {Said(w)}x{Said(o.GetPublic("height"))})",
        AsObject o => "{" + string.Join(",", o.DynamicKeys.OrderBy(k => k).Select(k => k + "=" + Said(o.GetDynamic(k)))) + "}",
        _ => a.ToString(),
    };

    // what the window tells the client, the same names and arguments from either window
    void LogCalls()
    {
        var player = Dialog.Host.Player;
        var client = player.External;
        player.External = (ev, args) =>
        {
            GD.Print($"call {step} {string.Join(" ", args.Select(Said))}"
                + (ev == Dialog.Host.Id ? "" : $" [{ev}]"));
            return client(ev, args);
        };
    }

    void Move(Vector2 p, MouseButtonMask held = 0)
    {
        GetViewport().WarpMouse(p);   // a drop asks the display for the pointer, not the last event
        Input.ParseInputEvent(new InputEventMouseMotion { Position = p, GlobalPosition = p, Relative = p - mouse, ButtonMask = held });
        mouse = p;
    }

    void Button(MouseButton b, bool down) => Input.ParseInputEvent(new InputEventMouseButton
    {
        Position = mouse, GlobalPosition = mouse, ButtonIndex = b, Pressed = down,
        ButtonMask = down ? b == MouseButton.Right ? MouseButtonMask.Right : MouseButtonMask.Left : 0,
    });

    async Task Click(Vector2 p, MouseButton b = MouseButton.Left)
    {
        Move(p); await Frames(2);
        Button(b, true); await Frames(2);
        Button(b, false); await Frames(2);
    }

    /// <summary>The look of the button in this box of the window while it is held, left and met again.</summary>
    async Task Held(string what, Rect2 box)
    {
        var part = new Rect2(At(box.Position.X, box.Position.Y), At(box.End.X, box.End.Y) - At(box.Position.X, box.Position.Y));
        var wrong = await HeldLight.Wrong(this, what, part, At(470, 12), (p, held) => Move(p, held ? MouseButtonMask.Left : 0), down => Button(MouseButton.Left, down));
        Check(wrong == null, wrong);
    }

    async Task Hover(string name, Vector2 p, bool press = false)
    {
        Move(p); await Seconds(0.4);
        await Shot(name + "-over");
        if (!press) return;
        Button(MouseButton.Left, true); await Frames(8);
        await Shot(name + "-down");
        Move(new Vector2(3, 3), MouseButtonMask.Left); await Frames(2);     // let go outside: no click
        Button(MouseButton.Left, false); await Frames(2);
    }

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        layout = args.Contains("--layout");
        for (int i = 0; i + 1 < args.Length; i++)
            switch (args[i])
            {
                case "--shot-dir": shotDir = args[i + 1]; break;
                case "--job": subJob = int.Parse(args[i + 1]); break;
                case "--level": level = int.Parse(args[i + 1]); break;
            }
        if (shotDir != null) DirAccess.MakeDirRecursiveAbsolute(shotDir);
        _ = Guarded();
    }

    async Task Guarded()
    {
        try { await Run(); }
        catch (Exception e) { Check(false, e.ToString()); }
        GD.Print("skill window: " + (fails.Count == 0 ? "OK" : $"FAIL {fails.Count}"));
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    /// <summary>A book of the job at a rank with the states mixed: every third skill the level allows is learnt (its level 1, 3 or
    /// the highest), every fifth marked as changed.</summary>
    SkillBook Mixed(JobTable jobs, int rank)
    {
        int n = 0;
        return new SkillBook
        {
            Rank = rank, JobGroup = subJob / 10,
            Skills = jobs.GetJobData(subJob / 10).Skills.Select(r =>
            {
                n++;
                bool open = r.GetRequireLevel(1) <= level;
                int max = Math.Max(1, (int)jobs.GetSkillMaxLevel(r.SkillId));
                bool learnt = r.IsLearn || open && n % 3 != 0;
                return new BookSkill((int)r.SkillId, learnt ? Math.Min(max, n % 4 == 0 ? max : n % 4 == 1 ? 3 : 1) : 1, n % 5 == 0, learnt, false);
            }).ToList(),
        };
    }

    void PrintLayout(AsDisplayObject o, string indent, int depth)
    {
        GD.Print($"layout {indent}{o.name} {o.GetType().Name} @{o.x:0.##},{o.y:0.##} s{o.scaleX:0.###},{o.scaleY:0.###} a{o.alpha:0.##} v{o.visible}"
            + (o is AsInteractiveObject { doubleClickEnabled: true } ? " double" : "") + Heard(o)
            + (o is AsMovieClip m ? $" f{m.currentFrame} {m.currentLabel}" : "") + (o is AsTextField t ? $" \"{t.text}\"" : ""));
        if (depth > 0 && o is AsContainer c)
            for (int i = 0; i < c.numChildren; i++) if (c.getChildAt(i) is { } k) PrintLayout(k, indent + "  ", depth - 1);
    }

    // the mouse events a part listens to
    static string Heard(AsDisplayObject o)
    {
        string all = "";
        foreach (var e in MouseEvents) if (o.hasEventListener(e)) all += "," + e;
        return all.Length > 0 ? " hears " + all[1..] : "";
    }
    static readonly string[] MouseEvents = { "click", "doubleClick", "mouseDown", "mouseUp", "rightClick", "rightMouseDown", "rightMouseUp", "buttonClick", "press", "buttonPress" };

    // the movies' own string table: the window's texts
    void PrintStrings()
    {
        var assets = Field<UiAssets>("assets");
        assets.Str("$s_skill_title");
        var table = (Dictionary<string, string>)typeof(UiAssets).GetField("strings", Private)!.GetValue(assets);
        foreach (var (k, v) in table.Where(e => e.Key.Contains("s_skill")).OrderBy(e => e.Key)) GD.Print($"string {k} = {v.Replace("\n", "\\n")}");
    }

    async Task Run()
    {
        while ((hud = GetTree().CurrentScene as HudScene) == null || Field<UiModel>("hudModel") == null) await Frames(1);
        await Seconds(2);
        var args = OS.GetCmdlineUserArgs();
        if (args.Contains("--strings")) { PrintStrings(); return; }
        var model = Field<UiModel>("hudModel");
        var jobs = model.Tables.Skills.Jobs;
        model.Player.SubJob = subJob;
        model.Player.Level = level;
        if (Array.IndexOf(args, "--text-size") is >= 0 and var at) Settings.TextSize = int.Parse(args[at + 1]);
        Move(new Vector2(3, 3));
        typeof(HudScene).GetMethod("OpenSkillBook", Private)!.Invoke(hud, null);
        await Seconds(1);
        var c = Book;
        Check(c.Native != null == args.Contains("--window-ui=native"), "the window asked for opens");
        if (Field<Ms2Godot.Ui.Native.NativeWindowArt>("skillArt")?.Pictures is { } pics)
        {
            Check(!pics.Missing.Any(), "parts the pictures lack: " + string.Join("; ", pics.Missing));
            Check(pics.Late.Count == 0, "pictures made on the main thread: " + string.Join("; ", pics.Late));
        }
        if (args.Contains("--options")) { await CheckOptions(c.Native != null); return; }
        if (args.Contains("--life")) { await CheckLife(); return; }
        LogCalls();
        GD.Print($"skill window: movie {c.Movie}, job {subJob}, level {level}, {jobs.GetJobData(subJob / 10).Skills.Count()} skills");
        var window = (AsDisplayObject)Dialog.Host.Entity;
        GD.Print($"skill window: at {window.x:0.###},{window.y:0.###} size {window.width:0.###}x{window.height:0.###}");
        await Shot("new-character");

        for (int r = 1; r <= 3; r++) for (int s = 0; s < 1; s++)
            { if (!c.Points.BySource.TryGetValue(s, out var g)) c.Points.BySource[s] = g = new(); g[r] = 90; c.Points.ByRank[r] = 90; }
        c.OnJob(1, Mixed(jobs, 2));
        SkillTreeTab Tab(long id, string name) => new(id, name, new List<(int, int)>());
        c.OnSkillBookTree(SkillBookTreePacket.Read(new ByteReader(SkillBookTreePacket.WriteTabs(3, 1, new[] { Tab(1, "Boss"), Tab(2, "Field 2") }))));
        await Seconds(1);
        await Shot("mixed");
        if (c.Native != null) Check(Cuts(Dialog) == 0, $"every caption shows its whole text ({Cuts(Dialog)} are cut)");
        if (layout) PrintLayout((AsDisplayObject)Dialog.Host.Entity, "", 4);

        var shown = c.Jobs.GetSkills(false, true).Where(s => s.Data != null && !s.IsSubSkill && s.JobLevel == c.JobLevel && s.Data.UiX >= 0).ToList();
        GD.Print("skill window: " + string.Join(" ", shown.Select(s => $"{s.Id}@{s.Data.UiX},{s.Data.UiY}:{(s.Learned ? s.Level : 0)}{(c.Simulator.CanLevelUp(s.Id) ? "+" : "")}{(s.Changed ? "!" : "")}")));
        var up = shown.FirstOrDefault(s => c.Simulator.CanLevelUp(s.Id));
        var refused = shown.FirstOrDefault(s => !c.Simulator.CanLevelUp(s.Id) && !s.Learned);
        var learnt = shown.FirstOrDefault(s => s.Learned);
        if (learnt != null) await Hover("learnt", SkillAt(learnt, 40, 43), true);
        if (refused != null)
        {
            await Hover("refused", SkillAt(refused, 40, 43));
            Move(SkillAt(refused, 76, 94)); await Seconds(0.4); await Shot("refused-plus");
        }
        int LevelOf(uint id) => c.Simulator.GetEditSkill(id) is { Learned: true } s ? s.Level : 0;
        if (up != null)
        {
            int before = LevelOf(up.Id);
            await Hover("plus", SkillAt(up, 76, 94), true);
            Check(LevelOf(up.Id) == before, "a button let go outside does nothing");
            await Click(SkillAt(up, 76, 94));
            await Frames(6); await Shot("raised-1");
            Move(new Vector2(3, 3)); await Seconds(1.5); await Shot("raised-2");
            Check(LevelOf(up.Id) == before + 1, $"a click on the plus button raises the skill by one ({before} -> {LevelOf(up.Id)})");
            await Hover("minus", SkillAt(up, -1, 94), true);
        }
        await Hover("save", At(584, 902), true);
        await Hover("reset", At(453, 902), true);
        await Hover("distribute", At(347, 902), true);
        await Hover("lapenshard", At(100, 440), true);
        await Hover("points", At(120, 905));
        await Hover("tab", At(270, 76), true);
        await Hover("close", At(940, 32), true);
        await Click(At(270, 76)); await Seconds(0.5); await Shot("tab-2");
        await Click(At(100, 310)); await Seconds(1.2); Move(new Vector2(3, 3)); await Seconds(0.6); await Shot("rank-2");
        if (layout) PrintLayout((AsDisplayObject)Dialog.Host.Entity, "", 2);
        if (args.Contains("--held"))
        {
            // the second tab and the second rank are open now
            await Held("close", new Rect2(927, 19, 24, 24)); await Held("lapenshard", new Rect2(50, 390, 68, 95));
            await Held("rank", new Rect2(50, (float)SkillWindow.RankTop(0), 68, 95)); await Held("tab", new Rect2(13, 60, 170, 30));
        }
        if (args.Contains("--more")) await More(up, shown.FirstOrDefault(s => s.Learned && !s.Changed && model.Tables.Skills.GetSkillData(s.Id) is { IsPassive: false } && s.Id != up?.Id));
        if (args.Contains("--pad")) await Pad(up, LevelOf);
        GD.Print("skill window: movie errors: " + string.Join("; ", Dialog.Host.Player.RT.Errors.Take(5)));
    }

    /// <summary>--more: a tab clicked twice and with the right button, skills pulled out of the window, a right click on a skill.</summary>
    async Task More(JobSkill up, JobSkill learnt)
    {
        await Hover("points-below", At(120, 930));
        await Click(At(100, 180)); await Seconds(1); step = "rank-1";
        await Click(At(98, 76)); await Seconds(1); await Shot("tab-1");
        await Click(At(98, 76), MouseButton.Right); await Seconds(0.4); await Shot("tab-right");
        Move(new Vector2(3, 3)); await Seconds(0.4);
        if (learnt != null)
        {
            var wrong = await DraggedPicture.Wrong(this, "skill", SkillAt(learnt, 40, 43), At(410, 157), At(1, 0).X - At(0, 0).X,
                (p, held) => Move(p, held ? MouseButtonMask.Left : 0), down => Button(MouseButton.Left, down));
            Check(wrong == null, wrong);
            Move(new Vector2(3, 3)); await Seconds(0.4);
        }
        foreach (var (name, s) in new[] { ("learnt", learnt), ("raised", up) })
        {
            if (s == null) continue;
            await Click(SkillAt(s, 40, 43), MouseButton.Right); await Seconds(0.3); await Shot(name + "-right");
            Move(SkillAt(s, 40, 43)); await Frames(2);
            Button(MouseButton.Left, true); await Frames(2);
            for (int i = 1; i <= 6; i++) { Move(SkillAt(s, 40 + i * 12, 43 + i * 6), MouseButtonMask.Left); await Frames(2); }
            await Shot(name + "-pulled");
            Button(MouseButton.Left, false); await Frames(4);
            Move(new Vector2(3, 3)); await Seconds(0.4); await Shot(name + "-dropped");
        }
        Move(At(98, 76)); await Frames(2);
        for (int i = 0; i < 2; i++) { Button(MouseButton.Left, true); await Frames(1); Button(MouseButton.Left, false); await Frames(1); }
        await Seconds(0.5); await Shot("tab-twice");
    }

    /// <summary>--pad: the select button turns the pad's cursor mode on, the left stick moves the cursor onto a plus button and pressing that
    /// stick (the default left click) raises the skill. The pad is a connect signal and its events, no device.</summary>
    async Task Pad(JobSkill up, Func<uint, int> LevelOf)
    {
        if (up == null) { Check(false, "no skill to raise with the pad"); return; }
        await Click(At(98, 76)); await Seconds(0.6);
        await Click(At(100, 180)); await Seconds(1.2);
        bool use = GameOptions.GamePad.Use;
        GameOptions.GamePad.Use = true;
        Input.Singleton.EmitSignal(Input.SignalName.JoyConnectionChanged, 0, true);
        await Frames(4);
        try
        {
            await PadPress(JoyButton.Back);
            Check(PadInput.Shared.CursorMode, "the select button turns the cursor mode on");
            var plus = SkillAt(up, 76, 94);
            Move(plus - new Vector2(90, 0)); await Frames(4);
            // short pushes, the place read once each has arrived: the longer the way left, the further the stick
            for (int i = 0; i < 200; i++)
            {
                float left = plus.X - GetViewport().GetMousePosition().X;
                if (Math.Abs(left) <= 5) break;
                PadStick(Math.Sign(left) * Math.Clamp(Math.Abs(left) / 100f, 0.3f, 0.8f)); await Frames(1);
                PadStick(0); await Frames(4);
            }
            await Seconds(0.4); await Shot("pad-over");
            float off = GetViewport().GetMousePosition().X - plus.X;
            Check(Math.Abs(off) < 10, $"the stick moves the cursor onto the plus button ({off:0.#} px off)");
            int before = LevelOf(up.Id);
            await PadPress(JoyButton.LeftStick);
            await Shot("pad-raised");
            Check(LevelOf(up.Id) == before + 1, $"the pad's click raises the skill by one ({before} -> {LevelOf(up.Id)})");
            await PadPress(JoyButton.Back);
            Check(!PadInput.Shared.CursorMode, "the select button turns the cursor mode off");
        }
        finally
        {
            PadStick(0);
            GameOptions.GamePad.Use = use;
            Input.Singleton.EmitSignal(Input.SignalName.JoyConnectionChanged, 0, false);
        }
    }

    static void PadStick(float x) => Input.ParseInputEvent(new InputEventJoypadMotion { Device = 0, Axis = JoyAxis.LeftX, AxisValue = x });

    async Task PadPress(JoyButton b)
    {
        foreach (bool down in new[] { true, false })
        {
            Input.ParseInputEvent(new InputEventJoypadButton { Device = 0, ButtonIndex = b, Pressed = down, Pressure = down ? 1f : 0f });
            await Frames(5);
        }
    }
}
