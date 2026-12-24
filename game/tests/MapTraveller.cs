using System;
using System.Collections.Generic;
using System.Linq;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.WorldMap;

namespace Ms2Godot.Tests;

/// <summary>A character for the world map's checks: most fields seen, half the stations found, quests, a party, bosses.</summary>
static class MapTraveller
{
    const int PlayerLevel = 45;

    public static List<WorldmapRanking> Ranks(WorldMapTable table) => table.WorldTiles(102).Take(12).Select((t, i) => new WorldmapRanking((int)t.FieldId, i, (ushort)(2 + i % 3))).ToList();

    static readonly int[] Bosses = { 23000001, 23000009, 23000012, 23000013, 23000017, 23000018, 23000019, 23000020, 23000024, 23000026, 23000029, 23000034, 23000035, 23000045, 23000047, 23000054, 23000057, 23000094, 23000099 };
    public static Worldmap Signs(WorldMapController map) => new(0, Bosses.Where(b => map.Meta.NpcFields.ContainsKey(b)).Select(b => (Npc: b, Field: map.Meta.NpcFields[b].FirstOrDefault(f => map.Table.FindTile((uint)f) != null && map.Table.FindField((uint)f) != null)))
        .Where(b => b.Field != 0).SelectMany(b => new[] { 3, 1, 2 }.Select(ch => new SpecialNpcInfo(b.Npc, (int)b.Field, (ushort)ch, 1_700_000_000, 1))).ToList(), null, Ranks(map.Table));

    public static void Dress(WorldMapController map, QuestTable quests)
    {
        var table = map.Table;
        var first = table.WorldTiles(102);
        map.VisitedFields = table.Worlds.Values.SelectMany(w => w).Where((_, i) => i % 3 != 0).Select(t => t.FieldId).Append((uint)map.FieldId).ToArray();
        map.HasPlayer = () => true;
        map.CurrentChannel = () => 2;
        map.ChannelLimit = _ => 20;
        map.FoundTaxis = map.Meta.TaxiStations.Keys.Where((_, i) => i % 2 == 0).Select(k => (uint)k).Append((uint)map.FieldId).ToHashSet();
        map.SelfCharacterId = () => 1;
        var book = new PartyBook();
        PartyInfoMember Member(long id, string name, uint map, int channel) =>
            new(false, new PartyUser { AccountId = id + 100, CharacterId = id, Name = name, CurrentMapId = (int)map, MapId = (int)map, Level = 30, Channel = (ushort)channel });
        book.Apply(new PartyInfo(false, 9, 1, new[] { Member(1, "Selfy", (uint)map.FieldId, 2), Member(2, "Alpha", (uint)map.FieldId, 2), Member(3, "Charly", first[20].FieldId, 5) }, false, 0), 1, false);
        map.Party = book;
        map.EventIcon = f => f == first[10].FieldId || f == first[22].FieldId ? new WorldmapEventIcon(f, f == first[10].FieldId ? "event" : "mushking", "s_world_WorldmapIcon_mushking_appear", 0, 0, 1) : null;
        map.TicketCount = tag => tag == CashCall.AirTaxiTag ? 3 : tag == CashCall.AdvancedAirTaxiTag ? 2 : 0;
        var state = QuestShotState.Played(quests, PlayerLevel);
        map.MissionState = state;
        if (map.Quests is WorldMapQuests q) q.State = state;
        map.OnCallback("onChangeWorld", new object[] { 102 });
        map.OnWorldmap(Signs(map));
    }
}
