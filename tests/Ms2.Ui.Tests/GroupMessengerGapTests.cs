using System;
using System.IO;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Tests for GroupMessengerController settings file persistence (vfunc_4/5/53/54/84, uigroupmessenger.cpp:377-475),
/// UGC member profile icons (BuildUserList / AddMessageLine), and 10 s profile update timer
/// (vfunc_15 / FUN_14194d6f0, :538-550, 965-978, 1355-1367).
/// </summary>
[DataFixture]
public class GroupMessengerGapTests
{
    static GroupChat MakeChat(int oid)
    {
        var chat = new GroupChat { Oid = oid };
        chat.AddMember(new GroupChatMember
        {
            State = 1,
            User = new PartyUser { CharacterId = 10, Name = "Alice", Level = 50, Job = 10, Picture = "pic_alice.png" },
        });
        chat.AddMember(new GroupChatMember
        {
            State = 1,
            User = new PartyUser { CharacterId = 20, Name = "Bob", Level = 60, Job = 20, Picture = "pic_bob.png" },
        });
        return chat;
    }

    static UiHost OpenMovie(UiController c, Ms2.Formats.Pack.PackSet packs, UiModel model)
    {
        var src = TestData.Movies(packs);
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, c, model);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        return h;
    }

    [Test, GameData]
    public void GroupMessengerPersistsSettingsResolvesIconsAndFlushesProfileUpdatesAfter10s()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ms2-grpmsg-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var packs = TestData.Packs(DataSets.Dir());
            var tables = GameTables.Shared(packs, "en");
            var model = new UiModel(tables);
            long tick = 1000;
            var book = new GroupChatBook { LocalName = () => "Alice", Common = model.Tables.Common };
            var browser = new GroupMessengerBrowserController
            {
                Book = book,
                Names = new MessengerBrowser(),
                Common = model.Tables.Common,
                LocalName = () => "Alice",
                LocalCharacterId = () => 10,
                SettingsDir = () => tempDir,
                ProfileImagePath = (id, pic) => $"ugc://{id}/{pic}",
                TickMs = () => tick,
            };
            book.Messenger = () => browser;
            book.Apply(new GroupChatAdd(MakeChat(501)));

            var w = new GroupMessengerController(browser, 501, 0, deleteSave: false);
            var host = OpenMovie(w, packs, model);
            Assert.That(host.Entity, Is.Not.Null);

            // 1. Settings file save + load + delete on the loaded controller (including alpha, minimize, name, userlist round-trip)
            string xmlPath = Path.Combine(tempDir, "GroupMessenger0.xml");
            File.WriteAllText(xmlPath, """<GroupMessenger offsetX="12" offsetY="34" alignType="1" scrollPosition="5" width="320" height="420" name="RaidChat" alpha="65" userlist="1" minimize="1" />""");
            w.LoadTransform();
            Assert.That((w.Name, w.Alpha, w.UserListShown, w.Minimized), Is.EqualTo(("RaidChat", 65, true, true)));

            // a settings import replaced the file under the open window: the movie gets its place, alpha and lists, not the name
            File.WriteAllText(xmlPath, """<GroupMessenger offsetX="50" offsetY="60" alignType="5" scrollPosition="5" width="320" height="420" name="Other" alpha="40" userlist="0" minimize="0" />""");
            w.ReloadAfterImport();
            Assert.That((w.Name, w.Alpha, w.UserListShown, w.Minimized), Is.EqualTo(("RaidChat", 40, false, false)));
            Assert.That((Ms2.Avm2.Rt.ToNumber(host.Get(host.Entity, "x")), Ms2.Avm2.Rt.ToNumber(host.Get(host.Entity, "y"))), Is.EqualTo((50d, 60d)));
            File.WriteAllText(xmlPath, """<GroupMessenger offsetX="12" offsetY="34" alignType="1" scrollPosition="5" width="320" height="420" name="RaidChat" alpha="65" userlist="1" minimize="1" />""");
            w.ReloadAfterImport();

            // Delete the seed file before SaveTransform so the test proves SaveTransform itself writes the XML from the loaded host
            File.Delete(xmlPath);
            Assert.That(File.Exists(xmlPath), Is.False);
            w.SaveTransform();
            Assert.That(File.Exists(xmlPath), Is.True, "SaveTransform must write GroupMessenger0.xml");

            var w2 = new GroupMessengerController(browser, 501, 0, deleteSave: false);
            w2.LoadTransform();
            Assert.That((w2.Name, w2.Alpha, w2.UserListShown, w2.Minimized), Is.EqualTo(("RaidChat", 65, true, true)),
                "LoadTransform must round-trip name, alpha, userlist, and minimize written by SaveTransform");

            w2.DeleteSave(true);
            Assert.That(File.Exists(xmlPath), Is.False, "DeleteSave must remove GroupMessenger0.xml");
            Assert.That(w2.Saves, Is.False);

            // 2. Member list iconPath uses ProfileImagePath (restore from minimized first)
            w.SetMinimized(false);
            w.OnCallback("OnShowUserList", Array.Empty<object>());
            w.OnCallback("OnBuildScrollingList", Array.Empty<object>());
            var userList = host.Child("m_userList") as Ms2.Avm2.AsObject;
            Assert.That(userList, Is.Not.Null);
            var dp = host.Get(userList, "dataProvider") as Ms2.Avm2.AsObject;
            var firstItem = host.Invoke(dp, "requestItemAt", 0) as Ms2.Avm2.AsObject;
            Assert.That(Ms2.Avm2.Rt.ToString(host.Get(firstItem, "iconPath")), Is.EqualTo("ugc://10/pic_alice.png"));

            // Also verify AddMessageLine resolves sender iconPath
            w.AddChatMessage("Bob", "hello");
            var output = host.Child("m_textOutput") as Ms2.Avm2.AsObject;
            var outDp = host.Get(output, "dataProvider") as Ms2.Avm2.AsObject;
            int outLen = (int)Ms2.Avm2.Rt.ToNumber(host.Get(outDp, "length"));
            var lastMsg = host.Invoke(outDp, "requestItemAt", outLen - 1) as Ms2.Avm2.AsObject;
            Assert.That(Ms2.Avm2.Rt.ToString(host.Get(lastMsg, "iconPath")), Is.EqualTo("ugc://20/pic_bob.png"));

            // 3. Profile picture update debounces for 10 s (vfunc_15) then flushes (FUN_14194d6f0)
            w.OnProfileUpdated(20, "pic_bob_v2.png", tick);
            Assert.That(w.Tick(tick + 9999), Is.False, "must not flush before 10000 ms");
            Assert.That(w.Tick(tick + 10000), Is.True, "must flush at 10000 ms");
            Assert.That(w.Tick(tick + 20000), Is.False, "must not flush twice once cleared");

            // 4. Close() clears pending profile updates and timer so Tick does not flush after close
            w.OnProfileUpdated(20, "pic_bob_v3.png", tick + 25000);
            w.Close();
            Assert.That(w.Tick(tick + 40000), Is.False, "Close() must clear pending profile update timer");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }
}
