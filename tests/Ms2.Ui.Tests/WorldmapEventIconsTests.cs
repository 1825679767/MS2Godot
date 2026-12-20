using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The world map icon events' field map (GameEventWorldmapIconCli OnStart @0x140ce4e00 / vfunc_6 @0x140ce5010,
/// client/ms2/gameeventcli.cpp:859-898; EventIconInfo::Load @0x140cea090, :1422-1430; WorldMapManager SetEventIconInfo
/// @0x141b9a300 / RemoveEventIconInfo @0x141b9a360): <see cref="WorldmapEventIcons"/>. The xml shapes are the Maple2 server's 12
/// KR rows (all ended, so injected here). The class is new, so these do not compile on the old code; the old session dropped
/// the event and no tile ever got an event tag.
/// </summary>
public class WorldmapEventIconsTests
{
    const string MushKing = "<ms><v fieldID=\"02000423\" iconFrame=\"mushking\" eventStr=\"s_world_WorldmapIcon_mushking_appear\" offsetX=\"-20\" offsetY=\"-40\" scale=\"1.3\" /></ms>";
    const string Event = "<ms><v fieldID=\"02010041\" iconFrame=\"event\" eventStr=\"Event field\" offsetX=\"-50\" offsetY=\"-65\" scale=\"1.3\" />"
                       + "<v fieldID=\"02000423\" iconFrame=\"event\" eventStr=\"Event field\" /><v fieldID=\"0\" iconFrame=\"event\" />"
                       + "<w fieldID=\"02000264\" iconFrame=\"event\" /></ms>";

    static GameEventMessage Msg(byte kind, params WorldmapIconEvent[] e) =>
        new(kind, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false) { EventContexts = e.Cast<object>().ToList() };

    static GameEventMessage Removed(params int[] ids) => new(2, Array.Empty<ShutdownInteractObjectEvent>(), ids, false);

    [Test]
    public void AStartedEventPlacesItsTagsAndItsEndRemovesThem()
    {
        var s = new WorldmapEventIcons();
        Assert.That(s.Get(2000423), Is.Null);
        s.Apply(Msg(0, new WorldmapIconEvent(500009, MushKing)));
        Assert.That(s.Get(2000423), Is.EqualTo(new WorldmapEventIcon(2000423, "mushking", "s_world_WorldmapIcon_mushking_appear", -20, -40, 1.3f)));
        s.Apply(Removed(500009));
        Assert.That(s.Get(2000423), Is.Null);
        Assert.That(s.Count, Is.Zero);
    }

    [Test]
    public void OnlyVChildrenWithAFieldCountAndAbsentAttributesKeepTheConstructorValues()
    {
        var icons = WorldmapEventIcons.Load(Event).ToList();
        Assert.That(icons, Is.EqualTo(new[]
        {
            new WorldmapEventIcon(2010041, "event", "Event field", -50, -65, 1.3f),
            new WorldmapEventIcon(2000423, "event", "Event field", 0, 0, 1f),
        }));
        Assert.That(WorldmapEventIcons.Load("<ms><v fieldID=\"5\"></ms>"), Is.Empty, "xml that does not load places nothing");
        Assert.That(WorldmapEventIcons.Load(""), Is.Empty);
    }

    [Test]
    public void TheLastStartWinsAFieldAndAnyEndErasesIt()
    {
        var s = new WorldmapEventIcons();
        s.Apply(Msg(0, new WorldmapIconEvent(500009, MushKing), new WorldmapIconEvent(500001, Event)));
        Assert.That(s.Get(2000423)?.IconFrame, Is.EqualTo("event"), "m_c8[field] = info: the later event replaces the tag");
        s.Apply(Removed(500009));
        Assert.That(s.Get(2000423), Is.Null, "RemoveEventIconInfo erases the field whoever set it");
        Assert.That(s.Get(2010041)?.IconFrame, Is.EqualTo("event"));
        s.Clear();
        Assert.That(s.Count, Is.Zero);
        s.Apply(Msg(0, new WorldmapIconEvent(500009, MushKing)));
        Assert.That(s.Get(2000423)?.IconFrame, Is.EqualTo("mushking"), "a cleared session takes the same event again");
    }
}
