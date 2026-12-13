using System.Xml.Linq;

namespace Ms2.Formats.World;

/// <summary>
/// The Design Lab's map (62900000), the room of the GameMaker instance type. The Design Lab is this project's own feature, not
/// the client's: the retail client shipped the Lua console dialog and the map's xblock but no opener, a fielddata row with no
/// environment (KMS table/fielddata.xml:12270 gives <c>&lt;fieldData id="62900000"/&gt;</c>), and a map name that is only the
/// untranslated marker "[F]UserGeneratedDungeon_01". The row of the data is never read here as it is: its feature
/// (UserGeneratedDungeon_01 = 99) is closed in every locale, so <see cref="FieldData"/> drops it. This class is the one named
/// override: an own row with the environment the GMS2 pack's map/62900000.xml carries, used only where the data gives the id no
/// usable row, and an own English map name used only where the string table gives it none.
/// </summary>
public static class DesignLabField
{
    /// <summary>The map id of the Design Lab (InstanceField 4100000, instanceType GameMaker).</summary>
    public const int MapId = 62900000;

    /// <summary>The xblock of the map (the pack's name is upper case; lookups by name ignore the case).</summary>
    public const string XBlock = "62900000_UGD";

    /// <summary>The instance type the server sends in the field enter for a Design Lab room (InstanceField.xml
    /// instanceType "GameMaker").</summary>
    public const byte GameMakerInstanceType = 5;

    /// <summary>The map name, our own English: the data's string row is only the marker "[F]UserGeneratedDungeon_01".</summary>
    public const string MapName = "Design Lab";

    /// <summary>Whether a field enter is the Design Lab: the instance type the server sends says so; only where no instance type is
    /// known (<paramref name="instanceType"/> null) the map id does.</summary>
    public static bool IsDesignLab(int mapId, int? instanceType) => instanceType is { } t ? t == GameMakerInstanceType : mapId == MapId;

    /// <summary>The own &lt;fieldData&gt; row: map/62900000.xml's environment (GMS2 Xml.m2d) without its feature and locale
    /// attributes, so it is available in every data set. Built fresh; the caller may keep it.</summary>
    public static XElement Row() =>
        new("fieldData", new XAttribute("id", MapId),
            new XElement("environment",
                new XElement("xblock", new XAttribute("name", XBlock)),
                new XElement("property",
                    new XAttribute("continentCode", 102), new XAttribute("regionCode", ""), new XAttribute("mapCategoryCode", ""),
                    new XAttribute("mapType", 3), new XAttribute("bigCity", 0), new XAttribute("revivalreturnid", 0),
                    new XAttribute("enterreturnid", 0), new XAttribute("useTimeEvent", 1), new XAttribute("homeReturnable", 0),
                    new XAttribute("deathPenalty", 0), new XAttribute("minimapInvisible", 1), new XAttribute("autoRevivalType", ""),
                    new XAttribute("autoRevivalTime", 0), new XAttribute("onlyDarkTomb", 0), new XAttribute("pkMode", 0),
                    new XAttribute("capacity", 100), new XAttribute("webFinder", 0), new XAttribute("checkFly", 1),
                    new XAttribute("checkClimb", 1), new XAttribute("limitMove", 0), new XAttribute("checkPartyObserve", 0),
                    new XAttribute("doNotRevivalHere", 0), new XAttribute("channelGroupID", 1), new XAttribute("enterAdminLevel", 0),
                    new XAttribute("cubeSkillIntervalTime", 0), new XAttribute("skillUseDisable", ""), new XAttribute("limitContent", 0),
                    new XAttribute("mapSearch", 0), new XAttribute("infinityMeratRevival", 1), new XAttribute("exploreType", 0),
                    new XAttribute("enterMinLevel", 0), new XAttribute("enterMaxLevel", 0)),
                new XElement("drop", new XAttribute("maplevel", ""), new XAttribute("dropRank", ""), new XAttribute("globalDropBoxID", "")),
                new XElement("indoor", new XAttribute("type", 1)),
                new XElement("optimize", new XAttribute("fastglow", 1), new XAttribute("fastshimmer", 1)),
                new XElement("cashCall",
                    new XAttribute("cashTaxiNotDeparture", 0), new XAttribute("cashTaxiNotDestination", 1),
                    new XAttribute("cashCallMedicProhibit", 0), new XAttribute("cashCallMarketProhibit", 0),
                    new XAttribute("RecallOtherUserProhibit", 1)),
                new XElement("fov", new XAttribute("value", 40)),
                new XElement("split", new XAttribute("globalSplit", 1)),
                new XElement("bgm", new XAttribute("id", 24), new XAttribute("param", 5), new XAttribute("value", 0)),
                new XElement("hdr", new XAttribute("threshold", "0.27"), new XAttribute("offset", 30), new XAttribute("middlegray", "0.51"),
                    new XAttribute("bloomscale", 2), new XAttribute("glowscale", "0.1")),
                new XElement("camera", new XAttribute("distance", 1100), new XAttribute("hangle", 45), new XAttribute("vangle", 30),
                    new XAttribute("zoomOutHeightOffset", 60), new XAttribute("zoomInHeightOffset", 95), new XAttribute("useFileSetting", "")),
                new XElement("shadow", new XAttribute("intensity", "0.3"), new XAttribute("simpleshadow", "0.5")),
                new XElement("ui",
                    new XAttribute("bgMask", ""), new XAttribute("vscroll", 1), new XAttribute("hscroll", 1), new XAttribute("useEffLight", 0),
                    new XAttribute("instancingGrid", 0), new XAttribute("fieldName", 0), new XAttribute("effectLOD", 1),
                    new XAttribute("mapEffectId", ""), new XAttribute("fallDamage", 1), new XAttribute("useEPSkill", 1),
                    new XAttribute("useRidee", 1), new XAttribute("usePet", 1), new XAttribute("globalNameTag", 0),
                    new XAttribute("useOptimalHide", 1), new XAttribute("showHitEffect", 1), new XAttribute("applyCameraOption", 1),
                    new XAttribute("cameraExtraDistance", 1000), new XAttribute("autoFindTaxiStation", 0))));

    /// <summary>The map name table with the Design Lab's name where the table has none (a marker row is already dropped by
    /// <see cref="GameStrings"/>): the rows when they have a name for it, else the same rows with ours added (a fresh table, as Table returns it).</summary>
    public static Dictionary<string, string> WithMapName(Dictionary<string, string> rows)
    {
        string key = MapId.ToString("D8", System.Globalization.CultureInfo.InvariantCulture);
        if (rows.TryGetValue(key, out var had) && !string.IsNullOrEmpty(had) && !IsMarker(had)) return rows;
        rows[key] = MapName;
        return rows;
    }

    static bool IsMarker(string text) => text.StartsWith("[F]", StringComparison.Ordinal);
}
