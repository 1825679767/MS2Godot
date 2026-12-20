using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The merat preview's model switch: OpenProduct's paths end in AddPreviewSlot -> ChangeModel (@0x141308ae0), which
/// hands m_charView.changeModel the controls (SetPreviewControls), music text (SetMusicInfo) and blueprint image
/// (SetBlueprintInfo) of the product; OnUnEquip's tail goes back to (0, 0, none).</summary>
public partial class MeratMarketDialogTests
{
    static object View(ModelHouseRun r, string child) => r.Host.Get(r.Host.Child("m_charView"), child);
    static bool Shown(ModelHouseRun r, string child) => Rt.ToBoolean(r.Host.Get(View(r, child), "visible"));

    static int ScoreItem(ModelHouseRun r)
    {
        int id = EmotionCastTests.ItemIds(packs).FirstOrDefault(i => r.Model.Tables.Items.Get(i) is { IsScoreItem: true });
        Assume.That(id, Is.Not.Zero, "a score item in this data set");
        return id;
    }

    static MeratProduct MusicProduct(int itemId)
    {
        var p = Blueprint(9);
        p.Ugc.Blueprint = null;
        p.Ugc.ItemId = itemId;
        p.Ugc.CategoryId = 401;
        p.Ugc.Music = new MeratMusicNote(5, 61000, 3, "the writer", "the title", "", 0, 0, 0, "");
        return p;
    }

    [Test]
    public void SlotKindOfGivesScoreAndType16ItsOwnKindOnlyInSlotZero()
    {
        var score = new Ms2.Ui.Items.ItemData { Type = 0xc };
        var ugc = new Ms2.Ui.Items.ItemData { Type = 0x16 };
        Assert.That(MeratMarketDialogController.SlotKindOf(0, null), Is.EqualTo(0));
        Assert.That(MeratMarketDialogController.SlotKindOf(0, score), Is.EqualTo(5));
        Assert.That(MeratMarketDialogController.SlotKindOf(0, ugc), Is.EqualTo(6));
        Assert.That(MeratMarketDialogController.SlotKindOf(1, score), Is.EqualTo(1));
        Assert.That(MeratMarketDialogController.SlotKindOf(4, ugc), Is.EqualTo(4));
        Assert.That(MeratMarketDialogController.SlotKindOf(5, ugc), Is.EqualTo(7));
    }

    [Test, GameData]
    public void ABlueprintPreviewShowsTheModelHousePanelWithTheBlueprintMarketOn()
    {
        foreach (bool on in new[] { true, false })
        {
            var r = on ? LoadModelHouse() : LoadModelHouse(0xec);
            Assume.That(Rt.IsNullish(View(r, "m_blueprintInfo")), Is.False, "the preview's blueprint panel in this movie");
            var downloads = new List<(string, string)>();
            r.C.DownloadBlueprintImage = (u, f) => downloads.Add((u, f));
            var p = Blueprint(7);
            p.Ugc.ItemId = Equip(r.Model.Tables, r.Model.Player.Gender);
            p.Ugc.Look = new UgcLook { Url = "/blueprint/abc.png" };
            r.C.PreviewProduct(p);
            Assert.That(Shown(r, "m_modelHouse"), Is.EqualTo(on), "model house, feature 0xec " + on);
            Assert.That(Shown(r, "m_blueprintInfo"), Is.EqualTo(on));
            Assert.That(Shown(r, "m_renderTarget"), Is.EqualTo(!on));
            Assert.That(Shown(r, "m_buyEquipAll"), Is.EqualTo(!on));
            Assert.That(downloads, on ? Has.Count.EqualTo(1) : Is.Empty, "the kind 9 download");
        }
    }

    [Test, GameData]
    public void AMusicProductShowsTheMusicPanelWithItsTitleAndWriter()
    {
        var r = LoadModelHouse();
        Assume.That(Rt.IsNullish(View(r, "m_musicControl")), Is.False, "the preview's music control in this movie");
        var p = MusicProduct(ScoreItem(r));
        r.C.PreviewProduct(p);
        Assert.That((r.C.PreviewIndex, r.C.PreviewKind), Is.EqualTo((0, 5)));
        Assert.That(Shown(r, "m_musicControl"), Is.True);
        Assert.That(Shown(r, "m_musicInfo"), Is.True);
        Assert.That(Shown(r, "m_myChar"), Is.False, "kind 5 hides the model radio");
        var info = View(r, "m_musicInfo");
        Assert.That(Rt.ToString(r.Host.Get(r.Host.Get(info, "m_title"), "text")), Is.EqualTo("the title"));
        Assert.That(Rt.ToString(r.Host.Get(r.Host.Get(info, "m_writer"), "text")), Is.EqualTo("the writer"));
    }

    [Test, GameData]
    public void UnequippingTheLastIconOfAMusicPreviewGoesBackToThePlayersModel()
    {
        var r = LoadModelHouse();
        Assume.That(Rt.IsNullish(View(r, "m_musicControl")), Is.False, "the preview's music control in this movie");
        r.C.PreviewProduct(MusicProduct(ScoreItem(r)));
        Assume.That(Shown(r, "m_musicControl"), Is.True);
        Assert.That(r.C.OnCallback("OnUnEquip", new object[] { 0 }), Is.True);
        Assert.That(Shown(r, "m_musicControl"), Is.False, "ChangeModel(0, 0, none)");
        Assert.That(Shown(r, "m_myChar"), Is.True, "kind 0 shows the model radio");
    }

    [Test, GameData]
    public void AnEquipPreviewKeepsTheRenderTargetAndTheModelRadio()
    {
        var r = LoadModelHouse();
        int gender = r.Model.Player.Gender;
        foreach (var (item, slot) in new[] { (Equip(r.Model.Tables, gender), 0), (Equip(r.Model.Tables, 1 - gender), 1) })
        {
            var p = Blueprint(8);
            p.Ugc.Blueprint = null;
            p.Ugc.ItemId = item;
            r.C.PreviewProduct(p);
            Assert.That((r.C.PreviewIndex, r.C.PreviewKind), Is.EqualTo((slot, slot)), "the player's model, else the mannequin");
            Assert.That(Shown(r, "m_renderTarget"), Is.True);
            Assert.That(Shown(r, "m_myChar"), Is.True);
            Assert.That(Shown(r, "m_modelHouse"), Is.False);
            Assert.That(Shown(r, "m_musicControl"), Is.False);
        }
    }
}
