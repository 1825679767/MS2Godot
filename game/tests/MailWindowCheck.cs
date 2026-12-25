using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Display check (res://tests/mail_window.tscn; args after `--`: --window-ui=classic|native, --size WxH, --shot-dir DIR): the
/// mailbox and the window a letter is written in, of a HudScene without a session, over letters of its own: one of every kind the
/// client knows, read and unread, with items, money and nothing. The places of what is drawn, the questions, the option that brings the
/// original windows and the cost of opening. Quits with 0 when all of it holds. --text PERCENT: the text size.
/// --steps FILE plays the steps of a text file instead and prints what the window asked, sent and showed at each.
/// </summary>
public partial class MailWindowCheck : Node
{
    public override void _Ready()
    {
        var size = new Vector2I(1280, 800);
        if (Arg("--size")?.Split('x') is [var w, var h]) size = new Vector2I(int.Parse(w), int.Parse(h));
        ScreenMode.ApplyRequest(new WindowRequest(false, false, size.X, size.Y));
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new MailWindowDriver { Name = "MailWindowDriver" });
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }

    public static string Arg(string name) => OS.GetCmdlineUserArgs().SkipWhile(a => a != name).Skip(1).FirstOrDefault();
}

/// <summary>Letters for the mail checks: ids 1.. are the system's, 101.. the players'.</summary>
static class MailFixture
{
    public static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    const long Hour = 3600, Day = 24 * Hour;

    static MailAttachment Item(int slot, int id, int amount, int rarity, int lockState = 0) => new()
    {
        ItemId = id, Uid = 7000 + slot, Slot = (byte)slot, Rarity = rarity, Amount = amount,
        Item = new EquipItem { Id = id, Uid = 7000 + slot, Amount = amount, Rarity = rarity, LockState = (byte)lockState },
    };

    static MailInfo With(MailInfo m, params MailAttachment[] items)
    {
        foreach (var a in items) m.Attachments[a.Slot] = a;
        return m;
    }

    const string Long = "A letter with more lines than the paper has.\n\n";

