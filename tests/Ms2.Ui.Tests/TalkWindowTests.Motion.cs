using System.Runtime.CompilerServices;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

// What moves by itself in the native npc talk: at the original's frames, and nothing once it has come to rest.
public partial class TalkWindowTests
{
    const double Near = 0.02;

    /// <summary>The opacity a part of the original is drawn with, up to its page.</summary>
    static double Alpha(AsDisplayObject o)
    {
        double a = 1;
        for (; o != null; o = o.Parent) a *= o.visible ? o.alpha : 0;
        return a;
    }

    static AsDisplayObject Named(Talk t, string name) => t.Host.FindNamed(name) as AsDisplayObject;

    /// <summary>Compares numbers of both windows at each frame; the original's places are taken from where the part rests.</summary>
    static void SameMotion(Talk movie, Talk native, int frames, params (string What, Func<double> Movie, Func<double> Native)[] parts)
    {
        var seen = new List<double[]>();
        for (int i = 0; i <= frames; i++)
        {
            seen.Add(parts.SelectMany(p => new[] { p.Movie(), p.Native() }).ToArray());
            movie.Run(1);
            native.Run(1);
        }
        var wrong = new List<string>();
        for (int k = 0; k < parts.Length; k++)
        {
            bool place = parts[k].What.EndsWith("place");
            double rest = place ? seen[^1][2 * k] - seen[^1][2 * k + 1] : 0;
            var off = Enumerable.Range(0, frames + 1).Where(i => Math.Abs(seen[i][2 * k] - rest - seen[i][2 * k + 1]) > (place ? 1 : Near)).ToList();
            if (off.Count > 0) wrong.Add($"{parts[k].What}: " + string.Join("; ", off.Take(12).Select(i => FormattableString.Invariant($"{i}: {seen[i][2 * k] - rest:0.###} / {seen[i][2 * k + 1]:0.###}"))));
            Assert.That(seen.Select(s => Math.Round(s[2 * k], 2)).Distinct().Count(), Is.GreaterThan(1), parts[k].What + " moves in the original");
        }
        Assert.That(wrong, Is.Empty, "frame: original / native\n" + string.Join("\n", wrong));
    }

    [Test]
    [GameData]
    public void TheWindowComesInAsTheOriginal()
    {
        Talk movie = Open(false, Page(4), 4, open: false), native = Open(true, Page(4), 4, open: false);
        double shown = 0;
        double Lagging() { double before = shown; shown = native.Window.ScriptAlpha; return before; }      // the original shows its page one frame after it came
        SameMotion(movie, native, 50,
            ("lower bar's opacity", () => Alpha(Named(movie, "m_lowerCut")), () => native.Window.LowerAlpha),
            ("lower bar's place", () => Named(movie, "m_lowerCut").y, () => native.Window.LowerShift),
            ("upper bar's opacity", () => Alpha(Named(movie, "m_upperCut")), () => native.Window.UpperAlpha),
            ("upper bar's place", () => Named(movie, "m_upperCut").y, () => native.Window.UpperShift),
            ("page's opacity", () => Named(movie, "m_script") is { } s ? Alpha(s) : 0, Lagging));
    }

    [Test]
    [GameData]
    public void TheRewardComesInAsTheOriginal()
    {
        void Give(TalkCinematicController c) { c.QuestOf = q => new("Quest", 10, ""); c.QuestRewardOf = q => new() { Exp = 1234567, Meso = 2 }; }
        Talk movie = Open(false, Page(7), 7, Give), native = Open(true, Page(7), 7, Give);
        double Came(double from) => Math.Clamp((native.Window.RewardFrame - from) / TalkWindow.SlideTime, 0, 1);
        static double Out(double t) => 1 - (1 - t) * (1 - t);
        SameMotion(movie, native, 90,
            ("title's opacity", () => Alpha(Named(movie, "m_rewardTitle")), () => Out(Came(TalkWindow.TitleAt))),
            ("amounts' opacity", () => Alpha(Named(movie, "m_defaultDummy")), () => Out(Came(TalkWindow.ValuesAt))));
    }

