using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

public partial class MailWindowDriver
{
    /// <summary>The checks without a file of steps: what the drawn window looks like, its questions with the real message boxes, the option
    /// that puts the original window in its place, and what opening costs.</summary>
    async Task CheckAll()
    {
        Settings.TextSize = int.Parse(MailWindowCheck.Arg("--text") ?? "100");
        await Cost();
        bool native = !Settings.OriginalInventory;
        Open(20);
        await Seconds(0.8);
        if (native) await Align("mailbox", MailboxInk);
        foreach (long id in new long[] { 1, 3, 11, 8, 13, 20, 21, 6 })
        {
            while (Row(id) < 0 && Window.CanGoOn) Window.PickPage(true);
            while (Row(id) < 0 && Window.CanGoBack) Window.PickPage(false);
            if (!native || Row(id) < 0) continue;
            Window.PickRow(Row(id));
            await Align("letter " + id, LetterInk);
        }
        if (!native) return;
        await Questions();
        await Switch();
        await Life();
        Call("OpenMailSend", book.Find(101));
        writing = true;
        await Seconds(0.8);
        await Align("writing", WritingInk);
        await SameFrame();
    }

    MailWindowState Window => Mail.Native as MailWindowState;
    int Row(long id) => Window?.IndexOf(id) ?? -1;

    // ---- where the drawn things stand

    /// <summary>The drawn part of a box of the window, in its units.</summary>
    sealed class Drawn(MailWindowDriver d, DrawnInk ink, string where)
    {
        readonly float pixel = d.At(1, 0).X - d.At(0, 0).X;
        public Rect2? Find(double x, double y, double w, double h, int step = 60)
        {
            Vector2 from = d.At(x, y), corner = d.At(0, 0);
            return ink.Box(new Rect2(from, d.At(x + w, y + h) - from), step) is { } b ? new Rect2((b.Position - corner) / pixel, b.Size / pixel) : null;
        }
        public double Near => Math.Max(1, 1 / pixel) + 0.01;
        public Rect2 Ink(string what, (double X, double Y, double W, double H) b, int step = 60)
        {
            var at = Find(b.X, b.Y, b.W, b.H, step);
            d.Check(at != null, $"{where}, {what}: nothing is drawn");
            return at ?? new Rect2((float)b.X, (float)b.Y, (float)b.W, (float)b.H);
        }
        public void Same(string what, double a, double b, double by = 0) =>
            d.Check(Math.Abs(a - b) <= Near + by, FormattableString.Invariant($"{where}, {what}: {a:0.0} and {b:0.0} are more than a pixel apart"));
        /// <summary>A label in the middle of its button, with room at both sides.</summary>
        public Rect2 Label(string what, (double X, double Y, double W, double H) b, double rim)
        {
            var at = Ink(what, (b.X + rim, b.Y + rim, b.W - 2 * rim, b.H - 2 * rim));
            Same(what + ", middle", at.GetCenter().X, b.X + b.W / 2, 0.5);
            d.Check(at.Position.X > b.X + rim + 0.5 && at.End.X < b.X + b.W - rim - 0.5, $"{where}, {what} touches its button's edge");
            return at;
        }
    }

    async Task Align(string where, Action<Drawn> look)
    {
        Move(new Vector2(3, 3));
        await Seconds(0.7);
        // an even ground behind the window: the world shows through a switched off button, and the edge of a shadow counts as ink
        var view = GetViewport();
        RenderingServer.SetDefaultClearColor(new Color(0.65f, 0.65f, 0.65f));
        view.Disable3D = true;
        await Frames(2);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = view.GetTexture().GetImage();
        view.Disable3D = false;
        int before = fails.Count;
        look(new Drawn(this, new DrawnInk(image), where));
        if (shotDir != null) image.SavePng(Path.Combine(shotDir, $"{where}-{Settings.TextSize}.png"));
        GD.Print($"   align {where}: {fails.Count - before} faults");
    }

