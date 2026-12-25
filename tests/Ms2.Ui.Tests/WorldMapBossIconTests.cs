using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2.Ui.WorldMap;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The world map's boss icons: the Worldmap packet (UIWorldMapDialog::vfunc_79) through WorldMapManager::LoadIconPacket /
/// LoadSpecialNpcs (worldmapmanager.cpp:646-718), the tile's boss part (FUN_141b5e160, uiworldmapdialog.cpp:1969), the boss
/// tooltip (GetBossIconTooltip, :779-840), OnBoss (:555-585) and the hot spot ranks (LoadAddtionalInfos, FUN_141b5faa0).
/// </summary>
public partial class WorldMapTests
{
    static SpecialNpcInfo Rec(int npc, int field, int channel, byte type = 1) => new(npc, field, (ushort)channel, 1_700_000_000, type);
    static Worldmap Icons(IReadOnlyList<SpecialNpcInfo> npcs, IReadOnlyList<SpecialNpcInfo> extra = null,
                          IReadOnlyList<WorldmapRanking> ranks = null) => new(0, npcs, extra, ranks);

    /// <summary>Every scheduled field boss's first field with a world map tile.</summary>
    static List<(int Npc, uint Field)> BossFields()
    {
        var list = new List<(int, uint)>();
        foreach (int boss in ScheduledFieldBosses)
        {
            Assert.That(meta.NpcFields.TryGetValue(boss, out var fields), Is.True, $"{boss} spawns somewhere");
            uint field = fields.Select(f => (uint)f).FirstOrDefault(f => table.FindTile(f) != null && table.FindField(f) != null);
            Assert.That(field, Is.Not.Zero, $"{boss} has a field with a world map tile");
            list.Add((boss, field));
        }
        return list;
    }

    static void Settle(UiHost h, WorldMapController c)
    {
        for (int i = 0; i < 400 && c.QueuedTiles > 0; i++) { c.Process(); h.Player.Tick(); }
        for (int i = 0; i < 5; i++) h.Player.Tick();
    }

