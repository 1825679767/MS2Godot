using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The messenger's slash command popup (UIMessenger::vfunc_74 @0x141a0cab0, uimessenger.cpp:4107-4205; the extra components
/// m_2e0 "export_input_textarea_for_scroll" and m_2f0 "export_scroll", SetExtraComponentsVisible @0x141a0d880) lists only rows of
/// s_debugCommands. LoadDebugChatCommand (@0x141a0d930, :902) fills them from DebugChatCommand.xml of the XmlDebug folder and
/// returns false without the file. With the table empty the html stays empty, bShow is false and the popup is never shown.
/// </summary>
[DataFixture]
public class MessengerSlashCommandPopupTests
{
    /// <summary>No archive of the data set holds DebugChatCommand.xml: the dev install's XmlDebug pair is empty files and every
    /// other install has none, so the popup's table is empty and its components are never shown (nothing to port).</summary>
    [Test, GameData]
    public void NoArchiveHoldsTheDebugChatCommandTable()
    {
        string dir = DataSets.Dir();
        var packs = TestData.Packs(dir);
        var archives = PackIndex.Archives(dir).Where(a => PackIndex.Opens(Path.Combine(dir, a + ".m2h"))).ToList();
        Assert.That(archives, Is.Not.Empty, "the data set has archives to look in");
        foreach (var a in archives)
            Assert.That(packs.FindByFileName(a, "DebugChatCommand.xml"), Is.Null, a);
        Assert.That(archives, Does.Not.Contain("XmlDebug"), "an XmlDebug archive that opens would hold the table");
    }
}
