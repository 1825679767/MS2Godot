using System.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class HudTests
{
    /// <summary>A channel change under the minimap that stays: every mark of the old channel goes, clip and all, and the new
    /// channel's objects come in under the same ids (each server numbers its own from the start).</summary>
    [Test]
    [GameData]
    public void MinimapDropsTheOldChannelsMarksAndTakesTheNewOnesUnderTheSameIds()
    {
        var (c, h) = PingMinimap(true, new List<string>());
        int state = 1;
        MinimapController.InteractObject Chest(string name, float x) =>
            new() { Name = name, RowId = 12000050, Icon = "heal", State = () => state, Position = new Vec3(x, 0, 0) };
        var listed = new List<MinimapController.InteractObject> { Chest("a", 100), Chest("b", 200) };
        c.InteractObjects = () => listed;
        var mob = new NpcRow { Id = 21000001, Class = 4 };
        void Channel(float at)
        {
            c.AddOtherPlayer(OtherPc(21, "pc" + at, () => new Vec3(at, 0, 0)));
            c.AddNpc(FieldNpc(5, mob, () => new Vec3(at, 0, 0)));
            foreach (var o in listed) c.RefreshNamedObject(o);
        }
        Channel(1);
        c.AddPing(21, 0, new Vec3(1, 2, 0));
        c.AddStormMarker("storm", 100, default);
        Assert.That(new object[] { c.Others[0].Clip, c.Npcs[0].Clip }, Has.None.Null);
        Assert.That((c.NamedMark("a"), c.NamedMark("b")), Is.EqualTo((("heal", "interact"), ("heal", "interact"))));
        var gone = new[] { c.Others[0].Clip, c.Npcs[0].Clip, c.StormMarkerOf("storm")!.Value.Clip };

        c.ChannelLeft();
        Assert.That((c.Others.Count, c.Npcs.Count, c.NamedMark("a"), c.NamedMark("b"), c.StormMarkerNames.Count, c.TryGetPing(21, out _, out _)),
            Is.EqualTo((0, 0, ((string, string)?)null, ((string, string)?)null, 0, false)));
        Assert.That(gone.Select(x => h.Get(x, "parent")), Has.All.Null, "a mark's clip stays on the map");

        listed = new List<MinimapController.InteractObject> { Chest("a", 300) };
        c.AddOtherPlayer(OtherPc(21, "new", () => new Vec3(9, 0, 0)));
        c.AddNpc(FieldNpc(5, mob, () => new Vec3(9, 0, 0)));
        Assert.That((c.Others[0].Name, c.Others[0].Clip != null, c.Npcs[0].Clip != null), Is.EqualTo(("new", true, true)));
        ulong now = 1000;
        NpcRound(c, ref now);
        Assert.That((c.NamedMark("a") != null, c.NamedMark("b") != null), Is.EqualTo((true, false)), "the next refresh makes the new channel's interact objects");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>The minimap's movie is not open yet (or was closed): the lists still go, and nothing is called on it.</summary>
    [Test]
    public void MinimapWithoutAMovieForgetsTheOldChannelsObjects()
    {
        var c = new MinimapController();
        c.AddOtherPlayer(OtherPc(21, "pc", () => default));
        c.AddNpc(FieldNpc(5, new NpcRow { Id = 21000001 }, () => default));
        c.ChannelLeft();
        Assert.That((c.Others.Count, c.Npcs.Count), Is.EqualTo((0, 0)));
    }

    /// <summary>The notice is the client's own line in plain text, and never empty.</summary>
    [Test]
    [GameData]
    public void ChannelNoticeIsTheClientsLoadingLineInPlainText()
    {
        var movies = GameStrings.FlashTable(packs, "en", LobbyFeatures.LocaleOf(packs));
        string text = ChannelNotice.Text(k => movies.GetValueOrDefault(k));
        TestContext.Out.WriteLine(text);
        Assert.That(text, Is.Not.Empty.And.Not.EqualTo(ChannelNotice.Own).And.Not.Contain("<").And.Not.Contain("$").And.Not.Contain("\n"));
        Assert.That(ChannelNotice.Text(_ => null), Is.EqualTo(ChannelNotice.Own));
        Assert.That(ChannelNotice.Text(k => k), Is.EqualTo(ChannelNotice.Own), "the HUD's lookup gives an unknown key back");
        Assert.That(ChannelNotice.Text(_ => " <font color='#fff'></font> "), Is.EqualTo(ChannelNotice.Own));
    }
}