    [Test]
    [GameData]
    public void EveryScheduledFieldBossGetsItsIconFrameAndTooltip()
    {
        var (h, c, rt) = Load();
        var tables = NewModel().Tables;
        var common = Common();
        c.HasPlayer = () => true;
        c.CurrentChannel = () => 2;
        c.ChannelLimit = _ => 20;
        var bosses = BossFields();
        // every boss on channels 3, 1, 2 (LoadSpecialNpcs sorts them); a field's first npc keeps it
        var records = bosses.SelectMany(b => new[] { 3, 1, 2 }.Select(ch => Rec(b.Npc, (int)b.Field, ch))).ToList();
        c.OnWorldmap(Icons(records));
        Settle(h, c);
        Assert.That(rt.Errors, Is.Empty);
        var owners = bosses.GroupBy(b => b.Field).ToDictionary(g => g.Key, g => g.First().Npc);
        Assert.That(c.BossIcons.Select(b => (b.Field, b.Npc)), Is.EquivalentTo(owners.Select(o => (o.Key, o.Value))));
        string Line(int ch) => Fill(common(ch == 2 ? "s_worldmap_tooltip_channel_enabled" : "s_worldmap_tooltip_channel_disabled"), ch);
        int drawn = 0;
        foreach (var (field, npc) in owners)
        {
            var row = npcs.Find(npc);
            // a tile hidden behind its quest or dungeon (TileShown) is not drawn, its icon with it
            if (c.TileObject(table.FindTile(field)) is { } o)
            {
                drawn++;
                Assert.That(o["npcID"], Is.EqualTo((uint)npc), $"{npc} on {field}");
                Assert.That(o["bossIcon"], Is.EqualTo(true));
                Assert.That(o["bossFrameName"], Is.EqualTo(row.HasTag("event_icon") ? "event" : "boss"), $"{npc}: class {row.Class}");
            }
            var tip = c.BossIconTooltip(field);
            Assert.That(tip, Is.Not.Null);
            Assert.That(tip["tooltip"], Is.EqualTo("WorldMapTooltip_Boss"));
            Assert.That(tip["onDelay"], Is.EqualTo(300));
            Assert.That(tip["offDelay"], Is.EqualTo(5000));
            string name = tables.NpcNameWithTitle(npc);
            Assert.That(name, Is.Not.Empty);
            object level = row.HideHpBarLevel ? "??" : (object)(ushort)row.Level;
            Assert.That(tip["text"], Is.EqualTo(ClientFormat.Format(common("s_worldmap_tooltip_boss"), name, level)), $"{npc}");
            Assert.That((string)tip["text"], Does.Contain(name));
            Assert.That(tip["channels"], Is.EqualTo(new[] { Line(1), Line(2), Line(3) }), "sorted; the current channel enabled");
            Assert.That(tip.ContainsKey("extra"), Is.False, "3 channels fit the 9 a tooltip lists");
        }
        TestContext.WriteLine($"bosses {bosses.Count}, fields {owners.Count}, drawn tiles {drawn}");
        Assert.That(drawn, Is.GreaterThan(owners.Count / 2), "most boss fields are drawn tiles");
        Assert.That(owners.Keys, Does.Contain(bosses.First(b => b.Npc == 23000094).Field), "Armored Checky's field");
        Assert.That(owners.Keys, Does.Contain(bosses.First(b => b.Npc == 23000013).Field), "Doondun's field");
        // an icon packet without bosses clears them
        c.OnWorldmap(Icons(Array.Empty<SpecialNpcInfo>()));
        Settle(h, c);
        Assert.That(c.BossIcons, Is.Empty);
        foreach (var field in owners.Keys)
        {
            Assert.That(c.TileObject(table.FindTile(field))?.ContainsKey("npcID") ?? false, Is.False);
            Assert.That(c.BossIconTooltip(field), Is.Null);
        }
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void SpecialNpcsAreFilteredSortedAndTheFirstNpcKeepsTheField()
    {
        var (_, c, _) = Load();
        c.HasPlayer = () => true;
        c.CurrentChannel = () => 1;
        var bosses = BossFields();
        var (checky, field) = bosses.First(b => b.Npc == 23000094);
        var (doondun, other) = bosses.First(b => b.Npc == 23000013);
        int group = table.FindField(field).ChannelGroupId;
        c.ChannelLimit = g => g == group ? 4 : 0;
        c.OnWorldmap(Icons(new[]
        {
            Rec(checky, (int)field, 5),            // above the group's channel count: dropped
            Rec(checky, 99, 1),                    // no field data: dropped
            Rec(1, (int)field, 0),                 // no npc data: skipped (and does not take the field)
            Rec(checky, (int)field, 4),
            Rec(doondun, (int)field, 2),           // another npc on a field Armored Checky holds (it sorts first at channel 0)
            Rec(checky, (int)field, 0),            // channel 0 gives the icon but no channel
            Rec(checky, (int)field, 3),
        }, extra: new[] { Rec(doondun, (int)other, 1) }));
        var icons = c.BossIcons.ToDictionary(b => b.Field);
        Assert.That(icons.Keys, Is.EquivalentTo(field == other ? new[] { field } : new[] { field, other }));
        Assert.That(icons[field].Npc, Is.EqualTo(checky));
        Assert.That(icons[field].Channels, Is.EqualTo(new[] { 3, 4 }));
        if (field != other)
        {
            Assert.That(icons[other].Npc, Is.EqualTo(doondun), "the second list");
            Assert.That(icons[other].Channels, Is.EqualTo(new[] { 1 }));
        }
        // a group outside 0-7 or without a count lists nothing
        c.ChannelLimit = _ => 0;
        c.OnWorldmap(Icons(new[] { Rec(checky, (int)field, 1), Rec(checky, (int)field, 0) }));
        Assert.That(c.BossIcons.Single().Channels, Is.Empty, "channel 1 dropped, channel 0 kept the icon");
    }

    [Test]
    [GameData]
    public void TheTooltipListsTheConstantsChannelCountAndCountsTheRest()
    {
        var (_, c, _) = Load();
        var common = Common();
        int count = NewModel().Tables.WorldmapBossTooltipCount;
        Assert.That(count, Is.EqualTo(30), "Constants WorldmapBossTooltipCount in the data (the Define default is 9)");
        c.BossTooltipCount = count;
        c.HasPlayer = () => true;
        c.CurrentChannel = () => count + 3;
        c.ChannelLimit = _ => 100;
        var (checky, field) = BossFields().First(b => b.Npc == 23000094);
        c.OnWorldmap(Icons(Enumerable.Range(1, count + 3).Reverse().Select(ch => Rec(checky, (int)field, ch)).ToList()));
        var tip = c.BossIconTooltip(field);
        var channels = (string[])tip["channels"];
        Assert.That(channels, Has.Length.EqualTo(count));
        Assert.That(channels[0], Is.EqualTo(Fill(common("s_worldmap_tooltip_channel_disabled"), 1)));
        Assert.That(tip["extra"], Is.EqualTo(Fill(common("s_worldmap_tooltip_channel_extra"), 3)));
        c.BossTooltipCount = count + 3;
        tip = c.BossIconTooltip(field);
        Assert.That(((string[])tip["channels"])[^1], Is.EqualTo(Fill(common("s_worldmap_tooltip_channel_enabled"), count + 3)));
        Assert.That(tip.ContainsKey("extra"), Is.False);
        c.HasPlayer = () => false;
        Assert.That(c.BossIconTooltip(field), Is.Null, "no local player, no tooltip");
    }

    [Test]
    [GameData]
    public void AWorldChampionShowsEveryChannelAndAsksItsRewardsOnClick()
    {
        var (_, c, _) = Load();
        var common = Common();
        c.HasPlayer = () => true;
        c.ChannelLimit = _ => 20;
        var (checky, field) = BossFields().First(b => b.Npc == 23000094);
        c.OnWorldmap(Icons(new[] { Rec(checky, (int)field, 3, type: 2) }));
        var tip = c.BossIconTooltip(field);
        Assert.That(tip.ContainsKey("channels"), Is.False);
        Assert.That(tip["extra"], Is.EqualTo(common("s_worldmap_tooltip_channel_all")));
        Assert.That(tip["enableLClick"], Is.EqualTo(common("s_msg_lclick_usable")));
        int champion = 0;
        var previews = new List<int>();
        c.WorldChampionReward = () => champion++;
        c.OpenBossRewardPreview = previews.Add;
        c.HasBossRewardPreview = _ => true;
        c.FeatureEnabled = _ => true;
        Assert.That(c.OnCallback("OnBoss", new object[] { field }), Is.True);
        Assert.That(champion, Is.EqualTo(1), "type 2: the world champion rewards");
        Assert.That(previews, Is.Empty);
        // type 1: the reward preview, behind feature 0x1a and only for an npc with one
        c.OnWorldmap(Icons(new[] { Rec(checky, (int)field, 3) }));
        c.FeatureEnabled = _ => false;
        c.OnCallback("OnBoss", new object[] { field });
        c.FeatureEnabled = f => f == WorldMapController.DungeonRoomFeature;
        c.HasBossRewardPreview = _ => false;
        c.OnCallback("OnBoss", new object[] { field });
        Assert.That(previews, Is.Empty);
        c.HasBossRewardPreview = n => n == checky;
        c.OnCallback("OnBoss", new object[] { field });
        c.OnCallback("OnBoss", new object[] { 99u });
        Assert.That(champion, Is.EqualTo(1));
        Assert.That(previews, Is.EqualTo(new[] { checky }));
        // no override: the model's CRewardPreviewTable decides (GetBoss)
        c.HasBossRewardPreview = null;
        c.OnCallback("OnBoss", new object[] { field });
        bool hasRow = c.Model.Tables.RewardPreviews.GetBoss(checky) != null;
        TestContext.Out.WriteLine($"npc {checky} boss preview row: {hasRow}");
        Assert.That(previews, Is.EqualTo(hasRow ? new[] { checky, checky } : new[] { checky }));
    }

    [Test]
    [GameData]
    public void TheHotSpotModeShowsEachFieldsRankAndChannel()
    {
        var (h, c, rt) = Load();
        var common = Common();
        c.CurrentChannel = () => 4;
        var sent = new List<(int, int, int)>();
        c.SendRequestWorldmap = (m, radio, w) => sent.Add((m, radio, w));
        Assert.That(c.OnCallback("onRadioBtn", new object[] { 1 }), Is.True);
        Assert.That(sent, Has.Count.EqualTo(1));
        Assert.That(sent[0].Item1, Is.EqualTo(1), "mode 1 asks the ranks");
        var tile = table.FindTile(Tria);
        var henesys = table.FindTile(table.FindSearch(Henesys).MappedId);
        c.OnWorldmap(new Worldmap(1, null, null, new[] { new WorldmapRanking((int)Tria, 2, 4), new WorldmapRanking((int)henesys.FieldId, 1, 7) }));
        Settle(h, c);
        Assert.That(rt.Errors, Is.Empty);
        var a = c.AdditionalObject(tile);
        Assert.That(a["ranking"], Is.EqualTo("2"));
        Assert.That(a["rankingChannel"], Is.EqualTo(Fill(common("s_worldmap_tooltip_channel_enabled"), 4)));
        var b = c.AdditionalObject(henesys);
        Assert.That(b["ranking"], Is.EqualTo("1"));
        Assert.That(b["rankingChannel"], Is.EqualTo(Fill(common("s_worldmap_tooltip_channel_disabled"), 7)));
        var none = c.AdditionalObject(table.WorldTiles(tile.World).First(t => t.FieldId != Tria && t.FieldId != henesys.FieldId));
        Assert.That(none["ranking"], Is.EqualTo("0"), "a field the packet did not name");
        Assert.That(none["rankingChannel"], Is.EqualTo(Fill(common("s_worldmap_tooltip_channel_disabled"), 0)));
        // the quest mode clears them (ClearAddtionalInfos)
        c.OnCallback("onRadioBtn", new object[] { 2 });
        c.OnCallback("onRadioBtn", new object[] { 1 });
        Assert.That(c.AdditionalObject(tile)["ranking"], Is.EqualTo("0"));
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheBossIconTooltipCarriesItsRewardOnTheHudShapedModel()
    {
        // GetBossIconTooltip ends in BuildNpcRewardPreview (:837), which reads the local player (WorldService::GetLocalPlayer): the
        // HUD makes the world map's model over its own, so the player, the job group and the level are the HUD's
        Packs();
        int npc = BossFields().Select(b => b.Npc).FirstOrDefault(n => NewModel().Tables.RewardPreviews.GetBoss(n) != null);
        if (npc == 0) Assert.Ignore("no scheduled field boss with a reward preview in this data");
        var first = NewModel().Tables.RewardPreviews.GetBoss(npc).First();
        var model = HudShapedModel(first.ReqJobs.Count > 0 ? first.ReqJobs[0] : 1, Math.Max(1, first.ReqLevelLow));
        model.Features.Add(NpcRewardPreview.Feature);
        var (h, c, rt) = Load(model);
        Assert.That((model.HasLocalPlayer, model.IsFeatureEnabled(NpcRewardPreview.Feature), c.Model == model), Is.EqualTo((true, true, true)), "the dialog's model");
        c.HasPlayer = () => true;
        c.CurrentChannel = () => 1;
        c.ChannelLimit = _ => 20;
        var field = BossFields().First(b => b.Npc == npc).Field;
        c.OnWorldmap(Icons(new[] { Rec(npc, (int)field, 3, type: 2) }));
        var tip = c.BossIconTooltip(field);
        Assert.That(tip, Is.Not.Null);
        Assert.That(tip["reward"], Is.Not.Null, "the reward preview of the boss's items");
        Assert.That(tip["enableLClick"], Is.EqualTo(model.Tables.Common(NpcRewardPreview.EnableLClickCommon) ?? ""));
        Assert.That(rt.Errors, Is.Empty);
    }
}
