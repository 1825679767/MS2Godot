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
using Ms2.Ui.Touch;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>The notice lines of the HUD (uisystemtext) on a phone, measured: letters at least as large as the phone chat's, two lines at
/// most, the whole text, in the middle, inside the safe area, clear of the buttons, the keyboard, the corner parts and the first-run help.
/// The texts are the longest refusals of the language's own table. <c>--size WxH --text 100..150 --language XX --shot-dir D</c>;
/// <c>--form pc|tablet</c>: the lines keep the client's place and size.</summary>
public partial class PhoneNoticeCheck : Node
{
    public override void _Ready()
    {
        var size = new Vector2I(3120, 1440);
        if (MailWindowCheck.Arg("--size")?.Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        bool pc = MailWindowCheck.Arg("--form") == "pc";
        Settings.TouchMode = pc ? TouchOptions.Mode.Off : TouchOptions.Mode.On;
        TouchDisplay.TestDevice = !pc;
        Settings.TextSize = int.Parse(MailWindowCheck.Arg("--text") ?? "100");
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new PhoneNoticeDriver { Name = "PhoneNoticeDriver", Wanted = size });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class PhoneNoticeDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    public Vector2I Wanted;
    readonly List<string> fails = new();
    HudScene hud;
    string shotDir;

    void Check(bool ok, string what) { if (ok) return; fails.Add(what); GD.Print("phone notice FAIL: " + what); }
    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
    T Field<T>(string name) where T : class => typeof(HudScene).GetField(name, Private)?.GetValue(hud) as T;
    MovieDialog Movie => Field<MovieDialog>("systemText");

    public override void _Ready() { shotDir = MailWindowCheck.Arg("--shot-dir"); _ = Guarded(); }

    async Task Guarded()
    {
        try { await Run(); }
        catch (Exception e) { Check(false, e.ToString()); }
        GD.Print("phone notice: " + (fails.Count == 0 ? "OK" : $"FAIL {fails.Count}"));
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    const float ChatLetters = 34, OpenChatLetters = 40;     // the phone chat's, at the reference height
    static readonly (int Type, string Clip, float Letters, bool Older)[] Lines =
    [
        (SystemTextController.FieldName, "m_fieldMessage", ChatLetters, false),     // it waits for the yellow line
        (SystemTextController.Warning, "m_gameWarnMessage", OpenChatLetters, true), (SystemTextController.Warning2, "m_gameWarnMessage2", ChatLetters, false),
        (SystemTextController.Info, "m_gameInfoMessage", ChatLetters, false), (SystemTextController.Info2, "m_gameInfoMessage2", ChatLetters, false),
        (SystemTextController.Quest, "m_questMessage", 0, true), (SystemTextController.Gm, "m_gmMessage", ChatLetters, false),
        (SystemTextController.Letter, "m_letterMessage", ChatLetters, false),
        (SystemTextController.Emergency, "m_emergency", ChatLetters, false), (SystemTextController.Interact, "m_interactMessage", ChatLetters, false),
        (SystemTextController.GuildMegaphone, "m_guildMegaphoneMessage", ChatLetters, true), (SystemTextController.AiWarning, "m_aiWarningMessage", ChatLetters, true),
    ];

    T Call<T>(string name, params object[] args) => (T)typeof(HudScene).GetMethod(name, Private).Invoke(hud, args);
    Rect2 Place(TouchHudPart part) => Call<Rect2>("TouchPlaceBox", part);
    Rect2 Help => (Rect2)typeof(HudScene).GetField("touchHelpBox", Private).GetValue(hud);
    AsMovieClip Clip(string name) => ((AsContainer)Movie.Host.Entity).Children.First(c => c.InstanceName == name) as AsMovieClip;

    static IEnumerable<AsTextField> Texts(AsContainer of)
    {
        foreach (var c in of.Children)
            if (c is AsTextField f) yield return f;
            else if (c is AsContainer inner) foreach (var t in Texts(inner)) yield return t;
    }

    Vector2 Pixel(AsDisplayObject o, double x, double y)
    {
        var (gx, gy) = o.LocalToGlobal(x, y);
        return Movie.View.GetGlobalTransformWithCanvas() * new Vector2((float)gx, (float)gy);
    }

    /// <summary>The lines with letters: a line handed on as html ends with an empty one.</summary>
    static int Count(AsTextField f) => f.numLines - (f.Text[^1] is '\n' or '\r' ? 1 : 0);

    /// <summary>The pixels the lines of a text cover, and its letters' size.</summary>
    (Rect2 Box, float Letters) Drawn(AsTextField f)
    {
        int lines = Count(f);
        double w = f.textWidth, h = f.textHeight * lines / f.numLines, line = TextMeasure.LineHeight(f.FontClass, f.FontSize, f.Leading);
        double y = f.VerticalAlign == "center" ? f.Box.Y + (f.Box.H - h) / 2 : f.Box.Y + 2, x = f.Box.X + (f.Box.W - w) / 2;
        if (f.InstanceName == "textField" && f.Parent.InstanceName == "") x = f.Box.X + f.getLineMetrics(0).x;
        var at = Pixel(f, x, y);
        return (new Rect2(at, Pixel(f, x + w, y + h) - at), (float)(f.FontSize * h / (lines * line - f.Leading)) * (Pixel(f, 0, 1).Y - Pixel(f, 0, 0).Y));
    }

    async Task Shot(string name)
    {
        if (shotDir == null) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        image.SavePng(Path.Combine(shotDir, name + ".png"));
    }

    static string Language => MailWindowCheck.Arg("--language") ?? "EN";
    static bool Korean(string t) => Ms2.Formats.World.GameStrings.IsKorean(t);

    /// <summary>The longest plain texts of the language's table that a line of this many letters can be asked to hold.</summary>
    string[] LongTexts()
    {
        int most = Language is "KR" or "CN" or "JP" ? 62 : 125;
        var texts = new Ms2.Formats.World.GameStrings(Field<UiAssets>("assets").Packs, Language.ToLowerInvariant()).CommonTables().Common.Values;
        // a data set whose Korean table holds another language: the client's own Korean texts
        return Longest((Language == "KR" ? texts.Concat(Ms2.Formats.World.OwnKoreanText.Rows.Values).Where(Korean) : texts)
            .Where(t => t.Length <= most && t.IndexOfAny(['<', '{', '$', '\\', '\n', '&']) < 0)).Take(2).ToArray();
    }

    string LongMapName()
    {
        var names = new Ms2.Formats.World.GameStrings(Field<UiAssets>("assets").Packs, Language.ToLowerInvariant()).Shared("mapname");
        return Longest(names.Values.Where(t => !t.Contains('#') && (Language != "KR" || Korean(t)))).FirstOrDefault()
            ?? Longest(Ms2.Formats.World.OwnKoreanText.Rows.Values.Where(t => t.Length <= 14 && Korean(t))).First();
    }

    static IEnumerable<string> Longest(IEnumerable<string> of) => of.Distinct().OrderByDescending(t => t.Length).ThenBy(t => t, StringComparer.Ordinal);

    void Show(int type, string text)
    {
        if (type == SystemTextController.AiWarning) hud.SystemText.ShowTimedMessage(text, type, 4000);
        else hud.SystemText.ShowMessage(text, type, 0);
    }

    async Task Run()
    {
        await Frames(3);
        for (int i = 0; i < 1200 && (hud = GetTree().CurrentScene as HudScene) == null; i++) await Frames(1);
        for (int i = 0; i < 1800 && !(Ms2Godot.Field.LoadComplete && hud.SystemText?.Host?.Entity != null); i++) await Frames(1);
        for (int i = 0; i < 24 && Help.Size.X <= 0; i++) await Seconds(.5);      // the field's own name goes first
        var texts = LongTexts();
        Check(texts.Length == 2, "the table has long texts");
        if (texts.Length < 2) return;
        foreach (string t in texts) GD.Print($"phone notice text ({t.Length}): {t}");
        bool phone = PhoneWindows.Form == WindowForm.Phone;
        GD.Print($"phone notice form {PhoneWindows.Form}, the client's place {Movie.PcPlace}, now {Movie.Fitted}, help {Help}");
        Check(phone == (MailWindowCheck.Arg("--form") == null), $"form {PhoneWindows.Form}");
        if (phone) Check(Help.Size.X > 0, "the first-run help shows before the notices");
        string map = LongMapName();
        GD.Print($"phone notice map name ({map.Length}): {map}");
        foreach (var line in Lines) await One(line, line.Type == SystemTextController.FieldName ? [map] : texts, phone);
        if (!phone) return;
        TouchDisplay.TestKeyboard = Wanted.Y * .55f;
        await Frames(5);
        await One(Lines[1], texts, true, "keys");
        await One(Lines[10], texts, true, "keys");
        TouchDisplay.TestKeyboard = 0;
        await Together(texts);
        await Changing(texts[0]);
        foreach (var line in Lines) Clip(line.Clip).visible = false;
        await Seconds(.3);
        Check(Help.Size.X > 0, "the first-run help is back after the notices");
    }

    /// <summary>A line that has ended may stay with all of it faded out.</summary>
    static bool Seen(AsDisplayObject f)
    {
        for (var o = f; o != null; o = o.Parent) if (o.alpha <= .05) return false;
        return true;
    }

    (Rect2 Box, string Of)[] OnScreen() =>
        Lines.Select(l => Clip(l.Clip)).SelectMany(c => Texts(c).Where(f => f.Text.Trim().Length > 0 && f.EffectivelyVisible && Seen(f)).Select(f => (Drawn(f).Box, c.InstanceName))).ToArray();

    /// <summary>The lines shown before end by themselves.</summary>
    async Task AllGone()
    {
        foreach (var line in Lines) Clip(line.Clip).visible = true;
        for (int i = 0; i < 60 && OnScreen().Length > 0; i++) await Seconds(.25);
        await Seconds(.4);
        Check(OnScreen().Length == 0, "the lines end by themselves: " + string.Join("; ", OnScreen()));
        Check(!Field<Ms2.Ui.Phone.PhoneNotices>("phoneNotices").Showing, "no line is up any more");
    }

    /// <summary>What a player's group, a game master and a refusal say in one moment stands apart, over the buttons.</summary>
    async Task Together(string[] texts)
    {
        foreach (int type in new[] { SystemTextController.Gm, SystemTextController.GuildMegaphone, SystemTextController.Warning })
        {
            if (type == SystemTextController.Gm) await AllGone();
            Show(type, texts[type == SystemTextController.Warning ? 1 : 0]);
        }
        await Still(Clip("m_gameWarnMessage"), .6);
        await Shot("together");
        var now = OnScreen();
        GD.Print("phone notice together: " + string.Join("; ", now));
        Check(now.Length == 3, $"together: three lines, not {now.Length}");
        for (int i = 0; i < now.Length; i++)
        {
            Check(now[i].Box.End.Y <= Place(TouchHudPart.Buttons).Position.Y && now[i].Box.Position.Y >= 0, $"together: {now[i]} on the free part of the screen");
            for (int k = 0; k < i; k++) Check(!now[i].Box.Grow(-1).Intersects(now[k].Box.Grow(-1)), $"together: {now[i]} over {now[k]}");
        }
    }

    /// <summary>The phone turned, a window opened and closed, and the options changed while a line is up.</summary>
    async Task Changing(string text)
    {
        var safe = TouchDisplay.TestSafe;
        async Task<bool> Now(string what, bool phone, Action set)
        {
            await AllGone();
            Show(SystemTextController.Warning, text);
            await Still(Clip("m_gameWarnMessage"), .3);
            set();
            await Seconds(.4);
            if (OnScreen().Length == 0) { Show(SystemTextController.Warning, text); await Still(Clip("m_gameWarnMessage"), .3); }     // a slow run came too late
            await Shot(what);
            var on = OnScreen();
            GD.Print($"phone notice {what}: form {PhoneWindows.Form} {string.Join("; ", on)}");
            Check(on.Length == 1, $"{what}: the line stays up, {on.Length} on the screen");
            Check((Movie.Fitted != null) == phone, $"{what}: {(phone ? "fitted" : "the client's place")}");
            if (on.Length != 1) return false;
            var m = PhoneUi.MetricsFor(GetWindow(), 1);
            Check(on[0].Box.Position.X >= m.SafeLeft - 1 && on[0].Box.End.X <= m.SafeRight + 1 && Mathf.Abs(on[0].Box.GetCenter().X - Wanted.X * .5f) <= 6 * m.K, $"{what}: {on[0].Box} in the middle, inside the edges");
            if (!phone) Check(Clip("m_gameWarnMessage") is { scaleX: 1 } c && Texts(c).All(f => f.scaleX == 1), $"{what}: the client's sizes");
            return true;
        }
        var turned = new Vector4(safe.Z, safe.Y, safe.X, safe.W);
        await Now("turned", true, () => TouchDisplay.TestSafe = turned);
        await Now("turned back", true, () => TouchDisplay.TestSafe = safe);
        await Now("window open", true, () => typeof(HudScene).GetMethod("ToggleInventory", Private).Invoke(hud, null));
        Check(PhoneWindows.Covers, "window open: it has the screen");
        await Now("window closed", true, () => typeof(HudScene).GetMethod("ToggleInventory", Private).Invoke(hud, null));
        var (windows, compact) = (Settings.TouchWindows, Settings.TouchCompactControls);
        await Now("original size", false, () => Settings.TouchWindows = TouchOptions.Mode.Off);
        await Now("phone size", true, () => Settings.TouchWindows = windows);
        await Now("compact off", true, () => Settings.TouchCompactControls = TouchOptions.Mode.Off);
        await Now("compact on", true, () => Settings.TouchCompactControls = compact);
        await AllGone();
    }

    /// <summary>The older text goes over to another field: no frame shows it before it is fitted.</summary>
    async Task Handover(AsMovieClip clip, string name, bool phone, double seconds)
    {
        bool whole = true;
        for (ulong end = Time.GetTicksMsec() + (ulong)(seconds * 1000); Time.GetTicksMsec() < end;)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);     // what the frame has drawn
            foreach (var f in Texts(clip)) whole &= !phone || f.Text.Trim().Length == 0 || !f.EffectivelyVisible || Count(f) <= 2;
        }
        Check(whole, name + ": fitted in every frame");
    }

    /// <summary>Until the movie's own movement of the line has ended (a slow run has fewer frames for it).</summary>
    async Task Still(AsMovieClip clip, double least)
    {
        await Seconds(least);
        var last = Vector4.Zero;
        ulong end = Time.GetTicksMsec() + 1500, since = Time.GetTicksMsec();     // by time: with slow frames the line is gone after a few
        for (int same = 0; (same < 2 || Time.GetTicksMsec() < since + 130) && Time.GetTicksMsec() < end; await Frames(1))
        {
            var now = Vector4.Zero;
            foreach (var f in Texts(clip))
                if (f.Text.Trim().Length > 0 && f.EffectivelyVisible) { var b = Drawn(f).Box; now += new Vector4(b.Position.X, b.Position.Y, b.Size.X, b.Size.Y); }
            if (now.IsEqualApprox(last)) same++;
            else (same, since) = (0, Time.GetTicksMsec());
            if (MailWindowCheck.Arg("--moves") != null) GD.Print($"phone notice move {clip.InstanceName} f{clip.Frame} {Time.GetTicksMsec() - end + 1500} {now}");
            last = now;
        }
    }

    async Task One((int Type, string Clip, float Letters, bool Older) line, string[] texts, bool phone, string tag = "")
    {
        var clip = Clip(line.Clip);
        clip.visible = true;
        // a line shown before goes first: the movie queues the red line behind it
        for (int i = 0; tag.Length > 0 && i < 40 && Texts(clip).Any(f => f.Text.Trim().Length > 0); i++) await Seconds(.25);
        string name = line.Clip + tag;
        List<AsTextField> Now() => Texts(clip).Where(f => f.Text.Trim().Length > 0 && f.EffectivelyVisible).ToList();
        for (int again = 0; again < 4; again++)      // it leaves by itself: shown once more when a slow run came too late
        {
            Show(line.Type, texts[0]);
            await Still(clip, .6);
            if (line.Older) { Show(line.Type, texts[1]); await Handover(clip, line.Clip, phone, .6); await Still(clip, 0); }
            await Shot(name);
            if (Now().Count > 0) break;
        }
        if (!phone) { Check(Movie.Fitted == null && clip.scaleX == 1, name + ": the client's place"); clip.visible = false; return; }
        var m = PhoneUi.MetricsFor(GetWindow(), 1);
        float k = (float)(m.K * m.TextScale), floor = m.SafeBottom - TouchDisplay.Keyboard(GetViewport());
        floor = Mathf.Min(floor, Place(TouchHudPart.Buttons).Position.Y);
        var shown = Now();
        Check(shown.Count > 0, name + ": shows a text");
        Check(Help.Size.X <= 0, name + ": the help waits");
        Rect2 before = default;
        foreach (var f in shown)
        {
            var (box, letters) = Drawn(f);
            string at = $"{name} '{f.Text[..Math.Min(12, f.Text.Length)]}' {box} letters {letters:0.0} lines {Count(f)}";
            GD.Print($"phone notice {at} alpha {f.Parent.alpha:0.00}");
            Check(texts.Any(t => f.Text.Contains(t)), at + ": whole text");
            Check(Count(f) <= (line.Type == SystemTextController.FieldName ? 3 : 2), at + ": two lines");
            Check(f.textHeight <= f.Box.H - 3.9 && f.textWidth <= f.Box.W - 3.9, at + $": inside its box {f.textWidth:0}x{f.textHeight:0} in {f.Box.W:0}x{f.Box.H:0}");
            Check(letters >= (line.Letters == 0 ? ChatLetters * .8f : line.Letters) * k - .5f, at + $": letters, wanted {line.Letters * k:0.0}");
            Check(box.Position.X >= m.SafeLeft - 1 && box.End.X <= m.SafeRight + 1 && (box.Position.Y >= m.SafeTop || f.Parent.InstanceName == "step3"), at + ": in the safe area");
            Check(box.End.Y <= floor, at + $": above the buttons and the keyboard ({floor:0})");
            if (line.Type != SystemTextController.Emergency)     // its text begins beside a figure
                Check(Mathf.Abs(box.GetCenter().X - Wanted.X * .5f) <= 4 * k + (line.Type == SystemTextController.FieldName ? 12 * k : 0), at + ": in the middle");
            if (before.Size.X > 0) Check(before.Grow(-2).Intersects(box.Grow(-2)) == false, at + $": clear of the older line {before}");
            before = box;
            foreach (var part in new[] { TouchHudPart.Minimap, TouchHudPart.Navigator, TouchHudPart.StatBar, TouchHudPart.Stick, TouchHudPart.QuestStrip, TouchHudPart.ChatLine })
                if (Place(part) is { Size.X: > 0 } p && p.Intersects(box)) GD.Print($"phone notice NOTE {at}: over {part} {p}");
        }
        clip.visible = false;
    }
}
