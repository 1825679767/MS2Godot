using System.Text;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The minimap panel's 80 ms timer (MinimapDialogMax.onUpdate) is not sent while its run would repeat the last one
/// (<see cref="MinimapGuideInputs"/>). Compared here with the same minimap whose timer is always sent: after every change that
/// reaches the panel, both show the same picture on every frame.
/// </summary>
public partial class HudTests
{
    /// <summary>One minimap with its own moving player, npc, other player and portals.</summary>
    sealed class GuideMap
    {
        public MinimapController C; public UiHost H; public AsDisplayObject Panel; public AsTimer Timer; public CountingInputs Count;
        public Vec3 Player = new(3, 7, 0), Npc = new(200, 150, 0), Other = new(-250, 90, 0), Portal = new(850, 820, 0);
        public float Heading = 33f; public bool Dead, NpcShown = true;
        ulong now = 1000;

        public void Frame(int n = 1) { for (int i = 0; i < n; i++) { now += 16; C.Process(now); H.Player.Tick(); } }

        public GuideMap(bool gated)
        {
            C = new MinimapController { ImageName = "map/minimap/02000001.dds", LocalPlayer = () => (Player, Heading, Dead), Viewport = NpcView };
            var at = new[] { (400f, 300f), (-700f, 250f), (120f, -900f), (-300f, -400f) };
            for (int i = 0; i < at.Length; i++)
            {
                var (x, y) = at[i];
                AddPortal(i + 1, () => new Vec3(x, y, 0));
            }
            AddPortal(5, () => Portal);
            // as Load, with the field image at a size of its own: the whole map divides by it
            var (rt, p) = src.Open(C.Movie, r => { r.Budget = 20_000_000; r.FixedWallClock = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc); });
            p.StageW = 1920; p.StageH = 1080;
            p.ImageSize = url => url.Contains("02000001") ? (1920, 1200) : (0, 0);
            H = new UiHost(p, C, Model());
            Assert.That(H.Load(), Is.True, string.Join("; ", rt.Errors));
            for (int i = 0; i < 30; i++) p.Tick();
            Assert.That(C.OnCallback("onFieldLoadComplete", new object[] { C.FieldClip }), Is.True);
            C.AddNpc(FieldNpc(5, new Ms2.Formats.World.NpcRow { Id = 11000004, Friendly = 2 }, () => Npc, shown: () => NpcShown));
            C.AddOtherPlayer(new MinimapController.OtherPlayer { ObjectId = 9, CharacterId = 9, Name = "other", Position = () => Other });
            Panel = (AsDisplayObject)H.Child("m_maxpanel");
            Frame(8);
            Timer = (AsTimer)H.Get(Panel, "m_timer");
            Assert.That(Timer, Is.Not.Null, "the panel made its timer");
            Assert.That(Timer.Inputs, Is.Not.Null, "the controller watches it");
            Timer.Inputs = Count = gated ? new CountingInputs(Timer.Inputs) : null;
        }

        public void AddPortal(int id, Func<Vec3> at) =>
            C.Marks.Add(new() { Entity = new MinimapIcons.Entity("portal", "", "portal", "Field " + id, true, false), Position = at, HasPortal = true, PortalId = id, ShowGuide = true });

        public object Invoke(string method, params object[] args) => H.Invoke(Panel, method, args);
        public AsContainer Guides => (AsContainer)H.Get(Panel, "m_guide");

        /// <summary>Everything the panel shows: place, turn, size, alpha, frame and text of each object, top to bottom.</summary>
        public string Picture() => Picture(Panel);

