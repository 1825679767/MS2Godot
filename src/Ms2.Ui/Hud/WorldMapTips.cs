namespace Ms2.Ui.Hud;

/// <summary>What the marks of the world map explain themselves with: the tooltip's look and its members, as the tooltip layer takes them.</summary>
public static class WorldMapTips
{
    const string Plain = "export_common_tooltip_tooltipText"; public const string AirTaxi = "$s_worldmap_tooltip_airtaxi_icon";
    const int StayMs = 60000, DelayMs = 300, Above = 1;

    static Dictionary<string, object> Text(string look, string text) => text.Length == 0 ? null : new() { ["tooltip"] = look, ["text"] = text };
    static Dictionary<string, object> Lines(string look, string[] lines, string key = null, object more = null)
    {
        if (lines.Length == 0) return null;
        var o = new Dictionary<string, object> { ["tooltip"] = look, ["text"] = null, ["texts"] = lines };
        if (key != null) o[key] = more;
        return o;
    }

    /// <summary>A field's mark, null for one that has nothing to say; a boss's comes from the controller.</summary>
    public static Dictionary<string, object> Of(MapField f, MapMark mark, Func<string, string> translate)
    {
        var o = mark switch
        {
            MapMark.None => Text("WorldMapTooltip_MapTitle", f.Tooltip),
            MapMark.Party => Lines("WorldMapTooltip_Party", f.Party, "channels", f.PartyChannels),
            MapMark.Buddy => Lines("WorldMapTooltip_Friends", f.Buddies, "channels", f.BuddyChannels),
            MapMark.Portal => Lines("WorldMapTooltip_Event", f.Portals, "times", f.PortalTimes),
            MapMark.Quest => Lines("WorldMapTooltip_Quest", f.Quests, "levels", f.QuestLevels),
            MapMark.Taxi => new() { ["tooltip"] = "WorldMapTooltip_Taxi", ["text"] = f.TaxiTitle, ["taxicost"] = f.TaxiCost, ["taxidesc"] = f.TaxiText },
            MapMark.Self => Text("WorldMapTooltip_MyName", f.Self),
            MapMark.House => Text("WorldMapTooltip_MyHome", f.House),
            MapMark.Gate => Text(Plain, f.Gate),
            MapMark.Npc => Text(Plain, f.NpcTip),
            MapMark.Stars => Text(Plain, f.StarsTip),
            MapMark.Ranking => Text(Plain, f.RankingChannel),
            MapMark.AirTaxi => Text(Plain, translate?.Invoke(AirTaxi) ?? ""),
            _ => null,
        };
        if (o == null) return null;
        if (mark == MapMark.Quest) o["types"] = f.QuestKinds;
        o.TryAdd("offDelay", StayMs);
        (o["offsetX"], o["offsetY"], o["onDelay"], o["tooltipAlign"]) = (0, 0, DelayMs, Above);
        return o;
    }
}