    void MailboxInk(Drawn d)
    {
        var marked = new[] { MailSpot.ReadMarked, MailSpot.TakeMarked, MailSpot.DeleteMarked };
        for (int i = 0; i < 2; i++) d.Label("tab " + i, (MailWindow.TabX + i * MailWindow.TabWidth, MailWindow.TabY + 6, MailWindow.TabWidth, MailWindow.TabHeight - 6), 3);
        d.Label("write", MailWindow.Box(MailSpot.Write), 7);
        double top = 0;
        foreach (var b in marked)
        {
            // switched off, their letters are gray on gray
            var at = d.Ink(b.ToString(), Shrunk(MailWindow.Box(b), 8), 25);
            d.Same(b + ", middle", at.GetCenter().X, MailWindow.Box(b).X + MailWindow.Box(b).Width / 2, 0.5);
            if (b == MailSpot.ReadMarked) top = at.GetCenter().Y; else d.Same(b + ", row", at.GetCenter().Y, top, 1.5);
        }
        var (back, on) = (MailWindow.Box(MailSpot.PageBack), MailWindow.Box(MailSpot.PageOn));
        d.Same("page number, middle", d.Ink("page number", (back.X + back.Width, back.Y + 8, on.X - back.X - back.Width, 20)).GetCenter().X, (back.X + back.Width + on.X) / 2, 0.5);
        for (int i = 0; i < Window.Rows.Count; i++)
        {
            double y = MailWindow.ListY + i * MailWindow.RowHeight;
            var sender = d.Ink($"sender {i}", (MailWindow.ListX + MailWindow.SenderX, y + 3, MailWindow.SenderWidth - 2, MailWindow.RowHeight - 6));
            var left = d.Ink($"time {i}", (MailWindow.ListX + MailWindow.LeftX, y + 3, MailWindow.LeftWidth, MailWindow.RowHeight - 6));
            d.Same($"row {i}, sender and time", sender.GetCenter().Y, left.GetCenter().Y, 2.5);      // letters go under the line by up to a fifth
            Check(left.End.X < MailWindow.ListX + MailWindow.LeftX + MailWindow.LeftWidth - 0.5, $"mailbox, time {i} is cut");
            if (!Window.CanMark(i)) continue;
            var mark = d.Ink($"mark {i}", (MailWindow.ListX + MailWindow.MarkX, y + MailWindow.MarkY, MailWindow.MarkSize, MailWindow.MarkSize), 30);
            d.Same($"row {i}, mark", mark.GetCenter().Y, y + MailWindow.RowHeight / 2.0, 1);
        }
    }

    static (double, double, double, double) Shrunk((double X, double Y, double W, double H) b, double by) => (b.X + by, b.Y + by, b.W - 2 * by, b.H - 2 * by);

    void LetterInk(Drawn d)
    {
        var w = (MailWindow)Window;
        Check(w.Letter != null, "the letter is open");
        Rect2 act = default;
        if (w.OfferLabel == null && w.Letter is { Ad: false }) act = d.Label("take or reply", w.ActBox, 5);
        if (w.Letter is not { Ad: true })
        {
            var remove = d.Label("delete", w.RemoveBox, 5);
            d.Same("buttons, row", act.GetCenter().Y, remove.GetCenter().Y, 2.5);
        }
        var (y, height) = w.TextPlace;
        if (height == 0) return;
        var text = d.Find(MailWindow.PageX + MailWindow.TextX, MailWindow.PageY + y, MailWindow.TextWidth, height);
        Check(text is not { } t || t.End.X < MailWindow.PageX + MailWindow.TextX + MailWindow.TextWidth - 0.5, "the letter's text is cut at its right");
        for (int i = 0; i < MailWindowState.SlotCount && w.SlotTop > 0; i++)
        {
            if (w.Binding(i) == null) continue;
            var (sx, sy) = w.SlotPlace(i);
            var slot = d.Ink("slot " + i, (sx - 2, sy - 2, MailWindow.SlotSize + 4, MailWindow.SlotSize + 4), 25);
            d.Same($"slot {i}, middle", slot.GetCenter().X, sx + MailWindow.SlotSize / 2, 1.5);
        }
    }

