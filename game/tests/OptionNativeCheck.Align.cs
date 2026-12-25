using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>The part that measures the desktop's window by its drawn pixels.</summary>
public partial class OptionNativeDriver
{
    /// <summary>Moves every box that is measured by this many units: a run with it must fail.</summary>
    double plant;
    int measured;
    /// <summary>Where the text of a check box stands in its row, and that of a radio button: from, to and the middle.</summary>
    static readonly (double From, double To, double Middle) CheckText = (5, 25, 15.5), RadioText = (0, 22, 11);

    Vector2 On(double x, double y)
    {
        var e = Host.Movie.Host.Entity as Ms2.Avm2.Flash.AsDisplayObject;
        return View.Movie.View.GetGlobalTransformWithCanvas() * new Vector2((float)(e.x + x + plant), (float)(e.y + y));
    }

    Rect2 On(OptionBox b) => new(On(b.X, b.Y), On(b.Right, b.Bottom) - On(b.X, b.Y));

    /// <summary>
    /// At interface sizes of 100, 150 and 200 percent: the window with its close button is on the screen, the labels of the buttons and tabs
    /// stand in their middle, the list at the side and the rows of every page each on one edge and halfway down their box, and no text
    /// reaches the end of its field.
    /// </summary>
    async Task Align()
    {
        await Open();
        if (Window == null) return;
        Input.ParseInputEvent(new InputEventMouseMotion { Position = new Vector2(1, 1), GlobalPosition = new Vector2(1, 1) });
        if (MouseCursorLayer.Instance is { } cursor) cursor.Visible = false;
        float unit = 0;
        foreach (int scale in new[] { 100, 150, 200 })
        {
            UiScale.SetExtraScale(scale);
            await Seconds(.6);
            var screen = new Rect2(Vector2.Zero, GetViewport().GetVisibleRect().Size);
            var close = On(OptionWindow.CloseBox);
            Check(screen.Encloses(close), $"at {scale} the close button {close} is not on the screen {screen}");
            var whole = On(new OptionBox(0, 0, OptionWindow.Width, OptionWindow.ApplyBox.Bottom));
            if (whole.Size.X <= screen.Size.X && whole.Size.Y <= screen.Size.Y) Check(screen.Grow(1).Encloses(whole), $"at {scale} the window {whole} is not whole on the screen {screen}");
            float now = On(1, 0).X - On(0, 0).X;
            if (Math.Abs(now - unit) < .001f)
            {
                GD.Print($"option native align at {scale}: the screen allows no larger a window, it is measured already");
                continue;
            }
            unit = now;
            measured = 0;
            foreach (int n in Numbers())
            {
                if (!Host.ShowTab(n) || Window.OnKeys) continue;
                for (double y = 0, last = Range(); ; y += 460)
                {
                    ScrollTo(Math.Min(y, last));
                    await Frames(4);
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    using var image = GetViewport().GetTexture().GetImage();
                    string at = $"{scale} page{n}-{Math.Min(y, last):0}";
                    int before = fails.Count;
                    Measure(at, image);
                    if (shotDir != null && (fails.Count > before || y == 0)) Save(image, $"{Settings.TextSize}-{at.Replace(' ', '-')}");
                    if (y >= last) break;
                }
            }
            GD.Print($"option native align at {scale}: {measured} texts measured, a unit is {On(1, 0).X - On(0, 0).X:0.##} pixels");
            Check(measured > 100, $"at {scale} only {measured} texts were measured");
        }
        UiScale.SetExtraScale(100);
        Host.Movie.Close();
        Check(await Until(() => View.Movie == null, 200), "the dialog closes");
    }

