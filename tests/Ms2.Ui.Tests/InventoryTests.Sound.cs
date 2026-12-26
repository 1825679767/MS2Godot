using Ms2.Net.Packets;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The sounds of the bag's own parts: the native window asks for what the movie asks for, at the same mouse step.</summary>
public partial class InventoryTests
{
    /// <summary>What the mouse makes a bag ask for, one line for each part; the button's own silent hover request is left out.</summary>
    static List<string> BagSounds(bool native, out string letter)
    {
        var got = new List<string>();
        var lines = new List<string>();
        UiSound.Requested = (n, a) => { if (n != "button_over") got.Add(n + (a.Length > 0 ? "|" + a : "")); };   // parallel-ok: InventoryTests is [NonParallelizable] (InventoryTests.cs)
        try
        {
            InventoryController c; Player p; AsDisplayObject e;
            EquipItem[] Items(UiModel m) => Named(m, 24).Select((id, i) => Bag(id, 100 + i, (short)i, 1)).ToArray();
            if (native) { (var n, c, _, _) = NativeDragBag(96, Items); p = n.Player; e = n.Entity; }
            else
            {
                var model = NewModel();
                model.HasLocalPlayer = true;
                (var h, c) = DragBag(model, 96, Items(model));
                p = h.Player; e = (AsDisplayObject)h.Entity;
            }
            string Take(int ticks = 2)
            {
                for (int i = 0; i < ticks; i++) { p.Tick(); c.Process(); }
                string s = string.Join(",", got);
                got.Clear();
                return s;
            }
            void To(double x, double y) { var (a, b) = e.LocalToGlobal(x, y); p.MouseMove(a, b); }
            void Click(string name, double x, double y, int hold = 2, int button = 0)
            {
                To(5, 5); Take();
                To(x, y);
                string over = Take();
                if (button == 0) p.MouseButton(true); else p.MouseButton(true, button);
                string down = Take(hold);
                if (button == 0) p.MouseButton(false); else p.MouseButton(false, button);
                lines.Add($"{name}: over [{over}] down [{down}] up [{Take()}]");
            }
            lines.Add("open: " + Take());
            const double barX = BagWindow.ScrollX + 12, listBarX = BagWindow.CandidateBarX + 12, listX = BagWindow.CandidateX + 40;
            void Tab(string name, int t, int button = 0) => Click(name, BagWindow.TabX + 40, BagWindow.TabY + t * BagWindow.TabStep + 14, button: button);
            for (int t = 0; t < 6; t++) Tab("tab " + t, t);
            Tab("tab 5 again", 5);
            Tab("tab 3 with the right button", 3, Player.RightButton);
            Tab("tab 2", 2);
            Click("arrow up at the top", barX, BagWindow.ScrollY + 10);
            Click("arrow down", barX, BagWindow.ScrollY + BagWindow.ScrollHeight - 10);
            Click("arrow up to the top", barX, BagWindow.ScrollY + 10);
            Click("arrow down held", barX, BagWindow.ScrollY + BagWindow.ScrollHeight - 10, 200);
            To(BagWindow.SlotX + 30, BagWindow.SlotY + 30);
            for (int i = 0; i < 24; i++) p.Wheel(-1);
            lines.Add("wheel to the end: " + Take());
            Click("arrow down at the end", barX, BagWindow.ScrollY + BagWindow.ScrollHeight - 10);
            Click("track", barX, BagWindow.ScrollY + BagWindow.ArrowHeight + 6);
            To(BagWindow.SlotX + 30, BagWindow.SlotY + 30);
            for (int i = 0; i < 24; i++) p.Wheel(1);
            Click("thumb", barX, BagWindow.ScrollY + BagWindow.ArrowHeight + 30);
            Click("empty slot", BagWindow.SlotX + 5 * BagWindow.SlotStep + 30, BagWindow.SlotY + 7 * BagWindow.SlotStep + 30);
            Click("count", BagWindow.CountX + 30, BagWindow.CountY + 10);
            Click("title bar", 250, 20);
            for (int col = 0; col < 3; col++)
                for (int r = 0; r < BagWindow.ButtonRows; r++)
                    Click($"button {col} {r}", new[] { 40, 220, 410 }[col], BagWindow.ButtonY + r * BagWindow.ButtonStep + 14);
            letter = (DataSets.Name == "cms2" ? c.FindMatchingItemNames("").SelectMany(n => n).Where(char.IsLetter).Distinct() : "abcdefghijklmnopqrstuvwxyz").Select(l => l.ToString()).MaxBy(l => c.FindMatchingItemNames(Ms2.Formats.Text.JamoSearchText.Of(l)).Count());
            Click("search field", BagWindow.SearchX + 40, BagWindow.SearchY + 15);
            p.TypeText(letter);
            lines.Add("typed: " + Take());
            const double listEnd = BagWindow.CandidateY + BagWindow.ShownCandidates * BagWindow.CandidateHeight;
            Click("list arrow up at the top", listBarX, BagWindow.CandidateY + 10);
            Click("list arrow down", listBarX, listEnd - 10);
            Click("list arrow up", listBarX, BagWindow.CandidateY + 10);
            Click("list thumb", listBarX, BagWindow.CandidateY + BagWindow.ArrowHeight + 8);
            Click("list row", listX, BagWindow.CandidateY + 1.5 * BagWindow.CandidateHeight);
            Click("search button", BagWindow.GoX + 5, BagWindow.GoY + 5);
            Click("close", BagWindow.CloseX + 8, BagWindow.CloseY + 8);
            return lines;
        }
        finally { UiSound.Requested = null; }   // parallel-ok: InventoryTests is [NonParallelizable] (InventoryTests.cs)
    }