    /// <summary>While the screen fades the buttons are away and nothing answers; after it the same click answers once.</summary>
    [Test]
    [GameData]
    public void AFadeHoldsTheButtonsAsInTheOriginal()
    {
        string Try(bool native, string action)
        {
            var page = Page(4);
            (page.ScreenEffectMovie, page.ScreenEffectAction, page.ScreenEffectValue) = ("mask_black", action, 300);
            var t = Open(native, page, 4);
            string Buttons() => native ? t.Window.ButtonsShown.ToString() : (Named(t, "m_buttons").visible).ToString();
            t.Run(1);
            var all = new List<string> { "in the fade: " + Buttons() };
            foreach (int x in new[] { 1380, 1200 }) t.Click(x, 1170);
            t.C.Key(TalkCinematicController.TalkKey.Next);
            all.Add(string.Join(" ", t.Log));
            if (native) t.Run(20);
            else for (int i = 0; i < 40; i++) { Thread.Sleep(10); t.Run(1); }     // the original's fade keeps the clock's time
            all.Add("after it: " + Buttons());
            t.Click(1380, 1170);
            all.Add(string.Join(" ", t.Log));
            return string.Join("\n", all);
        }
        foreach (string action in new[] { "fadein", "fadeout" })
        {
            string movie = Try(false, action);
            Assert.That(movie, Does.Contain("in the fade: False").And.Contain("after it: True").And.Contain("SendNext"));
            Assert.That(Try(true, action), Is.EqualTo(movie), action);
        }
    }

    /// <summary>The share of its colour a portrait of the original is drawn with, by the red of its gray scale filter.</summary>
    static double Colour(AsDisplayObject side)
    {
        var face = ((AsContainer)side).getChildAt(0);
        return face.Filters is AsArray { Items.Count: > 0 } f && f.Items[0] is AsColorMatrixFilter { Matrix: { Items.Count: >= 20 } m }
            ? (Rt.ToNumber(m.Items[0]) - 0.3086) / (1 - 0.3086) : face.PlaceFilters is System.Text.Json.Nodes.JsonArray { Count: > 0 } p ? ((double)p[0]["matrix"][0] - 0.3086) / (1 - 0.3086) : 1;
    }

    static double FaceX(AsDisplayObject side) => ((AsContainer)side).getChildAt(0).x;

    /// <summary>The listening portrait steps back and turns grey, the speaking one comes forward and gets its colours.</summary>
    [Test]
    [GameData]
    public void ThePortraitsTakeTurnsAsInTheOriginal()
    {
        static TalkCinematicController.TalkContent Of(string left, string right, string speaks) => new() { Script = "One", LeftIllust = left, RightIllust = right, SpeakerIllust = speaks };
        static void Files(TalkCinematicController c) => c.FileExists = p => !p.Contains("none");
        Talk movie = Open(false, Of("a", "b", "b"), 4, Files), native = Open(true, Of("a", "b", "b"), 4, Files);
        movie.Run(30);
        native.Run(30);
        foreach (var (page, what) in new[] { (Of("a", "b", "a"), "the left one speaks"), (Of("c", "b", "b"), "another left one listens"), (Of("", "b", "b"), "the left one leaves"), (Of("a", "", "a"), "the right one leaves"),
            (Of("none", "b", "b"), "the left one has no picture"), (Of("a", "b", "a"), "it has one again"), (Of("none", "none", "none"), "neither has one"), (Of("a", "b", "b"), "both have") })
        {
            movie.C.OnServerPage(page, 4);
            native.C.OnServerPage(page, 4);
            var wrong = new List<string>();
            for (int i = 0; i < 14; i++)
            {
                foreach (var (name, face) in new[] { ("m_lNpc", native.Window.Left), ("m_rNpc", native.Window.Right) })
                {
                    var side = Named(movie, name);
                    double alpha = ((AsContainer)side).getChildAt(0).alpha;
                    string at = FormattableString.Invariant($"{i} {name}: colour {Colour(side):0.##} / {face.Colour:0.##}, x {FaceX(side):0.#} / {face.Shift:0.#}, opacity {alpha:0.##} / {face.Alpha:0.##}");
                    if (Math.Abs(alpha - face.Alpha) > Near || alpha > 0 && (Math.Abs(Colour(side) - face.Colour) > Near || Math.Abs(FaceX(side) - face.Shift) > 1)) wrong.Add(at);
                }
                movie.Run(1);
                native.Run(1);
            }
            Assert.That(wrong, Is.Empty, what + " (original / native)\n" + string.Join("\n", wrong));
        }
    }

