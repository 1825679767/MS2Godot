using System.Text;
using System.Xml.Linq;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;
using static Ms2.Net.Tests.SkillSequenceSweepTests;

namespace Ms2.Net.Tests;

/// <summary>
/// Every skill whose &lt;ui&gt; shows the casting bar (showCastingBar, skilloverlapcompare.cpp:830-834), over every level's
/// motions on both PC bodies: the own skill state times the bar from the motion's sequence keys (StateSkill::FUN_1417f2150,
/// stateskill.cpp:2411, <see cref="SkillCastingBar.Times"/>) and starts it with the skill's paramCastingBar
/// (StartCastingBar :2476, FUN_1418e0ad0). Checked: the skills the table reads with the flag are those of the xml files, each
/// one's param parsed whole; every level shows a bar on its first motion with the sequence (a later motion of the same cast
/// shows none, m_nCastId); the bar started from it runs the timed duration with the param's caption, colour and frame,
/// and the first attack's stop (FireCurrentAttack's StopCastingBar :2267) ends it. MS2_SKILLCASTBAR_OUT names a file the
/// rows are written to.
/// </summary>
[NonParallelizable]
[DataFixture]
public class SkillCastingBarSweepTests
{
    [Test] [GameData("kms")]
    public void KmsCastingBarSkills()
    {
        DataSets.IgnoreWhenKmsSlotHoldsGms2Data("the KMS pins (10900263: 48 loops of 0.05 s)");
        Sweep("MS2_DATA", 20);
    }
    [Test] [GameData("gms2")] public void Gms2CastingBarSkills() => Sweep("MS2_GMS2_DATA", 20);

    /// <summary>The ids of the skill xml whose &lt;ui&gt; has showCastingBar set, with the paramCastingBar text.</summary>
    static Dictionary<uint, string> RawRows(PackSet packs)
    {
        var rows = new Dictionary<uint, string>();
        // the entries Ms2.Formats.World.SkillTable reads: skilldata/*.xml, else the per-skill files
        var entries = packs.List("Xml").Where(n => n.StartsWith("skilldata/", StringComparison.OrdinalIgnoreCase)
            && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).ToList();
        if (entries.Count == 0) entries = packs.List("Xml").Where(n => Ms2.Formats.World.SkillTable.PerSkillId(n) != null).ToList();
        foreach (var entry in entries)
        {
            string text = PackXml.Text(packs.Read("Xml", entry));
            if (!text.Contains("showCastingBar", StringComparison.Ordinal)) continue;
            var doc = XDocument.Parse(text);
            string fileId = Ms2.Formats.World.SkillTable.PerSkillId(entry);
            foreach (var ui in doc.Descendants("ui"))
            {
                var v = (string)ui.Attribute("showCastingBar");
                if (v == null || v.Trim() == "0" || v.Trim() == "") continue;
                string id = fileId ?? (string)ui.Ancestors("skill").FirstOrDefault()?.Attribute("id");
                rows[uint.Parse(id)] = (string)ui.Attribute("paramCastingBar") ?? "";
            }
        }
        return rows;
    }

    /// <summary>Rows checked by hand from the sequences' keys (the out file's key columns): casting_start 0.01 to casting_end
    /// 0.42 plus 5 loops of 0.1 s, less 100 ms; no start key, so the whole 1 s sequence plus a 0.1 s loop at speed 0.9 (the
    /// end key not read); 0.13 plus 48 (KMS) or 60 (GMS2) loops of 0.05 s; 0.63 plus 8 loops of 0.5 s, truncated in float.</summary>
    static readonly Dictionary<(string, uint, string), (int, int)> pins = new()
    {
        [("MS2_DATA", 10500141, "male")] = (10, 810),
        [("MS2_DATA", 10300212, "male")] = (0, 1122),
        [("MS2_DATA", 10900263, "male")] = (10, 2420),
        [("MS2_GMS2_DATA", 10900263, "male")] = (10, 3020),
        [("MS2_DATA", 11100314, "male")] = (10, 4519),
    };

