using Ms2.Avm2;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The whisper notice dialog (uiwhispernotifydialog, UI id 0x4e5e) over the real movies: the rows its calls add to the
/// movie's list, the whisper cooldown, the gift row and the boss notice row. No language's strings are compared.</summary>
public partial class HudTests
{
    /// <summary>The dialog class's private fields, read in their own namespace.</summary>
    static object WhisperField(UiHost h, string local)
    {
        var e = (AsObject)h.Entity;
        for (var k = e.Class; k != null; k = k.Super)
            foreach (var b in k.InstanceTraits.All)
                if (b.Local == local && b.Kind == BindingKind.Slot) return h.RT.GetProperty(e, new Name(local, new[] { b.Ns }));
        return null;
    }

    static List<object> WhisperRows(UiHost h) => ((AsArray)WhisperField(h, "m_whispers")).Items.ToList();

    [Test]
    [GameData]
    public void TheWhisperNoticeTakesTheConstantsAndKeepsASendersCooldown()
    {
        var m = Model();
        m.HasLocalPlayer = true;
        long now = 1000;
        var c = new WhisperNotifyController { Ticks = () => now, ProfileImage = (id, pic) => "img" + id + pic };
        var h = Load(c, m);
        // OnLoadInit: init(WisperMaxCount, WisperDurationTime)
        Assert.That((c.LastCall, Rt.ToNumber(WhisperField(h, "m_whisperMaxCnt")), Rt.ToNumber(WhisperField(h, "m_whisperDuration"))),
            Is.EqualTo(("init", (double)m.Tables.WisperMaxCount, (double)m.Tables.WisperDurationTime)));
        Assert.That(c.AlwaysOn, Is.True);

        c.AddWhisper(7, "hi", "pic");
        Assert.That(c.LastArgs, Is.EqualTo(new object[] { "7", "img7pic", "hi" }));
        Assert.That(WhisperRows(h).Select(r => h.Get(r, "key")), Is.EqualTo(new object[] { "7" }));
        c.AddWhisper(7, "again", "pic");
        Assert.That(WhisperRows(h), Has.Count.EqualTo(1), "the same sender within WisperIgnoreTime: nothing");
        c.AddWhisper(8, "other", "");
        Assert.That(WhisperRows(h), Has.Count.EqualTo(2), "another sender shows");
        now += m.Tables.WisperIgnoreTime + 1;
        c.AddWhisper(7, "later", "pic");
        Assert.That(c.LastArgs[2], Is.EqualTo("later"), "past the cooldown the sender shows again");

        c.OnProfileImage(7, "a/b/c/d/e");
        Assert.That((c.LastCall, c.LastArgs[0]), Is.EqualTo(("updateProfileImage", "7")));
    }

    [Test]
    [GameData]
    public void TheWhisperNoticeShowsAGiftAndTheBossNotice()
    {
        var m = Model();
        m.HasLocalPlayer = true;
        var c = new WhisperNotifyController();
        var h = Load(c, m);
        var data = m.Tables.Items.Get(20300327);
        Assume.That(data, Is.Not.Null, "20300327 is an item in this data");
        int before = WhisperRows(h).Count;
        c.OnGift("sender", 20300327, 1, 3);
        Assert.That(c.LastCall, Is.EqualTo("addGiftItem"));
        var slot = (AsObject)c.LastArgs[0];
        Assert.That((h.Get(slot, "iconPath"), h.Get(slot, "itemGrade")), Is.EqualTo((data.IconPath, 1)));
        Assert.That(h.Get(slot, "itemCount"), data.SlotMax > 1 ? Is.EqualTo(Math.Min(3, (int)data.SlotMax).ToString()) : Is.Null.Or.EqualTo(Undefined.Value));
        Assert.That((string)c.LastArgs[1], Does.Contain("sender"));
        Assert.That(WhisperRows(h), Has.Count.EqualTo(before + 1));
        Assume.That(m.Tables.Items.Get(1999999999), Is.Null);
        c.OnGift("sender", 1999999999, 1, 1);
        Assert.That(WhisperRows(h), Has.Count.EqualTo(before + 1), "an unknown item: nothing");

        var w = new SystemWhisperNotice
        {
            Loaded = () => c.Loaded, NpcDisplayName = id => "n", Portrait = id => "portrait", Common = _ => "{0}",
            AddSystemWhisper = c.AddSystemWhisper,
        };
        w.Add(11000001, 0, 0, 0);
        Assert.That((c.LastCall, c.LastArgs[0], c.LastArgs[1]), Is.EqualTo(("addSystemWhisper", "11000001", "portrait")));
        Assert.That(h.Get(WhisperRows(h)[^1], "key"), Is.EqualTo("11000001"));
    }

    /// <summary>AddGiftItem (@0x141b52210) sets the UGC tag on every gift slot (SetUgcTag, no condition), 0 for a plain item.</summary>
    [Test]
    [GameData]
    public void TheWhisperNoticeGiftSlotAlwaysHasTheUgcTag()
    {
        var m = Model();
        m.HasLocalPlayer = true;
        var c = new WhisperNotifyController();
        var h = Load(c, m);
        Assume.That(m.Tables.Items.Get(20300327), Is.Not.Null, "20300327 is an item in this data");
        c.OnGift("sender", 20300327, 1, 1);
        var slot = (AsObject)c.LastArgs[0];
        Assert.That(h.Get(slot, "ugctag"), Is.EqualTo(0));
    }

