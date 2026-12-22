using Ms2.Avm2;
using Ms2.Ui.Hud;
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

    /// <summary>A downloader with a host and nothing on disk; <paramref name="downloads"/> gets each pushed (kind, key).</summary>
    static UgcProductIcons Icons(List<(int, string)> downloads)
    {
        var icons = new UgcProductIcons { Host = "http://ugc.test", Exists = (_, _) => false };
        icons.DownloadRequested += (kind, key, _, _) => downloads.Add((kind, key));
        return icons;
    }

    static MeratProduct BlueprintProduct(ModelHouseRun r, long uid, string url)
    {
        var p = Blueprint(7);
        p.Ugc.Blueprint = p.Ugc.Blueprint with { Uid = uid };
        p.Ugc.ItemId = Equip(r.Model.Tables, r.Model.Player.Gender);
        p.Ugc.Look = new UgcLook { Url = url };
        return p;
    }

    static string BlueprintImage(ModelHouseRun r) =>
        Rt.ToString(r.Host.Get(r.Host.Get(View(r, "m_blueprintInfo"), "image"), "imgpath"));

    static MeratProduct MusicProduct(int itemId)
    {
        var p = Blueprint(9);
        p.Ugc.Blueprint = null;
        p.Ugc.ItemId = itemId;
        p.Ugc.CategoryId = 401;
        p.Ugc.Music = new MeratMusicNote(5, 61000, 3, "the writer", "the title", "", 0, 0, 0, "");
        return p;
    }

    static object Music(ModelHouseRun r, string child) => r.Host.Get(View(r, "m_musicControl"), child);
    static double SliderMax(ModelHouseRun r) => Rt.ToNumber(r.Host.Get(Music(r, "m_slider"), "maximum"));

    static MeratProduct PremiumProduct(int itemId) => new()
    {
        Kind = 0, Key = new MeratKey(90000101, 0),
        Premium = new MeratPremiumProduct { Id = 90000101, Type = 8, ItemId = itemId, Grade = 1, Currency = 1, Price = 100, SalePrice = 100, JobFlags = 0xfff },
    };

    /// <summary>Every instrument item (type 0x17, CItemData::FUN_14053cd50) whose instrument has a category: SetMusicInfo's premium branch.
    /// The GMS2 files write the instruments as type 10 subtype 20 and the GMS2 client's instrument test is not read yet, so these
    /// cases run on the KMS data only.</summary>
    static List<int> InstrumentItems(ModelHouseRun r)
    {
        var items = EmotionCastTests.ItemIds(packs)
            .Where(i => r.Model.Tables.Items.Get(i) is { Type: 0x17 } d && r.Model.Tables.Instruments.CategoryOfInstrument(d.InstrumentId) != null).ToList();
        Assume.That(items, Is.Not.Empty, "type 0x17 instrument items (the KMS data)");
        return items;
    }

    sealed class MusicRun
    {
        public ModelHouseRun R;
        public InstrumentManager M;
        public int Tick = 100000;
        public InstrumentTable.Category Cat;
    }

    static MusicRun LoadMusic()
    {
        var m = new MusicRun { R = LoadModelHouse() };
        Assume.That(Rt.IsNullish(View(m.R, "m_musicControl")), Is.False, "the preview's music control in this movie");
        var table = m.R.Model.Tables.Instruments;
        m.Cat = table.Categories.First();
        m.M = new InstrumentManager { ClientTick = () => m.Tick, FindCategory = table.FindCategory, Throttle = new PacketThrottle() };
        m.R.C.Instruments = () => m.M;
        m.R.C.Clock = () => m.Tick;
        return m;
    }

    static void Click(ModelHouseRun r, string child, bool? select = null)
    {
        var b = Music(r, child);
        if (select is { } on) r.Host.Set(b, "selected", Rt.Box(on));
        r.Host.Invoke(b, "dispatchEvent", r.Host.RT.Construct(r.Host.RT.GetClass("scaleform.clik.events.ButtonEvent"), new object[] { "buttonClick" }));
    }

    static string TimeText(ModelHouseRun r) => Rt.ToString(r.Host.Get(Music(r, "m_time"), "text"));

    [Test, GameData]
    public void TheSampleScoreIsTheCommonResourceChordAndItsParsedLength()
    {
        var r = LoadModelHouse();
        string chord = r.Model.Tables.PremiumShopSampleChord;
        Assert.That(chord, Is.Not.Empty, "MUSIC_SCORE_PREMIUM_SHOP_SAMPLE's harmony chord");
        Assert.That(chord, Does.Not.Contain(" ").And.Not.Contain("\n").And.Not.Contain("\t"));
        Assert.That(r.C.SampleChord, Is.EqualTo(chord), "LoadSampleScore on the load (feature 0xac)");
        Assert.That(r.C.SampleLength, Is.EqualTo((int)MmlScore.EndOfLine(chord, 0, 0, 0, true)).And.GreaterThan(1000));
        Assert.That(LoadModelHouse(0xac).C.SampleLength, Is.Zero, "no sample without feature 0xac");
        r.C.Close();
        Assert.That((r.C.SampleLength, r.C.SampleChord), Is.EqualTo((0, "")), "the close clears it (:1209-1210)");
    }

    [Test, GameData]
    public void TheMusicSliderTakesAUgcScoresLength()
    {
        var r = LoadModelHouse();
        Assume.That(Rt.IsNullish(Music(r, "m_slider")), Is.False, "the music control's slider in this movie");
        r.C.PreviewProduct(MusicProduct(ScoreItem(r)));
        Assert.That(SliderMax(r), Is.EqualTo(61), "MsToSeconds(m_n20 61000)");
        var p = MusicProduct(ScoreItem(r));
        p.Ugc.Music = p.Ugc.Music with { Length = 400 };
        r.C.PreviewProduct(p);
        Assert.That(SliderMax(r), Is.EqualTo(1), "at least 1");
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void EveryPremiumInstrumentsMusicSliderTakesTheSampleLength()
    {
        var r = LoadModelHouse();
        var items = InstrumentItems(r);
        TestContext.Progress.WriteLine($"instrument items with a category: {items.Count}");
        int seconds = Math.Max(1, r.C.SampleLength / 1000);
        foreach (int id in items)
        {
            r.Host.Set(Music(r, "m_slider"), "maximum", 999.0);
            r.C.PreviewProduct(PremiumProduct(id));
            Assert.That(SliderMax(r), Is.EqualTo(seconds), "item " + id + ": MsToSeconds(m_62c)");
        }
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void ThePlayButtonPlaysTheScoreFromTheSliderAndTheTickRunsTheTimeToTheEnd()
    {
        var m = LoadMusic();
        var r = m.R;
        var p = MusicProduct(ScoreItem(r));
        p.Ugc.Music = p.Ugc.Music with { Instrument = m.Cat.Id, Mml = "C4D4E4F4G4A4B4>C4" };
        int length = (int)MmlScore.EndOfLine(p.Ugc.Music.Mml, 0, 0, 0, true);
        r.C.PreviewProduct(p);
        Click(r, "m_play", true);
        Assert.That(r.C.MusicPlaying, Is.True, "OnModelCheck: StartMusicPreview");
        Assert.That(r.C.AvatarPose, Is.EqualTo(3), "ApplyPreviewChanges: a playing score item's pose 3");
        Assert.That(Rt.ToBoolean(r.Host.Get(Music(r, "m_playEff"), "visible")), Is.True, "the play effect of a score");
        m.Tick += 1500;
        r.C.Tick();
        Assert.That(TimeText(r), Is.EqualTo("00:01"));
        Assert.That(Rt.ToNumber(r.Host.Get(Music(r, "m_slider"), "position")), Is.EqualTo(1));
        Assert.That(r.C.MusicPlaying, Is.True, "moving the slider from the tick does not stop it");
        m.Tick += length;
        r.C.Tick();
        Assert.That(r.C.MusicPlaying, Is.False, "Refresh7710 at the end");
        Assert.That(TimeText(r), Is.EqualTo("00:00"));
        Assert.That(Rt.ToBoolean(r.Host.Get(Music(r, "m_play"), "selected")), Is.False);
        Assert.That(r.C.AvatarPose, Is.Zero, "kind 5: ApplyPreviewChanges, pose 0");
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    /// <summary>OnModelReset (@0x141306ff0) -> SetModelTime (:6823-6828): a slider dragged inside the second the time already
    /// shows snaps back to that whole second.</summary>
    [Test, GameData]
    public void DraggingTheSliderInsideTheShownSecondSnapsItToThatSecond()
    {
        var m = LoadMusic();
        var r = m.R;
        var p = MusicProduct(ScoreItem(r));
        p.Ugc.Music = p.Ugc.Music with { Instrument = m.Cat.Id, Mml = "C4D4E4F4G4A4B4>C4" };
        r.C.PreviewProduct(p);
        Click(r, "m_play", true);
        m.Tick += 1500;
        r.C.Tick();
        Assume.That(TimeText(r), Is.EqualTo("00:01"));
        var slider = Music(r, "m_slider");
        r.Host.Set(slider, "position", 1.4);
        Assume.That(Rt.ToNumber(r.Host.Get(slider, "value")), Is.EqualTo(1.4).Within(1e-6), "the slider keeps a fractional value");
        r.Host.Invoke(slider, "dispatchEvent", r.Host.RT.Construct(r.Host.RT.GetClass("scaleform.clik.events.SliderEvent"), new object[] { "valueChange" }));
        Assert.That(r.C.MusicPlaying, Is.False, "moving the slider stops the preview");
        Assert.That(TimeText(r), Is.EqualTo("00:01"));
        Assert.That(Rt.ToNumber(r.Host.Get(slider, "position")), Is.EqualTo(1), "SetModelTime puts the slider on the whole second");
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void AnInstrumentPlaysItsDefaultOctaveAndTheSampleAndGoToStartStopsIt()
    {
        var m = LoadMusic();
        var r = m.R;
        int id = InstrumentItems(r).First();
        r.C.PreviewProduct(PremiumProduct(id));
        Click(r, "m_play", true);
        Assert.That(r.C.MusicPlaying, Is.True);
        Assert.That(Rt.ToBoolean(r.Host.Get(Music(r, "m_playEff"), "visible")), Is.False, "no play effect for an instrument");
        Assert.That(r.C.AvatarPose, Is.Zero, "no pose for an instrument");
        Click(r, "m_goStart");
        Assert.That(r.C.MusicPlaying, Is.False, "OnModelRefresh: Refresh7710");
        Assert.That(TimeText(r), Is.EqualTo("00:00"));
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void ThePreviewIsRefusedWhileThePlayInstrumentDialogOrAnotherInstrumentFlagIsOn()
    {
        var m = LoadMusic();
        var r = m.R;
        r.C.PreviewProduct(PremiumProduct(InstrumentItems(r).First()));
        bool open = true;
        r.C.PlayInstrumentOpen = () => open;
        Click(r, "m_play", true);
        Assert.That(r.C.MusicPlaying, Is.False);
        Assert.That(Rt.ToBoolean(r.Host.Get(Music(r, "m_play"), "selected")), Is.False, "StopMusicPreview unselects it");
        open = false;
        m.M.AddFlags(1);
        Click(r, "m_play", true);
        Assert.That(r.C.MusicPlaying, Is.False);
        var keys = new[] { "s_play_instrument_cant_while_play_instrument", "s_play_instrument_cant_while_pre_listening" };
        Assert.That(keys.Select(r.Model.Tables.Common), Has.None.Empty.And.None.Null, "both refusal texts in the string table");
        Assert.That(r.Notices, Is.EqualTo(keys.Select(r.Model.Tables.Common)));
    }

    [Test, GameData]
    public void AnInstrumentOrScorePreviewHoldsTheInstrumentManagersFlag2UntilTheClose()
    {
        var m = LoadMusic();
        var r = m.R;
        bool Flag2() => m.M.HasOtherFlags(0) && !m.M.HasOtherFlags(2);
        r.C.PreviewProduct(PremiumProduct(InstrumentItems(r).First()));
        Assert.That(Flag2(), Is.True, "SetPreviewItem: an instrument (feature 0xac) AddFlags(2)");
        r.C.PreviewProduct(PremiumProduct(Equip(r.Model.Tables, 2)));
        Assert.That(m.M.HasOtherFlags(0), Is.False, "another item: RemoveFlags(2)");
        r.C.PreviewProduct(MusicProduct(ScoreItem(r)));
        Assert.That(Flag2(), Is.True, "a score item");
        r.C.Close();
        Assert.That(m.M.HasOtherFlags(0), Is.False, "the close drops it (:1222)");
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
            var downloads = new List<(int, string)>();
            r.C.ProductIcons = Icons(downloads);
            r.C.PreviewProduct(BlueprintProduct(r, 77, "/blueprint/2025/0101/abc.png"));
            Assert.That(Shown(r, "m_modelHouse"), Is.EqualTo(on), "model house, feature 0xec " + on);
            Assert.That(Shown(r, "m_blueprintInfo"), Is.EqualTo(on));
            Assert.That(Shown(r, "m_renderTarget"), Is.EqualTo(!on));
            Assert.That(Shown(r, "m_buyEquipAll"), Is.EqualTo(!on));
            Assert.That(downloads, on ? Is.EqualTo(new[] { (9, "/blueprint/2025/0101/abc.png") }) : Is.Empty, "the kind 9 download of the look url");
        }
    }

    [Test, GameData]
    public void ADownloadedBlueprintImageLoadsIntoTheModelHousePanelOfItsBlueprintOnly()
    {
        var r = LoadModelHouse();
        Assume.That(Rt.IsNullish(View(r, "m_blueprintInfo")), Is.False, "the preview's blueprint panel in this movie");
        var downloads = new List<(int, string)>();
        var icons = Icons(downloads);
        r.C.ProductIcons = icons;
        r.C.PreviewProduct(BlueprintProduct(r, 77, "/blueprint/2025/0101/abc.png"));
        r.C.PreviewProduct(BlueprintProduct(r, 78, "/blueprint/2025/0101/def.png"));
        Assert.That(downloads, Has.Count.EqualTo(2));
        string before = BlueprintImage(r);
        icons.Downloaded(9, "/blueprint/2025/0101/abc.png", true);
        Assert.That(BlueprintImage(r), Is.EqualTo(before), "blueprint 77 is no longer previewed");
        icons.Downloaded(9, "/blueprint/2025/0101/def.png", true);
        Assert.That(BlueprintImage(r), Is.EqualTo("img://icon:./Custom/Download/Blueprint/" + ProfileImages.FileName("/blueprint/2025/0101/def.png")),
            "updateData {type: blueprint, imagePath}");
        Assert.That(r.Host.RT.Errors, Is.Empty);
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
        Assert.That(r.C.OnCallback("OnUnEquip", new object[] { 0x7c }), Is.True);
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