    /// <summary>One letter of every kind; <paramref name="more"/> plain ones after them fill the pages.</summary>
    public static List<MailInfo> Letters(int more)
    {
        long now = Now;
        MailInfo M(int kind, long id, string title, string content, long left, bool read = false, string sender = null) => new()
        {
            Kind = (byte)kind, Id = id, SenderId = kind < 3 ? 500 + id : 0, Sender = sender ?? (kind < 3 ? "Mapler" : "Maple World"), Title = title, Content = content,
            SentTime = now - id * 600, ExpireTime = now + left, ReadTime = read ? now - 60 : 0,
        };
        var list = new List<MailInfo>
        {
            With(M(101, 1, "Items and mesos", "Five kinds of slots.", 29 * Day + Hour), Item(0, 20000004, 120, 1), Item(1, 11400003, 1, 3), Item(2, 30000001, 5, 2), Item(3, 11300009, 1, 4), Item(4, 15300005, 1, 5)),
            With(M(102, 2, "One item left", "The others were taken.", 5 * Hour + 90), Item(2, 11400003, 1, 4)),
            M(103, 3, "Merets of both kinds", "Red and blue.", 3 * Day + Hour),
            M(104, 4, "Tokens", "Four of them.", 12 * Day + Hour),
            M(105, 5, "Nothing inside", "Only words.", 1 * Day + Hour, true),
            M(106, 6, "A long letter with a title that is much longer than the column it stands in, so it must end somewhere", string.Concat(Enumerable.Repeat(Long, 14)) + "The end.", 9 * Day + Hour),
            With(M(107, 7, "Read, with an item", "Still something inside.", 50 * 60, true), Item(0, 20000004, 5, 1)),
            M(0x70, 8, "Wedding invitation", "We marry and would be glad to see you there.", 9 * Day + Hour),
            With(M(108, 9, "A locked item", "Its item is locked.", 9 * Day + Hour), Item(0, 11400003, 1, 4, 1)),
            M(109, 10, "A link", "Open <a href=\"event:https://example.com\"><u>this page</u></a> and come back.", 9 * Day + Hour),
            M(110, 11, "Everything at once", "Mesos, merets and tokens with items.", 9 * Day + Hour),
            M(111, 12, "Gone soon", "Expired already.", -60),
            M(0x70, 13, "Wedding cancelled", "The wedding does not take place.", 9 * Day + Hour),
            M(1, 101, "Hello", "See you in Tria.\n\nMapler", 25 * Day + Hour),
            M(2, 102, "From a stranger", "<b>as typed & more", 24 * Day + Hour, true, "Wanderer"),
            With(M(3, 103, "A notice", "From the house.", 24 * Day + Hour, false, "Lucky Shop"), Item(0, 20000004, 1, 1)),
            M(1, 104, "WWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWW", string.Concat(Enumerable.Repeat(Long, 14)), 24 * Day + Hour, false, "WWWWWWWWWWWW"),
        };
        MailInfo By(long id) => list.First(m => m.Id == id);
        By(1).Meso = new MailRange { Begin = 1234567 };
        By(3).Meret = new MailRange { Begin = 1500 }; By(3).RedMeret = new MailRange { Begin = 320 };
        By(4).Benefits.AddRange(new[] { Token(3, 40), Token(4, 500), Token(5, 6000), Token(6, 7) });
        var all = By(11);
        all.Meso = new MailRange { Begin = 9_999_999_999 }; all.Meret = new MailRange { Begin = 123456 }; all.RedMeret = new MailRange { Begin = 65432 };
        all.Benefits.Add(Token(3, 77));
        With(all, Item(0, 20000004, 1000, 6), Item(1, 11400003, 1, 6));
        By(8).Text68 = $"<ms2><wedding groom=\"Mapler\" bride=\"Wanderer\" date=\"{now + 5 * Day}\" package=\"1\" hall=\"1\" cancelMail=\"0\"/></ms2>";
        By(13).Text68 = $"<ms2><wedding groom=\"Mapler\" bride=\"Wanderer\" date=\"{now + 5 * Day}\" package=\"1\" hall=\"1\" cancelMail=\"1\"/></ms2>";
        list.Add(Ad(20, "An offer", now + 5 * Hour, 0));
        list.Add(Ad(21, "An offer that is over", now - Hour, 0));
        list.Add(Ad(22, "An offer already bought", now + 5 * Hour, 1));
        for (int i = 0; i < more; i++)
        {
            list.Add(M(101, 40 + i, $"Letter {i + 1}", "Nothing new.", (2 + i) * Day + Hour, i % 2 == 0));
            list.Add(M(1, 140 + i, $"Greetings {i + 1}", "Nothing new.", (2 + i) * Day + Hour, i % 2 == 1, $"Player{i + 1}"));
        }
        return list;

        MailInfo Ad(long id, string title, long end, byte sold)
        {
            var m = M(200, id, title, "Three things for the price of one.", 9 * Day + Hour);
            int[] items = { 11400003, 20000004, 15300005 };
            for (int i = 0; i < 3; i++) m.Ads[i] = new MailAd(items[i], i == 1 ? 50 : 1, 3 + i % 2, 0, 0, 1000 + 100 * i, 700 + 50 * i);
            (m.AdName, m.AdEnd, m.AdSold) = ("The bundle of the week", end, sold);
            return m;
        }
    }

    static MailBenefit Token(byte type, long amount) => new() { Type = type, Amount = amount };
}

