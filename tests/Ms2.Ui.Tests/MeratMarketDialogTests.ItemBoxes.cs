using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The item boxes of my shop's answers: FUN_141349ae0 (unit_141347b10.cpp:504) -> ShowItemMessageBox (@0x141349ba0)
/// with the product's item (CreateProductItem @0x140ebc070) and common 0xa32 (a listing on sale kind 1 that went to state 3,
/// OnProductStateChanged), 0xa33 (OnRegisterItem), 0xa34 (OnRemoveItem) and 0xa35 (OnUpdateItem).</summary>
public partial class MeratMarketDialogTests
{
    static (MeratMarketDialogController, List<MessageBoxData>, Action) MyShopWithBoxes(UiModel model, int tab = 4)
    {
        var boxes = new List<MessageBoxData>();
        var c = new MeratMarketDialogController { OpenTab = tab, Send = _ => { }, CloseRegisterDialog = () => { }, ShowData = boxes.Add };
        var (_, errs, tick) = Load(c, model);
        Assert.That(errs, Is.Empty);
        c.Held.Registered += c.OnRegisterItem;
        c.Held.Removed += c.OnRemoveItem;
        c.Held.Updated += c.OnUpdateItem;
        c.Held.StateChanged += c.OnProductStateChanged;
        return (c, boxes, tick);
    }

    static MeratProduct Listing(long uid, int itemId)
    {
        var p = Blueprint(uid);
        p.Ugc.ItemId = itemId;
        return p;
    }

    static void AssertItemBox(MessageBoxData box, UiModel model, int stringId, int itemId)
    {
        Assert.That(box.Type, Is.EqualTo(0x11));
        // :6281 and :6330 pass DAT_143ad76a8 ("design_Upload"); :6255 and :6304 an empty sound, which SetSound skips, so the
        // type 0x11 box keeps its own (the ctor's GetSoundName(3)).
        Assert.That(box.Sound, Is.EqualTo(stringId is 0xa33 or 0xa35 ? "design_Upload" : MessageBoxData.SoundName(3)), $"0x{stringId:x}'s sound");
        Assert.That(box.Msg, Is.EqualTo(model.Tables.Common(stringId) ?? ""));
        Assert.That(box.ItemEntry?.Item?.ItemId, Is.EqualTo(itemId));
        Assert.That((box.ItemEntry.Count, box.ItemEntry.Max, box.ItemEntry.Price, box.ItemEntry.UnitCount), Is.EqualTo((0, -1, -1, 1)));
        Assert.That(box.Callback?.Invoke(0, box), Is.True, "FUN_141349e10 only closes it");
    }

    [Test, GameData]
    public void RegisterRemoveAndUpdateShowTheProductsItem()
    {
        var (t, model) = Tables();
        int item = OtherItem(t);
        var (c, boxes, tick) = MyShopWithBoxes(model);
        c.Held.Apply(Answer(0x0d, Listing(7, item)));
        tick();
        Assert.That(boxes, Has.Count.EqualTo(1));
        AssertItemBox(boxes[0], model, 0xa33, item);
        c.Held.Apply(Answer(0x12, Listing(7, item)));
        Assert.That(boxes, Has.Count.EqualTo(2));
        AssertItemBox(boxes[1], model, 0xa35, item);
        c.Held.Apply(new MeretMarketBrowse { Mode = 0x0e, Key = new MeratKey(0, 7), Uid = 7 });
        tick();
        Assert.That(boxes, Has.Count.EqualTo(3));
        AssertItemBox(boxes[2], model, 0xa34, item);
    }

    [Test, GameData]
    public void AProductWithoutAnItemShowsNoBox()
    {
        var (_, model) = Tables();
        var (c, boxes, tick) = MyShopWithBoxes(model);
        c.Held.Apply(Answer(0x0d, Listing(7, 999999999)));
        c.Held.Apply(Answer(0x12, Listing(7, 999999999)));
        c.Held.Apply(new MeretMarketBrowse { Mode = 0x0e, Key = new MeratKey(0, 7), Uid = 7 });
        tick();
        Assert.That(boxes, Is.Empty);
    }