    void WritingInk(Drawn d)
    {
        var send = MailSendWindow.Box(MailSendSpot.Send);
        d.Label("send", send, 12);
        var receiver = d.Ink("receiver", (20, MailSendWindow.ReceiverY, MailSendWindow.BoxX - 24, MailSendWindow.BoxHeight));
        var title = d.Ink("title", (20, MailSendWindow.TitleY, MailSendWindow.BoxX - 24, MailSendWindow.BoxHeight));
        d.Same("labels, distance", title.GetCenter().Y - receiver.GetCenter().Y, MailSendWindow.TitleY - MailSendWindow.ReceiverY, 2);
        var typed = d.Ink("typed title", (MailSendWindow.BoxX + 3, MailSendWindow.TitleY + 3, MailSendWindow.BoxWidth - 6, MailSendWindow.BoxHeight - 6));
        d.Same("typed title, row", typed.GetCenter().Y, MailSendWindow.TitleY + MailSendWindow.BoxHeight / 2, 2.5);
    }

    // ---- the questions, with the real boxes

    async Task Questions()
    {
        int boxes = 0;
        void Fresh()
        {
            Open(4);
            Mail.ShowBox = b => { boxes++; Ms2.Ui.Hud.MessageBoxQueue.Show(b); };
        }
        foreach (string how in new[] { "yes", "no", "Escape", "Enter" })
        {
            Fresh();
            await Seconds(0.5);
            boxes = 0;
            while (Row(1) < 0 && Window.CanGoOn) Window.PickPage(true);
            Window.PickRow(Row(1));
            asked.Clear();
            Window.PickRemove(); Window.PickRemove();
            await Seconds(0.8);      // a box takes no key right after it came
            Check(boxes == 1, $"a double press on delete asks {boxes} times");
            Check(Ms2.Ui.Hud.MessageBoxQueue.Current() != null, "the question is on the screen");
            Check(!asked.Any(a => a.StartsWith("sent ")), "nothing is sent before the answer");
            switch (how)
            {
                case "yes": hud.ClickMessageBox(0); break;
                case "no": hud.ClickMessageBox(1); break;
                case "Escape": await KeyPress(Key.Escape); break;
                default: await KeyPress(Key.Enter); await KeyPress(Key.Enter); break;
            }
            await Seconds(0.6);
            int sent = asked.Count(a => a.StartsWith("sent ")), want = how is "yes" or "Enter" ? 1 : 0;
            Check(sent == want, $"{how} sends {sent} requests, not {want}: {string.Join("; ", asked)}");
            Check(Mail is { IsClosed: false } && Row(1) >= 0 && Window.Letter is { Id: 1, Holds: true }, $"{how}: the letter stays as it is until the server took it away");
            GD.Print($"   delete, {how}: {sent} sent");
            if (want == 1) { book.Apply(new MailMessage.Error(0, 0x10), true, MailFixture.Now); Check(!Window.Waiting && Row(1) >= 0, "a refused delete leaves the letter"); }
        }
    }

    // ---- the option, and a window that is closed and opened in one frame

    async Task Switch()
    {
        // the places of windows are kept in the folder of a character, and a window takes the folder when it is made
        var was = CharacterFolder.Shot;
        var folder = CharacterFolder.Shot = new CharacterFolder(1, 2);
        void Forget() { folder.Delete("MailListDialog.xml"); folder.Delete("MailSendDialog.xml"); }
        Forget();
        try { await SwitchIn(); }
        finally { Forget(); CharacterFolder.Shot = was; }
    }

