using System.Globalization;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Hud;

namespace Ms2.Ui;

/// <summary>
/// UIServerListDialog (client/ms2/uiserverlistdialog.cpp; UI id 0x4ef0, movie uiserverlistdialog, TypeName
/// "ServerListDialog"): server and channel selection dialog between login (0x6200009) and character select (0x620001b).
/// <list type="bullet">
/// <item><see cref="ReceiveServerList"/> (@0x141ad1150, :310-343): stores servers keyed by name (m_servers).</item>
/// <item><see cref="OnLoadComplete"/> (@0x141ad16b0, :346-371): resets connecting state, clamps channel &gt;= 1, builds the
/// sorted server list (<see cref="BuildServerList"/>, :452-499), opens <c>UIBannerAdvertisingDialog</c> (0x4eca, :355-357)
/// when <see cref="ShowServerList"/> is true (platform vfunc_1 == 1) or auto-connects and hides itself (:358-367), and
/// clears cached rankings (:368-369).</item>
/// <item><see cref="Close"/> (vfunc_67 @0x141ad1cc0, :441-449): resets scene/connect state and releases
/// <c>UIBannerAdvertisingDialog</c> (0x4eca, :446-448).</item>
/// <item><see cref="OnCallback"/> (vfunc_28 @0x141ad1a30, :409-438): handles <c>OnGameExit</c> / <c>OnGameOption</c>
/// (FUN_1418fc760), <c>OnSceneLogin</c>, <c>OnSelectServer</c>, <c>OnConnectServer</c>, and <c>OnEndPopdown</c>.</item>
/// </list>
/// </summary>
public sealed class ServerListDialogController : UiController
{
    public const int UiId = 0x4ef0;
    public const int SceneLoginId = 0x6200009;
    public const int SceneCharacterListId = 0x620001b;

    public override string Movie => "uiserverlistdialog";
    /// <summary>UIServerListDialog's ctor sets flag 0 (uiserverlistdialog.cpp:250): vfunc_56, always-on lobby dialog.</summary>
    public override bool AlwaysOn => true;
    protected override string EntityMethod => "buildServerList";
    public override string TypeName => "ServerListDialog";
    /// <summary>
    /// LobbyDialog subclass (same pattern as <see cref="LoginDialogController"/> and <see cref="CharacterListController"/>):
    /// no SetTweenEnabled in the ctor (uiserverlistdialog.cpp:245-252), and the AS3 <c>ServerListDialog</c> constructor calls
    /// <c>setTopMostEnable(false)</c> while the movie plays its own popup/popdown timelines rather than UIDialog's startOpen.
    /// </summary>
    protected override bool IsDialog => false;
    public override int LoadLayer => CommonDepth.Dialog;

    readonly Dictionary<string, ServerListChannelEntry> servers = new(StringComparer.Ordinal);
    readonly List<ServerListChannelEntry> orderedServers = new();
    bool bannerOpened;

    /// <summary>The server type name the list carried, applied by <see cref="ReceiveServerList"/> as the live type name (CFeatureManager::SetServerTypeName, uiserverlistdialog.cpp:314); it changes no feature level.</summary>
    public string ServerTypeName { get; private set; } = "";
    /// <summary>m_strServer: selected server name (initialised from GameOption.ConnectOption.WorldName, :249).</summary>
    public string ServerName { get; set; } = "";
    /// <summary>m_nServerId: selected server id (-1 until built/selected, :246, :497, :538).</summary>
    public int ServerId { get; private set; } = -1;
    /// <summary>m_nChannel: selected channel number (-1 until OnLoadComplete clamps &gt;= 1, :350-352).</summary>
    public int Channel { get; private set; } = -1;
    /// <summary>Saved channel from GameOption.ConnectOption.ChannelNumber read on OnLoadComplete (:350).</summary>
    public int SavedChannel { get; set; } = 1;
    /// <summary>m_nConnecting: true while a server connection is in flight (:246, :513, :668).</summary>
    public bool Connecting { get; private set; }
    /// <summary>m_nSceneId: target scene for OnEndPopdown (0x6200009 login or 0x620001b character list, :301, :416, :703).</summary>
    public int SceneId { get; private set; }
    /// <summary>GetClientPlatform()->vfunc_1() == 1 (:354): true keeps the dialog visible and opens banner 0x4eca; false auto-connects and hides.</summary>
    public bool ShowServerList { get; set; } = true;
    /// <summary>DAT_143ab285c != 0 (:359): lobby reconnect flag when auto-connecting.</summary>
    public bool Reconnecting { get; set; }

