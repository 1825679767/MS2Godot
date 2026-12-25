using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>--part align: every page of the native guild window beside the original: the labels of all that can be clicked stand where the
/// original has them (its tabs have theirs at the left, not in the middle). At the largest text size, at which the original's letters grow
/// less, each keeps its left end or its middle and its height. No text is cut, the buttons of the small windows have their labels in the
/// middle, and the window stays in reach at every interface size.</summary>
public partial class GuildWindowDriver
{
    GuildCanvas Canvas => Movie?.FindChildren("*", "", true, false).OfType<GuildCanvas>().FirstOrDefault();

    /// <summary>The pictures of the buttons have a shadow under them: the middle of the button itself is higher than that of its box.</summary>
    const double Rim = 1.5;
    /// <summary>How far a label may stand from the original's place, in pixels, and how much a check's own fault moves it.</summary>
    const float Loose = 1.5f, LooseDown = 2.5f;
    const int Fault = 3;
    /// <summary>How much a letter stands out from its ground: on the yellow buttons more than the light on them does.</summary>
    static int StepOf(in GuildPart p) => p.Enabled && p.Symbol.StartsWith(GuildWindow.TypeB, StringComparison.Ordinal) ? 140 : 60;

    async Task CheckAlign()
    {
        bool was = Settings.OriginalInventory;
        var places = new Dictionary<string, List<(string Name, Rect2 Part, int Step, Rect2? Ink)>>();
        foreach (var (size, original) in new[] { (100, false), (100, true), (150, false) })
        {
            Settings.TextSize = size;
            Settings.OriginalInventory = original;
            await Seconds(0.3);
            foreach (string kind in new[] { "out", "master" })
            {
                await Open(kind);
                if (!original && kind == "out")
                {
                    var (w, h) = Guild.Native.CentredSize;
                    Vector2 screen = GetViewport().GetVisibleRect().Size, corner = At(0, 0), end = At(GuildWindow.Width, GuildWindow.Height), centre = At(w / 2, h / 2);
                    Check((centre - screen / 2).Abs() is { X: <= 1.5f, Y: <= 1.5f }, $"text {size}: the window opens in the middle of the screen, not at {centre}");
                    Check(corner.X >= 0 && corner.Y >= 0 && end.X <= screen.X && end.Y <= screen.Y, $"text {size}: the whole window is on the screen");
                }
                foreach (string page in kind == "out" ? new[] { "Join", "Create" } : InGuild)
                {
                    Guild.OpenCategoryPage(page);
                    if (page == "ChampionShipHistroy") GuildFixture.History(book);
                    await Seconds(0.4);
                    for (int inner = 0; inner < (page is "Join" or "House" or "Storage" or "Raid" or "ChampionShipHistroy" ? 2 : 1); inner++)
                    {
                        if (inner > 0) { await Click(GuildWindow.PageX + 175, GuildWindow.PageY + 28); await Seconds(0.3); }
                        string name = $"{kind}-{page}-{inner}-{size}";
                        using var all = await Picture(name + (original ? "-original" : ""));
                        var ink = new DrawnInk(all);
                        string at = $"{kind}-{page}-{inner}";
                        if (!original) WholeTexts(name);
                        if (original || size > 100) Compare(name, places[at], ink, !original);
                        else places[at] = Window.Parts.Where(static p => p.Symbol != null && !string.IsNullOrEmpty(p.Label))
                                .Select(p => (Name: $"{p.Hit.Part} {p.Hit.Index}", Part: OnScreen(p), Step: StepOf(p))).Select(p => (p.Name, p.Part, p.Step, ink.Box(p.Part, p.Step))).ToList();
                    }
                }
                if (!original && kind == "master") await SmallWindows(size);
            }
        }
        Settings.OriginalInventory = was;
        Settings.TextSize = 100;
        foreach (int percent in new[] { 125, 150, 200 })
        {
            UiScale.SetExtraScale(percent);
            await Open("master");
            var close = Window.Parts.First(p => p.Hit.Part == GuildSpot.Close);
            var screen = GetViewport().GetVisibleRect();
            foreach (var (what, at) in new[] { ("close button", At(close.X + close.Width / 2, close.Y + close.Height / 2)), ("title bar", At(60, 27)) })
                Check(screen.HasPoint(at), $"interface {percent}: the {what} is on the screen, not at {at} of {screen.Size}");
        }
        UiScale.SetExtraScale(100);
    }