    /// <summary>The picture over the talk comes in and stays as translucent as the original leaves it.</summary>
    [Test]
    [GameData]
    public void ThePictureComesAndGoesAsInTheOriginal()
    {
        Talk movie = Open(false, Page(4), 4), native = Open(true, Page(4), 4);
        double Plate() => Named(movie, "m_imagePlate") is AsContainer { visible: true, numChildren: > 0 } p ? p.getChildAt(0).alpha : 0;
        void Both(TalkCinematicController.TalkContent page) { movie.C.OnServerPage(page, 4); native.C.OnServerPage(page, 4); }
        Both(new() { Script = "One", ImagePlate = "Data/Resource/Image/a.dds" });
        SameMotion(movie, native, 20, ("opacity coming", Plate, () => native.Window.PlateAlpha));
        Assert.That(native.Window.PlateAlpha, Is.EqualTo(0.9).Within(1e-6));
        Both(new() { Script = "Two" });
        SameMotion(movie, native, 20, ("opacity going", Plate, () => native.Window.PlateAlpha));
    }

    /// <summary>A maid's line stands at the top when it is alone.</summary>
    [Test]
    [GameData]
    public void AMaidsLinesStandWhereTheOriginalHasThem()
    {
        foreach (var (mood, affinity) in new[] { ("Mood", ""), ("Mood", "Affinity") })
        {
            string[] Lines(bool native)
            {
                var t = Open(native, Page(4), 4);
                t.C.ShowMaidRewardPage(new[] { Item.Create(GameTables.Shared(TalkCinematicTests.Packs(), "en").Items, 20000001, 1) }, "Reward", mood, affinity, false);
                t.C.ModifyScript("Two", null);
                t.Run(90);
                if (native) return t.Window.Values.Select((v, i) => FormattableString.Invariant($"{v.Text} {t.Window.LineY(i) - TalkWindow.MaidY:0.#}")).ToArray();
                var box = (AsContainer)Named(t, "m_maidDummy");
                return Enumerable.Range(0, box.numChildren).Select(box.getChildAt).OfType<AsTextField>().Where(f => f.visible && f.text.Length > 0).OrderBy(f => f.y)
                    .Select(f => FormattableString.Invariant($"{f.text} {f.y:0.#}")).ToArray();
            }
            Assert.That(Lines(true), Is.EqualTo(Lines(false)), $"'{mood}' '{affinity}'");
        }
    }

    /// <summary>A maid's lucky gift sets off the firework, and its glow goes on for as long as it is shown.</summary>
    [Test]
    [GameData]
    public void AMaidsLuckyGiftShinesAsInTheOriginal()
    {
        foreach (bool lucky in new[] { true, false })
        {
            string[] Frames(bool native)
            {
                var t = Open(native, Page(4), 4);
                t.Run(20);
                t.C.ShowMaidRewardPage(new[] { Item.Create(GameTables.Shared(TalkCinematicTests.Packs(), "en").Items, 20000001, 1) }, "Reward", "Mood", "Affinity", lucky);
                t.C.ModifyScript("Two", null);
                var seen = new List<string>();
                foreach (int run in new[] { 2, 28, 50, 60, 45 })
                {
                    t.Run(run);
                    double fire, glow;
                    if (native) (fire, glow) = (t.Window.FireworkFrame, t.Window.Lucky ? t.Window.LuckyFrame % 90 : -1);
                    else (fire, glow) = (FrameOf(t, "talk_movie_firework"), FrameOf(t, "export_effect_particle3"));
                    seen.Add(FormattableString.Invariant($"{fire:0} {glow:0}"));
                }
                return seen.ToArray();
            }
            Assert.That(Frames(true), Is.EqualTo(Frames(false)), lucky ? "lucky" : "plain");
        }
    }