    public IReadOnlyDictionary<string, ServerListChannelEntry> Servers => servers;

    // ---- host hooks -------------------------------------------------------------------------------------------------------
    /// <summary>UIBannerAdvertisingDialog::FUN_141031260 (0x4eca, uiserverlistdialog.cpp:355-357) on OnLoadComplete when ShowServerList is true.</summary>
    public Action ShowBannerAdvertising;
    /// <summary>UIBannerAdvertisingDialog::FUN_1410312d0 (0x4eca, uiserverlistdialog.cpp:446-448) on Close (vfunc_67).</summary>
    public Action HideBannerAdvertising;
    /// <summary>CGameRankingCli::Clear (uiserverlistdialog.cpp:368-369) on OnLoadComplete.</summary>
    public Action ClearRanking;
    /// <summary>FUN_1418fc760 (uichatballoon.cpp:463, uiserverlistdialog.cpp:413): OnGameExit / OnGameOption.</summary>
    public Action GameExit;
    public Action GameOption;
    /// <summary>CUIService::CloseDialog(0x4ef3) (uiserverlistdialog.cpp:739) before popdown.</summary>
    public Action CloseGameOption;
    /// <summary>ConnectToServer (@0x141ad2380, :502-517): (serverName, serverId, channel, host, port).</summary>
    public Action<string, int, int, string, ushort> ConnectRequested;
    /// <summary>CSceneStateMulti::FUN_14174f470 (:362) when auto-connecting with Reconnecting set.</summary>
    public Action ReconnectRequested;
    /// <summary>OnEndPopdown case 0x620001b (:705-711): enter character select scene.</summary>
    public Action EndPopdownToCharacters;
    /// <summary>OnEndPopdown case 0x6200009 (:712-715): disconnect and return to login scene.</summary>
    public Action EndPopdownToLogin;
    /// <summary>FUN_141ad3260 (:720-734): sends WaitingTicket mode 1 when user cancels queue box.</summary>
    public Action SendWaitingTicketCancel;
    /// <summary>SetChannel (:657-662): persists non-zero channel into GameOption.</summary>
    public Action<int> SaveChannel;
    /// <summary>ShowMessageBox (:487): shown when table/serverlist.xml has no rows.</summary>
    public Action<string> ShowMessageBox;
    /// <summary>Optional table override for unit tests without PackSet; defaults to Model.Tables.ServerList.</summary>
    public ServerListTable TableOverride;
    /// <summary>Address picker index (rand() % count, :509); overridable for deterministic tests.</summary>
    public Func<int, int> PickAddressIndex = count => count > 1 ? Random.Shared.Next(count) : 0;
    /// <summary>DAT_143ab2914 (GM grade, :757): accounts &lt; 50 filter channels above ChannelLimit.</summary>
    public Func<int> GmGrade = () => 0;
    /// <summary>WorldService::FUN_141bd9870 (:756): field/world channel limit; defaults to unrestricted.</summary>
    public Func<int> ChannelLimit = () => int.MaxValue;
    /// <summary>Streamer mode: hides server/world display names while keeping internal server id selection working.</summary>
    public Func<bool> StreamerMode;

    /// <summary>ReceiveServerList (@0x141ad1150, uiserverlistdialog.cpp:310-343): replaces m_servers keyed by server name.</summary>
    public void ReceiveServerList(Ms2.Net.Packets.ServerList list)
    {
        servers.Clear();
        orderedServers.Clear();
        if (list == null) return;
        ServerTypeName = list.EnvName ?? "";
        // CFeatureManager::SetServerTypeName(packet.ReadString()) (:314): the list's type becomes the live type name (GetServerTypeName,
        // GetServerType, IsTestServerType); an empty name is ignored there. The feature levels stay the start type's (the -env value):
        // the feature manager copied it at startup and SetServerTypeName does not refresh it (featuremanager.cpp:720-725, :1116-1122)
        LobbyFeatures.SetServerTypeName(ServerTypeName);
        foreach (var s in list.Servers)
        {
            if (s == null) continue;
            string name = s.Name ?? "";
            var channels = new SortedSet<ushort>(s.Channels ?? Array.Empty<ushort>()).ToArray();
            servers[name] = s with { Name = name, Channels = channels };
        }
        orderedServers.AddRange(servers.Values.OrderBy(s => s.ServerId));
    }

    /// <summary>GetChannelCount (@0x141ad0f80, :267-272): channels on the currently selected server.</summary>
    public int GetChannelCount() =>
        !string.IsNullOrEmpty(ServerName) && servers.TryGetValue(ServerName, out var s) ? s.Channels.Length : 0;

