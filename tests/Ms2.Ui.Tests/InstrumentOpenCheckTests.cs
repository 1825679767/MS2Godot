using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>OpenInstrument (@0x140d23c50, unit_140d1ae30_itemfunctiondispatch.cpp:1872-1960) and WorldService::FUN_141bcada0
/// (worldservice_1.cpp:5406-5428): the checks in the client's order.</summary>
public class InstrumentOpenCheckTests
{
    static InstrumentOpenCheck.Facts Ok() => new()
    {
        FeatureOn = true, HasPlayer = true, StateId = 1, SubState = 1, HasFieldData = true, ConcertAllows = true,
    };

    static string Key(InstrumentOpenCheck.Facts f) => InstrumentOpenCheck.Decide(f) is { Open: false } r ? r.Notice.Key : "open";

    [Test]
    public void Every_check_passed_opens()
        => Assert.That(InstrumentOpenCheck.Decide(Ok()).Open, Is.True);

    [Test]
    public void The_feature_off_and_no_player_and_no_field_data_refuse_silently()
    {
        foreach (var f in new[] { Ok() with { FeatureOn = false }, Ok() with { HasPlayer = false }, Ok() with { HasFieldData = false } })
        {
            var r = InstrumentOpenCheck.Decide(f);
            Assert.That(r.Open, Is.False);
            Assert.That(r.Notice.Shows, Is.False);
        }
    }

    [Test]
    public void The_shut_down_content_is_told_after_the_feature_and_before_the_player()
    {
        var shut = Ok() with { ShutDown = true, HasPlayer = false };
        Assert.That(InstrumentOpenCheck.Decide(shut), Is.EqualTo(new InstrumentOpenCheck.Result(false, new CastNotice.Notice(0x2f7, null, null))));
        Assert.That(InstrumentOpenCheck.Decide(shut with { FeatureOn = false }).Notice.Shows, Is.False);
    }

    [Test]
    public void A_state_other_than_the_move_state_is_the_invalid_state()
        => Assert.That(Key(Ok() with { StateId = 0x2f }), Is.EqualTo(InstrumentOpenCheck.InvalidState));

    [TestCase(0, "s_play_instrument_invalid_state")]
    [TestCase(1, "open")]
    [TestCase(5, "open")]
    [TestCase(6, "s_play_instrument_invalid_state")]
    [TestCase(-1, "open")]   // the port does not know the sub: no refusal on it
    public void The_move_sub_state_must_be_one_to_five(int sub, string want)
        => Assert.That(Key(Ok() with { SubState = sub }), Is.EqualTo(want));

    [Test]
    public void A_held_item_is_the_invalid_state()
        => Assert.That(Key(Ok() with { HoldsItem = true }), Is.EqualTo(InstrumentOpenCheck.InvalidState));

    [Test]
    public void Limit_content_8_is_the_invalid_map()
        => Assert.That(Key(Ok() with { LimitContent8 = true }), Is.EqualTo(InstrumentOpenCheck.InvalidMap));

    [Test]
    public void The_write_music_dialog_open_refuses_with_its_own_notice()
        => Assert.That(Key(Ok() with { WriteMusicOpen = true }), Is.EqualTo(InstrumentOpenCheck.WhileWriteMusic));

    [Test]
    public void Pre_listening_refuses_with_its_own_notice()
        => Assert.That(Key(Ok() with { PreListening = true }), Is.EqualTo(InstrumentOpenCheck.WhilePreListening));

    [Test]
    public void The_play_dialog_open_is_the_invalid_state()
        => Assert.That(Key(Ok() with { PlayDialogOpen = true }), Is.EqualTo(InstrumentOpenCheck.InvalidState));

    [Test]
    public void The_house_permission_shows_block_text_0x62_with_the_not_this_place_sound()
    {
        var r = InstrumentOpenCheck.Decide(Ok() with { HouseForbids = true });
        Assert.That(r.Open, Is.False);
        Assert.That(r.Notice, Is.EqualTo(new CastNotice.Notice(0x62, null, CastNotice.NotThisPlaceSound)));
    }

    [Test]
    public void Not_registered_for_the_concert_refuses()
        => Assert.That(Key(Ok() with { ConcertAllows = false }), Is.EqualTo(InstrumentOpenCheck.NotRegistered));