    async Task SwitchIn()
    {
        Open(20);
        await Seconds(0.5);
        Window.PickPage(true);
        Window.PickRow(2);
        long open = Window.OpenId;
        int page = Window.PageNumber;
        Call("OpenMailSend", new object[] { null });
        await Seconds(0.5);
        Send.TypeAgain(new("Momo", "Hello", "Some words"));
        writing = true;
        var (cameX, cameY) = (Entity.x, Entity.y);
        Move(At(60, 14)); await Frames(3);
        Button(MouseButton.Left, true); await Frames(2);
        for (int i = 0; i < 5; i++) { Move(mouse + new Vector2(-30, 12)); await Frames(2); }
        Button(MouseButton.Left, false); await Frames(2);
        var (x, y) = (Entity.x, Entity.y);
        Check(Math.Abs(x - cameX) > 40 && Math.Abs(y - cameY) > 15, $"the letter window is dragged: {cameX:0} {cameY:0} to {x:0} {y:0}");
        void Stays(string what)
        {
            Check(Math.Abs(Entity.x - x) < 1.5 && Math.Abs(Entity.y - y) < 1.5, $"{what}: the letter window stands where it was dragged to: {Entity.x:0} {Entity.y:0}, not {x:0} {y:0}");
            Node Movies(string name) => (Node)typeof(HudScene).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(hud);
            Check(Movies("mailSendMovie").IsGreaterThan(Movies("mailMovie")), $"{what}: the letter window stays over the mailbox");
        }
        Call("ReplaceMail");           // what a picture that the packs lack does
        await Seconds(0.5);
        Stays("a new mailbox");
        Settings.OriginalInventory = true;
        Call("ShowNativeParts");       // what the option's row does
        await Seconds(1);
        Check(Mail.Native == null && Send.Native == null, "the option brings the original windows at once");
        Check(Mail.Shown.Is(0, page - 1, open), "the original window shows the same letter");
        Check(Send.Typed is { Receiver: "Momo", Title: "Hello", Content: "Some words" }, $"the original window has the words: {Send.Typed}");
        Stays("the original window");
        await Shot("switched-classic");
        Settings.OriginalInventory = false;
        Call("ShowNativeParts");
        await Seconds(1);
        Check(Mail.Native != null && Send.Native != null && Window.OpenId == open && Window.PageNumber == page, "and back");
        Check(Send.Typed is { Receiver: "Momo", Title: "Hello", Content: "Some words" }, $"the drawn window has the words: {Send.Typed}");
        Stays("the drawn window");
        await Shot("switched-back");
        writing = false;
        Send.Close();
        await Seconds(0.6);
    }

    /// <summary>An open window that nobody touches draws nothing.</summary>
    async Task Life()
    {
        Move(new Vector2(3, 3));
        await Seconds(0.6);
        int drawn = 0;
        for (int i = 0; i < 60; i++) { await Frames(1); if (((MailWindow)Window).Dirty) drawn++; }
        Check(drawn == 0, $"{drawn} of 60 frames draw though nothing changes");
    }

    async Task SameFrame()
    {
        for (int i = 0; i < 3; i++)
        {
            Mail.Close(); Send.Close();
            await Seconds(0.6);
            Call("OpenMail"); Call("OpenMailSend", new object[] { null });
            Mail.CloseAtOnce(); Send.CloseAtOnce();
            Call("OpenMail"); Call("OpenMailSend", new object[] { null });
            book.Apply(new MailMessage.EndList(), true, MailFixture.Now);      // the list shows when the server has sent it
            await Seconds(0.8);
            Check(Mail is { IsClosed: false, Native: not null } && Send is { IsClosed: false, Native: not null }, "closed and opened in one frame, both windows are there");
            Check(Window.Rows.Count > 0 && Row(Window.Rows[0].Id) == 0, "and show their letters");
        }
        await Shot("reopened");
    }

    // ---- what it costs

    async Task Cost()
    {
        double[] list = new double[12], writing = new double[12];
        for (int i = 0; i < list.Length; i++)
        {
            await Seconds(0.3);
            int collected = GC.CollectionCount(0);
            var watch = Stopwatch.StartNew();
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            Call("OpenMail");
            list[i] = watch.Elapsed.TotalMilliseconds;
            long kb = (GC.GetAllocatedBytesForCurrentThread() - bytes) / 1024;
            await Frames(1);
            int between = GC.CollectionCount(0);
            watch.Restart(); bytes = GC.GetAllocatedBytesForCurrentThread();
            Call("OpenMailSend", new object[] { null });
            writing[i] = watch.Elapsed.TotalMilliseconds;
            GD.Print($"   cost {i + 1}: mailbox {list[i]:0.0} ms {kb} KB, writing {writing[i]:0.0} ms {(GC.GetAllocatedBytesForCurrentThread() - bytes) / 1024} KB, collections {between - collected} + {GC.CollectionCount(0) - between}");
            await Seconds(0.3);
            Mail.Close(); Send.Close();
        }
        static string Of(double[] ms) { var again = ms[1..]; Array.Sort(again); return $"{ms[0]:0.0} ms first, then {again[again.Length / 2]:0.0} (at most {again[^1]:0.0})"; }
        GD.Print($"   cost: mailbox {Of(list)}, writing {Of(writing)}");
        await Seconds(0.6);
    }
}
