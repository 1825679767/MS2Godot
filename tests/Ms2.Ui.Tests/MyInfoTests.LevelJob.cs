using Ms2.Avm2;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class MyInfoTests
{
    /// <summary>UIMyInfoDialog's level listener (vfunc_oa0_9 @0x141a59aa0, uimyinfodialog.cpp:474, status 6 at a level up)
    /// and job listener (vfunc_oa0_7 @0x141a59b20, :486, status 4 on a job change) both call FUN_141a5a560 (@0x141a5a560):
    /// the open window marks itself dirty and its next vfunc_15 redraws the profile, so the level and the job name follow
    /// the record without a reopen. Driven through the record's own change (MyCharacter.Apply(LevelUp) / ApplyJob), the
    /// hooks the HUD uses (WatchRecord); after the unwatch the window keeps what it shows.</summary>
    [Test]
    [GameData]
    public void LevelUpAndJobChangeRedrawTheOpenWindow()
    {
        Packs();
        long now = 0;
        var (h, c, me, errors) = Load();
        Assert.That(errors, Is.Empty);
        var unwatch = c.WatchRecord(me, () => now);
        string Text(string name) => Rt.ToString(h.Get(h.Child(name), "text"));
        Assert.That(Text("m_level"), Is.EqualTo("21"));
        string jobBefore = Text("m_job");
        Assert.That(jobBefore, Is.EqualTo(h.Model.Tables.JobName(100)));

        now = 1000;
        me.Apply(new LevelUp(me.ObjectId, 22));
        Assert.That(Text("m_level"), Is.EqualTo("21"), "the redraw waits for the next update (vfunc_15)");
        c.Process(now);
        Assert.That(Text("m_level"), Is.EqualTo("22"), "level up while open");

        string berserker = h.Model.Tables.JobName(200);
        Assert.That(berserker, Is.Not.Empty.And.Not.EqualTo(jobBefore), "job 200 has its own name in both data sets");
        now = 2000;
        me.ApplyJob(20, 200);
        c.Process(now);
        Assert.That(Text("m_job"), Is.EqualTo(berserker), "job change while open");

        unwatch();
        now = 3000;
        me.Apply(new LevelUp(me.ObjectId, 23));
        c.Process(now); c.Process(now + 200);
        Assert.That(Text("m_level"), Is.EqualTo("22"), "unwatched: no listener");
        now = 4000;
        me.ApplyJob(10, 100);
        c.Process(now); c.Process(now + 200);
        Assert.That(Text("m_job"), Is.EqualTo(berserker), "unwatched: the job change is not drawn either");
    }
}
