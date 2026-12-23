using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/damage_fonts.tscn): every damage text kind the client makes, on a user and on a monster
/// target, and every gem font of the data on a monster, built through <see cref="DamageText"/> as a hit or a gain builds
/// it. The client's factory loads CommonDamageFont.swf beside its own movie and finds every class by name
/// (DamageTextCommon.initImageText / initNumbers / loadDamageFont through getDefinitionByName), so each number must hold:
/// <list type="bullet">
/// <item>its glyphs (<see cref="DamageLook.Glyph"/> for every character, the Exp glyph before an exp gain's digits, the
/// Meso glyph after a meso gain's, the one Miss or Block glyph), each built from the movie of the data that defines its
/// class (uidamagetext, commondamagefont or the gem's uidamagefont_&lt;id&gt;);</item>
/// <item>its critical text when the ani has the slot: the gem's dmg_mc_monstercri_&lt;id&gt; when a movie has it, else the
/// plain one (getCriticalTxt).</item>
/// </list>
/// A gem class no movie of the data has (some gem Miss_ / Block_ / critical texts on GMS2) is left out as the client
/// leaves it (createDamageMovie adds nothing; getCriticalTxt falls back) and counted. The three movies' class names must
/// not overlap, so the lookup order cannot change what a name gives. A kind with no number array of its name (a monster's
/// recover or meso) builds nothing, as in the client. A damage text made after one is freed holds again every font the
/// freed one held (the saved font ids, gfxmoviedamage.cpp:314/:337). Quits with 0 when all hold, else 1.
/// </summary>
public partial class DamageFontsCheck : Node
{
    int frame, failures;
    readonly List<string> fails = new();

    void Fail(string what) { failures++; if (fails.Count < 40) fails.Add(what); }

    static HashSet<string> Classes(PackSet packs, string movie)
    {
        var e = packs.FindByFileName("Resource/Gfx", movie + ".gfx");
        return e == null ? new HashSet<string>(StringComparer.Ordinal)
            : Ms2.Swf.SwfMovie.Parse(packs.Read("Resource/Gfx", e)).SymbolClasses.Values.ToHashSet(StringComparer.Ordinal);
    }

    public override void _Process(double delta)
    {
        if (++frame != 2) return;
        var assets = new UiAssets(PackSet.Shared(Settings.DataDir));
        var packs = assets.Packs;
        var d = new DamageText(assets, Ms2.Ui.FeatureElements.Constants(packs), new Vector2(1280, 720));
        AddChild(d);
        var own = Classes(packs, "uidamagetext");
        var common = Classes(packs, "commondamagefont");
        if (own.Count == 0 || common.Count == 0) Fail($"movie classes: uidamagetext {own.Count}, commondamagefont {common.Count}");
        foreach (var c in own.Intersect(common)) Fail("class in both uidamagetext and commondamagefont: " + c);
        var ids = packs.List("Resource/Gfx").Select(n => System.IO.Path.GetFileNameWithoutExtension(n).ToLowerInvariant())
            .Where(k => k.StartsWith("uidamagefont_", StringComparison.Ordinal) && int.TryParse(k["uidamagefont_".Length..], out _))
            .Select(k => k["uidamagefont_".Length..]).Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal).ToList();
        var fontClasses = ids.ToDictionary(id => id, id => Classes(packs, "uidamagefont_" + id), StringComparer.Ordinal);
        foreach (var (id, set) in fontClasses)
            foreach (var c in set.Where(c => own.Contains(c) || common.Contains(c))) Fail($"uidamagefont_{id} class also in a shared movie: {c}");

        string Owner(string cls, string font)
        {
            if (font != null && fontClasses[font].Contains(cls)) return "uidamagefont_" + font;
            if (common.Contains(cls)) return "commondamagefont";
            return own.Contains(cls) ? "uidamagetext" : null;
        }

