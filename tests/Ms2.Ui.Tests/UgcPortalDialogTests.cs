using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.WorldMap;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UIUGCPortalDialog (uiugcportaldialog.cpp, UI 0x4f1f): the UGC portal cube's edit box opened by OnHomeAction 6/0, its target
/// lists (the portal names, the visited maps, the friends) and its apply (HomeAction 6/0), the movie run by its own
/// ActionScript on the restored data (MS2_DATA) and the GMS2 data (MS2_GMS2_DATA).
/// </summary>
[DataFixture]
public class UgcPortalDialogTests
{
    static byte[] Bytes(IOutPacket p) { var w = new Maple2.PacketLib.Tools.ByteWriter(); p.Write(w); return w.ToArray(); }

    static HomeActionPacket.PortalSettings Settings(params string[] names) =>
        new(0x0a0b0c, "here", 1, 0, "b", names);

    [Test]
    public void OpenKeepsTheFieldsAndSortsTheNamesEmptyLast()
    {
        var c = new UgcPortalDialogController();
        int opened = 0;
        c.OpenRequested = () => opened++;
        c.Open(Settings("b", "", "a", "B"));
        Assert.That((opened, c.CubeKey, c.Name, c.Trigger, c.TargetType, c.Target), Is.EqualTo((1, 0x0a0b0c, "here", 1, 0, "b")));
        Assert.That(c.Names, Is.EqualTo(new[] { "B", "a", "b", "" }), "Unk_UgcpStrLess: ordinal, empty last");
    }

    [Test]
    public void ApplyRefusesAnotherPortalsName()
    {
        var sent = new List<byte[]>();
        var boxes = new List<int>();
        var c = new UgcPortalDialogController { Send = p => { sent.Add(Bytes(p)); return true; }, ShowCommon = boxes.Add };
        c.Open(Settings("a", "b"));
        c.Apply("b", "");
        Assert.That((sent.Count, boxes.Single()), Is.EqualTo((0, 0xc9c)), "a name another portal has: box 0xc9c, nothing sent");
    }

    [Test]
    public void TheMapListTakesVisitedTileFieldsOfFourWorldsThenVisitedPortalFieldsSortedByName()
    {
        var t = new WorldMapTable();
        t.Worlds[0x66] = new() { new() { FieldId = 3 }, new() { FieldId = 4, TileType = 1 }, new() { FieldId = 5 } };
        t.Worlds[0x68] = new() { new() { FieldId = 6 } };
        t.Worlds[0xca] = new() { new() { FieldId = 7 } };
        t.PortalFields.Add(3);
        t.PortalFields.Add(8);
        t.PortalFields.Add(9);
        var visited = new HashSet<uint> { 3, 4, 6, 7, 8 };
        var names = new Dictionary<int, string> { [3] = "c", [4] = "a", [6] = "a", [7] = "b", [8] = "a2" };
        var rows = UgcPortalDialogController.BuildMapRows(t, visited, id => names.GetValueOrDefault(id));
        Assert.That(rows, Is.EqualTo(new[] { ("8", "a2"), ("7", "b"), ("3", "c"), ("3", "c") }),
            "world 0x68 is not read, tile type 1 is skipped, 5 and 9 are not visited; the client keeps the duplicate");
    }

    [Test]
    public void TheFriendListTakesFriendsOnlyByTheirM48Id()
    {
        var rows = UgcPortalDialogController.BuildFriendRows(new[]
        {
            new BuddyInfo { AccountId = 11, CharacterId = 99, Name = "x" },
            new BuddyInfo { AccountId = 12, Name = "asked", Waiting = true },
            new BuddyInfo { AccountId = -1, Name = "y" },
        });
        Assert.That(rows, Is.EqualTo(new[] { ("11", "x"), (ulong.MaxValue.ToString(), "y") }));
    }

    // ---- the movie ------------------------------------------------------------------------------------------------------------

    static readonly PerDataSet<(PackSet, MovieSource)> dataBySet = new();

    static (PackSet, MovieSource) Data()
    {
        if (dataBySet.Value.Item1 == null)
        {
            var p = TestData.Packs(DataSets.Dir());
            dataBySet.Value = (p, TestData.Movies(p));
        }
        return dataBySet.Value;
    }

    static IEnumerable<TestCaseData> Sets()
    {
        yield return DataSets.Name != "gms2" ? new TestCaseData("restore").SetName("Restore") : new TestCaseData("gms2").SetName("Gms2");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheMovieShowsTheSettingsFillsEachTargetListAndAppliesTheSelectedId(string set)
    {
        var (packs, src) = Data();
        var sent = new List<byte[]>();
        var boxes = new List<int>();
        var c = new UgcPortalDialogController
        {
            Send = p => { sent.Add(Bytes(p)); return true; },
            ShowCommon = boxes.Add,
            MapRows = () => new[] { ("2000062", "Lith Harbor") },
            FriendRows = () => new[] { ("11", "x"), ("12", "y") },
        };
        c.Open(new HomeActionPacket.PortalSettings(0x01, "door", 1, 0, "", new[] { "door", "back" }));
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();

        var name = host.Child("m_textName");
        var combo = host.Child("m_dropDownTarget");
        Assert.That(name, Is.Not.Null, "m_textName");
        Assert.That(combo, Is.Not.Null, "m_dropDownTarget");
        Assert.That(Ms2.Avm2.Rt.ToString(host.Get(name, "text")), Is.EqualTo("door"), "setData puts the name in the box");
        int Len() => (int)Ms2.Avm2.Rt.ToNumber(host.Get(host.Get(combo, "dataProvider"), "length"));
        Assert.That(Len(), Is.EqualTo(3), "the none row and the two portal names (sorted)");

        Assert.That(c.OnCallback("onChangeTrigger", new object[] { "0" }), Is.True);
        Assert.That(c.Trigger, Is.EqualTo(0));
        c.OnCallback("onChangeTargetType", new object[] { "1" });
        Assert.That((c.TargetType, Len()), Is.EqualTo((1, 2)), "the maps list");
        c.OnCallback("onChangeTargetType", new object[] { "2" });
        Assert.That((c.TargetType, Len()), Is.EqualTo((2, 3)), "the friends list");

        host.Set(name, "text", "back");
        c.OnCallback("OnApply", Array.Empty<object>());
        Assert.That((sent.Count, boxes.Single()), Is.EqualTo((0, 0xc9c)));

        host.Set(name, "text", "z");
        host.Set(combo, "selectedIndex", 2);
        c.OnCallback("onApply", Array.Empty<object>());
        Assert.That(sent.Single(), Is.EqualTo(new byte[]
        {
            0x06, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01, 0x00, (byte)'z', 0, 0x00, 0x02, 0x02, 0x00, (byte)'1', 0, (byte)'2', 0,
        }), "the selected friend's id");
        for (int i = 0; i < 60; i++) p.Tick();   // the close tween
        Assert.That(c.IsClosed, Is.True);
        Assert.That(c.OnCallback("OnOther", Array.Empty<object>()), Is.False);
    }
}