    static void Sweep(string variable, int atLeast)
    {
        string data = DataDir(variable);
        var spec = new NifSpec(NifXml());
        using var packs = new PackSet(data);
        var tables = Ms2.Ui.GameTables.Shared(packs, "en");
        // GetStringCommonByKey (FUN_1418e0ad0's text, StartCastingBar's caption): the data's common strings
        var common = new Ms2.Formats.World.GameStrings(packs, "en").Common();
        var raw = RawRows(packs);
        var bodies = Bodies.ToDictionary(b => b, b => new BodyKfs(packs, spec, b));
        var bad = new List<string>();
        var log = new StringBuilder();
        int levels = 0, bars = 0, pinned = 0;
        Assert.That(raw.Count, Is.GreaterThanOrEqualTo(atLeast), "the data has casting bar skills");
        Assert.That(common("s_action_skill_cating_progress"), Is.Not.Empty, "StartCastingBar's caption string");
        foreach (var (id, rawParam) in raw.OrderBy(p => p.Key))
        {
            var skill = tables.Skills.Skills.GetSkillData(id);
            if (skill == null) { bad.Add($"{id}: not in the table"); continue; }
            if (!skill.ShowCastingBar) { bad.Add($"{id}: showCastingBar not read"); continue; }
            int rawValues = rawParam.Length == 0 ? 0 : XElement.Parse(rawParam).Attributes().Count();
            if ((skill.ParamCastingBar?.Count ?? 0) != rawValues) bad.Add($"{id}: param {skill.ParamCastingBar?.Count ?? 0} values, xml {rawValues}");
            var seen = new HashSet<string>();
            foreach (var level in skill.Levels.OrderBy(l => l.Level))
            {
                if (!level.HasSequenceName) continue;
                string sig = string.Join("|", level.Motions.Select(m => $"{m.SequenceName}/{m.SequenceSpeed}/{m.LoopCount}/{m.MoveType}"));
                if (!seen.Add(sig)) continue;
                levels++;
                foreach (var (body, kfs) in bodies)
                {
                    // the cast's motions in turn, as the state enters each: the bar of the first motion that times one
                    long clock = 0;
                    var bar = new CastingBarController { NowMs = () => clock };
                    var cb = new SkillCastingBar();
                    int shownAt = -1, shownMs = 0, startMs = 0;
                    CastingParam shown = null;
                    string keys = "";
                    for (int mi = 0; mi < level.Motions.Count; mi++)
                    {
                        var m = level.Motions[mi];
                        var kf = string.IsNullOrEmpty(m.SequenceName) || !kfs.Has(m.SequenceName) ? null : kfs.Get(m.SequenceName);
                        float speed = Ms2.Net.Replay.AttackSpeedRate.Motion(100, m.SequenceSpeed, m.MoveType);
                        long now = 1000 + mi * 100000L;
                        cb.Stop(bar, false);   // the state's exit before the next motion's enter
                        cb.Activated(bar, 77, skill, kf != null, now, speed, m.LoopCount, k => kf == null ? -1f : Key(kf, k), (float)(kf?.Duration ?? 0));
                        if (cb.CastDuration == 0) continue;
                        startMs = (int)(cb.CastEnd - now);
                        shownMs = cb.CastDuration;
                        if (cb.Due(cb.CastEnd)) bad.Add($"{id} lv{level.Level} {body}: due at its own tick");
                        clock = cb.CastEnd + 1;
                        if (!cb.Due(clock)) { bad.Add($"{id} lv{level.Level} {body}: not due after its tick"); break; }
                        cb.Start(bar, skill, 77, "caption", k => "common:" + k);
                        if (!ReferenceEquals(bar.Listener, cb) || !bar.IsCasting) bad.Add($"{id} lv{level.Level} {body}: the bar did not start");
                        shown = SkillCastingBar.Param(shownMs, "caption", skill.ParamCastingBar, common);
                        shownAt = mi;
                        keys = $"{m.SequenceName} x{speed} loops {m.LoopCount} len {kf.Duration:0.####} cs {Key(kf, "casting_start"):0.####} ce {Key(kf, "casting_end"):0.####}"
                            + $" sa {Key(kf, "startAutoChangeSkill"):0.####} ea {Key(kf, "endAutoChangeSkill"):0.####} ls {Key(kf, "loopstart"):0.####} le {Key(kf, "loopend"):0.####}";
                        // the bar runs its duration, then FireCurrentAttack's stop ends it
                        clock += shownMs - 1;
                        if (!bar.IsCasting) bad.Add($"{id} lv{level.Level} {body}: the bar ended before its duration");
                        cb.Stop(bar, false);
                        if (bar.Listener != null || bar.IsCasting) bad.Add($"{id} lv{level.Level} {body}: the stop left the bar running");
                    }
                    if (shownAt < 0) { bad.Add($"{id} lv{level.Level} {body}: no motion shows the bar ({sig})"); continue; }
                    bars++;
                    // a param text is a common string key the data has (an empty caption otherwise)
                    if (skill.ParamCastingBar is { } pv && pv.TryGetValue("text", out var t) && t.Length != 0
                        && (string.IsNullOrEmpty(shown.Text) || shown.Text != common(t)))
                        bad.Add($"{id} lv{level.Level} {body}: caption key {t} gives '{shown.Text}'");
                    log.AppendLine($"{id}\tlv{level.Level}\t{body}\tmotion {shownAt}\tstart {startMs}\tduration {shownMs}\t{shown.Str18}/{shown.Str20}/{shown.Start}/{shown.N10}\t{shown.Text}\t{keys}");
                    if (pins.TryGetValue((variable, id, body), out var pin) && ++pinned > 0 && (startMs, shownMs) != pin)
                        bad.Add($"{id} lv{level.Level} {body}: start {startMs} duration {shownMs}, pinned {pin}");
                }
            }
        }
        // the table reads no skill with the flag that the xml lacks
        foreach (var s in tables.Skills.Skills.Values.Where(s => s.ShowCastingBar && !raw.ContainsKey(s.Id)))
            bad.Add($"{s.Id}: flag read, not in the xml");
        log.Insert(0, $"{variable}: {raw.Count} skills, {levels} levels, {bars} bars\n");
        foreach (var b in bad) log.AppendLine("BAD " + b);
        var outPath = Environment.GetEnvironmentVariable("MS2_SKILLCASTBAR_OUT");
        if (!string.IsNullOrEmpty(outPath)) File.AppendAllText(outPath, log.ToString());
        TestContext.Progress.WriteLine($"{variable}: {raw.Count} skills, {levels} levels, {bars} bars, {bad.Count} bad");
        Assert.That(levels, Is.GreaterThan(atLeast), "levels were swept");
        Assert.That(pinned, Is.EqualTo(pins.Keys.Count(k => k.Item1 == variable)), "every pinned row was swept");
        Assert.That(bad.Take(40), Is.Empty);
    }
}
