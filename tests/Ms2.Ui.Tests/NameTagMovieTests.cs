using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Verifies the client's uinametag.gfx NameTag AS3 movie layout directly on each data set (KMS and GMS2):
/// m_symbol sits at x = -21 and y = -66 without a guild line, y = -88 with a guild line, while m_bgSkin stays at y = -50
/// across setting/changing/clearing skins, titles, and guild names.
/// </summary>
[DataFixture]
public class NameTagMovieTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static void Packs()
    {
        if (packs != null) return;
        packs = TestData.Packs(DataSets.Dir());
        src = TestData.Movies(packs);
    }

    static (Runtime Rt, Player Player, AsDisplayObject Tag) OpenTag()
    {
        Packs();
        var (rt, p) = src.Open("uinametag", r => r.Budget = 20_000_000);
        p.StageW = 1920; p.StageH = 1200;
        p.External = (_, _) => null;
        Assert.That(p.Start(), Is.True, "uinametag Start");
        for (int i = 0; i < 5; i++) p.Tick();
        var dlg = p.FindOwner("createEntity");
        Assert.That(dlg, Is.Not.Null, "missing createEntity owner in uinametag");
        var entity = p.Call(dlg, "createEntity", 1.0, "NameTag", false);
        Assert.That(entity, Is.InstanceOf<AsDisplayObject>(), "createEntity(NameTag) failed: " + string.Join("; ", rt.Errors));
        p.Tick();
        return (rt, p, (AsDisplayObject)entity);
    }

    static AsObject Data(Player p, string name, string guild, string symbol, string skin, bool visName = true, bool visSym = true)
    {
        return symbol != null
            ? p.NewObject(
                ("name", name),
                ("guild", guild),
                ("symbol", symbol),
                ("skin", skin),
                ("visibleName", visName),
                ("visibleSymbol", visSym),
                ("fontSize", 18u),
                ("fontColor", 0xffcf1bu))
            : p.NewObject(
                ("name", name),
                ("guild", guild),
                ("skin", skin),
                ("visibleName", visName),
                ("visibleSymbol", visSym),
                ("fontSize", 18u),
                ("fontColor", 0xffcf1bu));
    }

    static double Prop(Runtime rt, AsDisplayObject parent, string child, string prop)
    {
        var c = rt.GetProperty(parent, Name.Public(child));
        Assert.That(c, Is.Not.Null, $"missing child {child}");
        return Rt.ToNumber(rt.GetProperty(c, Name.Public(prop)));
    }

    [Test]
    [GameData]
    public void ClientMoviePlacesSymbolAtMinus66WithoutGuildAndMinus88WithGuildAcrossSkinAndTitleChanges()
    {
        var (rt, p, tag) = OpenTag();
        var symTable = GameTables.Shared(packs, "en").NametagSymbols;
        var sample = new NametagSymbols.Player(50, 10, 0, Array.Empty<uint>(), 0);
        string icon = null;
        foreach (var id in symTable.Ids)
        {
            if (symTable.Get(id) is { Condition: not NametagSymbols.Condition.Enchant })
            {
                var ic = symTable.Icon(id, sample, 2000);
                if (!string.IsNullOrEmpty(ic)) { icon = ic; break; }
            }
        }
        Assert.That(icon, Is.Not.Null.And.Not.Empty);

        var libEntry = packs.List("Resource/Gfx")
            .First(e => Path.GetFileNameWithoutExtension(e).Equals("commonnametag", StringComparison.OrdinalIgnoreCase));
        var lib = Ms2.Swf.SwfMovie.Parse(packs.Read("Resource/Gfx", libEntry));
        var skins = lib.Exports.Values.Concat(lib.SymbolClasses.Values)
            .Where(c => c.StartsWith("nametag_bg_")).Select(c => c.Substring(11)).Distinct().OrderBy(c => c).ToList();
        Assert.That(skins.Count, Is.GreaterThanOrEqualTo(2));

        // No guild + skin: m_symbol.y = -66, m_bgSkin.y = -50
        p.Call(tag, "setData", Data(p, "Hero", "", icon, skins[0]));
        Assert.That(Prop(rt, tag, "m_symbol", "x"), Is.EqualTo(-21).Within(0.01));
        Assert.That(Prop(rt, tag, "m_symbol", "y"), Is.EqualTo(-66).Within(0.01));
        Assert.That(Prop(rt, tag, "m_bgSkin", "y"), Is.EqualTo(-50).Within(0.01));
        Assert.That(Prop(rt, tag, "m_name", "y"), Is.EqualTo(-30).Within(0.01));
        Assert.That(Prop(rt, tag, "m_guild", "y"), Is.EqualTo(-45.25).Within(0.01));

        // With title + switched skin, still no guild: m_symbol.y stays -66
        p.Call(tag, "setData", Data(p, "Champion Hero", "", icon, skins[1]));
        Assert.That(Prop(rt, tag, "m_symbol", "y"), Is.EqualTo(-66).Within(0.01));
        Assert.That(Prop(rt, tag, "m_bgSkin", "y"), Is.EqualTo(-50).Within(0.01));

        // With guild + skin: m_symbol.y = -88
        p.Call(tag, "setData", Data(p, "Champion Hero", "<Guild>", icon, skins[0]));
        Assert.That(Prop(rt, tag, "m_symbol", "y"), Is.EqualTo(-88).Within(0.01));
        Assert.That(Prop(rt, tag, "m_bgSkin", "y"), Is.EqualTo(-50).Within(0.01));

        // Guild cleared with skin still active: m_symbol.y returns to -66
        p.Call(tag, "setData", Data(p, "Hero", "", icon, skins[0]));
        Assert.That(Prop(rt, tag, "m_symbol", "y"), Is.EqualTo(-66).Within(0.01));

        // Skin cleared with no guild: m_symbol.y stays -66
        p.Call(tag, "setData", Data(p, "Hero", "", icon, ""));
        Assert.That(Prop(rt, tag, "m_symbol", "y"), Is.EqualTo(-66).Within(0.01));
        Assert.That(rt.Errors, Is.Empty);
    }
}
