using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ms2.Formats.Cache;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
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
/// The ids are read once per install: one small file in the install's cache store, keyed by the archive, the features, the
/// locale and the code, so only the dictionary's items are read, and those not at a later start. The setup step writes it
/// (<see cref="BuildCache"/>).
/// </summary>
public static class BlackMarketItemIds
{
    public const string Piece = "blackmarketnames";

    /// <summary>The ids in the client's order, from the install's cache, else read from the item files (and cached). Empty for
    /// data without a file per item. Takes seconds the first time: not for the main thread.</summary>
    public static int[] Of(PackSet packs, ItemDataTable items)
    {
        var store = CacheStore.Of?.Invoke(packs);
        if (store == null) return Collect(packs, items);
        var ids = store.Get(Piece, Config(packs), Code,
            () => Collect(packs, items), Write, Read, (a, b) => a.AsSpan().SequenceEqual(b) ? null : "ids differ", out var outcome);
        CacheStore.Logged?.Invoke(outcome);
        return ids;
    }

    /// <summary>The setup step's part: writes the file of the ids when it is missing (true). Data with the client's own table has none.</summary>
    public static bool BuildCache(PackSet packs, CacheStore store) =>
        TablePath.Resolve(packs, "blackMarketSearchableItemID.xml") == null
        && store.Ensure(Piece, Config(packs), Code, () => Collect(packs, new ItemDataTable(packs)), Write);

    static string Config(PackSet packs) => LobbyFeatures.Stamp(packs) + "|" + LobbyFeatures.LocaleOf(packs);

    static string Code => CacheStore.Build(typeof(BlackMarketItemIds).Assembly, typeof(PerItemFiles).Assembly);

    internal static int[] Collect(PackSet packs, ItemDataTable items) =>
        !LobbyFeatures.IsEnabled(packs, "GameDictionary") ? Array.Empty<int>()
            : items.SweepPerItem(Dictionary(packs)).Where(Tradable).Select(d => d.Id).ToArray();

    /// <summary>The transfer type and tradable count test of @0x14034ad80.</summary>
    internal static bool Tradable(ItemData d) => d.TransferType is 0 or 6 || d.Gms2 is { TradableCount: >= 1 };

    /// <summary>gamedictionarymanager.cpp:52-128: the ids of itemwebfinder.xml's keys but those of value 0.</summary>
    internal static HashSet<int> Dictionary(PackSet packs)
    {
        var ids = new HashSet<int>();
        if (TablePath.Resolve(packs, "itemwebfinder.xml") is { } entry)
            foreach (var key in GameStrings.Parse(packs.Read("Xml", entry))?.Root?.Elements("key") ?? Array.Empty<System.Xml.Linq.XElement>())
                if (ItemData.Atoi((string)key.Attribute("value") ?? "") != 0) ids.Add(ItemData.Atoi((string)key.Attribute("id") ?? ""));
        return ids;
    }

    internal static byte[] Write(int[] ids)
    {
        var b = new byte[ids.Length * 4];
        for (int i = 0; i < ids.Length; i++) BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(i * 4), ids[i]);
        return b;
    }

    internal static int[] Read(byte[] b)
    {
        if (b.Length % 4 != 0) throw new InvalidDataException("a list of ids of " + b.Length + " bytes");
        var ids = new int[b.Length / 4];
        for (int i = 0; i < ids.Length; i++) ids[i] = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(i * 4));
        return ids;
    }
}
