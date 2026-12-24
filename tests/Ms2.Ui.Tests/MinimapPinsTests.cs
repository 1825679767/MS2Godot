using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Model;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

// The player's own pins on the engine's minimap.
public partial class HudTests
{
    /// <summary>A minimap with one pin, whose picture is 18 wide and stands on its point. As on the game's maps the camera looks down
    /// aslant, so the player's height counts too.</summary>
    sealed class PinRig
    {
        public static readonly Vec3 Player = new(0, 0, 150);
        static readonly Ms2.Formats.World.MinimapInfo Slant = new()
        {
            FrLeft = -1000, FrRight = 1000, FrBottom = -1000, FrTop = 1000, ScrRight = 1920, ScrBottom = 1200, ImgRight = 1920, ImgBottom = 1200,
            CamPos = new Vec3(100, 50, 800), CamRotDeg = new Vec3(20, -60, 0),
        };

        public readonly List<MapPin> Pins = new() { new("Chest", new Vec3(-100, 120, 0)) };
        public readonly List<Vec3> Asked = new();
        public readonly List<MapPin> Opened = new();
        public readonly List<object> Sent = new();
        public readonly MapRig R;

        public PinRig(bool native = true) => R = new MapRig(native, (c, _) =>
        {
            c.Viewport = Slant;
            c.LocalPlayer = () => (Player, 90, false);
            c.Pins = () => Pins;
            c.PinAsked = Asked.Add;
            c.PinOpened = Opened.Add;
            c.Send = p => Sent.Add(p);
            c.NativeMarkBox = (icon, _) => icon == MinimapController.PinIcon ? new RectD(-9, -24, 18, 24) : new RectD(-8, -8, 16, 16);
        });

        public List<MinimapMarker> Marks => R.C.Native?.LayerMarks.SelectMany(l => l).Where(m => m.Icon == MinimapController.PinIcon).ToList() ?? new();

        /// <summary>The middle of a mark in the window.</summary>
        public (double X, double Y) At(MinimapMarker m) { var r = R.C.Native.PlaceOf((object)m); return (r.X + r.W / 2, r.Y + r.H / 2); }

        /// <summary>A point of the map where no mark is.</summary>
        public (double X, double Y) Bare()
        {
            var n = R.C.Native;
            var cut = n.PlaceOf((object)NativeMinimap.Map);
            for (double y = cut.Y + 20; y < cut.Y + cut.H - 20; y += 7)
                for (double x = cut.X + 20; x < cut.X + cut.W - 50; x += 7)
                    if (n.At(x, y) == (object)NativeMinimap.Map) return (x, y);
            throw new InvalidOperationException("no bare map");
        }

        public void ShiftClick((double X, double Y) at)
        {
            R.H.Player.ShiftKeyDown = true;
            R.Click(at.X, at.Y);
            R.H.Player.ShiftKeyDown = false;
        }
    }

    [Test, GameData]
    public void ShiftClickSetsAPinWhereItPoints()
    {
        var p = new PinRig();
        var at = p.Bare();
        p.ShiftClick(at);
        Assert.That(p.Asked, Has.Count.EqualTo(1));
        Assert.That(p.Sent, Is.Empty, "a pin is no ping for the group");
        Assert.That(p.R.C.CanPin(p.Asked[0]));
        Assert.That(p.Asked[0].Z, Is.EqualTo(PinRig.Player.Z), "as high as the player stands");

        // the pin that is set there stands with its point under the mouse
        p.Pins.Add(new MapPin("New", p.Asked[0]));
        p.R.C.PinsChanged();
        p.R.Run(1);
        var place = p.R.C.Native.PlaceOf((object)p.Marks.Single(m => p.At(m) != p.At(p.Marks[0])));
        Assert.That((place.X + place.W / 2, place.Y + place.H), Is.EqualTo(at).Using<(double X, double Y)>((a, b) => Math.Abs(a.X - b.X) < .1 && Math.Abs(a.Y - b.Y) < .1));
    }

    [Test, GameData]
    public void APlainClickStillPings()
    {
        var p = new PinRig();
        var at = p.Bare();
        p.ShiftClick(at);
        p.R.Click(at.X, at.Y);
        Assert.That(p.Sent.OfType<MinimapPingRequest>().Count(), Is.EqualTo(1));
        Assert.That(p.Asked, Has.Count.EqualTo(1));
    }

    [Test, GameData]
    public void AClickOnAPinOpensItAndPingsNobody([Values] bool shift)
    {
        var p = new PinRig();
        var at = p.At(p.Marks.Single());
        if (shift) p.ShiftClick(at); else p.R.Click(at.X, at.Y);
        Assert.That(p.Opened, Is.EqualTo(p.Pins));
        Assert.That(p.Sent, Is.Empty);
        Assert.That(p.Asked, Is.Empty);
        Assert.That(p.R.C.Native.TextOf(p.Marks.Single()), Is.EqualTo("Chest"));
    }

    [Test, GameData]
    public void PinsFollowTheirChangesAndTheZoom()
    {
        var p = new PinRig();
        var before = p.Marks.Single();
        p.Pins[0] = p.Pins[0] with { Name = "Boss" };
        p.Pins.Add(new MapPin("Shop", new Vec3(400, -100, 0)));
        p.R.C.PinsChanged();
        p.R.Run(1);
        Assert.That(p.Marks.Select(p.R.C.Native.TextOf), Is.EqualTo(new[] { "Boss", "Shop" }));
        Assert.That(p.Marks, Has.No.Member(before));

        // nearer: the pins stand further apart, each still with its point on its place
        (double X, double Y) Between() { var (a, b) = (p.R.C.Native.PlaceOf((object)p.Marks[0]), p.R.C.Native.PlaceOf((object)p.Marks[1])); return (b.X - a.X, b.Y - a.Y); }
        var (far, size) = (Between(), p.R.C.Native.PlaceOf((object)p.Marks[0]));
        p.R.C.Native.StepZoom(1);
        p.R.Run(20);
        var near = Between();
        Assert.That(Math.Abs(near.X) + Math.Abs(near.Y), Is.GreaterThan(1.1 * (Math.Abs(far.X) + Math.Abs(far.Y))));
        Assert.That(p.R.C.Native.PlaceOf((object)p.Marks[0]).W, Is.EqualTo(size.W).Within(.01), "a pin keeps its size");
        p.Pins.Clear();
        p.R.C.PinsChanged();
        p.R.Run(1);
        Assert.That(p.Marks, Is.Empty);
        Assert.That(p.R.C.Native.LayerMarks.Sum(l => l.Count), Is.GreaterThan(0), "the map's own marks went too");
    }

    [Test, GameData]
    public void TheOriginalMinimapHasNone()
    {
        var p = new PinRig(false);
        Assert.That(p.R.C.TakesPins, Is.False);
        Assert.That(p.R.C.CanPin(p.Pins[0].At), Is.False);
        p.R.C.PinsChanged();
        // back and forth: one mark each time
        p.R.Switch();
        Assert.That(p.Marks, Has.Count.EqualTo(1));
        p.R.Switch();
        p.R.C.PinsChanged();
        p.R.Switch();
        Assert.That(p.Marks, Has.Count.EqualTo(1));
    }
}