    [Test, GameData]
    public void TheNativeBagSoundsLikeTheMovie()
    {
        Packs();
        var movie = BagSounds(false, out string letter);
        var own = BagSounds(true, out string same);
        foreach (var l in movie) TestContext.Out.WriteLine(l);
        Assert.That(same, Is.EqualTo(letter));
        Assert.That(own, Is.EqualTo(movie));
        foreach (var name in new[] { "tab 0", "tab 4", "arrow down", "thumb", "list row", "search button" })
            Assert.That(own, Does.Contain($"{name}: over [] down [{UiSound.ButtonClick}] up []"), name);
        foreach (var name in new[] { "arrow up at the top", "arrow down at the end", "track", "empty slot", "tab 3 with the right button" })
            Assert.That(own, Does.Contain($"{name}: over [] down [] up []"), name);
    }

    /// <summary>A bag of 96 slots with 24 items, opened and at rest.</summary>
    static PressGestures.Side BagSide(bool native) => BagSide(native, out _);
    static PressGestures.Side BagSide(bool native, out BagWindow window)
    {
        EquipItem[] Items(UiModel m) => Named(m, 24).Select((id, i) => Bag(id, 100 + i, (short)i, 1)).ToArray();
        UiHost h; InventoryController c; BagWindowHost n = null;
        if (native) { (n, c, _, _) = NativeDragBag(96, Items); h = c.Host; }
        else
        {
            var model = NewModel();
            model.HasLocalPlayer = true;
            (h, c) = DragBag(model, 96, Items(model));
        }
        window = n?.Window;
        var p = h.Player;
        double now = 60000;
        p.Clock = () => now;
        void Wait(int ticks) { for (int i = 0; i < ticks; i++) { now += 1000.0 / 60; p.Tick(); c.Process(); if (n?.Running == true) n.Advance(1 / 60.0); } }
        Wait(40);
        return new(p, (AsDisplayObject)h.Entity, () => Wait(2), h, Wait);
    }

    [Test, GameData, NonParallelizable]
    public void EveryPlaceOfTheNativeBagSoundsLikeTheMovie()
    {
        Packs();
        BagSide(true, out var w);
        PressGestures.ComparePresses(() => BagSide(false), w, PressGestures.Grid(1, 1, BagWindow.Width, BagWindow.Height, 3),
            (x, y) => w.HitTest(x, y).ToString(), (x, y) => PressGestures.AtAnEdge(w.HitTest, x, y),
            // the pictures of the movie's buttons end a few pixels inside the button
            (part, on) => part.Contains("Part = Button") && on.StartsWith("m_funcBg"));
    }

    [Test, GameData]
    public void EveryWayToPressTheNativeBagSoundsLikeTheMovie()
    {
        Packs();
        const double barX = BagWindow.ScrollX + 12;
        var parts = new (string, double, double)[]
        {
            ("tab", BagWindow.TabX + 40, BagWindow.TabY + 3 * BagWindow.TabStep + 14),
            ("arrow down", barX, BagWindow.ScrollY + BagWindow.ScrollHeight - 10),
            ("arrow up at the top", barX, BagWindow.ScrollY + 10),
            ("thumb", barX, BagWindow.ScrollY + BagWindow.ArrowHeight + 30),
            ("item", BagWindow.SlotX + 30, BagWindow.SlotY + 30),
            ("button", 220, BagWindow.ButtonY + 14),
            ("close", BagWindow.CloseX + 8, BagWindow.CloseY + 8),
        };
        PressGestures.Compare(BagSide, parts, BagWindow.SlotX + 5 * BagWindow.SlotStep + 30, BagWindow.SlotY + 7 * BagWindow.SlotStep + 30);
    }
}
