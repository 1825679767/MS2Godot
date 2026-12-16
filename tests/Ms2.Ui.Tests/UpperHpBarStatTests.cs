using System.Collections.Generic;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The target bar's HP stat reads (UpperHpBarEntity::GetHpBarValues @0x141b4a150, uiupperhpbar.cpp:47-90, and FUN_141b4c510
/// :300-313): setHP's "prev" is FUN_141670a60(4), the HP before its last change (PCBase m_unk_508); "max" and a tag-5 npc's
/// accumulated-damage unit are FUN_141670a30(4), the total max (m_unk_1c0[0]); never the base max.
/// </summary>
[DataFixture]
public class UpperHpBarStatTests
{
    [Test, GameData]
    public void PcBarIsTheCurrentOverTheTotalMax()
    {
        const int self = 1, pcId = 50;
        var c = new UpperHpBarController { LocalTargetId = self };
        var h = HudTests.Load(c, HudTests.Model());
        var pc = c.Track(pcId);
        // one hit took the PC from 6000 to 4500 of a 9000 total max
        pc.IsPc = true; pc.Name = "target"; pc.Level = 50; pc.SubJob = 10;
        pc.Hp = 4500; pc.MaxHp = 9000; pc.PrevHp = 6000;
        c.Damaged(pcId, self, self);
        for (int i = 0; i < 30; i++) { c.Process(); h.Player.Tick(); }
        Assert.That(h.RT.Errors, Is.Empty);
        var pb = h.Get(h.Get(c.ShownClip, "m_gauge"), "m_progressBar");
        var mask = h.Get(pb, "m_mask");
        double full = 673, w = Rt.ToNumber(h.Get(mask, "width"));
        TestContext.Progress.WriteLine($"{DataSets.Name}: mask {w:0.##} of {full}");
        Assert.That(w, Is.EqualTo(full * 0.5).Within(1.5), "4500 of the 9000 total max is half the bar");
    }

    [Test, GameData]
    public void Tag5AccumUnitIsTheTotalMax()
    {
        const int self = 1, bossId = 60;
        var c = new UpperHpBarController { LocalTargetId = self };
        var h = HudTests.Load(c, HudTests.Model());
        var boss = c.Track(bossId);
        boss.IsNpc = true; boss.NpcId = 21000001; boss.NpcClass = 4; boss.IsBoss = true; boss.Tag5 = true;
        boss.Name = "tag5"; boss.Level = 50;
        boss.Hp = 9000; boss.MaxHp = 9000; boss.PrevHp = 3000; boss.AccumDamage = 4500;
        c.Damaged(bossId, self, self);
        Assert.That(h.RT.Errors, Is.Empty);
        var texts = new List<string>();
        Texts(h.Entity as AsDisplayObject, texts);
        TestContext.Progress.WriteLine($"{DataSets.Name}: {string.Join(" | ", texts)}");
        // unit 9000, 4500 taken: total <= unit, the shield left is 9000 - 4500 (default-on Compact + % formats as "4,500 (50.0%)")
        Assert.That(texts, Has.Some.EqualTo("4,500 (50.0%)"));
        Assert.That(texts, Has.None.Contains("1,500"));
        Assert.That(texts, Has.None.EqualTo("1500"));
        // Raw (Original) format matches GetHpBarValues (@0x141b4a150) verbatim
        c.SetHpFormat(Ms2.Formats.Options.BossHpFormat.Raw);
        texts.Clear();
        Texts(h.Entity as AsDisplayObject, texts);
        Assert.That(texts, Has.Some.EqualTo("4500"));
        Assert.That(texts, Has.None.EqualTo("1500"));
    }

    static void Texts(AsDisplayObject node, List<string> into)
    {
        if (node == null) return;
        if (node is AsTextField tf && !string.IsNullOrEmpty(tf.Text)) into.Add(tf.Text);
        if (node is AsContainer cont) foreach (var ch in cont.Children) Texts(ch, into);
    }
}