public partial class MailWindowDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    readonly List<string> fails = new();
    readonly List<string> asked = new();
    string shotDir;
    HudScene hud;
    Vector2 mouse;
    MailBook book;
    bool writing;      // the steps go to the window a letter is written in
    MouseButtonMask held;
    readonly HashSet<object> listened = new();

    void Check(bool ok, string what)
    {
        if (ok) return;
        fails.Add(what);
        GD.Print("mail window FAIL: " + what);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
    T Field<T>(string name) where T : class => typeof(HudScene).GetField(name, Private)?.GetValue(hud) as T;
    object Call(string name, params object[] args) => typeof(HudScene).GetMethod(name, Private)!.Invoke(hud, args);

    MovieDialog Movie => Field<MovieDialog>(writing ? "mailSendMovie" : "mailMovie");
    MailListController Mail => Field<MailListController>("mail");
    MailSendDialogController Send => Field<MailSendDialogController>("mailSend");
    AsDisplayObject Entity => (AsDisplayObject)Movie.Host.Entity;

    async Task Shot(string name)
    {
        await Frames(3);
        if (shotDir == null) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        image?.SavePng(Path.Combine(shotDir, name + ".png"));
    }

    /// <summary>One line per object the original window shows: its path, place and size on the stage, frame and text.</summary>
    static void Dump(StringBuilder to, AsDisplayObject o, string path, int depth)
    {
        if (!o.IsVisible || depth > 9) return;
        string at = path + "/" + (o.InstanceName ?? "?");
        var b = o.GetBounds(null);
        var line = new StringBuilder($"{at} [{b.X:0.#},{b.Y:0.#} {b.W:0.#}x{b.H:0.#}]");
        if (o is AsMovieClip mc && mc.totalFrames > 1) line.Append($" f{mc.currentFrame}/{mc.totalFrames}");
        if (o.alpha != 1) line.Append($" a{o.alpha:0.##}");
        if (o is AsTextField t) line.Append(" \"" + (t.Text ?? "").Replace("\r", "|").Replace("\n", "|") + "\"");
        if (o.InstanceName != null || o is AsTextField) to.AppendLine(line.ToString());
        if (o is AsContainer c) foreach (var child in c.Children.ToArray()) Dump(to, child, at, depth + 1);
    }

    string Shown()
    {
        var text = new StringBuilder();
        if (Movie?.Host.Entity is AsDisplayObject e) Dump(text, e, "", 0);
        return text.ToString();
    }

    /// <summary>The mailbox over <see cref="MailFixture"/>'s letters; 0 mails with <paramref name="more"/> below 0.</summary>
    void Open(int more)
    {
        writing = false;
        Mail?.CloseAtOnce();      // the closing motion keeps a window from being opened, as in the original
        book = new MailBook((MailTexts)Call("MailTexts"));
        book.Notice += (t, type, log) => asked.Add($"notice \"{t}\"");
        book.Box += t => asked.Add($"box \"{t}\"");
        if (more >= 0) foreach (var m in MailFixture.Letters(more)) book.AddIfNew(m);
        typeof(HudScene).GetField("offlineMails", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, book);
        Reopen();
    }

    void Reopen()
    {
        var watch = Stopwatch.StartNew();
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        Call("OpenMail");
        GD.Print($"   opened in {watch.Elapsed.TotalMilliseconds:0.0} ms, {(GC.GetAllocatedBytesForCurrentThread() - bytes) / 1024} KB");
        Mail.Send = p => asked.Add($"sent {Told(p)}");
        Mail.HasMerat = price => true;
        Mail.ShowBox = d => { asked.Add($"box {d.Type} \"{d.Msg}\""); box = d; };
        Listen();
        book.Apply(new MailMessage.EndList(), true, MailFixture.Now);      // what the server ends the list with
    }

    MessageBoxData box;

    static string Told(object p) => p.GetType().Name + "(" + string.Join(", ", p.GetType().GetProperties().Where(f => f.CanRead && f.Name != "EqualityContract")
        .Select(f => f.GetValue(p) is System.Collections.IEnumerable and not string and var l ? string.Join(",", ((System.Collections.IEnumerable)l).Cast<object>()) : f.GetValue(p))) + ")";

    void Listen()
    {
        if (Movie?.Host.Player is not { } player || !listened.Add(player)) return;
        var to = player.External;
        player.External = (name, args) =>
        {
            asked.Add(name + "(" + string.Join(", ", args.Select(Say)) + ")");
            return to(name, args);
        };
    }

    static string Say(object o) => o is Ms2.Avm2.AsObject a ? "{" + string.Join(" ", new[] { "itemID", "tooltip", "text", "x", "y", "width", "height", "tooltipAlign", "onDelay" }
        .Select(k => (k, v: a.GetDynamic(k))).Where(p => p.v is not null and not Ms2.Avm2.Undefined).Select(p => $"{p.k}={p.v}")) + "}" : o?.ToString() ?? "null";

    /// <summary>A point of the window (its own coordinates) on the screen.</summary>
    Vector2 At(double x, double y)
    {
        var e = Entity;
        return Movie.View.GetGlobalTransformWithCanvas() * new Vector2((float)(e.x + x), (float)(e.y + y));
    }

    void Move(Vector2 p)
    {
        GetViewport().WarpMouse(p);
        Input.ParseInputEvent(new InputEventMouseMotion { Position = p, GlobalPosition = p, Relative = p - mouse, ButtonMask = held });
        mouse = p;
    }

    void Button(MouseButton b, bool down)
    {
        if (b is MouseButton.Left or MouseButton.Right) held = down ? b == MouseButton.Right ? MouseButtonMask.Right : MouseButtonMask.Left : 0;
        Input.ParseInputEvent(new InputEventMouseButton { Position = mouse, GlobalPosition = mouse, ButtonIndex = b, Pressed = down, ButtonMask = held });
    }

    async Task Click(double x, double y, MouseButton b = MouseButton.Left)
    {
        Move(At(x, y)); await Frames(3);
        Button(b, true); await Frames(2); Button(b, false); await Frames(2);
    }

    async Task KeyPress(Key key, char ch = '\0')
    {
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Unicode = ch, Pressed = true });
        await Frames(1);
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
        await Frames(1);
    }

    public override async void _Ready()
    {
        shotDir = MailWindowCheck.Arg("--shot-dir");
        if (shotDir != null) Directory.CreateDirectory(shotDir);
        try
        {
            for (int i = 0; i < 600 && hud == null; i++) { await Frames(1); hud = GetTree().CurrentScene as HudScene; }
            await Seconds(3);
            if (MailWindowCheck.Arg("--steps") is { } file) await RunSteps(File.ReadAllLines(file)); else await CheckAll();
        }
        catch (Exception e) { Check(false, e.ToString()); }
        GD.Print(fails.Count == 0 ? "mail window: OK" : $"mail window: FAIL ({fails.Count})");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async Task RunSteps(string[] lines)
    {
        string[] before = Array.Empty<string>();
        foreach (var line in lines.Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#'))
        {
            var a = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            double Num(int i) => double.Parse(a[i], CultureInfo.InvariantCulture);
            var button = a.Contains("right") ? MouseButton.Right : MouseButton.Left;
            asked.Clear();
            switch (a[0])
            {
                case "open": Open((int)Num(1)); await Seconds(0.8); break;
                case "reopen": Mail.Close(); await Seconds(0.6); Reopen(); await Seconds(0.8); break;
                case "write": Call("OpenMailSend", a.Length > 1 ? book.Find((long)Num(1)) : null); writing = true; Listen(); Send.Send = p => asked.Add($"sent {Told(p)}"); await Seconds(0.8); break;
                case "names": Send.Names = () => a[1..]; break;
                case "mailbox": writing = false; break;
                case "windows": Settings.OriginalInventory = a[1] == "classic"; break;
                case "tab": await Click(12 + 97 * Num(1) + 48, 78); break;
                case "row": await Click(250, 130 + 32 * Num(1) + 16, button); break;
                case "sender": await Click(80, 130 + 32 * Num(1) + 16, button); break;
                case "check": await Click(29, 130 + 32 * Num(1) + 16); break;
                case "over": Move(At(Num(1), Num(2))); break;
                case "click": await Click(Num(1), Num(2), button); break;
                case "down": Button(button, true); break;
                case "up": Button(button, false); break;
                case "away": Move(new Vector2(3, 3)); break;
                case "wheel": for (int i = 0; i < Math.Abs((int)Num(1)); i++) { var w = Num(1) > 0 ? MouseButton.WheelDown : MouseButton.WheelUp; Button(w, true); Button(w, false); await Frames(2); } break;
                case "type": foreach (char ch in line[5..]) await KeyPress((Key)char.ToUpperInvariant(ch), ch); break;
                case "key": await KeyPress(Enum.Parse<Key>(a[1])); break;
                case "wait": await Seconds(Num(1)); break;
                case "answer": box?.Callback?.Invoke((int)Num(1), box); break;
                // what the server answers
                case "read": book.Apply(new MailMessage.MarkedRead((long)Num(1), MailFixture.Now), true, MailFixture.Now); break;
                case "taken": book.Apply(new MailMessage.CollectedAll((long)Num(1), MailFixture.Now), true, MailFixture.Now); break;
                case "takenslot": book.Apply(new MailMessage.Collected((long)Num(1), true, (int)Num(2), MailFixture.Now), true, MailFixture.Now); break;
                case "gone": book.Apply(new MailMessage.Deleted((long)Num(1)), true, MailFixture.Now); break;
                case "bought": book.Apply(new MailMessage.AdBought((long)Num(1), MailFixture.Now), true, MailFixture.Now); break;
                case "error": book.Apply(new MailMessage.Error(0, (byte)Num(1)), true, MailFixture.Now); break;
                case "shot":
                    await Shot(a[1]);
                    if (shotDir != null) File.WriteAllText(Path.Combine(shotDir, a[1] + ".txt"), Shown());
                    break;
                default: Check(false, "unknown step " + line); break;
            }
            await Seconds(0.35);
            GD.Print("STEP " + line);
            foreach (var q in asked.Where(q => !q.StartsWith("MouseCursor", StringComparison.Ordinal)).GroupBy(q => q)) GD.Print($"   asked {q.Key}" + (q.Count() > 1 ? $" x{q.Count()}" : ""));
            if (Movie?.Host.Entity is null) { GD.Print("   closed"); continue; }
            var now = Shown().Split('\n', StringSplitOptions.RemoveEmptyEntries);
            if (a[0] is not ("open" or "write" or "mailbox"))
            {
                foreach (var l in before.Except(now).Take(14)) GD.Print("   - " + l);
                foreach (var l in now.Except(before).Take(14)) GD.Print("   + " + l);
            }
            before = now;
        }
    }
}
