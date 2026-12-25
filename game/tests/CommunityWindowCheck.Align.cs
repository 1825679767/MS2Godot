using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>--part align: whether the native window's texts stand in the middle of their tabs and buttons and in rows and columns, at the
/// usual and the largest text size, and whether the window stays in reach at every interface size. --part texts: whether a text of the
/// data's language is cut anywhere.</summary>
public partial class CommunityWindowDriver
{
    static readonly int[] TextSizes = { 100, 125, 150 };

    static Rect2 Unit(double x, double y, double w, double h) => new((float)x, (float)y, (float)w, (float)h);

    static Rect2 Inset(ChatRect r, double x, double y, double by, double top) => Unit(x + r.X + by, y + r.Y + top, r.W - 2 * by, r.H - 2 * top);

    CommunityWindow Win => Canvas is { } c ? (CommunityWindow)typeof(CommunityCanvas).GetField("win", Private)!.GetValue(c) : null;
    CommunityCanvas Canvas => Movie?.FindChildren("*", "", true, false).OfType<CommunityCanvas>().FirstOrDefault();
    CommunityQueryCanvas QuestionCanvas => QuestionMovie?.FindChildren("*", "", true, false).OfType<CommunityQueryCanvas>().FirstOrDefault();

    async Task OpenNew()
    {
        if (List is { IsClosed: false }) { Call("ToggleCommunity"); await Seconds(0.6); }
        List.SetTab(0);
        Call("ToggleCommunity");
        await Seconds(1);
        await Away();
    }

    async Task CheckAlign()
    {
        await Prepare();
        foreach (int size in new[] { 100, 150 })
        {
            Settings.TextSize = size;
            await OpenNew();
            Vector2 screen = GetViewport().GetVisibleRect().Size, corner = At(0, 0), end = At(Win.Width, CommunityWindow.Height);
            var (cw, ch) = List.Native.CentredSize;
            var centre = At(cw / 2, ch / 2);
            GD.Print($"community window align: {screen.X}x{screen.Y}, corner {corner}, end {end}, a unit is {(end.X - corner.X) / Win.Width:F3} pixels");
            Check((centre - screen / 2).Abs() is { X: <= 1.5f, Y: <= 1.5f }, $"text {size}: the window opens in the middle of the screen, not at {centre}");
            Check(corner.X >= 0 && corner.Y >= 0 && end.X <= screen.X && end.Y <= screen.Y, $"text {size}: the whole window is on the screen");
            for (int t = 0; t < plan.Model.TabCount; t++)
            {
                await Tab(t);
                await Seconds(0.5);
                await Measure($"tab{t}-{size}", Marks().ToList(), size == 100, At);
            }
            foreach (int q in new[] { 1, 4 })
            {
                await Ask(q);
                await Seconds(0.3);
                await Measure($"question{q}-{size}", QuestionMarks().ToList(), size == 100, (x, y) => At(QuestionMovie, x, y));
            }
            await CloseQuestion();
        }
        Settings.TextSize = 100;
        foreach (int percent in new[] { 125, 150, 200 })
        {
            UiScale.SetExtraScale(percent);
            await OpenNew();
            InReach($"interface {percent}: the close button", At(Win.Close));
            InReach($"interface {percent}: the title bar", At(60, 27));
            await Shoot($"interface{percent}");
            await Ask(1);
            InReach($"interface {percent}: the question's button", Ask(QuestionCancel));
            await CloseQuestion();
        }
        UiScale.SetExtraScale(100);
        await OpenNew();
    }

    void InReach(string what, Vector2 p)
    {
        var screen = GetViewport().GetVisibleRect();
        GD.Print($"community window align: {what} at {p} of {screen.Size}");
        Check(screen.HasPoint(p), $"{what} is on the screen");
    }

    IEnumerable<DrawnMark> Marks()
    {
        var w = Win;
        for (int i = 0; i < w.Model.TabCount; i++)
        {
            var r = w.TabRect(i);
            // a label too long for its tab is written smaller and fills it: there is nothing to measure beside it
            if (i != CommunityModel.HomeBlocked) yield return new("tab " + i, Unit(r.X + 4, r.Y + 54, r.W - 8, 20), Middle: r.X + r.W / 2, Line: double.NaN);
        }
        if (w.Model.CanAdd) yield return new("add", Inset(w.Add, 0, 0, 12, 9), Middle: w.Add.X + w.Add.W / 2, MiddleY: w.Add.Y + w.Add.H / 2 - Rim);
        for (int i = 0; i < CommunityWindow.ShownRows && w.Scroll.First + i < w.Model.RowCount; i++)
        {
            int at = w.Scroll.First + i;
            var row = w.Model.Rows[at];
            if (row.Vip) continue;
            var (x, y) = w.RowAt(i);
            // a small first letter begins lower, and the foot of an A reaches further left than a stem
            yield return new("name " + i, Unit(x + 114, y + 6, 160, 30), Left: row.Name.StartsWith('A') ? null : double.NaN, Top: row.Name.Length > 0 && char.IsUpper(row.Name[0]) ? double.NaN : null);
            if (row.Info.Length > 0) yield return new("info " + i, Unit(x + 114, y + 36, 60, 20), Left: double.NaN, Top: double.NaN);
            if (w.Model.CanVisit(at)) yield return Label("visit " + i, w.VisitRect(row.Waiting), x, y);
            if (row.Waiting) yield return Label("cancel " + i, w.CancelRect, x, y);
            if (w.Model.Tab != CommunityModel.Requests) continue;
            yield return Label("accept " + i, w.AcceptRect, x, y);
            yield return Label("decline " + i, w.DeclineRect, x, y);
        }
    }