    [Test, GameData]
    public void OnlyASaleKindOneListingThatWentToStateThreeOnMyShopShowsItsItem()
    {
        var (t, model) = Tables();
        int item = OtherItem(t);
        foreach (var (tab, state, kind, shown) in new[] { (4, 3, 1, true), (4, 3, 2, false), (4, 4, 1, false), (4, 2, 1, false), (0, 3, 1, false) })
        {
            var (c, boxes, tick) = MyShopWithBoxes(model, tab);
            c.Held.Apply(Answer(0x0d, Listing(7, item)));
            tick();
            boxes.Clear();
            c.Held.Apply(new MeretMarketBrowse { Mode = 0x15, Key = new MeratKey(0, 7), State = (byte)state, SaleKind = (byte)kind, Time = 0 });
            tick();
            Assert.That(boxes, Has.Count.EqualTo(shown ? 1 : 0), $"tab {tab} state {state} kind {kind}");
            if (shown) AssertItemBox(boxes[0], model, 0xa32, item);
        }
    }

    [Test, GameData]
    public void AMusicProductIsTheScoreItemWithItsScore()
    {
        var (t, model) = Tables();
        var c = new MeratMarketDialogController { Send = _ => { } };
        Load(c, model);
        Assume.That(t.Items.Get(model.MusicScoreItemId), Is.Not.Null, "the score item in this data");
        var p = Listing(7, 0);
        p.Ugc.CategoryId = 401;
        p.Ugc.Music = new MeratMusicNote(5, 61000, 3, "writer", "title", "", 0, 0, 0, "");
        var item = c.CreateProductItem(p);
        Assert.That(item?.ItemId, Is.EqualTo(model.MusicScoreItemId));
        Assert.That((item.Record.HasMusic, item.Record.MusicTitle, item.Record.MusicWriter, item.Record.MusicDuration, item.Record.MusicCategory, item.Record.MusicState),
            Is.EqualTo((true, "title", "writer", 61000, 3, (byte)1)));
    }

    [Test, GameData]
    public void ADesignProductCarriesItsLookAndBlueprintAndAPremiumOneItsGrade()
    {
        var (t, model) = Tables();
        var c = new MeratMarketDialogController { Send = _ => { } };
        Load(c, model);
        int design = ItemFunctionSweepTests.ItemIds(packs).FirstOrDefault(i => t.Items.Get(i) is { IsUgcType: true });
        Assume.That(design, Is.Not.Zero, "a designed item in this data");
        var p = Listing(7, design);
        p.Ugc.Look = new UgcLook { Uid = 77 };
        var item = c.CreateProductItem(p);
        Assert.That(item.Record.HasUgc, Is.True);
        Assert.That(item.Record.Ugc, Is.SameAs(p.Ugc.Look));
        Assert.That((item.Record.Blueprint?.Uid, item.Record.Blueprint?.CharacterName), Is.EqualTo((1007L, "bp7")));

        int plain = OtherItem(t);
        var premium = new MeratProduct { Kind = 0, Key = new MeratKey(1, 9), Premium = new MeratPremiumProduct { ItemId = plain, Grade = 3 } };
        var pi = c.CreateProductItem(premium);
        Assert.That(pi?.ItemId, Is.EqualTo(plain));
        Assert.That(pi.Rarity, Is.EqualTo(t.Items.Get(plain).Rank == 0 ? 3 : t.Items.Get(plain).Rank));
        Assert.That(c.CreateProductItem(new MeratProduct { Kind = 1, Key = new MeratKey(0, 1), Ugc = new MeratUgcProduct { ItemId = 999999999 } }), Is.Null);
    }
}