        public static string Picture(AsDisplayObject root)
        {
            var sb = new StringBuilder();
            void Add(AsDisplayObject o, int depth)
            {
                var m = o.Matrix;
                sb.Append(' ', depth).Append(o.Class.Name).Append(' ').Append(o.visible).Append(' ').Append(o.alpha).Append(' ')
                  .Append(m.A).Append(',').Append(m.B).Append(',').Append(m.C).Append(',').Append(m.D).Append(',').Append(m.Tx).Append(',').Append(m.Ty);
                if (o is AsMovieClip mc) sb.Append(" f").Append(mc.Frame);
                if (o is AsTextField t) sb.Append(" \"").Append(t.Text).Append('"');
                sb.Append('\n');
                if (o is AsContainer c) for (int i = 0; i < c.Children.Count; i++) Add(c.Children[i], depth + 1);
            }
            Add(root, 0);
            return sb.ToString();
        }
    }

    /// <summary>Counts the runs its inputs hold back.</summary>
    sealed class CountingInputs : ITimerInputs
    {
        readonly ITimerInputs inner;
        public int Skipped;
        public CountingInputs(ITimerInputs inner) { this.inner = inner; }
        public bool Take() => inner.Take();
        public bool Same() { if (!inner.Same()) return false; Skipped++; return true; }
    }

    static void SamePicture(GuideMap gated, GuideMap always, string at)
    {
        string a = gated.Picture(), b = always.Picture();
        if (a == b) return;
        string[] la = a.Split('\n'), lb = b.Split('\n');
        int i = 0;
        while (i < la.Length && i < lb.Length && la[i] == lb[i]) i++;
        Assert.Fail($"{at}, line {i}:\n  held back   {(i < la.Length ? la[i] : "-")}\n  always sent {(i < lb.Length ? lb[i] : "-")}");
    }

    /// <summary>Every way something reaches the panel, by name.</summary>
    static readonly (string Name, Action<GuideMap> Do)[] GuideChanges =
    {
        ("the player walks", m => m.Player = new Vec3(-420, 260, 0)),
        ("the player walks a little", m => m.Player = new Vec3(m.Player.X + 3, m.Player.Y, 0)),
        ("the player turns", m => m.Heading = 210f),
        ("the player dies", m => m.Dead = true),
        ("the player lives again", m => m.Dead = false),
        ("the npc walks", m => m.Npc = new Vec3(-500, 700, 0)),
        ("the npc goes", m => m.NpcShown = false),
        ("the npc comes back", m => m.NpcShown = true),
        ("the other player walks", m => m.Other = new Vec3(600, -300, 0)),
        ("a portal moves", m => { m.Portal = new Vec3(-60, 40, 0); m.C.InvalidateEntities(); }),
        ("a portal is added", m => m.C.AddPortal(new() { Entity = new MinimapIcons.Entity("portal", "", "portal", "Field 6", true, false), Position = () => new Vec3(-950, -950, 0), HasPortal = true, PortalId = 6, ShowGuide = true })),
        ("a portal is removed", m => m.C.RemovePortal(2)),
        ("zoom in", m => m.C.StepZoomBy(1)),
        ("zoom in again", m => m.C.StepZoomBy(1)),
        ("zoom out", m => m.C.StepZoomBy(-1)),
        ("the whole map", m => { while (!m.C.FullMap) m.C.StepZoomBy(-1); }),
        ("the player walks on the whole map", m => m.Player = new Vec3(500, 500, 0)),
        ("back to the player", m => m.C.StepZoomBy(1)),
        ("the portal layer is unchecked", m => m.Invoke("showEntity", "portal", false)),
        ("the portal layer is checked", m => m.Invoke("showEntity", "portal", true)),
        ("the names are hidden", m => m.Invoke("showEntity", "text", false)),
        ("the names are shown", m => m.Invoke("showEntity", "text", true)),
        ("the field fades", m => m.Invoke("changeFieldAlpha", 0.4)),
        ("the panel fades", m => m.Invoke("changePanelAlpha", 0.5)),
        ("a guide's text is set", m => ((AsTextField)m.H.Get(m.H.Get(m.Guides.Children[0], "m_text") as AsObject, "textField")).Text = "A much longer field name than before"),
        ("a guide is moved by the host", m => m.Guides.Children[1].x = 1),
        ("a target is moved by the host", m => ((AsDisplayObject)m.H.Get(m.Guides.Children[0], "target")).x += 40),
        ("the window is hidden", m => m.H.SetVisible(m.H.Entity, false)),
        ("the window is shown", m => m.H.SetVisible(m.H.Entity, true)),
        ("the panel is hidden", m => m.Panel.visible = false),
        ("the player walks behind it", m => m.Player = new Vec3(100, -640, 0)),
        ("the panel is shown", m => m.Panel.visible = true),
        ("the interface scale", m => { var e = (AsDisplayObject)m.H.Entity; e.scaleX = e.scaleY = 1.4; }),
        ("the window size", m => { double w = m.H.Player.StageW, h = m.H.Player.StageH; m.H.Player.StageW = 1280; m.H.Player.StageH = 720; m.C.Resize(w, h, 1280, 720); }),
        ("the mouse comes over", m => m.Invoke("onMouseRollOver")),
        ("the mouse leaves", m => m.Invoke("onMouseRollOut")),
        ("the quest layers are unchecked", m => m.C.RefreshQuestIconChecks(new() { DisplayEpicQuest = false, DisplayWorldQuestV2 = false, DisplayRepeatQuest = false })),
        ("a quest changes", m => m.C.OnQuestEvent(true)),
        ("the streamer mode", m => m.C.OnStreamerModeChanged()),
        ("a ping", m => m.C.AddPing(77, 0, new Vec3(330, -120, 0))),
        ("a storm marker", m => m.C.AddStormMarker("storm", 300, new Vec3(-200, -200, 0))),
        ("the storm marker grows", m => m.C.UpdateStormMarker("storm", 500, new Vec3(-150, -200, 0))),
        ("the storm marker goes", m => m.C.RemoveStormMarker("storm")),
        ("the minimap is minimized", m => m.H.Invoke("setWindowSize", true)),
        ("the player walks while it is minimized", m => m.Player = new Vec3(-300, -300, 0)),
        ("the minimap is opened", m => m.H.Invoke("setWindowSize", false)),
        ("a script timer restart", m => { m.Timer.stop(); m.Timer.start(); }),
    };

    [Test]
    [GameData]
    public void TheMinimapShowsTheSameWithItsRepeatedGuideRunsHeldBack()
    {
        var gated = new GuideMap(true); var always = new GuideMap(false);
        SamePicture(gated, always, "at the start");
        foreach (var (name, change) in GuideChanges)
        {
            change(gated); change(always);
            for (int f = 1; f <= 40; f++) { gated.Frame(); always.Frame(); SamePicture(gated, always, $"{name}, frame {f}"); }
            int before = gated.Count.Skipped;
            gated.Frame(60); always.Frame(60);
            SamePicture(gated, always, name + ", settled");
            TestContext.WriteLine($"{name}: {gated.Count.Skipped - before} runs held back in 60 still frames");
            // the movie stops the timer itself while it is minimized
            if (gated.Timer.running) Assert.That(gated.Count.Skipped, Is.GreaterThan(before), name + ": quiet again");
            else Assert.That(name, Does.Contain("minimized"));
        }
        Assert.That(gated.H.RT.Errors, Is.Empty);
        Assert.That(gated.Timer.currentCount, Is.EqualTo(always.Timer.currentCount), "a run held back is still counted");
    }

    [Test]
    [GameData]
    public void TheMinimapShowsTheSameOnAWalk()
    {
        // steps of every length, in random order with rests between them; compared only now and then, so nothing but the
        // minimap itself reads the marks' places in between
        var gated = new GuideMap(true); var always = new GuideMap(false);
        var rnd = new Random(20261222);
        for (int step = 0; step < 250; step++)
        {
            int what = rnd.Next(GuideChanges.Length + 20), rest = rnd.Next(1, 30);
            float dx = rnd.Next(-120, 121), dy = rnd.Next(-120, 121);
            foreach (var m in new[] { gated, always })
            {
                if (what < GuideChanges.Length) GuideChanges[what].Do(m);
                else m.Player = new Vec3(Math.Clamp(m.Player.X + dx, -950, 950), Math.Clamp(m.Player.Y + dy, -950, 950), 0);
                m.Frame(rest);
            }
            if (step % 3 == 0) SamePicture(gated, always, $"step {step} ({(what < GuideChanges.Length ? GuideChanges[what].Name : "walk")}, {rest} frames)");
        }
        gated.Frame(30); always.Frame(30);
        SamePicture(gated, always, "at the end");
        Assert.That(gated.Count.Skipped, Is.GreaterThan(0));
    }

    /// <summary>A font change alone moves no guide, held back or not (its field has a fixed box); a text set under
    /// the new font shows the same either way.</summary>
    [Test, NonParallelizable]   // sets the process-wide text measure
    [GameData]
    public void TheMinimapFollowsAFontChangeWithItsGuideRunsHeldBack()
    {
        var gated = new GuideMap(true); var always = new GuideMap(false);
        gated.Frame(120); always.Frame(120);
        SamePicture(gated, always, "before");
        var (width, height) = (TextMeasure.Width, TextMeasure.HeightRatio);
        try
        {
            string text = "A much longer field name";
            foreach (double by in new[] { 1.6, 1.02, 0.98, 0.7 })
            {
                TextMeasure.Width = (font, size, s) => width(font, size, s) * by;
                TextMeasure.HeightRatio = font => (height?.Invoke(font) ?? 1.25) * by;
                string before = GuideMap.Picture(always.Guides);
                for (int f = 1; f <= 40; f++) { gated.Frame(); always.Frame(); SamePicture(gated, always, $"texts {by} as large, frame {f}"); }
                Assert.That(GuideMap.Picture(always.Guides), Is.EqualTo(before), $"texts {by} as large: no guide moves by itself");
                text += "s";
                foreach (var m in new[] { gated, always })
                {
                    var field = (AsTextField)m.H.Get(m.H.Get(m.Guides.Children[0], "m_text") as AsObject, "textField");
                    field.text = text;
                }
                for (int f = 1; f <= 40; f++) { gated.Frame(); always.Frame(); SamePicture(gated, always, $"texts {by} as large, a text set, frame {f}"); }
                Assert.That(GuideMap.Picture(always.Guides), Is.Not.EqualTo(before), $"texts {by} as large: the new text shows");
                int skipped = gated.Count.Skipped;
                gated.Frame(60); always.Frame(60);
                Assert.That(gated.Count.Skipped, Is.GreaterThan(skipped), $"texts {by} as large: quiet again");
            }
        }
        finally { (TextMeasure.Width, TextMeasure.HeightRatio) = (width, height); }
    }

    [Test]
    [GameData]
    public void TheMinimapGuideRunsStopWhileNothingMoves()
    {
        var m = new GuideMap(true);
        m.Frame(120);
        int skipped = m.Count.Skipped, count = m.Timer.currentCount;
        m.Frame(600);
        Assert.That(m.Timer.currentCount - count, Is.GreaterThan(100), "the timer goes on");
        Assert.That(m.Count.Skipped - skipped, Is.EqualTo(m.Timer.currentCount - count), "every run is held back");
        m.Player = new Vec3(300, -200, 0);
        skipped = m.Count.Skipped; count = m.Timer.currentCount;
        m.Frame(12);
        Assert.That(m.Count.Skipped - skipped, Is.LessThan(m.Timer.currentCount - count), "a step wakes it");
    }
}
