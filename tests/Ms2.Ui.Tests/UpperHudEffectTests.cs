using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class HudTests
{
    /// <summary>The upper HUD's currency icon effects (GitHub issue #149): UIUpperHudDialog::vfunc_oa0_14 (@0x141356950,
    /// uiupperhuddialog.cpp:441) shows m_effectMerat and plays it from the start when the merat change is positive;
    /// OnTokenMoneyChanged (@0x1413571f0, :585) does the same with m_effectTokenPocket for a token gain.</summary>
    static readonly (StatusEvent Event, string Clip)[] CurrencyEffects =
    {
        (StatusEvent.Merat, "m_effectMerat"),
        (StatusEvent.TokenMoney, "m_effectTokenPocket"),
    };

    static bool Visible(UiHost h, string name) => ((AsDisplayObject)h.FindNamed(name)).visible;

    /// <summary>A child model's own Notify(e, 0) inside a parent's dispatch of a gain says 0, not the parent's amount.</summary>
    [Test]
    [GameData]
    public void AChildModelsZeroDeltaIsNotTheParentsDelta()
    {
        var parent = Model();
        var child = new UiModel(parent.Tables, parent);
        var seen = new System.Collections.Generic.List<long>();
        bool nested = false;
        child.Changed += _ => seen.Add(child.StatusDelta);
        parent.Changed += _ => { if (nested) return; nested = true; child.Notify(StatusEvent.Merat, 0); };
        parent.Notify(StatusEvent.Merat, 1000);
        Assert.That(seen, Does.Contain(0L), "the nested zero-delta event reads 0");
        Assert.That(seen, Does.Contain(1000L), "the parent's event reads its own amount");
    }

    [Test]
    [GameData]
    public void EveryUpperHudCurrencyEffectPlaysOnAGainAndNotOtherwise()
    {
        foreach (var (e, clip) in CurrencyEffects)
        {
            var m = Model();
            m.Features.Add(Feature.Merat);
            var h = Load(new UpperHudController(), m);
            Assert.That(Visible(h, clip), Is.False, clip + " starts hidden");

            m.Notify(e, 0);
            Assert.That(Visible(h, clip), Is.False, clip + " no change: no effect");
            m.Notify(e, -500);
            Assert.That(Visible(h, clip), Is.False, clip + " a spend: no effect");

            var c = h.FindNamed(clip);
            h.Invoke(c, "gotoAndStop", 9.0);                                  // somewhere in the middle of a run
            m.Notify(e, 1000);
            Assert.That(Visible(h, clip), Is.True, clip + " a gain shows the effect");
            Assert.That(Ms2.Avm2.Rt.ToInt32(h.Get(c, "currentFrame")), Is.EqualTo(1), clip + " restarts from its first frame");
            Assert.That(h.RT.Errors, Is.Empty);
        }
    }

    [Test]
    [GameData]
    public void TheMeratEffectNeedsTheMeratFeature()
    {
        var m = Model();
        m.Features.Remove(Feature.Merat);
        var h = Load(new UpperHudController(), m);
        m.Notify(StatusEvent.Merat, 1000);
        Assert.That(Visible(h, "m_effectMerat"), Is.False);
        m.Features.Add(Feature.Merat);
        m.Notify(StatusEvent.Merat, 1000);
        Assert.That(Visible(h, "m_effectMerat"), Is.True);
    }

    [Test]
    [GameData]
    public void ThePacketsReachTheEffects()
    {
        var m = Model();
        m.Features.Add(Feature.Merat);
        var h = Load(new UpperHudController(), m);
        var feed = new CurrencyFeed(m);
        feed.OnMeret(new MeretUpdate(1350, 0, 0, 0, 1000));
        Assert.That(Visible(h, "m_effectMerat"), Is.True);
        feed.OnCurrencyToken(new CurrencyTokenUpdate(5, 1990, 150, 0, 0));
        Assert.That(Visible(h, "m_effectTokenPocket"), Is.True);
    }
}
