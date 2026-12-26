using System.Linq;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using Ms2.Ui.Touch;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class PartySearchWindowTests
{
    static PressGestures.Side Side(UiHost h)
    {
        double now = 60000;
        var p = h.Player;
        p.Clock = () => now;
        void Wait(int ticks) { for (int i = 0; i < ticks; i++) { now += 1000.0 / 60; p.Tick(); } }
        Wait(60);
        return new(p, (AsDisplayObject)h.Entity, () => Wait(2), h, Wait);
    }

    /// <summary>A finger finds in each part of the party search what it finds in the original's; a button that is off is found as such.</summary>
    [Test, GameData]
    public void AFingerFindsInTheNativePartySearchWhatItFindsInTheOriginal()
    {
        Finder movie = new Finder().Open(true), native = new Finder().Open();
        movie.Answer(3); native.Answer(3);
        var places = PressGestures.Places(native.Pc.HitTest, 0, 0, PartySearchWindow.Width, PartySearchWindow.Height)
            .Where(p => p.Hit.Part is not (PartySpot.None or PartySpot.Body or PartySpot.Row)).Select(p => ($"{p.Hit.Part} {p.Hit.Index}", p.X, p.Y)).ToList();
        var looks = FingerLooks.Compare(Side(movie.Host), movie.C.Movie, Side(native.Host), native.Stage, places, Own);
        Assert.That(looks.Where(l => l.What.StartsWith("Page")).Select(l => l.Native.Off), Is.All.True, "one page");
        Assert.That(looks.Where(l => l.What.StartsWith("Whisper")).Select(l => l.Native.Off), Is.EqualTo(new[] { false, false, true }), "the third is mine");
        Assert.That(looks.Where(l => l.What.StartsWith("Join")).Select(l => l.Native.Hit), Does.Contain(FingerHit.Target));
    }

    [Test, GameData]
    public void AFingerFindsInTheNativeRegisterWindowWhatItFindsInTheOriginal()
    {
        Finder movie = new Finder().OpenRegister(true), native = new Finder().OpenRegister();
        var places = PressGestures.Places(native.PcMade.HitTest, 0, 0, PartyRegisterWindow.Width, PartyRegisterWindow.Height)
            .Where(p => p.Hit.Part is not (RegisterSpot.None or RegisterSpot.Body)).Select(p => ($"{p.Hit.Part} {p.Hit.Index}", p.X, p.Y)).ToList();
        FingerLooks.Compare(Side(movie.RegisterHost), movie.R.Movie, Side(native.RegisterHost), native.RegisterStage, places, Own);
    }

    /// <summary>Where the native list answers in its own way: its twelve rows do not scroll, and a row, which takes a press in the original
    /// and does nothing with it, takes none: neither under a name nor under a button that is off.</summary>
    static bool Own(string what, WindowLook movie, WindowLook native) => what.Split(' ')[0] switch
    {
        "Leader" => native == new WindowLook(FingerHit.None, FingerSpot.Plain, Right: true) && movie.Right,
        "Whisper" or "Join" => native == (native.Off ? new WindowLook(FingerHit.None, FingerSpot.Plain, Off: true) : movie with { Row = 0 }),
        _ => false,
    };
}
