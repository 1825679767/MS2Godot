using Ms2.Avm2;
using Ms2.Formats.World;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The minimap's status listeners: vfunc_oa0_9 (level, @0x141a38a10, uiminimapentity.cpp:1676) sets m_210 and re-reads
/// the taxi mark (FUN_141a3a200, :1918); vfunc_oa0_7 (job, @0x141a38a70, :1686) sets m_210.</summary>
public partial class HudTests
{
    [Test]
    [GameData]
    public void MinimapLevelUpPastTheBestDriverLevelSwapsTheTaxiMark()
    {
        int level = 24;
        var m = Model();
        var c = new MinimapController
        {
            ImageName = "map/minimap/02000001.dds", LocalPlayer = () => (default, 90f, false),
            PlayerLevel = () => level, TaxiCallBestDriverLevel = 25,
        };
        c.Marks.Add(new() { Entity = MinimapIcons.Taxi(true, false), Position = () => default, IsTaxi = true, GroupType = 2 });
        var h = Load(c, m);
        Assert.That(c.OnCallback("onFieldLoadComplete", new object[] { c.FieldClip }), Is.True);
        var taxi = c.Marks[0];
        Assert.That(taxi.Clip, Is.Not.Null);
        ulong now = 1000;
        void Tick(int n) { for (int i = 0; i < n; i++) { c.Process(now); now += 100; } }
        string Tip() => Rt.ToString(h.Get(taxi.UserFunction(new object[] { "tooltip" }) as AsObject, "text"));
        Tick(8);
        Assert.That(c.EntitiesInvalid, Is.False);

        // a level up that stays under the limit: m_210 set, the mark stays the plain taxi
        m.Notify(StatusEvent.Level);
        Assert.That(c.EntitiesInvalid, Is.True, "a level change sets m_210");
        Assert.That((taxi.IsBestTaxi, taxi.Entity.Icon), Is.EqualTo((false, "taxi")));
        Assert.That(Tip(), Is.EqualTo(m.Tables.Common("s_word_taxistation")));
        Tick(4);
        Assert.That(c.EntitiesInvalid, Is.False);

        // 24 -> 25 reaches TaxiCallBestDriverLevel: the best driver icon and text, no rebuild of the minimap
        level = 25;
        m.Notify(StatusEvent.Level);
        Assert.That((taxi.IsBestTaxi, taxi.Entity.Icon), Is.EqualTo((true, "taxibest")));
        Assert.That(Tip(), Is.EqualTo(m.Tables.Common("s_word_besttaxistation")));
        Assert.That(taxi.Clip, Is.Not.Null, "changeEntityData's object is the clip from then on");
        Assert.That(c.EntitiesInvalid, Is.True);
        Tick(4);

        // a job change only sets m_210
        m.Notify(StatusEvent.Job);
        Assert.That(c.EntitiesInvalid, Is.True, "a job change sets m_210");
        Assert.That((taxi.IsBestTaxi, taxi.Entity.Icon), Is.EqualTo((true, "taxibest")));

        // back under the limit (a GM level down): the plain taxi again
        level = 24;
        m.Notify(StatusEvent.Level);
        Assert.That((taxi.IsBestTaxi, taxi.Entity.Icon), Is.EqualTo((false, "taxi")));
        Assert.That(Tip(), Is.EqualTo(m.Tables.Common("s_word_taxistation")));
        Assert.That(h.RT.Errors, Is.Empty);
    }
}
