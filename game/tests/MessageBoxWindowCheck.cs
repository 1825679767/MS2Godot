using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/message_box_window.tscn; args after `--`: --size WxH, --phone, --dpi N, --side N (safe edge left and
/// right), --text N (text size in percent), --ui N (interface size in percent), --only name[,name], --shot-dir DIR, --classic (the original's boxes, pictures only),
/// --cost (only what a box costs, printed; with --ahead the window is made ahead of the first one, as in a field), --texts (every string of every language of the data instead of the sample boxes),
/// --strings kr,jp (only these languages)): every message box the new window draws, opened through the queue as in the game. The
/// places are checked by their numbers, the captions by their drawn pixels; a box at rest does nothing, and a press on its first button
/// is answered once. At the end faults are put into what was measured, which must all be found. Quits with 0 when every step holds, else 1.
/// </summary>
public partial class MessageBoxWindowCheck : Node
{
    readonly List<string> fails = new();
    string shotDir;
    Vector2I size;
    bool phone, classic;
    int side;
    double finger;
    GameTables tables;
    readonly List<string> answers = new();

    static string Arg(string name, string none) => OS.GetCmdlineUserArgs().SkipWhile(a => a != name).Skip(1).FirstOrDefault() ?? none;

    void Check(bool ok, string what)
    {
        if (ok) return;
        fails.Add(what);
        GD.Print("message box window FAIL: " + what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    public override void _Ready() => _ = RunAll();

    async Task RunAll()
    {
        try { await Run(); }
        catch (Exception e) { fails.Add(e.ToString()); GD.Print("message box window FAIL: " + e); }
        GD.Print(fails.Count == 0 ? "message box window OK" : $"message box window: {fails.Count} failures");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    sealed class Listener(List<string> answers) : IMessageBoxListener
    {
        public bool OnMessageBox(MessageBoxController sender, int button, string tag)
        {
            answers.Add($"{button} {tag}");
            MessageBoxQueue.Next();
            return true;
        }
    }

    // ---- the boxes

    const string Ask = "Do you really want to do this?";
    const string Words = "The road to the harbour is closed, and nobody has heard from the lighthouse since the storm. Do you want to set out all the same? What you leave behind cannot be brought back later.";
    static readonly string Much = string.Join("\n", Enumerable.Range(1, 24).Select(i => $"Line {i} of a text that is longer than the screen is high."));

    MessageBoxItem Potion(int id = 20000024)
    {
        var e = new MessageBoxItem { Item = Item.Create(tables.Items, id, 1), Count = 3, Max = 1234, Price = 1200, UnitCount = 1 };
        e.SetName("Red Potion", false, 1, null);
        return e;
    }

    MessageBoxData Box(int type, string msg)
    {
        var b = MessageBoxQueue.Create(type, msg, new Listener(answers), "tag");
        b.Title = "A Title";
        // captions without a letter below the line, so that the middle of their height can be measured
        if (type is 3 or 4 or 0x18) b.SetButtonLabels("Accept it", "Leave it", "Later");
        else if (type is 1 or 2 or 0x11) b.SetButtonLabels("Accept", "Decline", "");
        else if (type == MessageBoxContent.ExitPicture) b.SetButtonLabels("Exit", "Back to it", "");
        if (type is 0xd or 0x11 or 0x12 or 0x1a or 0x1d or 0x23 or 0x26 or 0x29 or 0x2a) b.SetItem(Potion());
        if (type is 0x2a) b.SetSecondItem(Potion());
        if (type is 0x19 or 0x1a or 0x1b or 0x1c or 0x1f) { b.SetCheckbox0("Do not ask again", false); b.SetCheckbox1("Tell the others", true); }
        if (type is 0x20 or 0x24 or 0x25 or 0x26 && tables.ClubBuffs.Rows.FirstOrDefault() is { } buff) b.SetBuff(buff.EffectId, buff.EffectLevel, "What the effect does", "What it does besides");
        if (type is 5 or 0xa) b.SetInput(0, "abc", 20, 0, 0);
        if (type == 6) b.Args.Add("0");   // "1" only while a pad is connected
        if (type == 7) b.SetInput(1, "1200", 9, 0, 0);
        if (type == 8) b.SetInput(1, "", 13, 0, 0);
        if (type == 0xd) b.SetInput(1, "71", 2, 0, 0);
        if (type == 0xc) b.SetInput(1, "", 3, 0, 0);
        if (type == 0xe) { b.SetInput(2, "Solo", 0, 0, 0); b.SetCheckbox0("Delete it with all it has", false); }
        if (type == 0x14) b.SetCharacterInfo("Harbour", "Lv. 50 Knight", "");
        if (type == 0x16) b.SetChoices("New chat", new[] { "New chat", "Harbour", "Lighthouse" });
        if (type == 0x23) b.SetRequiredItems(new[] { (20000028, 1, 2), (20000024, 1, 5) });
        if (type == 0x24)
        {
            b.SetButtonPreset(1);
            b.SetCheckbox0("Take this one from now on", false);
            (int Minutes, double Merat)[] rows = { (60, 100), (720, 550), (1445, 12345) };
            for (int i = 0; i < rows.Length; i++)
            {
                b.Values[$"autoActionMinute{i}"] = (uint)rows[i].Minutes;
                b.Values[$"autoActionMerat{i}"] = rows[i].Merat;
                b.Values[$"autoActionMeso{i}"] = 0.0;
            }
            b.Values["packageCount"] = rows.Length;
            b.Values["firstUseRedMerat"] = false;
            b.Values["actionName"] = "Fishing";
            b.Values["saleRate"] = 0u;
        }
        return b;
    }

    IEnumerable<(string Name, Func<MessageBoxData> Make)> Boxes()
    {
        foreach (int type in MessageBoxLayout.Drawn.Append(0x24).Distinct().OrderBy(t => t))
        {
            yield return ($"{type:x2}", () => Box(type, Ask));
            yield return ($"{type:x2}-words", () => Box(type, Words));
        }
        yield return ("00-much", () => Box(0, Much));
        yield return ("10-much", () => Box(0x10, Much));
        yield return ("19-one", () => { var b = Box(0x19, Ask); b.SetCheckbox1("", false); return b; });
        yield return ("2a-one", () => { var b = Box(0x2a, Ask); b.SecondItem = null; b.Flags &= ~0x20; return b; });
        // as the shop of the home's furniture asks: the old price in grey before the one to pay
        MessageBoxData Sale(string id, string before = "")
        {
            var b = Box(0x1a, before + ClientFormat.Format(tables.Common(id), "3,600", "1,200"));
            b.Strike = "3,600";
            return b;
        }
        yield return ("1a-strike", () => Sale("s_home_buycube_sale_and_install"));
        yield return ("1a-strike-words", () => Sale("s_home_buycube_sale_and_install_confirm", Words + "\n"));
        yield return ("04-left", () => { var b = Box(4, Ask); b.Align = 0; return b; });
        yield return ("24-plain", () => { var b = Box(0x24, Ask); b.SetCheckbox0("", false); return b; });
        // the page about what is agreed to, under the title or in its place
        MessageBoxData Link(string title)
        {
            var b = Box(0x1b, Ask);
            b.Title = title;
            b.Flags |= 0x40;
            (b.LinkTitle, b.LinkUrl) = ("Read more about it", "https://example.org/");
            return b;
        }
        yield return ("1b-link", () => Link(""));
        yield return ("1b-link-title", () => Link("Title"));
        yield return ("01-long-captions", () => { var b = Box(1, Ask); b.SetButtonLabels("Accept all of it", "Leave it to them", ""); return b; });
    }

    // ---- what is measured

    /// <summary>A part of the box in the pixels of the picture.</summary>
    sealed record Part(string Name, BoxItem Item, Rect2 At, string Text, double Wider = 1)
    {
        /// <summary>How far inside its place the face of a button begins, beside and above.</summary>
        public (int X, int Y) Edge { get; init; } = (6, 5);
        /// <summary>The lines stand in the middle of their field.</summary>
        public bool Middle { get; init; }
    }

    static bool Pressed(BoxItem i) => i is BoxItem.Button or BoxItem.Check or BoxItem.Page or BoxItem.Retract or BoxItem.Step or BoxItem.Radio or BoxItem.DropDown or BoxItem.Input or BoxItem.Amount;
    static bool Behind(BoxItem i) => i is BoxItem.Dark or BoxItem.Line;

    List<Part> Parts(MessageBoxWindow w, double unit)
    {
        var (left, top) = w.PlaceOf(w.Current);
        double k = unit * w.Scale;
        var list = new List<Part> { new("box", BoxItem.Dark, new Rect2((float)(left * unit), (float)(top * unit), (float)(w.Laid.Width * k), (float)(w.Laid.Height * k)), "") };
        foreach (var p in w.Laid.Places)
        {
            string text = p.Of.Item == BoxItem.Button ? w.Box.Labels[p.Of.Index] : MessageBoxLayout.TextOf(p.Of, w.Box);
            var (y, height) = (p.Y, p.Height);
            // a text is where its lines are, not its field: fields of the original reach over what is beside them
            if (p.Of.Item is BoxItem.Title or BoxItem.Text or BoxItem.Link or BoxItem.Message && p.Content > 0 && p.Content < p.Height) (y, height) = (p.Y + (p.Of.Middle ? (p.Height - p.Content) / 2 : 0), p.Content);
            list.Add(new($"{p.Of.Item} {p.Of.Index}", p.Of.Item, new Rect2((float)(left * unit + p.X * k), (float)(top * unit + y * k), (float)(p.Width * k), (float)(height * k)), text, p.Of.Width > 0 ? Math.Max(1, p.Width / p.Of.Width) : 1)
            {
                Middle = p.Of.Middle,
                Edge = p.Of.Symbol == "btn_imageYesNo" ? (11, 10) : (6, 5),      // the quit question's buttons have thick dark edges
            });
        }
        return list;
    }

    /// <summary>What is wrong with the places: a part off the screen's safe area, off its box or over another one, a row whose parts
    /// differ in height or distance or that is not in the middle.</summary>
    IEnumerable<string> Places(List<Part> parts, double k)
    {
        var box = parts[0].At;
        // the box stands on whole units of the stage, which are not whole pixels
        if (box.Position.X < side - 2.5 || box.End.X > size.X - side + 2.5 || box.Position.Y < -Math.Max(1, k + 0.01) || box.End.Y > size.Y + Math.Max(1, k + 0.01)) yield return $"the box {box} is off the screen";
        if (Math.Abs(box.GetCenter().X - size.X / 2.0) > k + 0.01 || Math.Abs(box.GetCenter().Y - size.Y / 2.0) > k + 0.01) yield return $"the box {box} is not in the middle of the screen";
        var own = parts.Skip(1).ToList();
        foreach (var p in own.Where(p => !box.Grow(1).Encloses(p.At))) yield return $"{p.Name} {p.At} leaves the box {box}";
        var solid = own.Where(p => !Behind(p.Item)).ToList();
        for (int i = 0; i < solid.Count; i++)
            for (int j = i + 1; j < solid.Count; j++)
            {
                // the letters of a text begin 2 units inside its field, and the original's fields reach that far over what is beside them
                // (3 over the row of a check box, which is higher than what is drawn of it)
                // (a message under the choices as well)
                bool text = solid[i].Item == BoxItem.Text || solid[j].Item == BoxItem.Text || solid[i].Item == BoxItem.Radio && solid[j].Item == BoxItem.Message || solid[i].Item == BoxItem.Message && solid[j].Item == BoxItem.Radio;
                double may = !text ? 1 : (solid[i].Item == BoxItem.Check || solid[j].Item == BoxItem.Check ? 3 : 2) * k + 1.1;
                if (solid[i].At.Intersection(solid[j].At) is var over && over.Size.X > (text ? 2 * k + 1 : 1) && over.Size.Y > may && (Pressed(solid[i].Item) || Pressed(solid[j].Item)))
                    yield return $"{solid[i].Name} {solid[i].At} lies over {solid[j].Name} {solid[j].At}";
            }
        foreach (var of in new[] { BoxItem.Button, BoxItem.Step })
        {
            var row = own.Where(p => p.Item == of).OrderBy(p => p.At.Position.X).ToList();
            if (row.Count == 0 || row.Count > 1 && row[1].At.Position.Y > row[0].At.End.Y - 1) continue;     // one under the other
            if (row.Any(p => Math.Abs(p.At.Position.Y - row[0].At.Position.Y) > 0.6 || Math.Abs(p.At.Size.Y - row[0].At.Size.Y) > 0.6)) yield return $"the {of}s stand at different heights";
            var gaps = row.Zip(row.Skip(1), (a, b) => b.At.Position.X - a.At.End.X).ToList();
            if (gaps.Count > 1 && gaps.Max() - gaps.Min() > k + 0.1) yield return $"the {of}s have the distances {string.Join(" ", gaps)}";
            if (Math.Abs((row[0].At.Position.X + row[^1].At.End.X) / 2 - box.GetCenter().X) > k + 0.1) yield return $"the {of}s are {(row[0].At.Position.X + row[^1].At.End.X) / 2 - box.GetCenter().X:0.0} px beside the middle";
        }
    }

    /// <summary>The last text over the lower edge of the dark field, when it stands too near to that edge: a text keeps as much free
    /// under its lines as on its left, one in the middle of its field as much as over them, a message about half of that. A line that fits its own
    /// field within a unit or so is left where it is.</summary>
    static IEnumerable<string> Under(List<Part> parts, double k)
    {
        if (parts.Skip(1).FirstOrDefault(p => p.Item == BoxItem.Dark) is not { } dark) yield break;
        var last = parts.Skip(1).Where(p => !Behind(p.Item) && p.At.Size.Y > 0 && p.At.Position.Y < dark.At.End.Y - k && (!string.IsNullOrEmpty(p.Text) || p.Item is not (BoxItem.Text or BoxItem.Message))).MaxBy(p => p.At.End.Y);
        if (last is not { Item: BoxItem.Text or BoxItem.Message }) yield break;
        double free = dark.At.End.Y - last.At.End.Y, least = last.Item == BoxItem.Text ? MessageBoxLayout.TextTop + MessageBoxLayout.UnderLast : 6;
        if (last is { Item: BoxItem.Text, Middle: true })
        {
            double over = last.At.Position.Y - parts.Skip(1).Where(p => p != last && p.Item != BoxItem.Dark && p.At.End.Y <= last.At.Position.Y + k).Select(p => p.At.End.Y).DefaultIfEmpty(dark.At.Position.Y).Max();
            least = Math.Clamp(over / k - 2, 6, least);
        }
        if (free < (least - 1) * k - 1) yield return $"{last.Name} ends {free / k:0.0} over the lower edge of the dark field, at least {least:0.0} is right";
    }

    /// <summary>What a finger does not get: a part that is not taken as far from its middle as a finger reaches.</summary>
    static IEnumerable<string> Reach(MessageBoxWindow w, double units)
    {
        foreach (var p in w.Laid.Places.Where(p => Pressed(p.Of.Item)))
        {
            var (x, y) = (p.X + p.Width / 2, p.Y + p.Height / 2);
            var at = w.HitTest(x, y);
            double by = units / 2 - 0.5;
            foreach (var (dx, dy) in new[] { (0.0, -by), (0.0, by), (-by, 0.0), (by, 0.0) })
                if (w.HitTest(x + dx, y + dy) != at) { yield return $"{p.Of.Item} {p.Of.Index} is not taken {dx:0.0},{dy:0.0} beside its middle, a finger is {units:0.0} wide"; break; }
        }
    }

    /// <summary>The drawn letters on a ground whose colour changes only from row to row: what is more than halfway from the ground to
    /// the letters' colour.</summary>
    static Rect2? Letters(Image image, Rect2 at, double k, double wider, (int X, int Y)? edge = null)
    {
        var (ex, ey) = edge ?? (6, 5);
        // the round ends of a button are as much wider as the button is
        int left = (int)Math.Ceiling(at.Position.X + ex * k * wider), right = (int)Math.Floor(at.End.X - ex * k * wider), top = (int)Math.Ceiling(at.Position.Y + ey * k), bottom = (int)Math.Floor(at.End.Y - ey * k);
        static float Off(Color a, Color b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
        float most = 0;
        for (int y = top; y < bottom; y++)
            for (int x = left; x < right; x++) most = Math.Max(most, Off(image.GetPixel(x, y), image.GetPixel(left, y)));
        if (most < 0.2f) return null;
        int l = right, r = left - 1, t = bottom, b = top - 1;
        for (int y = top; y < bottom; y++)
            for (int x = left; x < right; x++)
                if (Off(image.GetPixel(x, y), image.GetPixel(left, y)) > most / 2) (l, r, t, b) = (Math.Min(l, x), Math.Max(r, x), Math.Min(t, y), Math.Max(b, y));
        return new Rect2(l, t, r - l + 1, b - t + 1);
    }

    /// <summary>The middle of a button's drawn face: the darkest rows near its left end and the darkest columns near its upper end
    /// are its edges. Its picture has a shadow, which is no part of the face.</summary>
    static Vector2 FaceMiddle(Image image, Rect2 at, double k, double wider)
    {
        int x = (int)(at.Position.X + 8 * k * wider), y = (int)(at.Position.Y + 9 * k), high = (int)(at.Size.Y / 4), wide = (int)(6 * k * wider);
        float Light(bool row, int i) => row ? image.GetPixel(x, i).Luminance : image.GetPixel(i, y).Luminance;
        int Darkest(bool row, double from, int count)
        {
            int first = (int)from, best = first;
            for (int i = first; i < first + count; i++) if (Light(row, i) < Light(row, best)) best = i;
            return best;
        }
        return new Vector2(Darkest(false, at.Position.X, wide) + Darkest(false, at.End.X - wide, wide) + 1, Darkest(true, at.Position.Y, high) + Darkest(true, at.End.Y - high, high) + 1) / 2;
    }

    static readonly char[] Tails = { 'g', 'j', 'p', 'q', 'y' };

    /// <summary>What is wrong with the captions: not drawn, at the edge of the button, or not in its middle.</summary>
    static IEnumerable<string> Captions(Image image, List<Part> parts, double k, Action<string> tell = null, bool wide = false)
    {
        foreach (var p in parts.Where(p => p.Item is BoxItem.Button && !string.IsNullOrEmpty(p.Text)))
        {
            if (Letters(image, p.At, k, p.Wider, p.Edge) is not { } seen) { yield return $"{p.Name} has no caption"; continue; }
            var off = seen.GetCenter() - FaceMiddle(image, p.At, k, p.Wider);
            // a line stands in the middle and its tails hang under it, unless they are in the upper one of two lines
            if (p.Text.IndexOfAny(Tails) >= 0 && Math.Abs(off.Y - seen.Size.Y / 10) < Math.Abs(off.Y)) off.Y -= seen.Size.Y / 10;
            tell?.Invoke($"{p.Name} '{p.Text}' {off.X:0.0} {off.Y:0.0}, letters {seen.Size.X}x{seen.Size.Y} of {p.At.Size.X:0}x{p.At.Size.Y:0}");
            double free = Math.Min(seen.Position.X - p.At.Position.X, p.At.End.X - seen.End.X);
            if (free < 7 * k) yield return $"the caption of {p.Name} has only {free:0} px beside it";
            if (Math.Abs(off.X) > Allowed(k)) yield return $"the caption of {p.Name} is {off.X:0.0} px beside the middle";
            if (!wide && Math.Abs(off.Y) > Allowed(k)) yield return $"the caption of {p.Name} is {off.Y:0.0} px off the middle of its height";
        }
    }

    /// <summary>What is wrong with a message that has a look of its own: not at the left where the box asks for that, or without the
    /// bar over its old price, a flat one of one colour and 2 units thick.</summary>
    static IEnumerable<string> Look(Image image, MessageBoxContent box, Rect2 at, double k, bool scrolls)
    {
        if (box.Align == "left" && !(Letters(image, at, k, 0) is { } seen && seen.Position.X - at.Position.X < 6 * k)) yield return "the message does not begin at the left";
        if (box.Strike.Length == 0) yield break;
        int wide = 0, rows = 0;
        for (int y = (int)at.Position.Y; y < (int)at.End.Y; y++)
        {
            int run = 0, best = 0;
            for (int x = (int)at.Position.X; x < (int)at.End.X; x++)
            {
                var c = image.GetPixel(x, y);
                run = Math.Abs(c.R8 - 0x70) + Math.Abs(c.G8 - 0x70) + Math.Abs(c.B8 - 0x70) < 9 ? run + 1 : 0;
                best = Math.Max(best, run);
            }
            if (best >= 20 * k) (rows, wide) = (rows + 1, Math.Max(wide, best));
        }
        if (rows == 0 && scrolls) yield break;       // the price is further down
        if (rows < Math.Floor(2 * k) - 1 || rows > 2 * k + 1.1) yield return $"the old price is crossed out by {rows} rows, {wide} px wide";
    }
    static double Allowed(double k) => Math.Max(1.5, k + 0.5);      // letters stand on whole pixels, a box does not

    // ---- the run

    async Task Press(Vector2 pixel)
    {
        var at = pixel / (float)(ScreenMode.PixelSize(GetWindow()).X / GetViewport().GetVisibleRect().Size.X);
        Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at });
        foreach (bool down in new[] { true, false })
        {
            await Frames(2);
            Input.ParseInputEvent(new InputEventMouseButton { Position = at, GlobalPosition = at, ButtonIndex = MouseButton.Left, Pressed = down, ButtonMask = down ? MouseButtonMask.Left : 0 });
        }
        await Frames(3);
    }

    async Task Run()
    {
        var args = OS.GetCmdlineUserArgs();
        phone = args.Contains("--phone");
        classic = args.Contains("--classic");
        var wh = Arg("--size", phone ? "3120x1440" : "1920x1080").Split('x').Select(int.Parse).ToArray();
        size = new Vector2I(wh[0], wh[1]);
        int dpi = int.Parse(Arg("--dpi", "512")), text = int.Parse(Arg("--text", "100"));
        side = phone ? int.Parse(Arg("--side", "145")) : 0;
        shotDir = Arg("--shot-dir", null);
        if (shotDir != null) Directory.CreateDirectory(shotDir);
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        ScreenMode.UseWindowPixels(GetWindow());
        Settings.UiScale = int.Parse(Arg("--ui", "100"));
        UiScale.SetExtraScale(Settings.UiScale);
        await Frames(5);
        var have = ScreenMode.PixelSize(GetWindow());
        Check((int)have.X == size.X && (int)have.Y == size.Y, $"the window is {have}, not {size}");

        var packs = PackSet.Shared(Settings.DataDir);
        tables = GameTables.Shared(packs, GameOptions.StringLanguage);
        if (phone)
        {
            System.Environment.SetEnvironmentVariable("MS2_TOUCH_DPI", dpi.ToString());
            System.Environment.SetEnvironmentVariable("MS2_TOUCH_SAFE", $"{side},0,{side},0");
            finger = Math.Ceiling(7 * dpi / 25.4);
        }
        (Settings.TouchWindows, Settings.TextSize) = (phone ? TouchOptions.Mode.On : TouchOptions.Mode.Off, text);
        (Settings.OriginalInventory, Settings.MsgBoxKeyHints) = (classic, false);
        Check(PhoneUi.Chosen(GetWindow()) == phone, "the phone windows do not follow their option");
        AddChild(new ColorRect { MouseFilter = Control.MouseFilterEnum.Ignore, Color = new Color(0.35f, 0.5f, 0.4f), Size = GetViewport().GetVisibleRect().Size });
        if (MessageBoxLayer.Ensure(this) == null) { Check(false, "no client data"); return; }
        await Frames(10);
        var layer = MessageBoxLayer.Instance;

        double unit = UiScale.For(new Vector2(size.X, size.Y));
        GD.Print($"message box window: interface size {UiScale.ExtraScalePercent} %");
        if (args.Contains("--texts")) { await Texts(packs, unit); return; }
        if (args.Contains("--cost")) { await Cost(); return; }
        string[] only = Arg("--only", null)?.Split(',');
        (Image Image, List<Part> Parts, double K) kept = default;
        int measured = 0;
        foreach (var (name, make) in Boxes().ToList())
        {
            if (only != null && !only.Contains(name)) continue;
            answers.Clear();
            MessageBoxQueue.Show(make());
            await ToSignal(GetTree().CreateTimer(name.StartsWith("28") ? 1.1 : 0.45), SceneTreeTimer.SignalName.Timeout);
            // the scene of the quit question comes in first
            if (name.StartsWith("17")) await Stands();
            await Arrives();
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            var image = GetViewport().GetTexture().GetImage();
            if (shotDir != null) image.SavePng(Path.Combine(shotDir, name + ".png"));
            Check(layer.Controller.DrawnNative != classic, $"{name}: drawn by the {(classic ? "new window" : "original")}");
            if (layer.Controller.DrawnNative && MessageBoxLayer.NativeWindow is { Laid: not null } w)
            {
                double k = unit * w.Scale;
                var parts = Parts(w, unit);
                GD.Print($"message box window {name}: {w.Laid.Width:0}x{w.Laid.Height:0}, {k:0.00} px a unit{(w.HasScroll ? $", scrolls {w.Laid.Message.Content:0} in {w.Laid.Message.Height:0}" : "")}");
                foreach (string f in Places(parts, k).Concat(Captions(image, parts, k, t => GD.Print("    " + t)))) Check(false, $"{name}: {f}");
                if (parts.FirstOrDefault(p => p.Item == BoxItem.Message) is { } message)
                    foreach (string f in Look(image, w.Box, message.At, k, w.HasScroll)) Check(false, $"{name}: {f}");
                if (!w.HasScroll) foreach (string f in Under(parts, k)) Check(false, $"{name}: {f}");
                if (phone) foreach (string f in Reach(w, finger / k)) Check(false, $"{name}: {f}");
                foreach (var p in w.Laid.Places.Where(p => p.Of.Item is BoxItem.Title or BoxItem.Text or BoxItem.Message && !(p.Of.Item == BoxItem.Message && w.HasScroll)))
                    if (MessageBoxLayout.TextOf(p.Of, w.Box) is { Length: > 0 } words && w.Measure(p.Of, words, p.Width).Height is var high && high > p.Height + 0.5)
                        Check(false, $"{name}: {p.Of.Item} {p.Of.Name} is {high:0.0} high in a field of {p.Height:0.0}");
                foreach (string f in Broken(w)) Check(false, $"{name}: {f}");
                Dark(name);
                // the same box measured again at the text size of now: nothing may still have the size of before
                if (w.Box.Entries.Count == 0 && MessageBoxLayer.NativeLayer.View.FindChild("*Canvas*", true, false) is NativeWindowCanvas measuring)
                {
                    var before = (w.Laid.Width, w.Laid.Height, w.Laid.Message?.Content);
                    measuring.TextChanged();
                    var after = (w.Laid.Width, w.Laid.Height, w.Laid.Message?.Content);
                    Check(before == after, $"{name}: measured {before}, and {after} when the text size is read again");
                    await Frames(2);
                }
                measured++;
                if (parts.Count(p => p.Item == BoxItem.Button) >= 2 && parts.Skip(1).Any(p => p.Item == BoxItem.Dark) && kept.Image == null) (kept, image) = ((image, parts, k), null);
                var canvas = MessageBoxLayer.NativeLayer.View.FindChild("*Canvas*", true, false);
                // the caret of a line of text entry blinks
                Check(canvas != null && (!canvas.IsProcessing() || w.Box.Entries.Count > 0), $"{name}: {(canvas == null ? "no canvas" : "the box at rest still runs each frame")}");
                await Press(new Vector2(side + 4, 4));
                Check(answers.Count == 0, $"{name}: a press beside the box answered {string.Join(", ", answers)}");
                if (parts.Find(p => p.Name == "Button 0") is { } first && w.Enabled(new BoxHit(BoxSpot.Button, 0)))
                {
                    await Press(first.At.GetCenter());
                    Check(answers.Count == 1, $"{name}: a press on the first button answered {answers.Count} times ({string.Join(", ", answers)})");
                    // the pressed button's own movement may last longer than the box
                    for (int i = 0; i < 200 && w.Box != null; i++) await Frames(1);
                    await Frames(10);
                    Check(w.Box == null, $"{name}: the answered box does not go");
                    Check(canvas is NativeWindowCanvas { Visible: true }, $"{name}: the drawing ended with the answered box");
                }
            }
            image?.Dispose();
            MessageBoxQueue.Clear(1);
            await Frames(3);
        }
        if (kept.Image != null) Plant(kept.Image, kept.Parts, kept.K);
        if (!classic && (only == null || only.Contains("switch"))) await Switched(layer);
        GD.Print($"message box window: {measured} boxes measured");
        Check(classic || measured > 0, "nothing was measured");
    }

    /// <summary>The options that choose the drawing, changed while a box is up: it is there in the other drawing in the next frame, alone, with
    /// what was typed. And the kinds that only the original draws: none of the drawn boxes stands behind them.</summary>
    async Task Switched(MessageBoxLayer layer)
    {
        answers.Clear();
        var boxes = layer.Controller;
        async Task Is(bool drawn, string what)
        {
            await Frames(2);
            var w = MessageBoxLayer.NativeWindow;
            Check(boxes.DrawnNative == drawn, $"{what}: the {(drawn ? "original" : "new")} window has the box");
            Check(w != null && (w.Box != null) == drawn, $"{what}: {(drawn ? "no drawn box" : "a drawn box is still there")}");
            Check(boxes.CurrentBox != null && answers.Count == 0, $"{what}: the box is answered ({string.Join(", ", answers)})");
            await ToSignal(GetTree().CreateTimer(0.45), SceneTreeTimer.SignalName.Timeout);     // it moves in
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = GetViewport().GetTexture().GetImage();
            Check(image.GetPixel(size.X / 2 - 60, size.Y / 2).G < 0.4f, $"{what}: no box is drawn in the middle of the screen");
            if (shotDir != null) image.SavePng(Path.Combine(shotDir, what + ".png"));
        }
        var room = Box(0xd, "How many?");
        room.SetInput(1, "45", 3, 0, 0);
        MessageBoxQueue.Show(room);
        await ToSignal(GetTree().CreateTimer(0.45), SceneTreeTimer.SignalName.Timeout);
        boxes.SetInputText(room, "7");
        await Is(true, "switch-0");
        for (int i = 1; i < 5; i++)
        {
            bool original = i % 2 == 1;
            if (i < 3) Settings.OriginalInventory = original; else Settings.ScreenReader = original;
            MessageBoxLayer.DrawingChanged();
            await Is(!original, "switch-" + i);
        }
        boxes.ProcessKey("enter");
        await Frames(2);
        Check(answers.Count == 1 && answers[0].Contains(",7"), $"the box that changed its drawing answered {string.Join(", ", answers)}");
        MessageBoxQueue.Clear(1);
        await Frames(20);
        foreach (int type in new[] { 0xb, 0x15 })
        {
            answers.Clear();
            MessageBoxQueue.Show(Box(type, "Sure?"));
            await Frames(20);
            await Is(false, $"original-{type:x}");
            MessageBoxQueue.Clear(1);
            await Frames(20);
        }
    }

    /// <summary>Until a drawn scene plays no longer; the movie's has 4 seconds.</summary>
    async Task Stands()
    {
        ulong from = Time.GetTicksMsec();
        while (Time.GetTicksMsec() - from < 30000 && (classic ? Time.GetTicksMsec() - from < 5000 : MessageBoxLayer.NativeLayer?.View.FindChild("*Canvas*", true, false)?.IsProcessing() == true)) await Frames(5);
    }

    /// <summary>Until the box moves no longer: its opening counts only a part of a long frame, so a busy computer plays it for longer. It
    /// is drawn a frame after its place is set.</summary>
    async Task Arrives()
    {
        (double, double) at = (double.NaN, double.NaN);
        for (int i = 0, still = 0; i < 300 && still < 5; i++)
        {
            await Frames(1);
            if (MessageBoxLayer.NativeWindow is not { } w) return;
            var now = w.PlaceOf(w.Current);
            still = now == at ? still + 1 : 0;
            at = now;
        }
    }

    /// <summary>Behind the quit question the whole stage is dark, behind every other box nothing is.</summary>
    void Dark(string name)
    {
        var sheet = MessageBoxLayer.NativeLayer.View.FindChildren("*", "Node2D", true, false).OfType<Ms2Godot.Ui.Native.MessageBoxCanvas.SheetNode>().FirstOrDefault();
        Check(sheet != null, $"{name}: no sheet under the box");
        if (sheet == null) return;
        bool dark = sheet.IsVisibleInTree() && sheet.Modulate.A > 0.99f;
        Check(dark == name.StartsWith("17"), $"{name}: the stage behind it is {(dark ? "dark" : $"not dark ({sheet.Visible}, {sheet.Modulate.A:0.00})")}");
        if (!dark) return;
        var covers = sheet.GetGlobalTransformWithCanvas() * sheet.Bounds;
        Check(covers.Encloses(new Rect2(Vector2.Zero, size)), $"{name}: the dark picture covers {covers} of {size}");
    }

    // ---- what a box costs

    /// <summary>Prints what the boxes cost in this drawing: from the call to the first drawn frame, for the first box of the program
    /// and the later ones, and a frame's time and bytes with a box at rest beside a frame without one.</summary>
    async Task Cost()
    {
        const int Rest = 600;
        const double RestMs = 5000;     // of a slow machine
        static double Ms(long from) => System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds;
        async Task<(double Ms, double Bytes)> Resting()
        {
            await Frames(40);
            var times = new double[Rest];
            int n = 0;
            long from = System.Diagnostics.Stopwatch.GetTimestamp();
            for (; n < Rest && Ms(from) < RestMs; n++)
            {
                long t = System.Diagnostics.Stopwatch.GetTimestamp();
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                times[n] = Ms(t);
            }
            Array.Sort(times, 0, n);
            return (times[n / 2], await IdleFrames.Bytes(this, 60));
        }
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        if (OS.GetCmdlineUserArgs().Contains("--ahead"))
        {
            // as in a field: the pictures on a worker, then the window, before the first box
            var (worst, frames, whole) = (0.0, 0, System.Diagnostics.Stopwatch.GetTimestamp());
            for (; MessageBoxLayer.NativeLayer == null && Ms(whole) < 120000; frames++)
            {
                long t = System.Diagnostics.Stopwatch.GetTimestamp();
                MessageBoxLayer.Instance.PrepareArt();
                worst = Math.Max(worst, Ms(t));
                await Frames(1);
            }
            GD.Print($"cost: ahead of the first box {Ms(whole):0} ms and {frames} frames, the longest call {worst:0.0} ms");
        }
        var none = await Resting();
        GD.Print($"cost: no box {none.Ms:0.000} ms, {none.Bytes:0} B a frame (this check's own wait included)");
        foreach (string name in new[] { "01", "0c", "12", "2a", "01" })
        {
            var make = Boxes().First(b => b.Name == name).Make;
            var opened = new List<string>();
            for (int i = 0; i < 6; i++)
            {
                var data = make();
                long bytes = GC.GetAllocatedBytesForCurrentThread(), t = System.Diagnostics.Stopwatch.GetTimestamp();
                MessageBoxQueue.Show(data);
                double call = Ms(t);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                opened.Add($"{call:0.0}+{Ms(t) - call:0.0} ms {(GC.GetAllocatedBytesForCurrentThread() - bytes) / 1024} kB");
                if (i == 5) break;
                await Frames(40);
                MessageBoxQueue.Clear(1);
                await Frames(40);
            }
            var rest = await Resting();
            GD.Print($"cost: box {name} ({(MessageBoxLayer.Instance.Controller.DrawnNative ? "new window" : "original")}) opens in {string.Join(", ", opened)}; "
                + $"at rest {rest.Ms - none.Ms:+0.000;-0.000} ms, {rest.Bytes - none.Bytes:+0;-0} B a frame");
            MessageBoxQueue.Clear(1);
            await Frames(40);
        }
    }

    // ---- the texts of the data

    /// <summary>The captions the callers give their boxes: ids and keys of the common strings.</summary>
    static readonly string[] CaptionIds =
    {
        "1141", "1142", "1143", "1144", "1149", "1150", "1440", "1441", "2753", "2834", "3164", "s_word_cancel", "s_word_craft", "s_home_save_btn_text", "s_gamemode_rpg_close",
        "s_magicscroll_word_craft", "s_rank_duel_immediately_join", "s_quest_dispatch_yes", "s_quest_dispatch_no",
    };

    /// <summary>What is wrong with a box that is laid out: larger than the screen, or a text higher than its field.</summary>
    IEnumerable<string> Cut(MessageBoxWindow w, double unit)
    {
        double k = unit * w.Scale;
        // a scene has no frame: its free edge may reach a pixel over the screen above and below
        if (w.Laid.Height * k > size.Y + (w.Layout.Staged ? 2.5 : 1) || w.Laid.Width * k > size.X - 2 * side + 1) yield return $"{w.Laid.Width * k:0}x{w.Laid.Height * k:0} px is larger than the screen";
        foreach (var p in w.Laid.Places)
        {
            if (p.Of.Item == BoxItem.Message && w.HasScroll) continue;
            if (p.Of.Item is not (BoxItem.Title or BoxItem.Text or BoxItem.Link or BoxItem.Message or BoxItem.Check)) continue;
            string text = MessageBoxLayout.TextOf(p.Of, w.Box);
            double width = p.Of.Item == BoxItem.Check ? p.Width - MessageBoxLayout.CheckLabelX : p.Width, room = p.Of.Item == BoxItem.Check ? p.Height - MessageBoxLayout.CheckLabelY : p.Height;
            if (!string.IsNullOrEmpty(text) && w.Measure(p.Of, text, width).Height is var high && high > room + 0.5) yield return $"{p.Of.Item} {p.Of.Name} is {high:0.0} high in a field of {room:0.0}";
        }
    }

    /// <summary>What the texts may add to it, in MB: their letters at the sizes they are drawn at.</summary>
    const long MostHeld = 400;
    /// <summary>What the engine holds, in MB.</summary>
    static long Held() => (long)(OS.GetStaticMemoryUsage() >> 20);

    /// <summary>Texts that go on in the next line inside a word.</summary>
    static IEnumerable<string> Broken(MessageBoxWindow w)
    {
        foreach (var p in w.Laid.Places)
        {
            if (p.Of.Item is not (BoxItem.Title or BoxItem.Text or BoxItem.Link or BoxItem.Message or BoxItem.Check or BoxItem.Radio)) continue;
            string text = System.Text.RegularExpressions.Regex.Replace(MessageBoxLayout.TextOf(p.Of, w.Box) ?? "", "<[^>]*>", " ");
            double width = p.Width - MessageBoxLayout.LabelOf(p.Of).X;
            foreach (string word in text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
                if (w.Measure(p.Of, word, width) is var (height, line) && height > 1.5 * line) yield return $"{p.Of.Item} {p.Of.Name}: '{word}' does not fit in one line of {width:0}";
        }
    }

    /// <summary>Every common string and every string of the windows, in every language of the data: each in a plain box, the longest ones
    /// in every kind of box, and the captions on the buttons.</summary>
    async Task Texts(PackSet packs, double unit)
    {
        var w = await Opened(Box(1, Ask));
        if (w == null) return;
        int languages = 0, texts = 0, scrolled = 0, kinds = 0, captions = 0;
        long held = Held();
        foreach (string language in Arg("--strings", null)?.Split(',') ?? new[] { "en", "kr", "de", "pt", "jp", "cn" })
        {
            if (!packs.Exists("Xml", $"string/{language}/stringcommon.xml")) continue;
            languages++;
            var strings = new GameStrings(packs, language);
            var common = strings.Common();
            var all = strings.CommonTables().Common.Keys.Select(id => (Id: id, Text: common(id)))
                .Concat(GameStrings.FlashTable(packs, language, LobbyFeatures.LocaleOf(packs)).Select(e => (Id: e.Key, Text: e.Value)))
                .Where(e => !string.IsNullOrEmpty(e.Text)).DistinctBy(e => e.Text).ToList();
            w = await Opened(Box(1, Ask));
            foreach (var (id, words) in all)
            {
                w.SetMessage(words);
                foreach (string f in Cut(w, unit)) Check(false, $"{language} {id}: {f}");
                texts++;
                if (w.HasScroll && w.Laid.Message.Content > w.Laid.Message.Height) { scrolled++; GD.Print($"    {language} {id}: {words.Length} letters scroll"); }
                if (texts % 500 == 0 && Held() - held > MostHeld) { Check(false, $"{language}: the engine holds {Held() - held} MB more after {texts} texts"); return; }
                if (texts % 2000 == 0) await Frames(1);
            }
            var longest = all.OrderByDescending(e => e.Text.Length).Take(12).ToList();
            foreach (int type in MessageBoxLayout.Drawn)
            {
                foreach (var (id, words) in longest)
                {
                    if (await Opened(Box(type, words)) is not { } at) return;
                    foreach (string f in Cut(at, unit)) Check(false, $"{language} {type:x2} {id}: {f}");
                    kinds++;
                }
            }
            foreach (string id in CaptionIds)
            {
                string caption = common(id);
                if (string.IsNullOrEmpty(caption)) continue;
                var b = Box(1, Ask);
                b.SetButtonLabels(caption, common("s_word_cancel"), "");
                if (await Opened(b) is not { } at) return;
                await ToSignal(GetTree().CreateTimer(0.4), SceneTreeTimer.SignalName.Timeout);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var image = GetViewport().GetTexture().GetImage();
                foreach (string f in Captions(image, Parts(at, unit), unit * at.Scale, null, wide: true)) Check(false, $"{language} caption {id} '{caption}': {f}");
                captions++;
            }
        }
        GD.Print($"message box window: {texts} texts, {scrolled} of them scroll, {kinds} long texts in every kind of box, {captions} captions, {Held() - held} MB more held by the engine");
        Check(languages > 0 && texts > 1000 * languages && kinds > 0 && captions > languages, "too few texts were read");
    }

    async Task<MessageBoxWindow> Opened(MessageBoxData box)
    {
        MessageBoxQueue.Clear(1);
        await Frames(1);
        MessageBoxQueue.Show(box);
        await Frames(1);
        if (MessageBoxLayer.NativeWindow is { Laid: not null, Box: { } shown } w && shown.Data == box) return w;
        Check(false, $"{box.Type:x2}: not opened");
        return null;
    }

    /// <summary>Faults put into a box that was right: each must be told.</summary>
    void Plant(Image image, List<Part> parts, double k)
    {
        List<Part> Moved(int which, Vector2 by, Vector2 more = default) => parts.Select((p, i) => i == which ? p with { At = new Rect2(p.At.Position + by, p.At.Size + more) } : p).ToList();
        int button = parts.FindIndex(p => p.Item == BoxItem.Button), message = parts.FindIndex(p => p.Item == BoxItem.Message);
        float some = (float)(3 * k);
        var planted = new List<(string, bool)>
        {
            ("a button lower than its row", Places(Moved(button, new(0, some)), k).Any()),
            ("a button nearer to the edge", Places(Moved(button, new(-some, 0)), k).Any()),
            ("a button higher than its row", Places(Moved(button, default, new(0, some)), k).Any()),
            ("a message on the lower edge of its dark field", Under(Moved(message, new(0, parts.Skip(1).First(p => p.Item == BoxItem.Dark).At.End.Y - parts[message].At.End.Y)), k).Any()),
            ("a message over the buttons", Places(Moved(message, default, new(0, size.Y / 3f)), k).Any()),
            ("a box off the middle", Places(Moved(0, new(some, 0)), k).Any()),
            ("a caption beside the middle", Captions(image, Moved(button, new(some, 0)), k).Any()),
        };
        var at = parts[button].At;
        using (var bare = (Image)image.Duplicate())
        {
            // the first column of the button drawn over all of its letters
            for (int y = (int)at.Position.Y; y < at.End.Y; y++)
                for (int x = (int)(at.Position.X + 6 * k); x < at.End.X - 6 * k; x++) bare.SetPixel(x, y, bare.GetPixel((int)Math.Ceiling(at.Position.X + 6 * k), y));
            planted.Add(("a button without its caption", Captions(bare, parts, k).Any()));
        }
        using (var lower = (Image)image.Duplicate())
        {
            // the letters of the button drawn lower, its face where it was
            int left = (int)(at.Position.X + 12 * k), right = (int)(at.End.X - 12 * k);
            for (int y = (int)(at.End.Y - 8 * k); y > at.Position.Y + 8 * k + some; y--)
                for (int x = left; x < right; x++) lower.SetPixel(x, y, image.GetPixel(x, y - (int)Math.Ceiling(some)));
            planted.Add(("a caption off the middle of its height", Captions(lower, parts, k).Any()));
        }
        foreach (var (what, found) in planted) Check(found, "not found: " + what);
        GD.Print($"message box window: {planted.Count(p => p.Item2)} of {planted.Count} planted faults found");
        image.Dispose();
    }
}
