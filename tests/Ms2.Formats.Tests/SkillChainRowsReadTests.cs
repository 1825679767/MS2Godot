using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// <see cref="SkillMotion.ChainRows"/> reads the attack and level chain rows (actionSkill, actionAdditional, conditionSkill) in
/// one walk of the child nodes, without iterators or split strings, since the skill table reads every row on the field load. It
/// must give the rows the element-by-element reading gives: the KMS rows before the GMS2 conditionSkill rows, 0 ids left out,
/// level 1 past the end of the level list or where a level does not parse. <see cref="SkillMotion.AttackEffectRows"/> reads
/// the attack effect files the same way: the arrow ones before the damage ones, unset and empty ones left out.
/// </summary>
[DataFixture]
public class SkillChainRowsReadTests
{
    /// <summary>The element-by-element reading <see cref="SkillMotion.ChainRows"/> replaces.</summary>
    static IEnumerable<(int, int)> Reference(XElement parent, string kms, string kmsId, bool splash)
    {
        foreach (var e in parent.Elements(kms)) foreach (var p in ReferencePairs(e, kmsId)) yield return p;
        foreach (var e in parent.Elements("conditionSkill"))
            if (((string)e.Attribute("splash") == "1") == splash) foreach (var p in ReferencePairs(e, "skillID")) yield return p;
    }

    static IEnumerable<(int, int)> ReferencePairs(XElement e, string idName)
    {
        var ids = ((string)e.Attribute(idName) ?? "").Split(',');
        var levels = ((string)e.Attribute("level") ?? "").Split(',');
        for (int i = 0; i < ids.Length; i++)
            if (int.TryParse(ids[i].Trim(), out int id) && id != 0)
                yield return (id, i < levels.Length && int.TryParse(levels[i].Trim(), out int lv) ? lv : 1);
    }

    /// <summary>The array reading <see cref="SkillMotion.AttackEffectRows"/> replaces.</summary>
    static List<string> ReferenceEffects(XElement attack)
    {
        var arrow = attack.Element("arrow");
        var damage = attack.Element("damage");
        return new[]
        {
            (string)arrow?.Attribute("effect"), (string)arrow?.Attribute("effectRemain"), (string)arrow?.Attribute("effectDestroy"),
            (string)arrow?.Attribute("targetKeepEffect"), (string)damage?.Attribute("effectHit"), (string)damage?.Attribute("effectRemain"),
        }.Where(f => !string.IsNullOrEmpty(f)).ToList();
    }

    static void AssertSameEffects(XElement attack)
    {
        List<string> effects = null;
        SkillMotion.AttackEffectRows(attack, ref effects);
        Assert.That(effects ?? new(), Is.EqualTo(ReferenceEffects(attack)), attack.ToString());
        Assert.That(effects == null || effects.Count > 0, Is.True, "a list is made only for an effect");
    }

    static void AssertSame(XElement parent)
    {
        List<(int Id, int Level)> skills = null, additionals = null, levelSkills = null, levelAdditionals = null;
        SkillMotion.ChainRows(parent, true, ref skills, ref additionals);
        SkillMotion.ChainRows(parent, false, ref levelSkills, ref levelAdditionals);
        var refSkills = Reference(parent, "actionSkill", "skillID", true).ToList();
        var refAdditionals = Reference(parent, "actionAdditional", "additionalID", false).ToList();
        Assert.That(skills ?? new(), Is.EqualTo(refSkills), parent.ToString());
        Assert.That(additionals ?? new(), Is.EqualTo(refAdditionals), parent.ToString());
        Assert.That(levelSkills, Is.Null, parent.ToString());
        Assert.That(levelAdditionals ?? new(), Is.EqualTo(refAdditionals), parent.ToString());
        Assert.That(skills == null || skills.Count > 0, Is.True, "a list is made only for a row");
    }

    [Test]
    public void OddListsReadAsTheSplitReadingDoes()
    {
        var attack = XElement.Parse("""
            <attack>
              <conditionSkill skillID="900" level="4" splash="1" />
              <conditionSkill skillID=" 901 ,0, x,902," level="2, 3" />
              <actionSkill skillID="10, 0 ,11,12" level=" 5,x" />
              <actionAdditional additionalID="" level="3" />
              <actionAdditional additionalID="20" />
              <actionAdditional additionalID="21,22" level="7,8,9" />
              <conditionSkill skillID="903" level="" splash="0" />
              <actionSkill level="1" />
              <actionSkill skillID="13," level="6," />
            </attack>
            """);
        AssertSame(attack);
        List<(int Id, int Level)> skills = null, additionals = null;
        SkillMotion.ChainRows(attack, true, ref skills, ref additionals);
        Assert.That(skills, Is.EqualTo(new[] { (10, 5), (11, 1), (12, 1), (13, 6), (900, 4) }));
        Assert.That(additionals, Is.EqualTo(new[] { (20, 1), (21, 7), (22, 8), (901, 2), (902, 1), (903, 1) }));
        AssertSame(new XElement("attack"));
    }

    [Test]
    public void OddAttackEffectsReadAsTheArrayReadingDoes()
    {
        var attack = XElement.Parse("""
            <attack>
              <damage effectHit="h" effectRemain="" />
              <arrow effect="" effectRemain="r" targetKeepEffect="k" />
            </attack>
            """);
        AssertSameEffects(attack);
        List<string> effects = null;
        SkillMotion.AttackEffectRows(attack, ref effects);
        Assert.That(effects, Is.EqualTo(new[] { "r", "k", "h" }));
        var full = XElement.Parse("""
            <attack>
              <arrow effect="a" effectRemain="b" effectDestroy="c" targetKeepEffect="d" />
              <damage effectHit="e" effectRemain="f" />
            </attack>
            """);
        effects = null;
        SkillMotion.AttackEffectRows(full, ref effects);
        Assert.That(effects, Is.EqualTo(new[] { "a", "b", "c", "d", "e", "f" }));
        AssertSameEffects(full);
        AssertSameEffects(new XElement("attack"));
    }

    [Test]
    [GameData]
    public void EverySkillRowReadsAsTheSplitReadingDoes()
    {
        using var packs = new PackSet(DataSets.Dir());
        var entries = packs.List("Xml").Where(n => n.StartsWith("skilldata/", System.StringComparison.OrdinalIgnoreCase)
            || SkillTable.PerSkillId(n) != null).ToList();
        Assert.That(entries, Is.Not.Empty);
        int rows = 0, attacks = 0;
        foreach (var entry in entries)
        {
            XDocument x;
            try { x = XDocument.Parse(PackXml.Text(packs.Read("Xml", entry))); }
            catch { continue; }
            foreach (var e in x.Descendants())
                if (e.Name == "attack" || e.Name == "level")
                {
                    AssertSame(e);
                    if (e.Name == "attack")
                    {
                        AssertSameEffects(e);
                        attacks++;
                    }
                    rows++;
                }
        }
        Assert.That(rows, Is.GreaterThan(1000));
        Assert.That(attacks, Is.GreaterThan(1000));
    }
}