    /// <summary>OnMessage "OnReset" (@0x141ad1810, :378-386): reloads saved server and channel from options.</summary>
    public void ResetFromOptions(string savedServer, int savedChannel)
    {
        ServerName = savedServer ?? "";
        ServerId = -1;
        SavedChannel = savedChannel;
        Channel = Math.Max(1, savedChannel);
    }

    /// <summary>OnLoadComplete (@0x141ad16b0, uiserverlistdialog.cpp:346-371).</summary>
    public override void OnLoadComplete()
    {
        Connecting = false;
        MarkOpen();
        Channel = Math.Max(1, SavedChannel);
        BuildServerList();
        if (ShowServerList)
        {
            // uiserverlistdialog.cpp:354-357: open UIBannerAdvertisingDialog (0x4eca) while server list is shown.
            bannerOpened = true;
            ShowBannerAdvertising?.Invoke();
        }
        else
        {
            if (Reconnecting) ReconnectRequested?.Invoke();
            else Connect(Channel);
            if (Host?.Entity != null) Host.SetVisible(Host.Entity, false);     // vfunc_8(0) (:366)
        }
        ClearRanking?.Invoke();
    }

    /// <summary>vfunc_67 (@0x141ad1cc0, uiserverlistdialog.cpp:441-449): resets state and releases banner 0x4eca if opened.</summary>
    public override void Close()
    {
        SceneId = 0;
        Connecting = false;
        if (bannerOpened)
        {
            bannerOpened = false;
            HideBannerAdvertising?.Invoke();
        }
        MarkClosed();
    }

    /// <summary>vfunc_13 (@0x141ad19b0, uiserverlistdialog.cpp:396-406): Enter invokes onEnterKey.</summary>
    public bool EnterKey()
    {
        if (IsClosed || Host?.Entity == null) return false;
        Host.Invoke("onEnterKey");
        return true;
    }

    /// <summary>
    /// Steps the selected server by <paramref name="delta"/> (-1 up, +1 down) for gamepad navigation (improvement over
    /// UIServerListDialog, which only accepts mouse clicks on server rows). When the live movie is loaded, updates
    /// <c>m_serverlist.selectedIndex</c> so AS3 dispatches <c>INDEX_CHANGE -&gt; onChangeServer -&gt; OnSelectServer</c>
    /// without re-invoking <c>buildServerList</c>/<c>startPopup</c> (which disables mouseState and locks Confirm/clicks).
    /// </summary>
    public bool StepServer(int delta)
    {
        if (IsClosed || Connecting || orderedServers.Count == 0 || delta == 0) return false;
        int cur = orderedServers.FindIndex(s => s.Name == ServerName);
        int next = cur < 0 ? 0 : Math.Clamp(cur + delta, 0, orderedServers.Count - 1);
        if (next == cur) return false;
        if (Host?.Entity != null && Host.Get(Host.Entity, "m_serverlist") is { } list)
        {
            Host.Set(list, "selectedIndex", next);
            Host.Invoke(list, "validateNow");
            return true;
        }
        var chosen = orderedServers[next];
        ServerName = chosen.Name;
        ServerId = Math.Max(chosen.ServerId, 1);
        Channel = DefaultChannelFor(chosen);
        var (rows, selectedIndex) = BuildChannelListArray(chosen, Channel);
        if (Host?.Entity != null) Host.Invoke("buildChannelList", new AsArray(Host.RT, rows), selectedIndex);
        return true;
    }

    int DefaultChannelFor(ServerListChannelEntry server)
    {
        var ids = ChannelList.Build(server.Channels.Select(c => (int)c), 1, ChannelLimit(), GmGrade());
        if (ids.Count == 0) return 1;
        return ids.Contains(1) ? 1 : ids[0];
    }

    /// <summary>
    /// Steps the selected channel on the current server by <paramref name="delta"/> (-1 prev, +1 next) for gamepad
    /// navigation (improvement over UIServerListDialog, which only accepts mouse clicks on channels).
    /// </summary>
    public bool StepChannel(int delta)
    {
        if (IsClosed || Connecting || delta == 0 || string.IsNullOrEmpty(ServerName) || !servers.TryGetValue(ServerName, out var server)) return false;
        var ids = ChannelList.Build(server.Channels.Select(c => (int)c), Channel, ChannelLimit(), GmGrade());
        if (ids.Count == 0) return false;
        int cur = ids.IndexOf(Channel);
        int next = cur < 0 ? 0 : Math.Clamp(cur + delta, 0, ids.Count - 1);
        if (next == cur) return false;
        SetChannel(ids[next]);
        var (rows, selectedIndex) = BuildChannelListArray(server, Channel);
        if (Host?.Entity != null) Host.Invoke("buildChannelList", new AsArray(Host.RT, rows), selectedIndex);
        return true;
    }