    /// <summary>The gift mail (scenestategame.cpp:11636-11654): a custom score gift shows the gift's title and the
    /// instrument category icon of the gift's path read as a number (GetCategoryIconById(FUN_140718170(path)));
    /// a designed item gift shows the gift's title for an item path (GetUgcItemName with m_n30 = 1), the UGC tag of its type and the
    /// look's local icon path (CItem::GetIconPath, item.cpp:2323), empty when the url has no icon file.</summary>
    [Test]
    [GameData]
    public void TheWhisperNoticeGiftNamesACustomScoreAndADesignedItem()
    {
        var m = Model();
        m.HasLocalPlayer = true;
        var c = new WhisperNotifyController();
        var h = Load(c, m);
        var t = m.Tables;
        var ids = ItemFunctionSweepTests.ItemIds(packs);

        int score = ids.FirstOrDefault(i => t.Items.Get(i) is { IsScoreItem: true, CustomNote: true });
        var category = t.Instruments?.FindCategory(1);
        Assume.That(score != 0 && category is { Icon.Length: > 0 }, "a custom score item and instrument category 1 in this data");
        c.OnGift("sender", score, 1, 1, "1", "Song Title");
        var slot = (AsObject)c.LastArgs[0];
        Assert.That(h.Get(slot, "iconPath"), Is.EqualTo(category.Value.Icon), "GetCategoryIconById");
        Assert.That((string)c.LastArgs[1], Does.Contain("Song Title"), "FUN_140529500 title");

        int ugc = ids.FirstOrDefault(i => t.Items.Get(i) is { } d && (d.HasCubeTextureMesh || d.IsUgcType));
        Assume.That(ugc, Is.Not.Zero, "a designed item in this data");
        c.OnGift("sender", ugc, 1, 1, $"item/ms2/01/{ugc}/9001.m2u", "Design Icon");
        Assert.That(h.Get((AsObject)c.LastArgs[0], "iconPath"), Is.EqualTo($"./Custom/Download/Icon/ms201_{ugc}_9001.png"),
            "CItem::GetIconPath (item.cpp:2323): the look's local path, GetDownloadFilePath(0xc9) of the item url (ugcimagepath.cpp:333)");
        c.OnGift("sender", ugc, 1, 1, $"blueprint/ms2/01/{ugc}/9002.png", "Blueprint Design");
        Assert.That(h.Get((AsObject)c.LastArgs[0], "iconPath"), Is.EqualTo($"./Custom/Download/Blueprint/ms201_{ugc}_9002_icon.png"),
            "a blueprint url: GetLookLocalPath gives GetDownloadFilePath(0xd1) (ugcdef.cpp:1508), the url's _icon.png key (FUN_141027a20, ugcimagepath.cpp:223) in the blueprint folder (:362)");
        c.OnGift("sender", ugc, 1, 1, "item/ugc/abc.png", "My Design");
        slot = (AsObject)c.LastArgs[0];
        Assert.That(h.Get(slot, "iconPath"), Is.EqualTo(""),
            "an item url with no .m2u has no icon key (FUN_141027880): the client's path is the icon folder with no file name, nothing drawn");
        int tag = t.Items.Get(ugc).Type == 1 ? 1 : t.Items.Get(ugc).Type is 6 or 0x16 ? 2 : t.Items.Get(ugc).Type == 9 ? 3 : 0;
        Assert.That(h.Get(slot, "ugctag"), Is.EqualTo(tag), "GetUgcTag: FUN_14088de00 of the data, as the look has m_n30 set");
        Assert.That((string)c.LastArgs[1], Does.Contain("My Design"), "GetUgcItemName of an item path");
        c.OnGift("sender", ugc, 1, 1, "http://elsewhere/abc.png", "Other Design");
        Assert.That((string)c.LastArgs[1], Does.Not.Contain("Other Design"), "another path keeps the table name");
        Assert.That(h.Get((AsObject)c.LastArgs[0], "iconPath"), Is.EqualTo(""),
            "GetLookLocalPath of a url with no \"item/\" or \"blueprint/\" is empty (ugcdef.cpp:1508), nothing drawn");
    }

    /// <summary>CItem::GetUgcTag (item.cpp:2065): 0 without a UGC look or with m_n30 = 0; else FUN_14088de00 of the data: 1 for an
    /// equipment item (type 1), 2 for an install item (type 6) or a UGC type (0x16), 3 for a ride item (type 9).</summary>
    [Test]
    [GameData]
    public void TheUgcTagIsTheDataKindOfAnItemWithALook()
    {
        var m = Model();
        var items = m.Tables.Items;
        var ids = ItemFunctionSweepTests.ItemIds(packs);
        foreach (var (type, expected) in new[] { (1, 1), (6, 2), (0x16, 2), (9, 3) })
        {
            int id = ids.FirstOrDefault(i => items.Get(i)?.Type == type);
            if (id == 0) continue;
            var item = Ms2.Ui.Items.Item.Create(items, id, 1);
            Assert.That(item.UgcTag, Is.EqualTo(0), $"type {type}: no look");
            item.Record = new Ms2.Net.Packets.EquipItem { Id = id, HasUgc = true, Ugc = new Ms2.Net.Packets.UgcLook { Flag30 = 0 } };
            Assert.That(item.UgcTag, Is.EqualTo(0), $"type {type}: m_n30 is 0");
            item.Record.Ugc.Flag30 = 1;
            Assert.That(item.UgcTag, Is.EqualTo(expected), $"type {type}");
        }
    }

    [Test]
    public void TheWhisperNoticeIsQuietBeforeItsMovieLoads()
    {
        var c = new WhisperNotifyController();
        c.AddWhisper(7, "hi", "");
        c.AddGiftItem(null, "x");
        Assert.That((c.Loaded, c.LastCall), Is.EqualTo((false, (string)null)));
    }
}
