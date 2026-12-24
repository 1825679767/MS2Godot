using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using Ms2.Ui.Touch;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The skill window drawn by the client itself: the same controller, without the movie.</summary>
public partial class SkillBookTreeTests
{
    internal const uint First = 10500001, Locked = 10500041;

    internal static (SkillWindowHost N, SkillBookTreeController C, UiHost H, List<Ms2.Net.Wire.IOutPacket> Sent, List<string> Out) LoadNativeBook(int level = 1)
    {
        var model = new UiModel(Tables()) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f), HasLocalPlayer = true };
        model.Player.Level = (short)level;
        var t = model.Tables.Skills;
        var jobs = new JobSystem(t);
        jobs.Read(1, 50, t.Jobs.GetJobData(50).Skills.Select(r => new BookSkill((int)r.SkillId, 1, false, r.IsLearn, false)));
        var c = new SkillBookTreeController { JobChange01 = true, Jobs = jobs };
        c.SkillTooltip = (d, id, lv) => new AsTooltip { ["tooltip"] = "export_common_tooltip_kindsSkill", ["skillID"] = id, ["level"] = lv };
        var sent = new List<Ms2.Net.Wire.IOutPacket>();
        c.Send = Sink(sent);
        var n = new SkillWindowHost(c);
        opened?.Add(n.Player.RT);
        n.Player.StageW = 1280; n.Player.StageH = 720;
        var h = new UiHost(n.Player, c, model);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", n.Player.RT.Errors));
        c.OnSkillBookTree(NoTabs());
        Settle(n);
        var o = new List<string>();
        var ext = n.Player.External;
        n.Player.External = (id, args) => { o.Add(args.Length > 0 && args[0] is string s ? s : id); return ext(id, args); };
        return (n, c, h, sent, o);
    }

    static void Settle(SkillWindowHost n) { for (int i = 0; i < 200 && n.Running; i++) n.Advance(0.02); }

    static void MoveOn(SkillWindowHost n, double lx, double ly) { var (x, y) = n.Entity.LocalToGlobal(lx, ly); n.Player.MouseMove(x, y); }
    static void ClickOn(SkillWindowHost n, double lx, double ly) { MoveOn(n, lx, ly); n.Player.MouseButton(true); n.Player.MouseButton(false); }

    /// <summary>A place on a skill's part, in the window.</summary>
    static SkillSlotInfo[] Shown(SkillWindow w) => Enumerable.Range(0, w.SkillCount).Select(i => w.Skill(i)).ToArray();

    internal static (double X, double Y) On(SkillWindowHost n, uint skill, SkillPart part = SkillPart.Skill)
    {
        var (x, y) = SkillWindow.SkillPlace(n.Window.Skill(n.Window.IndexOf(skill)));
        return part switch
        {
            SkillPart.Next => (x + SkillWindow.NextX + 16, y + SkillWindow.StepY + 18),
            SkillPart.Prev => (x + SkillWindow.PrevX + 16, y + SkillWindow.StepY + 18),
            _ => (x + 37, y + 40),
        };
    }

    /// <summary>What a finger finds in the window: a skill is a slot, the buttons are found when they are lit, and the two that give
    /// back or spend all points are pressed only when they are hit themselves.</summary>
    [Test, GameData]
    public void AFingerFindsTheNativeSkillWindowsParts()
    {
        var (n, _, _, _, _) = LoadNativeBook(20);
        var w = n.Window;
        WindowLook At(double x, double y) { var (sx, sy) = n.Entity.LocalToGlobal(x, y); return n.Look(sx, sy); }
        var bar = new HashSet<bool>();
        foreach (var s in Shown(w))
        {
            int i = w.IndexOf(s.Id);
            var (x, y) = On(n, s.Id);
            var at = At(x, y);
            Assert.That((at.Hit, at.Spot, at.Right, at.Double), Is.EqualTo((FingerHit.Target, FingerSpot.Slot, w.CanPutOnBar(i), false)), s.Id.ToString());
            bar.Add(at.Right);
            foreach (var (part, can) in new[] { (SkillPart.Next, s.CanNext), (SkillPart.Prev, s.CanPrev) })
            {
                var (px, py) = On(n, s.Id, part);
                if (w.HitTest(px, py).Part == part) Assert.That(At(px, py).Hit, Is.EqualTo(can ? FingerHit.Target : FingerHit.None), $"{s.Id} {part}");
            }
        }
        Assert.That(bar, Has.Count.EqualTo(2), "skills for the bar and others");
        var seen = new Dictionary<SkillPart, FingerHit>();
        // a finger on the window's own ground or on a button that is off looks for what is beside it: Raw would stop that
        for (int y = 2; y < SkillWindow.Height; y += 5)
            for (int x = 2; x < SkillWindow.CloseX + SkillWindow.CloseWidth; x += 5)
                Assert.That(At(x, y).Spot, Is.Not.EqualTo(FingerSpot.Raw), $"{w.HitTest(x, y)} at {x},{y}");
        for (int y = 2; y < SkillWindow.Height; y += 5)
            for (int x = 2; x < SkillWindow.CloseX + SkillWindow.CloseWidth; x += 5)
                if (w.HitTest(x, y) is var h && w.Enabled(h)) seen.TryAdd(h.Part, At(x, y).Hit);
        foreach (var (part, can) in new[] { (SkillPart.Apply, w.CanApply), (SkillPart.Reset, w.CanReset), (SkillPart.Distribute, w.CanDistribute) })
            Assert.That(seen.ContainsKey(part), Is.EqualTo(can), part.ToString());
        Assert.That(seen[SkillPart.Close], Is.EqualTo(FingerHit.Target));
        Assert.That(seen[SkillPart.Distribute], Is.EqualTo(FingerHit.Risky));
        if (w.CanReset) Assert.That(seen[SkillPart.Reset], Is.EqualTo(FingerHit.Risky));
        if (w.CanApply) Assert.That(seen[SkillPart.Apply], Is.EqualTo(FingerHit.Target));
        Assert.That(seen[SkillPart.Panel], Is.EqualTo(FingerHit.None));
        Assert.That(At(-20, -20).Hit, Is.EqualTo(FingerHit.None));
    }

    /// <summary>A touch screen puts the window in its middle by the frame it draws; the size the PC holds it on the stage by stays
    /// the panel's and its X's.</summary>
    [Test, GameData]
    public void ATouchScreenIsToldTheWholeFrame()
    {
        var (_, c, _, _, _) = LoadNativeBook();
        var (pc, touch) = (c.DialogBounds(), c.ShownBounds());
        Assert.That((touch.X, touch.Y), Is.EqualTo((pc.X, pc.Y)));
        Assert.That((touch.Width, touch.Height), Is.EqualTo(((float)SkillWindow.FrameWidth, (float)SkillWindow.FrameHeight)));
        Assert.That(pc.Width, Is.LessThan(touch.Width));
        Assert.That(pc.Height, Is.LessThan(touch.Height));
    }

    /// <summary>The tree a new tab shows is the one its button is lit for, as in the movie.</summary>
    [Test, GameData]
    public void AnAddedTabIsTheSelectedOne()
    {
        var (n, c, _, _, _) = LoadNativeBook();
        c.OnSkillBookTree(new SkillBookTreePacket { Mode = 0, MaxTabs = 3, TabId = 11, Tabs = [new SkillTreeTab(11, "A", []), new SkillTreeTab(12, "B", [])] });
        c.InputText = _ => "C";
        c.ShowBox = b => b.Callback?.Invoke(0, b);
        Assert.That((n.Window.TabCount, n.Window.SelectedTab), Is.EqualTo((2, 0)));
        ClickOn(n, SkillWindow.TabX + 2 * SkillWindow.TabStep + 20, SkillWindow.TabY + 10);
        Assert.That((n.Window.TabCount, n.Window.SelectedTab), Is.EqualTo((3, 2)));
    }

    /// <summary>A part looks pressed until the held mouse has left it once; back on it, it is a part under the mouse again, with its tooltip.</summary>
    [Test, GameData]
    public void AHeldPartLooksPressedOnlyUntilTheMouseLeavesIt()
    {
        var (n, _, _, _, _) = LoadNativeBook();
        var w = n.Window;
        var (x, y) = (SkillWindow.RankX + 20, SkillWindow.LapenshardY + 10);
        w.MouseMove(x, y);
        w.MouseDown(x, y);
        Assert.That((w.Down, w.TooltipWaits), Is.EqualTo((new SkillWindowHit(SkillPart.Lapenshard), true)));
        w.MouseMove(470, 12);
        Assert.That((w.Down, w.TooltipWaits), Is.EqualTo((default(SkillWindowHit), true)), "away");
        w.MouseMove(x, y);
        Assert.That((w.Down, w.TooltipWaits), Is.EqualTo((default(SkillWindowHit), false)), "back");
        Assert.That(w.Pressed, Is.EqualTo(w.Hover), "letting go is still its click");
        w.PressedOutside();
        w.MouseDown(x, y);
        Assert.That(w.Down, Is.EqualTo(w.Hover), "a new press");
    }

    /// <summary>The close button reaches past the panel's right edge, and the whole of it answers the mouse.</summary>
    [Test, GameData]
    public void TheWholeCloseButtonAnswersTheMouse()
    {
        var (n, _, _, _, _) = LoadNativeBook();
        Assert.That(SkillWindow.CloseX + SkillWindow.CloseWidth, Is.GreaterThan(SkillWindow.Width));
        double y = SkillWindow.CloseY + SkillWindow.CloseHeight / 2;
        foreach (double x in new[] { SkillWindow.CloseX + 1, SkillWindow.Width + 1, SkillWindow.CloseX + SkillWindow.CloseWidth - 1 })
        {
            MoveOn(n, 470, 12);
            MoveOn(n, x, y);
            Assert.That(n.Window.Hover.Part, Is.EqualTo(SkillPart.Close), $"at {x}");
        }
        MoveOn(n, SkillWindow.CloseX + SkillWindow.CloseWidth + 1, y);
        Assert.That(n.Window.Hover.Part, Is.EqualTo(SkillPart.None), "beside it");
    }

    /// <summary>A right press whose release the window never heard (let go outside the game) is over with the next press, wherever
    /// that is: it puts no skill on the bar.</summary>
    [Test, GameData]
    public void ALostRightPressPutsNothingOnTheBar()
    {
        var (n, c, _, _, o) = LoadNativeBook();
        var asked = new List<string>();
        n.Window.Report = (name, _) => asked.Add(name);
        var p = n.Player;
        var s = Shown(n.Window).First(s => n.Window.CanDrag(n.Window.IndexOf(s.Id)));
        var (x, y) = On(n, s.Id);
        MoveOn(n, x, y); p.MouseButton(true, Ms2.Avm2.Flash.Player.RightButton);
        MoveOn(n, -50, y); p.MouseButton(true, Ms2.Avm2.Flash.Player.RightButton);
        MoveOn(n, x, y); p.MouseButton(false, Ms2.Avm2.Flash.Player.RightButton);
        Assert.That(asked, Does.Not.Contain("OnRegisterShortcutkey"));
        p.MouseButton(true, Ms2.Avm2.Flash.Player.RightButton); p.MouseButton(false, Ms2.Avm2.Flash.Player.RightButton);
        Assert.That(asked, Does.Contain("OnRegisterShortcutkey"), "a whole click does");
    }

    /// <summary>A window opens over the resting mouse and closes again: the skill under the mouse has its light and its tooltip
    /// back, though the mouse did not move.</summary>
    [Test, GameData]
    public void TheHoverComesBackWhenAWindowOverTheMouseCloses()
    {
        var (n, _, _, _, o) = LoadNativeBook();
        var (x, y) = On(n, n.Window.Skill(0).Id);
        MoveOn(n, x, y); n.Player.Tick();
        var on = n.Window.Hover;
        Assert.That((on.Part, o.Count(s => s == "createTooltip")), Is.EqualTo((SkillPart.Skill, 1)));
        n.Player.MouseRetest(true); n.Player.Tick();
        Assert.That(n.Window.Hover, Is.EqualTo(default(SkillWindowHit)));
        n.Player.MouseRetest(false); n.Player.Tick();
        Assert.That((n.Window.Hover, o.Count(s => s == "createTooltip")), Is.EqualTo((on, 2)));
    }

    [Test, GameData]
    public void TheNativeTreeHoldsWhatTheMovieShows()
    {
        var (ch, cc, _) = Load();
        cc.OnSkillBookTree(NoTabs());
        var (n, c, _, _, _) = LoadNativeBook();
        foreach (int level in new[] { 1, 20 })
        {
            foreach (var (h, book) in new[] { (ch, cc), (c.Host, c) }) { h.Model.Player.Level = (short)level; book.OnLevelChanged(level); }
            var tree = ch.Child("m_treeSkills");
            int count = (int)Rt.ToNumber(ch.Get(tree, "numChildren"));
            Assert.That(n.Window.SkillCount, Is.EqualTo(count));
            for (int i = 0; i < count; i++)
            {
                var s = ch.Invoke(tree, "getChildAt", i);
                uint id = (uint)Rt.ToNumber(ch.Get(s, "m_skillID"));
                int at = n.Window.IndexOf(id);
                Assert.That(at, Is.GreaterThanOrEqualTo(0), id.ToString());
                var own = n.Window.Skill(at);
                var (x, y) = SkillWindow.SkillPlace(own);
                Assert.That((x - SkillWindow.TreeX, y - SkillWindow.TreeY), Is.EqualTo((Rt.ToNumber(ch.Get(s, "x")), Rt.ToNumber(ch.Get(s, "y")))), id + " place");
                Assert.That(Rt.ToString(ch.Get(ch.Get(ch.Get(s, "m_currentLevel"), "textField"), "text")), Is.EqualTo(own.Level), id + " level");
                Assert.That(Rt.ToBoolean(ch.Get(ch.Get(s, "m_skillSlot"), "m_disabled")), Is.EqualTo(own.Disable), id + " disabled");
                Assert.That(Rt.ToBoolean(ch.Get(ch.Get(s, "m_nextLevel"), "enabled")), Is.EqualTo(own.CanNext), id + " plus");
                Assert.That(Rt.ToBoolean(ch.Get(ch.Get(s, "m_prevLevel"), "enabled")), Is.EqualTo(own.CanPrev), id + " minus");
            }
            Assert.That(Rt.ToString(ch.Get(ch.Get(ch.Child("m_point"), "textField"), "text")), Is.EqualTo(n.Window.Remain.ToString()), "points");
            foreach (var (button, own) in new[] { ("m_applySkill", n.Window.CanApply), ("m_skillReset", n.Window.CanReset), ("m_autoDistribute", n.Window.CanDistribute) })
                Assert.That(Rt.ToBoolean(ch.Get(ch.Child(button), "enabled")), Is.EqualTo(own), button);
        }
    }

    [Test, GameData]
    public void ThePlusMinusAndSaveButtonsOfTheNativeWindowWork()
    {
        var (n, c, _, sent, _) = LoadNativeBook(20);
        var w = n.Window;
        string Level() => w.Skill(w.IndexOf(Locked)).Level;
        int points = w.Remain;
        Assert.That((Level(), points > 0, w.CanApply), Is.EqualTo(("0/10", true, false)));
        var (px, py) = On(n, Locked, SkillPart.Next);
        ClickOn(n, px, py);
        Assert.That((Level(), w.Remain, w.CanApply, w.Effect(Locked)), Is.EqualTo(("1/10", points - 1, true, 1)));
        Assert.That(w.Skill(w.IndexOf(Locked)).Change, Is.True);
        var (mx, my) = On(n, Locked, SkillPart.Prev);
        ClickOn(n, mx, my);
        Assert.That((Level(), w.Remain, w.CanApply), Is.EqualTo(("0/10", points, false)));
        Assert.That(sent, Is.Empty);
        ClickOn(n, 580, 900);
        Assert.That(sent, Is.Empty, "nothing to save: the button is off");
        ClickOn(n, px, py);
        ClickOn(n, 580, 900);
        Assert.That(sent.Select(x => x.Op), Is.EqualTo(new[] { Ms2.Net.Outbound.RequestSkillBookTree, Ms2.Net.Outbound.Job }), "Save Skills");
        Assert.That(c.WaitServer, Is.True);
        ClickOn(n, px, py);
        Assert.That(Level(), Is.EqualTo("1/10"), "no change while the answer is out");
    }

    [Test, GameData]
    public void HoveringTheNativeTreeAsksForTheTooltipAndMarksTheNeededSkills()
    {
        var (n, c, _, _, o) = LoadNativeBook(20);
        var w = n.Window;
        var (x, y) = On(n, First);
        MoveOn(n, x, y);
        Assert.That(o, Does.Contain("createTooltip"));
        o.Clear();
        MoveOn(n, 700, 80);
        Assert.That(o, Is.EqualTo(new[] { "destroyTooltip" }));
        o.Clear();
        (x, y) = On(n, First, SkillPart.Prev);
        MoveOn(n, x, y);
        Assert.That(o, Does.Not.Contain("createTooltip"), "no level under the first");
        // a skill that needs others marks them, and only as long as the mouse is on it
        var needy = Shown(w).FirstOrDefault(s => { c.HoverSkill(s.Id, true); bool any = Shown(w).Any(k => w.Mark(k.Id) != null); c.HoverSkill(s.Id, false); return any; });
        Assert.That(needy.Id, Is.Not.Zero, "a skill of the tree needs another");
        Assert.That(Shown(w).Any(k => w.Mark(k.Id) != null), Is.False);
        (x, y) = On(n, needy.Id);
        MoveOn(n, x, y);
        Assert.That(Shown(w).Where(k => w.Mark(k.Id) != null).Select(k => w.Mark(k.Id)), Is.Not.Empty.And.All.Not.Empty);
        MoveOn(n, 700, 80);
        Assert.That(Shown(w).Any(k => w.Mark(k.Id) != null), Is.False);
    }

    /// <summary>Beside what the tooltips stand: measured on the movie's window, whose skill is wider than its icon with the glow
    /// in it, and whose points field reaches below its picture.</summary>
    [Test, GameData]
    public void TheTooltipsStandWhereTheMovieAsksForThem()
    {
        var (n, _, h, _, _) = LoadNativeBook(20);
        var ext = n.Player.External;
        object last = null;
        n.Player.External = (id, args) => { if (id == "Tooltip" && args[0] is "createTooltip") last = args[3]; return ext(id, args); };
        (double, double, double, double) Beside(double lx, double ly)
        {
            last = null;
            MoveOn(n, lx, ly);
            Assert.That(last, Is.Not.Null);
            var (x, y) = n.Entity.LocalToGlobal(0, 0);
            double Of(string side) => Rt.ToNumber(h.Get(last, side));
            return (Math.Round(Of("x") - x, 3), Math.Round(Of("y") - y, 3), Of("width"), Of("height"));
        }
        var (sx, sy) = SkillWindow.SkillPlace(n.Window.Skill(n.Window.IndexOf(First)));
        var (hx, hy) = On(n, First);
        Assert.That(Beside(hx, hy), Is.EqualTo((sx, sy, 199.9, 208.7)));
        (hx, hy) = On(n, First, SkillPart.Next);
        Assert.That(Beside(hx, hy), Is.EqualTo((sx + 60, sy + 76, 32.0, 37.0)));
        Assert.That(Beside(120, 905), Is.EqualTo((19.0, 886.0, 274.0, 49.0)));
        // the same texts without a mouse
        int first = n.Window.IndexOf(First);
        Assert.That(((AsTooltip)n.TooltipOf(new(SkillPart.Skill, first)))["skillID"], Is.EqualTo(First));
        Assert.That(n.TooltipOf(new(SkillPart.Next, first)), Is.Not.Null);
        Assert.That(n.TooltipOf(new(SkillPart.Prev, first)), Is.Null, "no level under the first");
        Assert.That(n.TooltipOf(new(SkillPart.Point)), Is.Not.Null);
        Assert.That((n.TooltipOf(new(SkillPart.Close)), n.TooltipOf(new(SkillPart.Skill, n.Window.SkillCount))), Is.EqualTo(((object)null, (object)null)));
    }

    [Test, GameData]
    public void ANativeSkillIsDraggedAndRightClickedOntoTheQuickSlots()
    {
        var (n, c, h, _, o) = LoadNativeBook();
        var (_, bar, sent, _) = QuickSlotBar(h.Model);
        c.RegisterShortcut = s => bar.AddSkillFromBook(s);
        var (x, y) = On(n, First);
        var (gx, gy) = n.Entity.LocalToGlobal(x, y);
        void Right(double px, double py) { n.Player.MouseMove(px, py); n.Player.MouseButton(true, 1); n.Player.MouseButton(false, 1); }
        Right(gx, gy);
        Assert.That(sent, Is.EqualTo(new[] { new KeyTableAddQuickSlotRequest(0, new QuickSlotEntry((int)First, 0, 0)) }));
        var (lx, ly) = On(n, Locked);
        Right(n.Entity.LocalToGlobal(lx, ly).Item1, n.Entity.LocalToGlobal(lx, ly).Item2);
        Assert.That(sent, Has.Count.EqualTo(1), "not learnt");

        string slot = n.SlotBindingAt(gx, gy);
        Assert.That(c.BookSkillId(slot), Is.EqualTo(First));
        Assert.That(c.IsDragSlot(slot), Is.True);
        Assert.That((n.Window.CanPutOnBar(n.Window.IndexOf(First)), n.Window.CanPutOnBar(n.Window.IndexOf(Locked))), Is.EqualTo((true, false)));
        Assert.That((n.Window.CanDrag(n.Window.IndexOf(First)), n.Window.CanDrag(n.Window.IndexOf(Locked))), Is.EqualTo((true, true)), "a drag takes one that is not learnt yet too");
        bar.SlotDroppedOn(MainPlayerInfoController.SlotBag + ".3", slot, c);
        Assert.That(sent[^1], Is.EqualTo(new KeyTableSetQuickSlotRequest(0, (int)First, 0, 0, 3)));
    }

    [Test, GameData]
    public void ADragOutOfTheNativeTreeEndsWithTheSkillAndNotItsPlace()
    {
        var (n, c, _, _, _) = LoadNativeBook();
        var stage = new UiStage();
        n.Join(stage);
        var (x, y) = On(n, First);
        MoveOn(n, x, y);
        n.Player.MouseButton(true);
        MoveOn(n, x + 2, y);
        Assert.That(n.DragSkill, Is.Zero, "a shaking hand");
        MoveOn(n, x + 12, y);
        Assert.That((n.DragSkill, n.Window.Dragged), Is.EqualTo((First, First)));
        n.Player.MouseButton(false);
        Assert.That((n.DragSkill, n.Window.Dragged, n.DragSprite), Is.EqualTo((0u, 0u, (AsSprite)null)));
        // a learnt skill whose tree is filled again during the press
        MoveOn(n, x, y);
        n.Player.MouseButton(true);
        c.OnLevelChanged(1);
        n.Player.MouseButton(false);
        Assert.That(n.Window.Pressed, Is.EqualTo(default(SkillWindowHit)));
    }

    [Test, GameData]
    public void HoveringAndIdlingInTheNativeTreeAllocatesNothingInTheWindow()
    {
        var (n, c, _, _, _) = LoadNativeBook();
        var w = n.Window;
        w.Hovered = null;      // the tooltip is the classic one and is built for every skill
        var (x, y) = On(n, First);
        void Rounds(int k)
        {
            for (int i = 0; i < k; i++)
            {
                w.MouseMove(x, y); w.MouseMove(x + 23, y + 50); w.MouseMove(700, 80); w.MouseMove(60, 420); w.MouseMove(930, 25);
                w.TakeDirty(); w.TakeSkills();
                if (n.Running) n.Advance(0.016);
            }
        }
        Rounds(300);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Rounds(500);
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
    }

    // the window's objects stay in this frame: the test keeps only the controller and weak references
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static (SkillBookTreeController C, WeakReference Window, WeakReference Player, WeakReference Runtime) ClosedNativeBook()
    {
        var (n, c, h, _, _) = LoadNativeBook();
        ClickOn(n, On(n, First, SkillPart.Next).X, On(n, First, SkillPart.Next).Y);
        Assert.That(n.Player.RT.Errors, Is.Empty);
        n.Reset();
        h.Unload();
        h.Release();
        n.Release();
        opened?.Remove(n.Player.RT);
        return (c, new WeakReference(n.Window), new WeakReference(n.Player), new WeakReference(n.Player.RT));
    }

    [Test, GameData]
    public void AClosedNativeTreesControllerKeepsNoWindow()
    {
        var (c, window, player, runtime) = ClosedNativeBook();
        for (int i = 0; i < 3; i++) { GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true); GC.WaitForPendingFinalizers(); }
        Assert.Multiple(() =>
        {
            Assert.That(window.IsAlive, Is.False, "the window");
            Assert.That(player.IsAlive, Is.False, "its player");
            Assert.That(runtime.IsAlive, Is.False, "and its runtime");
            // what the game still tells or asks a closed window's controller
            Assert.That(() => c.OnSkillPointsChanged(), Throws.Nothing);
            Assert.That(() => c.OnSkillTierChanged(), Throws.Nothing);
            Assert.That(() => c.OnLevelChanged(2), Throws.Nothing);
            Assert.That(() => c.Close(), Throws.Nothing);
        });
    }
}