    void Measure(string when, Image image)
    {
        var win = Window;
        var ink = new DrawnInk(image);
        float unit = On(1, 0).X - On(0, 0).X;
        double more = Math.Max(1, 1 / unit);
        // the ink of a label in units from the corner of its field; null when nothing is drawn
        Rect2? Ink(string what, OptionBox b, int step = 70)
        {
            var part = On(b);
            if (!GetViewport().GetVisibleRect().Encloses(part)) return null;
            if (ink.Box(part, step) is not { } r) { Check(false, $"{when} {what}: no text is seen"); return null; }
            measured++;
            return new Rect2((r.Position - part.Position) / unit, r.Size / unit);
        }
        void Near(string what, double a, double b, double by) => Check(Math.Abs(a - b) <= by * more, FormattableString.Invariant($"{when} {what}: {a:0.0}, not {b:0.0}"));
        void Middle(string what, OptionBox b, double rimX, double rimY)
        {
            var face = new OptionBox(b.X + rimX, b.Y + rimY, b.Width - 2 * rimX, b.Height - 2 * rimY);
            if (Ink(what, face) is not { } r) return;
            Near(what + ", across", r.GetCenter().X, face.Width / 2, 1.5);
            Near(what + ", down", r.GetCenter().Y, face.Height / 2, 3);
        }

        Middle("defaults", OptionWindow.DefaultsBox, 8, 9);
        Middle("ok", OptionWindow.OkBox, 8, 9);
        for (int i = 0; i < win.Form.Groups.Count; i++) if (!win.Form.Groups[i].RedCircle) Middle("group " + i, win.Box(new(OptionSpot.Group, i)), 5, 7);

        var search = OptionWindow.SearchText;
        if (win.SearchField.Empty && Ink("the hint of the search", new(search.X, search.Y + 5, search.Width, search.Height - 10), 30) is { } hint)
        {
            Check(hint.End.X <= search.Width - .5, FormattableString.Invariant($"{when} the hint of the search: ends at {hint.End.X:0.0} of {search.Width:0.0}"));
            Near("the hint of the search, down", hint.GetCenter().Y, (search.Height - 10) / 2, 3);
        }

        double? edge = null;
        for (int i = 0; i < win.Form.CurrentGroup.Sheets.Count; i++)
        {
            if (!win.Form.CurrentGroup.Sheets[i].Listed) continue;
            var b = win.Box(new(OptionSpot.Sheet, i));
            // the line of the page that shows has a light at its ends
            if (win.Form.CurrentGroup.Sheets[i] == win.Page || Ink("side " + i, new(b.X + 5, b.Y + 5, b.Width - 6, b.Height - 10), 90) is not { } r) continue;
            Near($"side {i}, left", r.Position.X, edge ??= r.Position.X, 1.5);
            Near($"side {i}, down", r.GetCenter().Y, (b.Height - 10) / 2, 3);
            Check(r.End.X < b.Width - 6 - 1, $"{when} side {i}: reaches the end of its line");
            // of two lines the second would reach the end of the row
            if (Ink("side " + i, new(b.X + 5, b.Y + 2, b.Width - 6, b.Height - 4), 90) is { } most)
                Check(most.Size.Y < b.Height - 4 - 1, FormattableString.Invariant($"{when} side {i}: {most.Size.Y:0.0} high, more than the one line its row has room for"));
        }

        var ticks = win.Rows.Where(c => c.Shown && !c.Dimmed && c.Label.Length > 0 && c.Kind is OptionKind.Check or OptionKind.Radio).ToArray();
        foreach (var c in win.Rows)
        {
            if (!c.Shown || c.Dimmed || c.Kind is OptionKind.Line or OptionKind.Input or OptionKind.Slider) continue;
            var b = win.BoxOf(c);
            if (b.Y < OptionWindow.ViewY + 2 || b.Bottom > OptionWindow.ViewY + OptionWindow.ViewHeight - 2) continue;
            string text = win.Form.Read(c.Kind == OptionKind.Drop ? c.Item : c.Label);
            if (string.IsNullOrWhiteSpace(text)) continue;
            string what = $"{c.Kind} {c.Name} \"{text}\"";
            double lead = c.Kind switch { OptionKind.Check => 28, OptionKind.Radio => 23, OptionKind.Drop => 5, OptionKind.Button => 5, _ => 0 };
            double end = c.Kind switch { OptionKind.Drop => 30, OptionKind.Button => 5, _ => 0 }, rim = c.Kind is OptionKind.Drop or OptionKind.Button ? 5 : 0;
            // a line or the marks of a slider may stand close over or under a tick's row
            (double From, double To, double Middle)? tick = c.Kind switch { OptionKind.Check => CheckText, OptionKind.Radio => RadioText, _ => null };
            var (from, to) = tick is { } t ? (t.From, t.To) : (rim, b.Height - rim);
            var field = new OptionBox(b.X + lead, b.Y + from, b.Width - lead - end, to - from);
            if (field.Width < 8 || Ink(what, field, c.Takes ? 60 : 30) is not { } r) continue;
            Check(r.End.X <= field.Width - .5, FormattableString.Invariant($"{when} {what}: ends at {r.End.X:0.0} of {field.Width:0.0}"));
            if (c.Kind == OptionKind.Button) Near(what + ", across", r.GetCenter().X, field.Width / 2, 1.5);
            if (tick is { } place)
            {
                Near(what + ", down", r.GetCenter().Y + from, place.Middle, 3);
                if (ticks.FirstOrDefault(o => o.Kind == c.Kind) is { } first && first.X == c.X) Check(r.Position.X is >= 0 and < 6, FormattableString.Invariant($"{when} {what}: begins {r.Position.X:0.0} after its box"));
            }
        }
    }
}