        int cases = 0, noArray = 0, glyphs = 0, critTexts = 0, gemAbsent = 0, gemCritOwn = 0;
        var byMovie = new SortedDictionary<string, int>(StringComparer.Ordinal);
        void Case(DamageLook look, string value, string grade, string what)
        {
            cases++;
            string font = look.Font;
            // what the DamageMovie and the ani must hold, as initImageText / initNumbers / loadDamageFont name them
            var want = new List<string>();
            bool isNumber = DamageLook.IsNumber(value);
            if (!isNumber) want.Add(look.Glyph(value == DamageTextNames.Miss ? DamageLook.MissKey : DamageLook.BlockKey));
            else
            {
                if (grade == DamageTextNames.Exp) want.Add(look.Glyph(DamageLook.ExpKey));
                foreach (char ch in value) if (DamageLook.GlyphIndex(ch) is int k and >= 0) want.Add(look.Glyph(k));
                if (grade == DamageTextNames.Meso) want.Add(look.Glyph(DamageLook.MesoKey));
            }
            string crit = null;
            if (look.Ani.HasCritText)
                crit = look.FontCritText != null && Owner(look.FontCritText, font) != null ? look.FontCritText : look.CritText;
            if (look.FontCritText != null && crit == look.FontCritText) gemCritOwn++;
            else if (look.FontCritText != null) gemAbsent++;
            var got = d.PartsForCheck(look, value, grade);
            if (look.Glyphs == null)
            {
                // no DamageTextCommon array of that name (MonsterRecover, MonsterMeso): getDamageNumberArray gives null and
                // the client's damageText makes no number
                noArray++;
                if (got != null) Fail($"{what}: built without a number array");
                return;
            }
            if (got == null) { Fail($"{what}: nothing built"); return; }
            var have = got.Select(p => (Movie: p[..p.IndexOf('/')], Class: p[(p.IndexOf('/') + 1)..])).ToList();
            foreach (var cls in want)
            {
                string owner = cls == null ? null : Owner(cls, font);
                if (owner == null)
                {
                    // the client's array has no such entry or its class is in no movie: the DamageMovie adds nothing
                    if (font != null && cls != null) { gemAbsent++; continue; }
                    Fail($"{what}: glyph {cls ?? "(none)"} is in no movie of the data");
                    continue;
                }
                int at = have.FindIndex(h => h.Class == cls);
                if (at < 0) { Fail($"{what}: glyph {cls} missing"); continue; }
                if (have[at].Movie != owner) Fail($"{what}: glyph {cls} from {have[at].Movie}, defined in {owner}");
                string key = owner.StartsWith("uidamagefont_", StringComparison.Ordinal) ? "gem font movies" : owner;
                byMovie[key] = byMovie.GetValueOrDefault(key) + 1;
                have.RemoveAt(at);
                glyphs++;
            }
            if (crit != null)
            {
                int at = have.FindIndex(h => h.Class == crit);
                if (at < 0) Fail($"{what}: critical text {crit} missing");
                else if (have[at].Movie != Owner(crit, font)) Fail($"{what}: critical text {crit} from {have[at].Movie}, defined in {Owner(crit, font)}");
                else critTexts++;
            }
        }