    /// <summary>Triggers the dialog's Back-to-Login popdown (OnSceneLogin, uiserverlistdialog.cpp:414-418) for pad Cancel.</summary>
    public bool BackToLogin()
    {
        if (IsClosed || Connecting) return false;
        SceneId = SceneLoginId;
        TriggerPopdown();
        return true;
    }

    /// <summary>BuildServerList (@0x141ad1d20, uiserverlistdialog.cpp:452-499).</summary>
    public void BuildServerList()
    {
        var table = TableOverride ?? Host?.Model?.Tables?.ServerList ?? ServerListTable.Empty;
        var rows = new List<object>(orderedServers.Count);
        int selectedId = -1;
        int selectedIndex = -1;
        for (int i = 0; i < orderedServers.Count; i++)
        {
            var s = orderedServers[i];
            if (s.Name == ServerName)
            {
                selectedId = s.ServerId;
                selectedIndex = i;
                Channel = Math.Max(1, Math.Min(Channel, s.Channels.Length));
            }
            var info = table.GetOrFirst(s.ServerId);
            if (info != null)
            {
                if (Host != null)
                {
                    bool sm = StreamerMode?.Invoke() == true;
                    string displayLabel = Ms2.Formats.Options.StreamerMode.WorldName(info.Name, sm);
                    rows.Add(Host.Obj(
                        ("label", displayLabel),
                        ("icon", sm ? "" : info.Icon),
                        ("id", s.Name),
                        ("charCnt", (int)s.Characters),
                        ("trafficPercent", s.TrafficPercent)));
                }
            }
            else
            {
                // uiserverlistdialog.cpp:487: missing serverlist.xml row -> box 0x20e with 99999.
                string fmt = Host?.Model?.Tables?.Common(0x20e) ?? "{0}";
                ShowMessageBox?.Invoke(ClientFormat.Format(fmt, 99999));
            }
        }
        ServerId = selectedId;
        if (Host?.Entity != null)
        {
            bool sm = StreamerMode?.Invoke() == true;
            Host.Invoke("buildServerList", new AsArray(Host.RT, rows), selectedIndex, sm ? 0 : Channel, 1, 1);
        }
    }

    /// <summary>OnSelectServer (@0x141ad25a0, uiserverlistdialog.cpp:529-575).</summary>
    public void OnSelectServer(string name)
    {
        if (string.IsNullOrEmpty(name) || !servers.TryGetValue(name, out var server)) return;
        if (ServerName != name) Channel = DefaultChannelFor(server);
        ServerName = name;
        ServerId = Math.Max(server.ServerId, 1);
        var (rows, selectedIndex) = BuildChannelListArray(server, Channel);
        if (Host?.Entity != null) Host.Invoke("buildChannelList", new AsArray(Host.RT, rows), selectedIndex);
    }

    /// <summary>BuildChannelList (@0x141ad3370, uiserverlistdialog.cpp:744-772).</summary>
    public (List<object> Rows, int SelectedIndex) BuildChannelListArray(ServerListChannelEntry server, int selectedChannel)
    {
        var rows = new List<object>();
        int selectedIndex = -1;
        if (server == null || server.Channels.Length == 0) return (rows, selectedIndex);
        var ids = ChannelList.Build(server.Channels.Select(c => (int)c), selectedChannel, ChannelLimit(), GmGrade());
        string chWord = Host?.Model?.Tables?.Common(0x579) ?? "CH";
        for (int i = 0; i < ids.Count; i++)
        {
            int id = ids[i];
            string label = ClientFormat.Format("{0} {1}", chWord, id);
            if (id == selectedChannel) selectedIndex = i;
            if (Host != null)
                rows.Add(Host.Obj(("id", id), ("label", label), ("labelDropdown", label)));
        }
        return (rows, selectedIndex);
    }

    /// <summary>SetChannel (@0x141ad2ea0, uiserverlistdialog.cpp:657-662).</summary>
    public void SetChannel(int channel)
    {
        Channel = channel;
        if (channel != 0) SaveChannel?.Invoke(channel);
    }

    /// <summary>FUN_141ad2560 (@0x141ad2560, :520-526) -> ConnectToServer (@0x141ad2380, :502-517).</summary>
    public bool Connect(int channel)
    {
        if (Connecting) return false;
        SetChannel(channel);
        return ConnectToServer();
    }

