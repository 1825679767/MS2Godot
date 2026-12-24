using System.Diagnostics;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The per-install additional effect cache gives the same effects and descriptions as the XML.</summary>
[NonParallelizable]   // sets process-wide hooks the product reads
[DataFixture]
public class AdditionalCacheTests
{
    static readonly string[] Tags = { "name", "uiDescription", "mainDescription", "functionDescription", "tooltipDescription", "guideDescription" };

    [Test]
    [GameData]
    public void CacheMatchesTheXml()
    {
        var d = DataSets.Dir();
        var dir = Path.Combine(Path.GetTempPath(), "ms2-additional-cache-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, AdditionalCache.FileName("test"));
        var keep = GameTables.AdditionalCacheOf;
        try
        {
            using var packs = new PackSet(d);
            var sw = Stopwatch.StartNew();
            AdditionalCache.Build(packs, path);
            TestContext.Progress.WriteLine($"additional cache: built in {sw.Elapsed.TotalSeconds:F2} s, {new FileInfo(path).Length / 1024} KB");

            var xml = new GameTables(packs, "en");
            GameTables.AdditionalCacheOf = _ => path;
            var cached = new GameTables(packs, "en");

            sw.Restart();
            var first = cached.Additional.GetLevel(10500111, 1);
            var firstName = cached.AdditionalDescription(10500111, 1, "name");
            TestContext.Progress.WriteLine($"additional cache: cold first buff {sw.Elapsed.TotalMilliseconds:F2} ms");
            Assert.That(first?.Icon, Does.EndWith("10500111_buff.png"));
            // the name is the data's language (an English or a Korean client), so it is compared with the XML read
            Assert.That(firstName, Is.Not.Empty.And.EqualTo(xml.AdditionalDescription(10500111, 1, "name")));

            // the ids as the table reads them: the KMS additional/ rows, or (the GMS2 data has no additional/) the file names
            // of additionaleffect/<id>.xml
            var ids = new SortedSet<uint>();
            foreach (var n in packs.List("Xml").Where(n => n.StartsWith("additional/", StringComparison.OrdinalIgnoreCase) && n.IndexOf('/', 11) < 0))
                foreach (var e in GameStrings.Parse(packs.Read("Xml", n)).Root?.Elements("additional") ?? Enumerable.Empty<XElement>())
                    if (uint.TryParse((string)e.Attribute("id"), out var id)) ids.Add(id);
            if (ids.Count == 0)
                foreach (var n in packs.List("Xml").Where(n => n.StartsWith(AdditionalTable.Gms2Folder, StringComparison.OrdinalIgnoreCase)
                    && n.IndexOf('/', AdditionalTable.Gms2Folder.Length) < 0 && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
                    if (uint.TryParse(Path.GetFileNameWithoutExtension(n), out var id)) ids.Add(id);
            Assert.That(ids.Count, Is.GreaterThan(1000));
            int category9 = 0, shields = 0, shieldUis = 0, levels = 0, balloons = 0, specials = 0, armors = 0, stuns = 0, overlaps = 0, keeps = 0, overlapKeeps = 0, dotSounds = 0, confusions = 0, noFlies = 0, silences = 0, slotDisables = 0, fixedZ = 0, tails = 0, chains = 0, hitImmuneBreaks = 0;
            foreach (var id in ids.Append(0u).Append(99999999u))
            {
                var a = xml.Additional.GetAdditional(id);
                var b = cached.Additional.GetAdditional(id);
                Assert.That(b == null, Is.EqualTo(a == null), $"effect {id}");
                if (a == null) continue;
                Assert.That((b.Id, b.MainType, b.IsDebuff, b.Category), Is.EqualTo((a.Id, a.MainType, a.IsDebuff, a.Category)), $"effect {id}");
                if (a.Category == 9) category9++;
                for (ushort lv = 1; lv <= 30; lv++)
                {
                    var la = a.GetLevel(lv);
                    var lb = b.GetLevel(lv);
                    Assert.That(lb == null, Is.EqualTo(la == null), $"effect {id} level {lv}");
                    if (la == null) break;
                    levels++;
                    Assert.That((lb.Level, lb.StringParam, lb.DurationTick, lb.KeepCondition, lb.IconOnOff, lb.Icon, lb.Priority, lb.IsHideCooltime, lb.EventBuffType, lb.PvpOnOff, lb.DisableRevivalHere, lb.ForceApplyTarget, lb.Hide, lb.Invincible, lb.VisibleItemOption, lb.InfinitySp, lb.ConsumeSpRate, lb.ConsumeSpChangeHpRate, lb.Parent == b),
                        Is.EqualTo((la.Level, la.StringParam, la.DurationTick, la.KeepCondition, la.IconOnOff, la.Icon, la.Priority, la.IsHideCooltime, la.EventBuffType, la.PvpOnOff, la.DisableRevivalHere, la.ForceApplyTarget, la.Hide, la.Invincible, la.VisibleItemOption, la.InfinitySp, la.ConsumeSpRate, la.ConsumeSpChangeHpRate, true)), $"effect {id} level {lv}");
                    Assert.That((lb.SuperArmor, lb.SuperArmorApplyFieldType), Is.EqualTo((la.SuperArmor, la.SuperArmorApplyFieldType)), $"effect {id} level {lv} super armor");
                    if (la.SuperArmor != 0) armors++;
                    Assert.That(lb.IconBalloonOnOff, Is.EqualTo(la.IconBalloonOnOff), $"effect {id} level {lv} icon balloon");
                    if (la.IconBalloonOnOff) balloons++;
                    Assert.That((lb.MaxBuffCount, lb.Stun, lb.StunAnimation), Is.EqualTo((la.MaxBuffCount, la.Stun, la.StunAnimation)), $"effect {id} level {lv} overlap and stun");
                    Assert.That((lb.ConfusionMove, lb.NoFly), Is.EqualTo((la.ConfusionMove, la.NoFly)), $"effect {id} level {lv} confusion and no-fly");
                    if (la.ConfusionMove != 0) confusions++;
                    if (la.NoFly != 0) noFlies++;
                    Assert.That((lb.SkillUseDisable, lb.SkillUseDisableIds), Is.EqualTo((la.SkillUseDisable, la.SkillUseDisableIds)), $"effect {id} level {lv} skill use disable");
                    if (la.SkillUseDisable != 0 || la.SkillUseDisableIds != null) silences++;
                    Assert.That(lb.ItemSlotDisable, Is.EqualTo(la.ItemSlotDisable), $"effect {id} level {lv} item slot disable");
                    if (la.ItemSlotDisable != 0) slotDisables++;
                    if (la.Stun != 0) stuns++;
                    if (la.MaxBuffCount != 1) overlaps++;
                    Assert.That(lb.TailEffect, Is.EqualTo(la.TailEffect), $"effect {id} level {lv} tail");
                    if (la.TailEffect != 0) tails++;
                    Assert.That(lb.CostumeSetId, Is.EqualTo(la.CostumeSetId), $"effect {id} level {lv} costume set");
                    Assert.That(lb.SkillSetId, Is.EqualTo(la.SkillSetId), $"effect {id} level {lv} skill set");
                    Assert.That((lb.Additionals, lb.Skills), Is.EqualTo((la.Additionals, la.Skills)), $"effect {id} level {lv} chain rows");
                    if (la.Additionals.Length + la.Skills.Length > 0) chains++;
                    Assert.That((lb.SpecialEffectType, lb.SpecialEffectProbability, lb.SpecialEffectValues), Is.EqualTo((la.SpecialEffectType, la.SpecialEffectProbability, la.SpecialEffectValues)), $"effect {id} level {lv} special effect");
                    Assert.That((lb.InvokeSkillId, lb.InvokeSkillGroupId, lb.InvokeEffectId, lb.InvokeEffectGroupId, lb.InvokeTypes, lb.InvokeValues, lb.InvokeRates),
                        Is.EqualTo((la.InvokeSkillId, la.InvokeSkillGroupId, la.InvokeEffectId, la.InvokeEffectGroupId, la.InvokeTypes, la.InvokeValues, la.InvokeRates)), $"effect {id} level {lv} invoke effect");
                    Assert.That(lb.SpecialAbilities, Is.EqualTo(la.SpecialAbilities), $"effect {id} level {lv} special abilities");
                    if (la.SpecialAbilities != null) specials++;
                    Assert.That((lb.StartEffect, lb.KeepEffect, lb.StopEffect, lb.InvokeEffect, lb.IgnoreOptimalHideStartEffect, lb.InvokeEvent),
                        Is.EqualTo((la.StartEffect, la.KeepEffect, la.StopEffect, la.InvokeEffect, la.IgnoreOptimalHideStartEffect, la.InvokeEvent)), $"effect {id} level {lv} motion effects");
                    Assert.That(lb.DotSoundMaterial, Is.EqualTo(la.DotSoundMaterial), $"effect {id} level {lv} dot sound material");
                    Assert.That(lb.HitImmuneBreak, Is.EqualTo(la.HitImmuneBreak), $"effect {id} level {lv} hit immune break");
                    if (la.HitImmuneBreak != 0) hitImmuneBreaks++;
                    Assert.That((lb.RecoveryHpValue, lb.RecoveryHpRate, lb.RecoverySpValue, lb.RecoverySpRate, lb.RecoveryEpValue, lb.RecoveryEpRate),
                        Is.EqualTo((la.RecoveryHpValue, la.RecoveryHpRate, la.RecoverySpValue, la.RecoverySpRate, la.RecoveryEpValue, la.RecoveryEpRate)), $"effect {id} level {lv} recovery");
                    Assert.That((lb.RecoveryShowUiText, lb.RecoveryRate, lb.RecoveryDisableCriticalRecovery, lb.IntervalTick, lb.DotCondition, lb.IsRecovery),
                        Is.EqualTo((la.RecoveryShowUiText, la.RecoveryRate, la.RecoveryDisableCriticalRecovery, la.IntervalTick, la.DotCondition, la.IsRecovery)), $"effect {id} level {lv} recovery flags");
                    Assert.That((lb.ShieldHpValue, lb.ShieldHpByTargetMaxHp, lb.ShieldUiType, lb.ShieldUiTypeValue),
                        Is.EqualTo((la.ShieldHpValue, la.ShieldHpByTargetMaxHp, la.ShieldUiType, la.ShieldUiTypeValue)), $"effect {id} level {lv} shield");
                    Assert.That(lb.AttackPossibleSkillIds, Is.EqualTo(la.AttackPossibleSkillIds), $"effect {id} level {lv} attack possible skills");
                    Assert.That(lb.FixedZRotation, Is.EqualTo(la.FixedZRotation), $"effect {id} level {lv} fixed z rotation");
                    if (la.FixedZRotation != 0) fixedZ++;
                    if (la.HasShieldGauge) shields++;
                    if (la.ShieldUiType != 0) shieldUis++;
                    if (la.DotSoundMaterial != 0) dotSounds++;
                    Assert.That(lb.OverlapKeep == null, Is.EqualTo(la.OverlapKeep == null), $"effect {id} level {lv} overlap keep");
                    if (la.OverlapKeep != null)
                    {
                        Assert.That((lb.OverlapKeep.Start, lb.OverlapKeep.Keep, lb.OverlapKeep.End), Is.EqualTo((la.OverlapKeep.Start, la.OverlapKeep.Keep, la.OverlapKeep.End)), $"effect {id} level {lv} overlap keep rows");
                        overlapKeeps++;
                    }
                    if (la.KeepEffect.Length > 0) keeps++;
                    foreach (var t in Tags)
                        Assert.That(cached.AdditionalDescription(id, lv, t), Is.EqualTo(xml.AdditionalDescription(id, lv, t)), $"effect {id} level {lv} {t}");
                }
            }
            TestContext.Progress.WriteLine($"additional cache: {ids.Count} ids, {levels} levels compared");
            Assert.That(specials, Is.GreaterThan(1000), "levels with special abilities");
            Assert.That(armors, Is.GreaterThan(0), "levels with super armor");
            Assert.That(balloons, Is.GreaterThan(50), "levels with an icon balloon");
            TestContext.Progress.WriteLine($"additional cache: {stuns} stun levels, {overlaps} levels with a max buff count other than 1");
            Assert.That(stuns, Is.GreaterThan(300), "levels with a stun");
            TestContext.Progress.WriteLine($"additional cache: {confusions} confusion levels, {noFlies} no-fly levels");
            Assert.That(confusions, Is.GreaterThan(0), "levels with confusionMove");
            Assert.That(noFlies, Is.GreaterThan(0), "levels with noFly");
            TestContext.Progress.WriteLine($"additional cache: {silences} skill use disable levels");
            Assert.That(silences, Is.GreaterThan(0), "levels with skillUseDisable or skillUseDisableIDs");
            TestContext.Progress.WriteLine($"additional cache: {slotDisables} item slot disable levels");
            Assert.That(slotDisables, Is.GreaterThan(0), "levels with itemSlotDisable");
            Assert.That(overlaps, Is.GreaterThan(0), "levels with a max buff count");
            Assert.That(tails, Is.GreaterThan(0), "levels with a tail");
            Assert.That(chains, Is.GreaterThan(0), "levels with an Additional or Skill chain row");
            TestContext.Progress.WriteLine($"additional cache: {keeps} levels with a keep effect, {overlapKeeps} with overlap keep effects");
            Assert.That(keeps, Is.GreaterThan(1000), "levels with a keep effect");
            TestContext.Progress.WriteLine($"additional cache: {dotSounds} levels with a dot sound material");
            TestContext.Progress.WriteLine($"additional cache: {fixedZ} levels with a fixed z rotation");
            Assert.That(fixedZ, Is.GreaterThan(0), "levels with a fixed z rotation");
            Assert.That(dotSounds, Is.GreaterThan(0), "levels with a dot sound material");
            Assert.That(hitImmuneBreaks, Is.GreaterThan(0), "levels with a hitImmuneBreak");
            TestContext.Progress.WriteLine($"additional cache: {category9} effects of category 9");
            Assert.That(category9, Is.GreaterThan(0), "effects of category 9 (an npc's effect on the target bar)");
            TestContext.Progress.WriteLine($"additional cache: {shields} shield levels");
            Assert.That(shields, Is.GreaterThan(0), "levels with a shield (hpValue or hpByTargetMaxHP)");
            TestContext.Progress.WriteLine($"additional cache: {shieldUis} shield levels with a uiType");
            Assert.That(shieldUis, Is.GreaterThan(0), "levels whose shield has a uiType (the lapenshard shield bar)");
        }
        finally
        {
            GameTables.AdditionalCacheOf = keep;
            if (File.Exists(path)) File.Delete(path);
            if (Directory.Exists(dir)) Directory.Delete(dir);
        }
    }

    /// <summary>Every public field and property of every effect and level comes back from the cache as the XML read it: the
    /// field list is the type's own, so a field added to the table without a cache write fails here.</summary>
    [Test]
    [GameData]
    public void EveryFieldComesBackFromTheCache()
    {
        var d = DataSets.Dir();
        var dir = Path.Combine(Path.GetTempPath(), "ms2-additional-fields-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, AdditionalCache.FileName("test"));
        var keep = GameTables.AdditionalCacheOf;
        try
        {
            using var packs = new PackSet(d);
            AdditionalCache.Build(packs, path);
            var xml = new GameTables(packs, "en");
            GameTables.AdditionalCacheOf = _ => path;
            var cached = new GameTables(packs, "en");
            var lost = new SortedDictionary<string, List<string>>();
            int effects = 0, levels = 0;
            foreach (var a in xml.Additional.LoadAll())
            {
                var b = cached.Additional.GetAdditional(a.Id);
                Assert.That(b, Is.Not.Null, $"effect {a.Id}");
                effects++;
                Assert.That(b.Levels.Count, Is.EqualTo(a.Levels.Count), $"effect {a.Id} level count");
                foreach (var diff in FieldCompare.Differences(a, b, nameof(AdditionalData.Levels)))
                    Note(lost, diff.Split(':')[0], $"{a.Id}:{diff}");
                for (int i = 0; i < a.Levels.Count; i++)     // by position: an effect can list one level number twice
                {
                    var la = a.Levels[i];
                    var lb = b.Levels[i];
                    levels++;
                    Assert.That(lb.Parent, Is.SameAs(b), $"effect {a.Id} level {la.Level} parent");
                    foreach (var diff in FieldCompare.Differences(la, lb, nameof(AdditionalLevelData.Parent)))
                        Note(lost, diff.Split(':')[0], $"{a.Id}/{la.Level}:{diff}");
                }
            }
            foreach (var (k, l) in lost) TestContext.Progress.WriteLine($"additional cache: {k} differs on {l.Count} entries, e.g. {string.Join(" | ", l.Take(3))}");
            TestContext.Progress.WriteLine($"additional cache: {effects} effects, {levels} levels, {FieldCompare.Names(typeof(AdditionalLevelData), nameof(AdditionalLevelData.Parent)).Count()} level members compared");
            Assert.That(lost.Keys, Is.Empty, "members the cache does not keep");
            Assert.That(levels, Is.GreaterThan(5000));
        }
        finally
        {
            GameTables.AdditionalCacheOf = keep;
            if (File.Exists(path)) File.Delete(path);
            if (Directory.Exists(dir)) Directory.Delete(dir);
        }
    }

    /// <summary>The buffs the game builds from the cached table behave as the ones from the XML: the voice pitch of a buff
    /// (AdditionalBuffList.SoundPitch, additionalcli_2.cpp:1083-1085) and whether it is an own continuous keep effect (the avatar
    /// in the character window, additionalcli_1.cpp:598-611) come out the same for every level of every effect.</summary>
    [Test]
    [GameData]
    public void BuffsFromTheCacheSoundAndKeepAsTheXmlOnes()
    {
        var d = DataSets.Dir();
        var dir = Path.Combine(Path.GetTempPath(), "ms2-additional-behave-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, AdditionalCache.FileName("test"));
        var keep = GameTables.AdditionalCacheOf;
        try
        {
            using var packs = new PackSet(d);
            AdditionalCache.Build(packs, path);
            var xml = new GameTables(packs, "en");
            GameTables.AdditionalCacheOf = _ => path;
            var cached = new GameTables(packs, "en");

            int pitched = 0, coolKeeps = 0, keeps = 0, own = 0;
            var wrong = new List<string>();
            foreach (var a in xml.Additional.LoadAll())
            {
                foreach (var la in a.Levels)
                {
                    var buffX = Own(xml, a.Id, la.Level);
                    var buffC = Own(cached, a.Id, la.Level);
                    if (buffX == null || buffC == null) { wrong.Add($"{a.Id}/{la.Level}: not added"); continue; }
                    var listX = buffX.Value.list; var listC = buffC.Value.list;
                    if (listX.SoundPitch != listC.SoundPitch) wrong.Add($"{a.Id}/{la.Level}: voice pitch {listX.SoundPitch} -> {listC.SoundPitch}");
                    if (listX.SoundPitch != 0) pitched++;
                    if (buffX.Value.buff.IsOwnContinuousKeepEffect != buffC.Value.buff.IsOwnContinuousKeepEffect)
                        wrong.Add($"{a.Id}/{la.Level}: own continuous keep effect {buffX.Value.buff.IsOwnContinuousKeepEffect} -> {buffC.Value.buff.IsOwnContinuousKeepEffect}");
                    if (buffX.Value.buff.IsOwnContinuousKeepEffect) own++;
                    if (!string.IsNullOrEmpty(la.KeepEffect)) { keeps++; if (la.CoolDownTime > 0f) coolKeeps++; }
                }
            }
            TestContext.Progress.WriteLine($"additional cache behaviour: {pitched} pitched levels, {keeps} keep effect levels ({coolKeeps} with a cool down), {own} own continuous");
            Assert.That(wrong, Is.Empty, string.Join("\n", wrong.Take(20)));
            Assert.That(pitched, Is.GreaterThan(0));
            Assert.That(coolKeeps, Is.GreaterThan(10));
            Assert.That(own, Is.GreaterThan(10));

            // the voice buff the data gives a pitch to is heard through the cached table
            var voice = Own(cached, 90000237, 1);
            Assert.That(voice, Is.Not.Null);
            Assert.That(voice.Value.list.SoundPitch, Is.Not.Zero);
        }
        finally
        {
            GameTables.AdditionalCacheOf = keep;
            if (File.Exists(path)) File.Delete(path);
            if (Directory.Exists(dir)) Directory.Delete(dir);
        }
    }

    /// <summary>One own, enabled buff of the table's level in a list (the level as the game reads it).</summary>
    static (AdditionalBuffList list, AdditionalBuff buff)? Own(GameTables t, uint id, ushort level)
    {
        var list = new AdditionalBuffList((i, l) => t.Additional.GetLevel(i, l));
        if (!list.Add(new Ms2.Net.Packets.BuffPacket(Ms2.Net.Packets.BuffPacket.Add, 5, 1, 5, 0, new Ms2.Net.Packets.BuffState(0, 1000, id, level, 1, 1), 0)))
            return null;
        var b = list.Find(1);
        return b == null ? null : (list, b);
    }

    static void Note(SortedDictionary<string, List<string>> lost, string member, string line)
    {
        if (!lost.TryGetValue(member, out var l)) lost[member] = l = new();
        l.Add(line);
    }

    [Test]
    [GameData]
    public void BadCacheFallsBackToTheXml()
    {
        var d = DataSets.Dir();
        var path = Path.Combine(Path.GetTempPath(), "ms2-additional-bad-" + Guid.NewGuid().ToString("N") + ".bin");
        var keep = GameTables.AdditionalCacheOf;
        try
        {
            File.WriteAllBytes(path, new byte[] { 0x4d, 0x32, 0x41, 0x44, 1, 0, 0, 0, 5 });     // the header, then cut short
            using var packs = new PackSet(d);
            var xml = new GameTables(packs, "en");
            GameTables.AdditionalCacheOf = _ => path;
            var t = new GameTables(packs, "en");
            Assert.That(t.Additional.GetLevel(10500111, 1)?.Icon, Does.EndWith("10500111_buff.png"));
            Assert.That(t.AdditionalDescription(10500111, 1, "name"), Is.Not.Empty.And.EqualTo(xml.AdditionalDescription(10500111, 1, "name")));
        }
        finally
        {
            GameTables.AdditionalCacheOf = keep;
            File.Delete(path);
        }
    }

    [Test]
    public void XmlKeyAndUiGeneratorKeyResolveLowercaseDataDir()
    {
        var root = Path.Combine(Path.GetTempPath(), "ms2-lower-keys-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "resource"));
            var xmlBytes = "lowercase-xml-pack"u8.ToArray();
            var gfxBytes = "lowercase-gfx-pack"u8.ToArray();
            File.WriteAllBytes(Path.Combine(root, "xml.m2d"), xmlBytes);
            File.WriteAllBytes(Path.Combine(root, "resource", "gfx.m2d"), gfxBytes);

            var xmlSha = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(xmlBytes)).ToLowerInvariant();
            var gfxSha = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(gfxBytes)).ToLowerInvariant();
            var xmlStamp = Path.Combine(root, "xml.stamp");
            var gfxStamp = Path.Combine(root, "gfx.stamp");

            Assert.That(AdditionalCache.XmlKey(root, xmlStamp, hash: true), Is.EqualTo(xmlSha[..16]));
            Assert.That(AdditionalCache.XmlKey(root, xmlStamp, hash: false), Is.EqualTo(xmlSha[..16]), "stamp hit without re-hashing");
            Assert.That(Ms2.UiGen.UiGenerator.Key(root, gfxStamp), Is.EqualTo(Ms2.UiGen.UiGenerator.KeyOf(gfxSha)));
            Assert.That(Ms2.UiGen.UiGenerator.Key(root, gfxStamp), Is.EqualTo(Ms2.UiGen.UiGenerator.KeyOf(gfxSha)), "stamp hit on repeat");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