/// <summary>The skill window's own state, without data.</summary>
public class SkillWindowTests
{
    static SkillSlotInfo Skill(uint id, int x, int y, int slot = 0) => new(slot, x, y, id, false, false, false, true, false, false, "1/10", true, true);

    static (SkillWindow W, List<string> Sent) Window()
    {
        var w = new SkillWindow { LookAt = _ => new SkillSlotLook("icon.png", true, true, false) };
        var sent = new List<string>();
        w.Report = (name, args) => sent.Add(name + "(" + string.Join(",", args) + ")");
        w.SetTabs([5, 7], ["Build 1", "Build 2"], 0);
        w.SetJob(50, 1, true);
        w.SetSkill(Skill(101, 0, 0, 0));
        w.SetSkill(Skill(102, 1, 0, 1));
        return (w, sent);
    }

    static (double X, double Y) Plus(int x) => (SkillWindow.TreeX + x * SkillWindow.ColumnStep + SkillWindow.NextX + 10, SkillWindow.TreeY + SkillWindow.StepY + 10);

    [Test]
    public void ATreeFilledAgainDuringAPressTakesNoClickForAnotherSkill()
    {
        var (w, sent) = Window();
        var (x, y) = Plus(0);
        w.MouseDown(x, y);
        w.UpdateSkill(Skill(101, 0, 0, 0) with { Level = "2/10" });
        w.MouseUp(x, y);
        Assert.That(sent, Is.EqualTo(new[] { "onSkillPointUp(101)" }));
        sent.Clear();
        w.MouseDown(x, y);
        w.ResetTree();
        w.SetSkill(Skill(201, 0, 0, 0));
        w.MouseUp(x, y);
        Assert.That(sent, Is.Empty, "another skill lies there now");
    }