        const string digits = "1234567890";
        foreach (var target in new[] { DamageTextNames.User, DamageTextNames.Monster })
        {
            foreach (var myDamage in new[] { true, false })
            {
                string m = myDamage ? "mine" : "other";
                Case(DamageLook.For("", target, DamageTextNames.Normal, "", "", myDamage), digits, DamageTextNames.Normal, $"{target} normal {m}");
                Case(DamageLook.For("", target, DamageTextNames.Critical, "", "", myDamage), digits, DamageTextNames.Critical, $"{target} critical {m}");
                Case(DamageLook.For(DamageTextNames.Miss, target, DamageTextNames.Normal, "", "", myDamage), DamageTextNames.Miss, DamageTextNames.Normal, $"{target} miss {m}");
                Case(DamageLook.For(DamageTextNames.Block, target, DamageTextNames.Normal, "", "", myDamage), DamageTextNames.Block, DamageTextNames.Normal, $"{target} block {m}");
                Case(DamageLook.For("", target, DamageTextNames.Recover, "", "", myDamage), "+" + digits, DamageTextNames.Recover, $"{target} recover {m}");
            }
            // the gains (FUN_141912b20): no caster and not mine; the item always in the own containers
            Case(DamageLook.For("", target, DamageTextNames.Exp), digits, DamageTextNames.Exp, $"{target} exp gain");
            Case(DamageLook.For("", target, DamageTextNames.Meso), digits, DamageTextNames.Meso, $"{target} meso gain");
        }
        // the EXP glyph: in one data set its clip only names an image another movie exports (exp.png), and the number starts
        // after the glyph's width (preGradeText), so a clip without its image also moves the digits
        {
            string cls = DamageLook.For("", DamageTextNames.User, DamageTextNames.Exp).Glyph(DamageLook.ExpKey);
            var exp = new UiMovie(assets, "commondamagefont").BuildClass(cls);
            var shown = exp?.ContentRect();
            if (exp == null || !exp.Bounds.HasArea() || shown is not { } r || !r.HasArea()) Fail($"the EXP glyph {cls} draws nothing (bounds {exp?.Bounds}, shown {shown})");
            else if ((exp.Bounds.Size - r.Size).Length() > 1) Fail($"the EXP glyph's width {exp.Bounds.Size} is not what it draws {r.Size}");
            else GD.Print($"damage fonts: EXP glyph {exp.Bounds.Size}");
            exp?.Free();
        }
        foreach (var id in ids)
        {
            d.LoadDamageFont(int.Parse(id, System.Globalization.CultureInfo.InvariantCulture));
            if (!d.FontLoaded(int.Parse(id, System.Globalization.CultureInfo.InvariantCulture))) { Fail($"font {id} not loaded"); continue; }
            DamageLook Gem(string value, string grade) => DamageLook.For(value, DamageTextNames.Monster, grade, "", id, myDamage: true, gemLoaded: true);
            Case(Gem("", DamageTextNames.Normal), digits, DamageTextNames.Normal, $"gem {id} normal");
            Case(Gem("", DamageTextNames.Critical), digits, DamageTextNames.Critical, $"gem {id} critical");
            Case(Gem(DamageTextNames.Miss, DamageTextNames.Normal), DamageTextNames.Miss, DamageTextNames.Normal, $"gem {id} miss");
            Case(Gem(DamageTextNames.Block, DamageTextNames.Normal), DamageTextNames.Block, DamageTextNames.Normal, $"gem {id} block");
        }
        // GFxMovieDamage::vfunc_11 saves the held fonts' ids when the damage text goes (SaveLoadedFontIds) and the next
        // damage text movie's loadComplete loads them again (FUN_140b621a0): a new damage text holds every font the freed
        // one held, before any gem asks for it
        if (ids.Count > 0)
        {
            d.Free();
            var again = new DamageText(assets, Ms2.Ui.FeatureElements.Constants(packs), new Vector2(1280, 720));
            int reloaded = ids.Count(id => again.FontLoaded(int.Parse(id, System.Globalization.CultureInfo.InvariantCulture)));
            if (reloaded != ids.Count) Fail($"saved fonts: {reloaded} of {ids.Count} loaded again by the next damage text");
            else GD.Print($"damage fonts: the next damage text loads the {reloaded} saved fonts again");
            again.Free();
        }
        GD.Print($"damage fonts: {cases} numbers ({ids.Count} gem fonts, {noArray} with no number array), {glyphs} glyphs ("
            + string.Join(", ", byMovie.Select(kv => $"{kv.Key} {kv.Value}")) + $"), {critTexts} critical texts, "
            + $"{gemCritOwn} gem critical texts of their own, {gemAbsent} gem classes in no movie (left out as the client does)");
        foreach (var f in fails) GD.Print("damage fonts: FAIL " + f);
        GD.Print($"damage fonts: {(failures == 0 ? "ok" : "FAIL")}, {failures} failures");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }
}
