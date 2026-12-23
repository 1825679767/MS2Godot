using Ms2.Audio;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Audio.Tests;

/// <summary>
/// What the original does with several button clicks of one step (buttons inside buttons: a skill slot asks four times):
/// CEffectService::PlaySystemSound (@0x1411a5a60, effectservice.cpp:1395) drops a repeat only for a row with a cooltime, and
/// then the FMOD event's max playbacks limits the copies. The click has no cooltime and room for the four: they all play.
/// </summary>
[DataFixture]
public class ButtonClickEventTests
{
    [Test]
    [GameData]
    public void FourClicksInOneStepAllPlay()
    {
        var d = DataSets.Dir();
        using var packs = new PackSet(d);
        var table = SystemSoundTable.Parse(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", "table/systemsound.xml")));
        var lib = new SoundLibrary(Path.Combine(d, "Sound"), 2);
        Assert.That(table.Rows["button_click"].CooltimeId, Is.EqualTo(0), "no cooltime drops a repeat");
        string path = table.Resolve("button_click", 0, 1);
        var ev = lib.Fev.FindEvent(path[(path.LastIndexOf('/') + 1)..], path[..path.LastIndexOf('/')]);
        Assert.That(ev.MaxPlaybacks, Is.GreaterThanOrEqualTo(4), "copies of the click at once");
    }
}