    [Test]
    public void The_checks_run_in_the_client_order()
    {
        // every refusal set at once: each one removed in turn uncovers the next of the client's order
        var f = new InstrumentOpenCheck.Facts
        {
            FeatureOn = true, HasPlayer = true, Dead = true, StateId = 2, SubState = 0, HoldsItem = true, ActionBlocked = true, HasFieldData = true,
            LimitContent8 = true, WriteMusicOpen = true, PreListening = true, PlayDialogOpen = true, HouseForbids = true, ConcertAllows = false,
        };
        Assert.That(Key(f), Is.EqualTo(InstrumentOpenCheck.InvalidState));
        f.Dead = false; Assert.That(Key(f), Is.EqualTo(InstrumentOpenCheck.InvalidState));
        f.StateId = 1; Assert.That(Key(f), Is.EqualTo(InstrumentOpenCheck.InvalidState));
        f.SubState = 2; Assert.That(Key(f), Is.EqualTo(InstrumentOpenCheck.InvalidState));
        f.HoldsItem = false; Assert.That(InstrumentOpenCheck.Decide(f), Is.EqualTo(new InstrumentOpenCheck.Result(false, default, true)));
        f.ActionBlocked = false; Assert.That(Key(f), Is.EqualTo(InstrumentOpenCheck.InvalidMap));
        f.LimitContent8 = false; Assert.That(Key(f), Is.EqualTo(InstrumentOpenCheck.WhileWriteMusic));
        f.WriteMusicOpen = false; Assert.That(Key(f), Is.EqualTo(InstrumentOpenCheck.WhilePreListening));
        f.PreListening = false; Assert.That(Key(f), Is.EqualTo(InstrumentOpenCheck.InvalidState));
        f.PlayDialogOpen = false; Assert.That(InstrumentOpenCheck.Decide(f).Notice.StringId, Is.EqualTo(InstrumentOpenCheck.HouseBlockId));
        f.HouseForbids = false; Assert.That(Key(f), Is.EqualTo(InstrumentOpenCheck.NotRegistered));
        f.ConcertAllows = true; Assert.That(Key(f), Is.EqualTo("open"));
    }

    // ConcertRegistered(concertField, serverTick, start, pcInField, inBox, isOwner, ownerInField, ownPartyId, ownerInOwnParty)

    [Test]
    public void Outside_the_concert_field_everyone_is_registered()
        => Assert.That(InstrumentOpenCheck.ConcertRegistered(false, 99999, 0, false, false, false, false, false, false), Is.True);

    [Test]
    public void Past_the_concert_start_nobody_is_registered()
    {
        Assert.That(InstrumentOpenCheck.ConcertRegistered(true, 5001, 5000, true, true, true, true, true, true), Is.False);
        Assert.That(InstrumentOpenCheck.ConcertRegistered(true, 5000, 5000, true, true, true, true, true, true), Is.True);
    }

    [Test]
    public void Outside_the_concert_box_the_owner_is_not_registered()
        => Assert.That(InstrumentOpenCheck.ConcertRegistered(true, 1, 5000, true, false, true, true, false, false), Is.False);

    [Test]
    public void The_owner_in_the_box_is_registered_without_a_party()
        => Assert.That(InstrumentOpenCheck.ConcertRegistered(true, 1, 5000, true, true, true, true, false, false), Is.True);

    [Test]
    public void Another_pc_needs_the_owner_in_the_field_and_the_same_party()
    {
        Assert.That(InstrumentOpenCheck.ConcertRegistered(true, 1, 5000, true, true, false, true, true, true), Is.True);
        Assert.That(InstrumentOpenCheck.ConcertRegistered(true, 1, 5000, true, true, false, false, true, true), Is.False);
        Assert.That(InstrumentOpenCheck.ConcertRegistered(true, 1, 5000, true, true, false, true, false, true), Is.False);
        Assert.That(InstrumentOpenCheck.ConcertRegistered(true, 1, 5000, true, true, false, true, true, false), Is.False);
    }

    [Test]
    public void The_server_tick_compares_unsigned()
        // a tick past 0x7fffffff is above every positive start (the client's unsigned compare)
        => Assert.That(InstrumentOpenCheck.ConcertRegistered(true, 0x80000000u, 0x7ffffff0, true, true, true, true, true, true), Is.False);
}

/// <summary>The OpenInstrument notices have their texts on the restored data and the GMS2 data.</summary>
[DataFixture]
public class InstrumentOpenCheckTextTests
{
    [Test, GameData]
    public void Every_notice_has_a_text()
    {
        var tables = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
        foreach (var key in new[] { InstrumentOpenCheck.InvalidState, InstrumentOpenCheck.InvalidMap, InstrumentOpenCheck.WhileWriteMusic,
                     InstrumentOpenCheck.WhilePreListening, InstrumentOpenCheck.NotRegistered })
            Assert.That(tables.Common(key), Is.Not.Null.And.Not.Empty, key);
        Assert.That(tables.Common(InstrumentOpenCheck.HouseBlockId), Is.Not.Empty);
    }
}
