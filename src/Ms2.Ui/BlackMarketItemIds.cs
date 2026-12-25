using System;
using System.Collections.Generic;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Ui.Items;

namespace Ms2.Ui;

/// <summary>
/// The items whose names the global client offers in the black market's search. It has no blackMarketSearchableItemID table:
/// every item file it loads ends in the function @0x14034ad80 (x64, build 20_02), and its start loads all of them on a thread
/// (@0x14099b770: every *.xml under Data/xml/Item, folder by folder). An item's name goes into the map when
///  - the item is in the game dictionary (the property's flag at +0x24, written by @0x140349950 from
///    GameDictionaryManager::Get(kItem, id), only with the feature GameDictionary): a key of Table/itemwebfinder.xml whose value
///    is not 0;
///  - its transfer type is 0 or 6 (@0x1403507d0), or its tradable count is 1 or more, both in the form the features
///    GlobalTransferType and GlobalTransferTypeNA pick;
///  - string table 1 names it (<see cref="BlackMarketSearchable"/> does this part: the names are the language's).
/// The map takes the later id of two items of one name, so the files' order counts: the archive's file search (FindFiles
/// @0x1402aef70) walks a std::map of its entries keyed by their paths, the byte order of the paths. An item something asks
/// for before the client's thread reaches its file is named at that moment and passed over after (LoadItemData), so between two
/// items of one name the client's answer may differ from start to start; the order of the files is the one kept here.
/// Only the dictionary's items are read here, side by side, when the search is first asked for.
/// </summary>
public static class BlackMarketItemIds
{
    /// <summary>The ids in the client's order. Empty for data without a file per item. Reads thousands of small files: not for
    /// the main thread.</summary>
    public static int[] Collect(PackSet packs, ItemDataTable items) =>
        LobbyFeatures.IsEnabled(packs, "GameDictionary") ? items.SweepPerItem(Dictionary(packs), Tradable) : Array.Empty<int>();

    /// <summary>The transfer type and tradable count test of @0x14034ad80.</summary>
    internal static bool Tradable(ItemData d) => d.TransferType is 0 or 6 || d.Gms2 is { TradableCount: >= 1 };

    /// <summary>gamedictionarymanager.cpp:52-128: the ids of itemwebfinder.xml's keys but those of value 0.</summary>
    internal static HashSet<int> Dictionary(PackSet packs)
    {
        var ids = new HashSet<int>();
        if (TablePath.Resolve(packs, "itemwebfinder.xml") is { } entry)
        {
            using var table = TableXml.Read(packs, "Xml", entry);
            foreach (var key in table.Root.Elements("key"))
                if (ItemData.Atoi(key["value"] ?? "") != 0) ids.Add(ItemData.Atoi(key["id"] ?? ""));
        }
        return ids;
    }
}