    /// <summary>The frame, from 0, the movie's clip of a class shows, -1 without one.</summary>
    static double FrameOf(Talk t, string type)
    {
        double found = -1;
        void Look(AsDisplayObject o)
        {
            if (o is AsMovieClip m && t.Host.RT.ClassOf(m)?.LocalName == type) found = m.currentFrame - 1;
            if (o is AsContainer c) for (int i = 0; i < c.numChildren; i++) Look(c.getChildAt(i));
        }
        Look(((AsDisplayObject)t.Host.Entity).Parent ?? (AsDisplayObject)t.Host.Entity);
        return found;
    }

    /// <summary>The scroll bar's thumb stands where the original's does at every row of lists of several lengths.</summary>
    [TestCase(4)]
    [TestCase(5)]
    [TestCase(6)]
    [TestCase(7)]
    [TestCase(10)]
    [GameData]
    public void TheThumbStandsWhereTheOriginalsStands(int choices)
    {
        var page = new TalkCinematicController.TalkContent { Script = "One" };
        for (int i = 0; i < choices; i++) page.Distractors.Add(("Choice " + i, true));
        Talk movie = Open(false, page, 9), native = Open(true, page, 9);
        movie.Run(120);
        native.Run(120);
        var places = new HashSet<double>();
        for (int k = 0; k < choices; k++)
        {
            var bar = (AsDisplayObject)movie.Host.FindNamed("m_scrollBar");
            var thumb = (AsDisplayObject)movie.Host.FindNamed("thumb", bar);
            double y = thumb.y;
            for (var o = thumb.Parent; o != movie.Host.Entity; o = o.Parent) y += o.y;
            Assert.That((native.Window.HasScroll, native.Window.HasScroll ? native.Window.Scroll.ThumbY : y), Is.EqualTo((bar.visible, y)), "after " + k + " keys");
            places.Add(y);
            foreach (var t in new[] { movie, native }) { t.C.Key(TalkCinematicController.TalkKey.Down); t.Run(20); }
        }
        if (choices > 4) Assert.That(places, Has.Count.GreaterThan(1), "the list never moved");
    }

    static TalkWindowHost Reward(out Talk t)
    {
        t = Open(true, new() { Script = "One", OpenTalkReward = true }, 3, c =>
        {
            c.Reward.Meso = 99;
            foreach (int id in new[] { 20000001, 30000001 }) if (Item.Create(GameTables.Shared(TalkCinematicTests.Packs(), "en").Items, id, 1) is { } item) c.Reward.Items.Add(item);
        });
        return t.Native;
    }

    [Test]
    [GameData]
    public void NothingRunsAndNothingIsAllocatedAtRest()
    {
        Reward(out var t);
        Assert.That(t.Window.ItemCount, Is.Positive);
        t.Run(400);
        t.Window.TakeDirty();
        Assert.That(t.Window.Counting, Is.False, "the canvas asks this to stop its frames");
        void Sweep()
        {
            for (int i = 0; i < 60; i++) t.Native.Advance(1 / 60.0);
            for (int y = 700; y < 1200; y += 9) for (int x = 300; x < 1600; x += 11) t.Window.MouseMove(x, y);
        }
        t.Window.Hovered = null;        // the tooltip's own
        Sweep();
        Assert.That(t.Window.TakeDirty() & ~TalkDirty.Hover, Is.EqualTo((TalkDirty)0), "nothing but the lit part is drawn again");
        long least = long.MaxValue;     // the smallest of a few: a collection another test starts counts the unused allocation buffer
        for (int i = 0; i < 5; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            Sweep();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.That(least, Is.Zero);
    }

    [Test]
    [GameData]
    public void AKeptControllerHoldsNoClosedWindow()
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        static (TalkCinematicController, WeakReference) Closed()
        {
            var host = Reward(out var t);
            t.Run(200);
            t.Host.Unload();
            t.Host.Release();
            host.Release();
            return (t.C, new WeakReference(host.Window));
        }
        var (c, window) = Closed();
        for (int i = 0; i < 5 && window.IsAlive; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
        Assert.That(window.IsAlive, Is.False);
        GC.KeepAlive(c);
    }

    /// <summary>The slot of a reward item reads the same into the native look as the original's slot gets.</summary>
    [Test]
    [GameData]
    public void ARewardItemLooksAsItsSlot()
    {
        var host = Reward(out var t);
        var look = new BagSlotLook();
        host.ReadItem(0, look);
        Assert.That(look.Icon, Is.Not.Null.And.Not.Empty);
    }
}
