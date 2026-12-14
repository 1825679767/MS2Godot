using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The ranking boards' web open (CSceneStateGame::OnWebOpen @0x141733140, scenestategame.cpp:3743-3786): the server
/// answers a board's interact with type 1 and a maview:/Rank/ url, which the rankings window matches to its category
/// (UIGameRankingDialog::SelectCategoryByUrl).</summary>
public class WebOpenBoardUrlTests {
    static byte[] Body(byte type, string url) {
        var w = new ByteWriter();
        w.WriteByte(type);
        w.WriteUnicodeString(url);
        return w.Buffer.AsSpan(0, w.Length).ToArray();
    }

    /// <summary>The five board urls read back as sent, and a trailing byte is a layout error.</summary>
    [Test]
    public void ReadsEveryRankingBoardUrl() {
        foreach (var url in new[] { "maview:/Rank/Guild", "maview:/Rank/Character", "maview:/Rank/GuildPVP",
                                    "maview:/Rank/Architect?tp=realtime", "maview:/Rank/PVP" })
            Assert.That(WebOpenMessage.Read(new ByteReader(Body(1, url))), Is.EqualTo(new WebOpenMessage(1, url)));
        var extra = Body(1, "maview:/Rank/Guild").Append((byte) 0).ToArray();
        Assert.Throws<PacketLayoutException>(() => WebOpenMessage.Read(new ByteReader(extra)));
    }
}