    [Test]
    public void ClicksCountOnlyWhereTheyBegan()
    {
        var (w, sent) = Window();
        var (x, y) = Plus(0);
        var (x2, _) = Plus(1);
        w.MouseDown(x, y);
        w.MouseUp(x2, y);
        w.MouseDown(x, y);
        w.MouseGone();
        w.MouseUp(x, y);
        Assert.That(sent, Is.Empty);
        w.MouseDown(SkillWindow.RankX + 5, SkillWindow.RankTop(1) + 5);
        w.MouseUp(SkillWindow.RankX + 5, SkillWindow.RankTop(1) + 5);
        w.SetJob(50, 1, false);
        w.MouseDown(SkillWindow.RankX + 5, SkillWindow.RankTop(1) + 5);
        w.MouseUp(SkillWindow.RankX + 5, SkillWindow.RankTop(1) + 5);
        Assert.That(sent, Is.EqualTo(new[] { "onChangeSubJob(1)" }), "no second rank, no button");
    }

    /// <summary>The movie's bottom buttons play their click to its end before they take the next: a double click asks once.</summary>
    [Test]
    public void ABottomButtonTakesTheNextClickHalfASecondLater()
    {
        foreach (var (x, name) in new[] { (580, "onApplySkill"), (450, "onResetSkill"), (340, "onAutoDistribute"), (880, "onUseTab") })
        {
            var (w, sent) = Window();
            long now = 1000;
            w.Clock = () => now;
            w.SetButtons(true, true, false, true);
            void Click(double at) { w.MouseDown(at, 903); w.MouseUp(at, 903); }
            Click(x);
            now += SkillWindow.ButtonRestMs - 1;
            Click(x);
            Assert.That(sent, Is.EqualTo(new[] { name + "()" }), "the second of two quick clicks");
            Click(x == 340 ? 450 : 340);
            Assert.That(sent, Has.Count.EqualTo(2), "another button does not wait");
            now++;
            Click(x);
            Assert.That(sent[^1], Is.EqualTo(name + "()"));
            Assert.That(sent, Has.Count.EqualTo(3));
        }
    }