    async Task SmallWindows(int size)
    {
        Guild.OpenCategoryPage("Manager");
        Window.PickMember("Boss");
        foreach (var (name, open) in new (string, Action)[] { ("grades", Window.PickGrades), ("letter", Window.PickMail), ("kind", Window.PickPropensity), ("grade", Window.PickMemberGrade), ("donate", Window.PickDonate) })
        {
            open();
            await Seconds(0.3);
            using var all = await Picture($"{name}-{size}");
            var marks = Window.Parts.Where(static p => p.Hit.Part is GuildSpot.PopupOk or GuildSpot.PopupCancel)
                .Select(p => new DrawnMark($"{p.Hit.Part} {p.Hit.Index}", Inside(p), Middle: p.X + p.Width / 2, MiddleY: p.Y + p.Height / 2 - Rim, Step: StepOf(p))).ToList();
            new DrawnMarks("guild window", At, Check).Measure(all, $"{name}-{size}", marks, size == 100);
            WholeTexts($"{name}-{size}");
            Window.ClosePopup();
        }
    }

    /// <summary>What a button's edge takes of its height, with its shadow.</summary>
    static float Rims(in GuildPart p) => Math.Max(5, (float)p.Height * 0.28f);
    static Rect2 Inside(in GuildPart p) => new((float)p.X + 6, (float)p.Y + Rims(p), (float)p.Width - 12, (float)p.Height - 2 * Rims(p));
    Rect2 OnScreen(in GuildPart p) { var r = Inside(p); Vector2 a = At(r.Position.X, r.Position.Y).Round(); return new Rect2(a, At(r.End.X, r.End.Y).Round() - a); }

    void WholeTexts(string name) { foreach (string part in CutTexts.Of(Canvas)) Check(false, $"{name}: a text of {part} is cut"); }

    /// <summary>The labels of the native window beside the same places of another picture: the original's, or its own with <paramref name="larger"/>
    /// letters. The same measure over places that are off by <see cref="Fault"/> pixels has to find each.</summary>
    void Compare(string name, List<(string Name, Rect2 Part, int Step, Rect2? Ink)> labels, DrawnInk other, bool larger)
    {
        int same = 0, found = 0;
        foreach (var (label, part, step, drawn) in labels)
        {
            if (other.Box(part, step) is not { } there) { Check(drawn == null, $"align {name}: {label} is in one of the pictures only"); continue; }
            if (drawn is not { } here) { Check(false, $"align {name}: {label} is not drawn"); continue; }
            Vector2 middle = here.GetCenter() - there.GetCenter();
            // a label that has no room is written smaller, on the line of the buttons beside it; the original's stands a little lower
            float left = here.Position.X - there.Position.X, foot = here.End.Y - there.End.Y, down = Math.Abs(foot) < Math.Abs(middle.Y) ? foot : middle.Y;
            bool Off(float x, float y) => Math.Abs(middle.X + x) > Loose && (!larger || Math.Abs(left + x) > Loose) || Math.Abs(down + y) > LooseDown;
            Check(!Off(0, 0), $"align {name}: {label} is off by {middle.X} (its left end by {left}) and {down} pixels");
            if (Off(0, 0)) continue;
            same++;
            if ((Off(Fault, 0) || Off(-Fault, 0)) && (Off(0, Fault) || Off(0, -Fault))) found++;
        }
        GD.Print($"guild window align {name}: {same} of {labels.Count} labels at their places, {found} faults of {Fault} pixels found");
        Check(labels.Count > 0 && found == same, $"align {name}: every label is there and its faults are found");
    }

    async Task<Image> Picture(string name)
    {
        await Away();
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var all = GetViewport().GetTexture().GetImage();
        all.Convert(Image.Format.Rgb8);
        if (shotDir != null) all.SavePng(Path.Combine(shotDir, $"align-{name}.png"));
        return all;
    }
}