    /// <summary>ConnectToServer (@0x141ad2380, uiserverlistdialog.cpp:502-517).</summary>
    public bool ConnectToServer()
    {
        ServerListChannelEntry server = null;
        if (!string.IsNullOrEmpty(ServerName)) servers.TryGetValue(ServerName, out server);
        if (server == null && !ShowServerList && orderedServers.Count > 0)
        {
            // Auto-connect without a saved server name falls back to the first server by id (ServerListPick parity).
            server = orderedServers[0];
            ServerName = server.Name;
            ServerId = Math.Max(server.ServerId, 1);
            Channel = Math.Max(1, Math.Min(Channel, Math.Max(1, server.Channels.Length)));
        }
        if (server == null || server.Addresses == null || server.Addresses.Length == 0) return false;
        int idx = Math.Clamp(PickAddressIndex(server.Addresses.Length), 0, server.Addresses.Length - 1);
        var (addrHost, addrPort) = server.Addresses[idx];
        ServerId = Math.Max(server.ServerId, 1);
        Connecting = true;
        if (Host?.Entity != null) Host.Invoke("requestConnect");
        ConnectRequested?.Invoke(server.Name, ServerId, Channel, addrHost, addrPort);
        return true;
    }

    /// <summary>FUN_141ad2ef0 (@0x141ad2ef0, uiserverlistdialog.cpp:665-671): resets connecting state and enables movie mouse input.</summary>
    public void FailConnect()
    {
        if (IsClosed) return;
        Connecting = false;
        if (Host?.Entity != null) Host.Invoke("failConnect");
    }

    /// <summary>vfunc_79 opcode 12 mode 3 (@0x141ad1080, :298-305): server accepted login and sent character list -> pop down to 0x620001b.</summary>
    public void OnCharacterListReady()
    {
        SceneId = SceneCharacterListId;
        Connecting = false;
        TriggerPopdown();
    }

    /// <summary>OnSceneLogin (@0x141ad3310, uiserverlistdialog.cpp:737-741): closes options 0x4ef3 and pops down.</summary>
    public void TriggerPopdown()
    {
        CloseGameOption?.Invoke();
        if (Host?.Entity != null) Host.Invoke("popdown");
    }

    /// <summary>SetChannels (@0x141ad3030, uiserverlistdialog.cpp:681-692): replaces channels on the selected server.</summary>
    public void SetChannels(IReadOnlyList<ushort> channels)
    {
        if (string.IsNullOrEmpty(ServerName) || channels == null || !servers.TryGetValue(ServerName, out var s)) return;
        var sorted = new SortedSet<ushort>(channels).ToArray();
        var updated = s with { Channels = sorted };
        servers[ServerName] = updated;
        int idx = orderedServers.FindIndex(x => x.Name == ServerName);
        if (idx >= 0) orderedServers[idx] = updated;
    }

    /// <summary>FUN_141ad3260 (@0x141ad3260, uiserverlistdialog.cpp:720-734): waiting ticket dialog cancel.</summary>
    public bool OnWaitingTicketCancel(int button)
    {
        if (button == 0)
        {
            SendWaitingTicketCancel?.Invoke();
            FailConnect();
        }
        return true;
    }

    /// <summary>vfunc_28 (@0x141ad1a30, uiserverlistdialog.cpp:409-438).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (name.Equals("OnGameExit", StringComparison.OrdinalIgnoreCase)) { GameExit?.Invoke(); return true; }
        if (name.Equals("OnGameOption", StringComparison.OrdinalIgnoreCase)) { GameOption?.Invoke(); return true; }
        if (name.Equals("OnSceneLogin", StringComparison.OrdinalIgnoreCase))
        {
            SceneId = SceneLoginId;
            TriggerPopdown();
            return true;
        }
        if (name.Equals("OnSelectServer", StringComparison.OrdinalIgnoreCase) && args is { Length: > 0 })
        {
            OnSelectServer(Rt.ToString(args[0]) ?? "");
            return true;
        }
        if (name.Equals("OnConnectServer", StringComparison.OrdinalIgnoreCase) && args is { Length: >= 2 })
        {
            ServerName = Rt.ToString(args[0]) ?? "";
            int ch = (int)Rt.ToNumber(args[1]);
            Connect(ch);
            return true;
        }
        if (name.Equals("OnEndPopdown", StringComparison.OrdinalIgnoreCase))
        {
            if (SceneId == SceneCharacterListId) EndPopdownToCharacters?.Invoke();
            else if (SceneId == SceneLoginId) EndPopdownToLogin?.Invoke();
            return true;
        }
        return base.OnCallback(name, args);
    }
}