    [Test]
    public void EveryClickCanBeDoneWithoutAMouseUnderTheSameChecks()
    {
        var (w, sent) = Window();
        void Check(bool on, Action act, string says)
        {
            sent.Clear();
            act();
            Assert.That(sent, Is.EqualTo(on ? new[] { says } : []), $"{says}, allowed {on}");
        }
        foreach (bool on in new[] { true, false })
        {
            w.SetButtons(on, on, !on, on);
            w.UpdateSkill(Skill(101, 0, 0, 0) with { CanNext = on, CanPrev = on });
            w.SetJob(50, 1, on);
            w.SetTabs(on ? [5, 7] : [5, 7, 9], on ? ["a", "b"] : ["a", "b", "c"], 0);
            Check(on, w.Apply, "onApplySkill()");
            Check(on, w.Reset, "onResetSkill()");
            Check(on, w.Distribute, "onAutoDistribute()");
            Check(on, w.UseTab, "onUseTab()");
            Check(on, () => w.RaiseSkill(101), "onSkillPointUp(101)");
            Check(on, () => w.LowerSkill(101), "onSkillPointDown(101)");
            Check(on, () => w.PickRank(1), "onChangeSubJob(1)");
            Check(on, w.AddTab, "onAddTab()");
            Check(true, w.OpenLapenshard, "onLapenshardBtn()");
        }
        Check(false, () => w.RaiseSkill(999), "a skill that is not in the tree");
        Check(false, () => w.PutOnBar(999), "a skill that is not in the tree");
        Check(false, () => w.PickTab(3), "a tab that is not there");
        Check(false, () => w.PickTab(w.SelectedTab), "the shown tab");
        Check(true, () => w.PickTab(1), "onChangeTab(7)");
    }

