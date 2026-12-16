using System;
using System.Collections.Generic;
using Ms2.Avm2;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

[DataFixture]
[NonParallelizable]   // the list's type name sets the process-wide server type other fixtures read
public sealed class ServerListDialogTests
{
    /// <summary>The start type and the list's type name are process-wide: put the default back after each test.</summary>
    [TearDown]
    public void ServerTypeBack() => LobbyFeatures.SetStartServerType("Live");

    static ServerList SampleList() => new("dev", new List<ServerListChannelEntry>
    {
        new(2, "Beta", 1, new[] { ("10.0.0.2", (ushort)21002) }, 40, new ushort[] { 1, 2, 3, 4 }),
        new(1, "Alpha", 3, new[] { ("10.0.0.1", (ushort)21001) }, 15, new ushort[] { 1, 2, 3 }),
    });

    [Test, GameData]
    public void ServerListMovieLoadsBuildsSortedListOpensAndClosesBannerAndConnects()
    {
        var model = HudTests.Model();
        Assert.That(model.Tables.ServerList.Count, Is.GreaterThan(0), "table/serverlist.xml must load on both data sets");

        int bannerShows = 0, bannerHides = 0, rankingClears = 0, exits = 0, options = 0, optionsClosed = 0;
        int toChars = 0, toLogin = 0, ticketCancels = 0;
        var savedChannels = new List<int>();
        var connects = new List<(string Name, int Id, int Ch, string Host, ushort Port)>();

        var c = new ServerListDialogController
        {
            ServerName = "Alpha",
            SavedChannel = 2,
            ShowServerList = true,
            ShowBannerAdvertising = () => bannerShows++,
            HideBannerAdvertising = () => bannerHides++,
            ClearRanking = () => rankingClears++,
            GameExit = () => exits++,
            GameOption = () => options++,
            CloseGameOption = () => optionsClosed++,
            SaveChannel = savedChannels.Add,
            ConnectRequested = (n, id, ch, h, p) => connects.Add((n, id, ch, h, p)),
            EndPopdownToCharacters = () => toChars++,
            EndPopdownToLogin = () => toLogin++,
            SendWaitingTicketCancel = () => ticketCancels++,
            PickAddressIndex = _ => 0,
            ChannelLimit = () => 3,
            GmGrade = () => 0,
        };
        c.ReceiveServerList(SampleList());

        var invoked = new List<string>();
        var host = HudTests.Load(c, model);
        host.Invoked += (_, method, _) => invoked.Add(method);
        Assert.That(host.RT.Errors, Is.Empty);

        // uiserverlistdialog.cpp:355, :368: banner 0x4eca opened and rankings cleared.
        Assert.That(bannerShows, Is.EqualTo(1));
        Assert.That(bannerHides, Is.EqualTo(0));
        Assert.That(rankingClears, Is.EqualTo(1));
        Assert.That(c.ServerId, Is.EqualTo(1));
        Assert.That(c.Channel, Is.EqualTo(2));

        // OnSelectServer switches server, resets channel to 1, filters channels > limit for non-GM (:529-544, :756-758).
        Assert.That(c.OnCallback("OnSelectServer", new object[] { "Beta" }), Is.True);
        Assert.That((c.ServerName, c.ServerId, c.Channel), Is.EqualTo(("Beta", 2, 1)));
        Assert.That(invoked, Does.Contain("buildChannelList"));
        var (chRows, selIdx) = c.BuildChannelListArray(c.Servers["Beta"], 1);
        Assert.That(chRows.Count, Is.EqualTo(3), "channel 4 filtered when ChannelLimit=3 and GmGrade<50");
        Assert.That(selIdx, Is.EqualTo(0));

        // OnConnectServer starts connect once and ignores second connect while Connecting (:425-432, :522).
        Assert.That(c.OnCallback("OnConnectServer", new object[] { "Beta", 2 }), Is.True);
        Assert.That(c.Connecting, Is.True);
        Assert.That(connects, Has.Count.EqualTo(1));
        Assert.That(connects[0], Is.EqualTo(("Beta", 2, 2, "10.0.0.2", (ushort)21002)));
        Assert.That(savedChannels, Is.EqualTo(new[] { 2 }));
        Assert.That(c.Connect(3), Is.False, "re-entrant connect refused while connecting");

        // FailConnect resets Connecting and calls failConnect (:665-671); waiting ticket cancel sends mode 1 (:720-734).
        c.FailConnect();
        Assert.That(c.Connecting, Is.False);
        Assert.That(invoked, Does.Contain("failConnect"));
        c.OnWaitingTicketCancel(0);
        Assert.That(ticketCancels, Is.EqualTo(1));

        // OnCharacterListReady closes options, invokes popdown, and OnEndPopdown routes to character select (:298-305, :705).
        c.OnCharacterListReady();
        Assert.That(c.SceneId, Is.EqualTo(ServerListDialogController.SceneCharacterListId));
        Assert.That(optionsClosed, Is.EqualTo(1));
        Assert.That(invoked, Does.Contain("popdown"));
        Assert.That(c.OnCallback("OnEndPopdown", Array.Empty<object>()), Is.True);
        Assert.That(toChars, Is.EqualTo(1));

        // OnSceneLogin routes OnEndPopdown to login (:415-418, :712).
        Assert.That(c.OnCallback("OnSceneLogin", Array.Empty<object>()), Is.True);
        Assert.That(c.SceneId, Is.EqualTo(ServerListDialogController.SceneLoginId));
        Assert.That(c.OnCallback("OnEndPopdown", Array.Empty<object>()), Is.True);
        Assert.That(toLogin, Is.EqualTo(1));

        // FUN_1418fc760 callbacks and EnterKey (:396, :413).
        Assert.That(c.OnCallback("OnGameExit", Array.Empty<object>()), Is.True);
        Assert.That(c.OnCallback("OnGameOption", Array.Empty<object>()), Is.True);
        Assert.That((exits, options), Is.EqualTo((1, 1)));
        Assert.That(c.EnterKey(), Is.True);
        Assert.That(invoked, Does.Contain("onEnterKey"));

        // SetChannels replaces only the selected server's channel list (:681-692).
        c.SetChannels(new ushort[] { 5, 6 });
        Assert.That(c.GetChannelCount(), Is.EqualTo(2));

        // vfunc_67 (:446-448): Close releases banner 0x4eca.
        c.Close();
        Assert.That(bannerHides, Is.EqualTo(1));
        Assert.That(host.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void AutoConnectModeSkipsBannerConnectsImmediatelyAndHidesDialog()
    {
        var model = HudTests.Model();
        int bannerShows = 0, bannerHides = 0;
        var connects = new List<(string Name, int Id, int Ch, string Host, ushort Port)>();
        var c = new ServerListDialogController
        {
            ServerName = "Alpha",
            SavedChannel = 2,
            ShowServerList = false,
            ShowBannerAdvertising = () => bannerShows++,
            HideBannerAdvertising = () => bannerHides++,
            ConnectRequested = (n, id, ch, h, p) => connects.Add((n, id, ch, h, p)),
            PickAddressIndex = _ => 0,
        };
        c.ReceiveServerList(SampleList());

        var host = HudTests.Load(c, model);
        Assert.That(host.RT.Errors, Is.Empty);
        // uiserverlistdialog.cpp:354-367: platform vfunc_1 != 1 skips banner 0x4eca, auto-connects, and hides entity.
        Assert.That(bannerShows, Is.EqualTo(0));
        Assert.That(connects, Has.Count.EqualTo(1));
        Assert.That(connects[0].Name, Is.EqualTo("Alpha"));
        Assert.That(connects[0].Ch, Is.EqualTo(2));
        Assert.That(Rt.ToBoolean(host.Get(host.Entity, "visible")), Is.False);
        // Closing an auto-connect dialog that never opened banner 0x4eca must not release another caller's banner ref.
        c.Close();
        Assert.That(bannerHides, Is.EqualTo(0));

        // Without a saved server name, OnSelectServer resets channel to 1 (uiserverlistdialog.cpp:534-535).
        connects.Clear();
        var cNoSaved = new ServerListDialogController
        {
            ServerName = "",
            SavedChannel = 2,
            ShowServerList = false,
            ShowBannerAdvertising = () => bannerShows++,
            ConnectRequested = (n, id, ch, h, p) => connects.Add((n, id, ch, h, p)),
            PickAddressIndex = _ => 0,
        };
        cNoSaved.ReceiveServerList(SampleList());
        var host2 = HudTests.Load(cNoSaved, model);
        Assert.That(host2.RT.Errors, Is.Empty);
        Assert.That(connects, Has.Count.EqualTo(1));
        Assert.That(connects[0].Name, Is.EqualTo("Alpha"));
        Assert.That(connects[0].Ch, Is.EqualTo(1));
    }

    [Test]
    public void MissingServerTableEntryShowsErrorBox99999()
    {
        var boxes = new List<string>();
        var c = new ServerListDialogController
        {
            TableOverride = ServerListTable.Empty,
            ShowMessageBox = boxes.Add,
        };
        c.ReceiveServerList(SampleList());
        c.BuildServerList();
        Assert.That(boxes, Has.Count.EqualTo(2));
        Assert.That(boxes[0], Does.Contain("99999"));
    }

    [Test, GameData]
    public void BackToLoginRestoresLoginDialogVisibilityAndFailureState()
    {
        var model = HudTests.Model();
        var steps = new List<string>();
        bool loginDialogVisible = false; // LoginScene.OpenServerList hides login dialog (LoginScene.cs:242)
        var c = new ServerListDialogController
        {
            ShowServerList = true,
            EndPopdownToLogin = () => LoginConnectFailure.BackFromServerList(
                () => steps.Add("closeServerList"),
                () => { loginDialogVisible = true; steps.Add("showLoginDialog"); },
                () => steps.Add("disconnect"),
                () => steps.Add("showDialogFailure"),
                () => steps.Add("failSceneConnect")),
        };
        c.ReceiveServerList(SampleList());
        var host = HudTests.Load(c, model);
        Assert.That(host.RT.Errors, Is.Empty);

        Assert.That(c.OnCallback("OnSceneLogin", Array.Empty<object>()), Is.True);
        Assert.That(c.OnCallback("OnEndPopdown", Array.Empty<object>()), Is.True);
        Assert.That(loginDialogVisible, Is.True, "returning to login must make login dialog visible again");
        Assert.That(steps, Is.EqualTo(new[]
        {
            "closeServerList",
            "showLoginDialog",
            "disconnect",
            "showDialogFailure",
            "failSceneConnect",
        }));
    }

    [Test, GameData]
    public void DirectOnConnectServerUpdatesServerIdInsteadOfUsingStaleId()
    {
        var model = HudTests.Model();
        var connects = new List<(string Name, int Id, int Ch, string Host, ushort Port)>();
        var c = new ServerListDialogController
        {
            ServerName = "Alpha",
            SavedChannel = 1,
            ShowServerList = true,
            ConnectRequested = (n, id, ch, h, p) => connects.Add((n, id, ch, h, p)),
            PickAddressIndex = _ => 0,
        };
        c.ReceiveServerList(SampleList());
        var host = HudTests.Load(c, model);
        Assert.That(host.RT.Errors, Is.Empty);
        Assert.That(c.ServerId, Is.EqualTo(1));

        // Direct OnConnectServer for "Beta" without prior OnSelectServer("Beta") must pass Beta's ServerId (2), not stale 1.
        Assert.That(c.OnCallback("OnConnectServer", new object[] { "Beta", 2 }), Is.True);
        Assert.That(connects, Has.Count.EqualTo(1));
        Assert.That(connects[0].Name, Is.EqualTo("Beta"));
        Assert.That(connects[0].Id, Is.EqualTo(2));
        Assert.That(c.ServerId, Is.EqualTo(2));
    }

    /// <summary>
    /// ReceiveServerList (uiserverlistdialog.cpp:314) hands the packet's type name to CFeatureManager::SetServerTypeName, which
    /// writes only s_strServerType / s_nServerType (featuremanager.cpp:1116-1122): the live type name and its id change, the
    /// feature levels (m_nLevel, copied from the -env start type when the manager was created, :720-725) never do. An empty
    /// name is ignored. Dev's level (99) holds more features than Live's (78).
    /// </summary>
    [Test, GameData]
    public void ListTypeNameChangesTheLiveNameAndNeverTheFeatureLevels()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var c = new ServerListDialogController();
        LobbyFeatures.SetStartServerType("Dev");
        int atDev = LobbyFeatures.Enabled(packs).Count;
        LobbyFeatures.SetStartServerType("Live");
        int atLive = LobbyFeatures.Enabled(packs).Count;
        Assert.That(atDev, Is.GreaterThan(atLive), "the data has a feature between Live's and Dev's level");

        // start Dev (-env:Dev), then the list says live: levels stay Dev's
        LobbyFeatures.SetStartServerType("Dev");
        c.ReceiveServerList(new ServerList("live", new List<ServerListChannelEntry>()));
        Assert.That(LobbyFeatures.ServerType, Is.EqualTo("live"));
        Assert.That(LobbyFeatures.IsTestServerType, Is.False, "the live name is read by IsTestServerType");
        Assert.That(LobbyFeatures.StartServerType, Is.EqualTo("Dev"));
        Assert.That(LobbyFeatures.Enabled(packs).Count, Is.EqualTo(atDev), "the list's type name left the start type's levels");

        // start Live, then the list says dev: levels stay Live's
        LobbyFeatures.SetStartServerType("Live");
        c.ReceiveServerList(new ServerList("dev", new List<ServerListChannelEntry>()));
        Assert.That(LobbyFeatures.ServerType, Is.EqualTo("dev"));
        Assert.That(LobbyFeatures.IsTestServerType, Is.True);
        Assert.That(LobbyFeatures.Enabled(packs).Count, Is.EqualTo(atLive));

        c.ReceiveServerList(new ServerList("", new List<ServerListChannelEntry>()));
        Assert.That(LobbyFeatures.ServerType, Is.EqualTo("dev"), "an empty name is ignored (featuremanager.cpp:1116-1122)");
        Assert.That(c.ServerTypeName, Is.EqualTo(""));
    }

    /// <summary>Parse_140219a50 (commonenum.cpp:613-621) and IsTestServerType (featuremanager.cpp:1131-1133): ids 1..3 are test types.</summary>
    [TestCase("dev", 1, true), TestCase("DevStage", 2, true), TestCase("QA", 3, true), TestCase("stage", 4, false),
     TestCase("LIVE", 5, false), TestCase("other", 0, false)]
    public void ServerTypeNameIdAndTestType(string name, int id, bool test)
    {
        LobbyFeatures.SetServerTypeName(name);
        Assert.That(LobbyFeatures.ServerTypeId, Is.EqualTo(id));
        Assert.That(LobbyFeatures.IsTestServerType, Is.EqualTo(test));
    }

    /// <summary>
    /// ServerListDialog registers stage MOUSE_WHEEL (hangeStageWheel) while the channel dropdown is open so scrolling
    /// outside the dialog dismisses the dropdown. Player.WheelStage(1) delivers that stage wheel event without needing
    /// the pointer over the movie's shapes.
    /// </summary>
    [Test, GameData]
    public void OutsideStageWheelClosesOpenChannelDropdown()
    {
        var model = HudTests.Model();
        var c = new ServerListDialogController
        {
            ServerName = "Alpha",
            SavedChannel = 1,
            ShowServerList = true,
            ChannelLimit = () => 3,
        };
        c.ReceiveServerList(SampleList());
        var host = HudTests.Load(c, model);
        for (int i = 0; i < 15; i++) host.Player.Tick();

        var chBtn = host.Child("m_ch");
        var chList = host.Child("m_channel");
        Assert.That(host.Player.Stage.hasEventListener("mouseWheel"), Is.False, "no stage wheel listener while dropdown is closed");

        // Open channel dropdown via toggle button select + click callback
        host.Set(chBtn, "selected", true);
        host.Invoke(host.Entity, "onClickChannelButton", new object[] { null });
        host.Player.Tick();
        Assert.That(Rt.ToBoolean(host.Get(chList, "visible")), Is.True, "channel dropdown opened");
        Assert.That(host.Player.Stage.hasEventListener("mouseWheel"), Is.True, "open channel dropdown registers stage mouseWheel");

        // Outside wheel via WheelStage dismisses the dropdown and unregisters the stage listener
        host.Player.MouseMove(-100, -100, covered: true);
        host.Player.WheelStage(1);
        host.Player.Tick();
        Assert.That(Rt.ToBoolean(host.Get(chBtn, "selected")), Is.False, "stage wheel unselected channel toggle");
        Assert.That(host.RT.Errors, Is.Empty);
    }

    /// <summary>
    /// Live movie proof for gamepad StepServer / StepChannel / EnterKey / BackToLogin on uiserverlistdialog (KMS + GMS2):
    /// stepping servers updates m_serverlist.selectedIndex without re-running buildServerList/startPopup (which would leave
    /// mouseState=false and softlock EnterKey), keeps C# Channel synced when a server lacks channel 1, and connects once.
    /// </summary>
    [Test, GameData]
    public void PadStepServerAndChannelConnectsWithoutSoftlockingMovie()
    {
        var model = HudTests.Model();
        var savedChannels = new List<int>();
        var connects = new List<(string Name, int Id, int Ch, string Host, ushort Port)>();
        int toLogin = 0;

        var list = new ServerList("dev", new List<ServerListChannelEntry>
        {
            new(1, "Alpha", 3, new[] { ("192.0.2.1", (ushort)1000) }, 15, new ushort[] { 1, 2, 3 }),
            new(2, "Beta", 1, new[] { ("192.0.2.2", (ushort)1000) }, 40, new ushort[] { 1, 2, 3, 4 }),
            new(3, "Gamma", 0, new[] { ("192.0.2.3", (ushort)1000) }, 10, new ushort[] { 5, 6 }),
        });

        var c = new ServerListDialogController
        {
            ServerName = "Alpha",
            SavedChannel = 1,
            ShowServerList = true,
            SaveChannel = savedChannels.Add,
            ConnectRequested = (n, id, ch, h, p) => connects.Add((n, id, ch, h, p)),
            EndPopdownToLogin = () => toLogin++,
            PickAddressIndex = _ => 0,
        };
        c.ReceiveServerList(list);

        var host = HudTests.Load(c, model);
        for (int i = 0; i < 60; i++) host.Player.Tick();   // complete initial popup animation so mouseState is enabled
        Assert.That(host.RT.Errors, Is.Empty);

        // Step down to Beta (channels 1..4), then step channel to 2, then confirm via EnterKey
        Assert.That(c.StepServer(1), Is.True);
        Assert.That((c.ServerName, c.ServerId, c.Channel), Is.EqualTo(("Beta", 2, 1)));
        Assert.That(c.StepChannel(1), Is.True);
        Assert.That(c.Channel, Is.EqualTo(2));
        Assert.That(savedChannels, Does.Contain(2));
        Assert.That(c.EnterKey(), Is.True);
        Assert.That(connects, Has.Count.EqualTo(1), "EnterKey must connect after StepServer without softlocking mouseState");
        Assert.That(connects[0], Is.EqualTo(("Beta", 2, 2, "192.0.2.2", (ushort)1000)));

        // FailConnect re-enables input; step down to Gamma whose channels are [5, 6] (no channel 1)
        c.FailConnect();
        connects.Clear();
        Assert.That(c.StepServer(1), Is.True);
        Assert.That((c.ServerName, c.ServerId, c.Channel), Is.EqualTo(("Gamma", 3, 5)),
            "StepServer onto a server without channel 1 must sync Channel to its first available channel");
        Assert.That(c.EnterKey(), Is.True);
        Assert.That(connects, Has.Count.EqualTo(1));
        Assert.That(connects[0], Is.EqualTo(("Gamma", 3, 5, "192.0.2.3", (ushort)1000)));

        // FailConnect, then BackToLogin pops down and routes OnEndPopdown to login
        c.FailConnect();
        Assert.That(c.BackToLogin(), Is.True);
        Assert.That(c.SceneId, Is.EqualTo(ServerListDialogController.SceneLoginId));
        for (int i = 0; i < 60 && toLogin == 0; i++) host.Player.Tick();
        Assert.That(toLogin, Is.EqualTo(1));
        Assert.That(host.RT.Errors, Is.Empty);
    }
}