    static DrawnMark Label(string name, ChatRect r, double x, double y) => new(name, Inset(r, x, y, 6, 6), Middle: x + r.X + r.W / 2, MiddleY: y + r.Y + r.H / 2);

    /// <summary>The pictures of the buttons have a shadow under them: the middle of the button itself is higher than that of its box.</summary>
    const double Rim = 1.5;
    /// <summary>The original's title stands this much left of the middle of its bar.</summary>
    const double TitleLeft = 7;

    static IEnumerable<DrawnMark> QuestionMarks()
    {
        var bar = CommunityQueryWindow.Bar;
        yield return new("title", Inset(bar, 0, 0, 4, 3), Middle: bar.X + bar.W / 2 - TitleLeft);
        foreach (var (name, r) in new[] { ("ok", QuestionOk), ("cancel", QuestionCancel) })
            yield return new("button " + name, Inset(r, 0, 0, 10, 9), Middle: r.X + r.W / 2, MiddleY: r.Y + r.H / 2 - Rim, Line: double.NaN);
    }

    async Task Measure(string name, List<DrawnMark> marks, bool plant, Func<double, double, Vector2> at)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var all = GetViewport().GetTexture().GetImage();
        all.Convert(Image.Format.Rgb8);
        if (shotDir != null) all.SavePng(Path.Combine(shotDir, $"align-{name}.png"));
        new DrawnMarks("community window", at, Check).Measure(all, name, marks, plant);
    }

    async Task Shoot(string name)
    {
        if (shotDir == null) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var all = GetViewport().GetTexture().GetImage();
        all.SavePng(Path.Combine(shotDir, name + ".png"));
    }

    /// <summary>What a player wrote may be longer than its field, as in the original: these players write little.</summary>
    static void WriteLittle(BuddyBook book)
    {
        foreach (var b in book.Buddies)
        {
            if (b.Message.Length > 0) b.Message = "Hi";
            if (b.TodayMemo.Length > 0) b.TodayMemo = "A short note";
            if (b.Memo.Length > 0) b.Memo = "Bad words";
        }
    }

    async Task CheckTexts()
    {
        var book = (BuddyBook)typeof(HudScene).GetMethod("CommunityBook", Private)!.Invoke(hud, null);
        WriteLittle(book);
        await Prepare();
        foreach (int size in TextSizes)
        {
            Settings.TextSize = size;
            await OpenNew();
            for (int t = 0; t < plan.Model.TabCount; t++)
            {
                await Tab(t);
                await Seconds(0.2);
                Whole($"text {size} tab {t}", Canvas);
                await Shoot($"text{size}-tab{t}");
            }
            foreach (int q in gms2 ? new[] { 1, 2, 4 } : new[] { 1, 2, 3, 4, 5 })
            {
                await Ask(q);
                Whole($"text {size} question {q}", QuestionCanvas);
                var o = (AsDisplayObject)QuestionMovie.Host.Entity;
                Check(o.y >= 0, $"text {size} question {q} begins on the screen");
                await Shoot($"text{size}-question{q}");
            }
            await CloseQuestion();
        }
        // nobody in any list: what the window says then
        book.Clear();
        ((HomeBlockBook)typeof(HudScene).GetMethod("HomeBlocks", Private)!.Invoke(hud, null)).Clear();
        List.NearbyPlayers = () => Enumerable.Empty<NearbyPlayer>();
        foreach (int size in TextSizes)
        {
            Settings.TextSize = size;
            await OpenNew();
            for (int t = 0; t < plan.Model.TabCount; t++)
            {
                await Tab(t);
                await Seconds(0.2);
                Whole($"text {size} empty tab {t}", Canvas);
                await Shoot($"text{size}-empty{t}");
            }
        }
        Fill(hud, gms2);
    }

    void Whole(string at, object canvas)
    {
        Check(canvas != null, at + ": the window is drawn");
        if (canvas == null) return;
        var cut = CutTexts.Of(canvas);
        GD.Print($"community window texts: {at}, cut: {(cut.Count == 0 ? "nothing" : string.Join(", ", cut))}");
        foreach (string part in cut) Check(false, $"{at}: a text of {part} is cut");
    }
}