    [Test]
    public void ThePointsAnswerOverTheirWholeBox()
    {
        var (w, _) = Window();
        Assert.That(w.HitTest(120, SkillWindow.PointY + SkillWindow.PointHeight + 5).Part, Is.EqualTo(SkillPart.Point), "the box of the movie reaches below its picture");
        Assert.That(w.HitTest(120, SkillWindow.PointY + SkillWindow.PointTipHeight + 1).Part, Is.Not.EqualTo(SkillPart.Point));
    }

    [Test]
    public void TabsAreChosenAndAdded()
    {
        var (w, sent) = Window();
        double y = SkillWindow.TabY + 10;
        void Click(double x) { w.MouseDown(x, y); w.MouseUp(x, y); }
        double second = SkillWindow.TabX + SkillWindow.TabStep + 20;
        Click(second);
        Assert.That((w.SelectedTab, sent[^1]), Is.EqualTo((1, "onChangeTab(7)")));
        Click(second);
        Assert.That(sent, Has.Count.EqualTo(1), "the shown tab again: the movie sends nothing for a second click");
        Click(w.AddTabX + 5);
        Assert.That(sent[^1], Is.EqualTo("onAddTab()"));
        w.SetTabs([5, 7, 9], ["a", "b", "c"], 1);
        Assert.That((w.SelectedTab, w.CanAddTab), Is.EqualTo((1, false)));
        int count = sent.Count;
        Click(w.AddTabX + 5);
        Assert.That(sent, Has.Count.EqualTo(count));
        w.SetTabs([5], ["a"], 1);
        Assert.That(w.SelectedTab, Is.Zero, "the shown tab is gone");
    }

    [Test]
    public void OnlyWhatChangedIsDrawnAgain()
    {
        var (w, _) = Window();
        w.TakeDirty(); w.TakeSkills();
        int woken = 0;
        w.Changed = () => woken++;
        w.UpdateSkill(Skill(102, 1, 0, 1));
        w.SetRemainPoint(w.Remain, w.RemainChanged);
        w.SetJob(50, 1, true);
        w.SetButtons(w.CanApply, w.CanReset, null, w.CanDistribute);
        Assert.That((w.Dirty, woken), Is.EqualTo((false, 0)), "the same values");
        w.UpdateSkill(Skill(102, 1, 0, 1) with { Level = "2/10" });
        w.SetRemainPoint(4, true);
        Assert.That((w.TakeDirty(), w.TakeSkills(), woken), Is.EqualTo((SkillDirty.Points, 2ul, 1)));
        w.PlayChangeEffect(999);
        w.RequireEffect(999, true, "x");
        w.RequireEffect(101, false, "");
        Assert.That(w.Dirty, Is.False, "skills that are not there");
    }
}
