using Godot;
using Ms2.Net;
using Ms2.Net.Packets;

namespace Ms2Godot.Net;

/// <summary>
/// The channel: the number the server announced, the list it offers, the change request and the notices around a change. The
/// client's change is a request only: the server answers with GameToGame (<see cref="OnGameToGame"/>), which tears the
/// field down and loads the next server's field; the client has no field reload of its own for a channel change.
/// </summary>
public partial class LiveSession
{
    /// <summary>DAT_1439f4a7c: the channel of the last ServerEnter (starts at 1 as the client's initializer does, data_data_1439ed000.cpp:2072; 0 = the last ServerEnter announced none).</summary>
    int serverChannel = 1;
    /// <summary>DAT_1439f4a80: GetCurrentChannel's value while <see cref="serverChannel"/> is 0.</summary>
    int fallbackChannel = 1;
    ushort[] channelTabs = Array.Empty<ushort>();
    ushort[] classTable = new ushort[8];
    readonly Ms2.Ui.SavedServerAddress savedAddress = new();
    (string Host, ushort Port) activeGameEndpoint;

    internal void NoteGameEndpoint(string endpointHost, ushort endpointPort) => activeGameEndpoint = (endpointHost ?? "", endpointPort);

    /// <summary>UIServerListDialog::EnterGame @0x141ad2c50 (uiserverlistdialog.cpp:633-637): the channel to ask for is m_nChannel (the login's, <see cref="Ms2Godot.Flow.Session.Channel"/>),
    /// else GetCurrentChannel; it becomes the current channel (DAT_1439f4a7c) at once, ServerEnter then replaces it (<see cref="NoteServerEnter"/> shows the notice when they differ). Returns it for the request.</summary>
    short BeginEnterGame()
    {
        int n = Ms2Godot.Flow.Session.Channel;
        if (n == 0) n = CurrentChannel;
        serverChannel = n;
        return (short)n;
    }

    /// <summary>UIServerListDialog::EnterGame's option part (uiserverlistdialog.cpp:642-649), after the enter request went out:
    /// NotifyChangeMyPC when the character is not the saved one, the character (CharSN), GetServer (the picked server's
    /// name), then the channel asked for when it is not 0.</summary>
    void RememberEnterGame(long characterId, short channel)
    {
        bool changed = GameOptions.Current.ConnectOption.CharSN != (ulong)characterId;
        GD.Print($"live: EnterGame saves character {characterId}{(changed ? ", changed: NotifyChangeMyPC" : ", unchanged")}");
        if (changed) Ms2.Ui.NotifyChangeMyPc.Post();
        GameOptions.RememberCharacter((ulong)characterId);
        GameOptions.RememberServer(pickedServer ?? "");
        GameOptions.RememberChannel(channel);
    }

    /// <summary>UIServerListDialog's m_strServer: the name of the server the login picked (ServerListPick).</summary>
    string pickedServer;

    /// <summary>GetCurrentChannel @0x14092f640.</summary>
    public int CurrentChannel => serverChannel == 0 ? fallbackChannel : serverChannel;
    /// <summary>FUN_14092f660 (DAT_1439f4a7c == 0): the server announced no channel in ServerEnter.</summary>
    public bool NoServerChannel => serverChannel == 0;

    /// <summary>The channels of the current server (DynamicChannel kind 1, UIServerListDialog::SetChannels), in the order sent.</summary>
    public IReadOnlyList<ushort> ChannelTabs => channelTabs;

    /// <summary>DAT_143add400, DynamicChannel kind 0's eight values: the highest channel offered per channel group.</summary>
    public IReadOnlyList<ushort> ClassTable => classTable;

    /// <summary>WorldService::FUN_141bd9870 @0x141bd9870: DAT_143add400 at the field's channel group id (GetFieldChannelGroupId; 0 without field data).</summary>
    public int ChannelLimit(int channelGroupId) => classTable[(uint)channelGroupId < (uint)classTable.Length ? channelGroupId : 0];

    /// <summary>The ids UIServerListDialog::BuildChannelList lists for the current server (<see cref="Ms2.Ui.ChannelList"/>); empty before any DynamicChannel kind 1.</summary>
    public List<int> ChannelIds(int channelGroupId)
    {
        int gm = Me.User?.GmGrade ?? 0;
        return Ms2.Ui.ChannelList.Build(channelTabs.Select(t => (int)t), CurrentChannel, ChannelLimit(channelGroupId), gm);
    }

    /// <summary>Raised after each DynamicChannel (UIServerEventDispatcher::vfunc_1 @0x141347410: every listener's Notify; the system menu and the minimap rebuild their channel lists).
    /// UIServerListDialog's own set at EnterGame is <see cref="BeginEnterGame"/>.</summary>
    public event Action ChannelsChanged;

    /// <summary>Raised after a server extension ChannelLoad answer: the channel lists rebuild with the load words.</summary>
    public event Action ChannelLoadsChanged;
    /// <summary>Server extension DesignLabScript: the stored script of the own project the room holds.</summary>
    public event Action<DesignLabScriptMessage> LabScriptReceived;

    /// <summary>A notice by common string id and its {0} argument (-1: none), shown by the HUD (FUN_141275260 /
    /// FUN_1412751b0 with a formatted string).</summary>
    public Action<int, int> ChannelNoticeSink;

    /// <summary>CSceneStateGame::OnServerEnter's channel part (scenestategame.cpp:2068-2082): with channel 0 the previous one
    /// is kept (at least 1) for GetCurrentChannel; with non-zero channel SaveServerAddress stores the current game address;
    /// a channel other than the current one shows string 0x2d7 as a chat line.</summary>
    void NoteServerEnter(short channel)
    {
        int n = (ushort)channel;
        if (n == 0 && serverChannel != 0) fallbackChannel = serverChannel < 1 ? 1 : serverChannel;
        if (n != 0 && CurrentChannel != 0 && CurrentChannel != n) ChannelNoticeSink?.Invoke(0x2d7, n);
        serverChannel = n;
        savedAddress.NoteServerEnter(channel, activeGameEndpoint.Host, activeGameEndpoint.Port);
        // the server list dialog's SetChannel (scenestategame.cpp:2136-2138; uiserverlistdialog.cpp:657-661): m_nChannel, and
        // the options' channel when it is not 0
        Ms2Godot.Flow.Session.Channel = n;
        GameOptions.RememberChannel(n);
        ChannelsChanged?.Invoke();
    }

    /// <summary>
    /// Server extension ChannelLoad (docs/server-extensions.md): the last load the server sent, by channel; the channel lists add
    /// its word to the dropdown label. Stays empty on a server without the extension, so the lists read as the original client's.
    /// </summary>
    public Ms2.Ui.ChannelLoads ChannelLoads { get; } = new();

    /// <summary>The channel's load percent for the channel lists, null with no load for it.</summary>
    public int? ChannelLoad(int channel) => ChannelLoads.Percent(channel);

    /// <summary>The server answers one ask a second per connection; the client keeps to the same pace.</summary>
    const long ChannelLoadAskMs = 1000;
    long lastChannelLoadAsk = long.MinValue / 2;

    /// <summary>
    /// Asks the game server for the channels' load (Extension ChannelLoad) when a channel list opens or changes. Sends nothing on
    /// a connection that did not agree on the extension: a stock server never sees the opcode.
    /// </summary>
    public void RequestChannelLoad()
    {
        if (game?.Session?.Extensions.Has(Ms2.Net.Wire.ServerExtension.ChannelLoad) != true) return;
        long now = System.Environment.TickCount64;
        if (now - lastChannelLoadAsk < ChannelLoadAskMs) return;
        lastChannelLoadAsk = now;
        Send(new ChannelLoadRequest());
        if (LogPackets) GD.Print("live: extension channel load asked");
    }

    /// <summary>An Extension packet: taken only for a command this game connection agreed on; a stray one and unknown commands are dropped.</summary>
    void OnExtension(Ms2.Net.Wire.RawPacket p)
    {
        var agreed = game?.Session?.Extensions ?? Ms2.Net.Wire.ExtensionSet.Empty;
        if (ChannelLoadAnswer.CommandOf(p) == ExtensionCommand.RemoteMotion)
        {
            if (remote == null) return;
            try { if (RemoteMotionIn.Accept(agreed, p, remote.Tracker.Profile) is { } motion) remote.Tracker.InboundEarly(motion); }
            catch (Exception ex) { GD.PushWarning("live: extension remote motion does not read: " + ex.Message); }
            return;
        }
        try { if (SeamlessChannelKept.Accept(agreed, p) is { } word) { seamless.Granted(word); return; } }
        catch (Exception ex) { GD.PushWarning("live: extension seamless channel does not read: " + ex.Message); return; }
        if (ChannelLoadAnswer.CommandOf(p) == ExtensionCommand.BalanceTables)
        {
            OnBalanceTables(agreed, p);
            return;
        }
        ChannelLoadAnswer answer;
        DesignLabScriptMessage script;
        try { answer = ChannelLoadAnswer.Accept(agreed, p); script = DesignLabScriptMessage.Accept(agreed, p); }
        catch (Exception ex) { GD.PushWarning($"live: extension {ChannelLoadAnswer.CommandOf(p)} does not read: {ex.Message}"); return; }
        if (script != null)
        {
            if (LogPackets) GD.Print($"live: extension design lab script project {script.ProjectId} version {script.Version}, {script.Script.Length} characters");
            LabScriptReceived?.Invoke(script);
            return;
        }
        if (answer == null) return;
        ChannelLoads.Set(answer.Percent);
        if (LogPackets) GD.Print($"live: extension channel load {DescribeLoad(answer.Percent)}");
        ChannelLoadsChanged?.Invoke();
    }

    /// <summary>MS2_LIVE_PACKETS: the hello's offer and the agreed set of a connection, as bit masks.</summary>
    static string DescribeExtensions(ClientSession s) =>
        s == null ? "no session" : $"offered 0x{s.Offered.Bits:x} agreed 0x{s.Extensions.Bits:x}";

    /// <summary>MS2_LIVE_PACKETS: a channel load answer as channel=percent pairs.</summary>
    static string DescribeLoad(IReadOnlyDictionary<int, int> load) =>
        load == null ? "none" : string.Join(" ", load.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}={kv.Value}"));

    /// <summary>CNetworkService::OnDynamicChannel @0x14153c4b0 (networkservice.cpp:977).</summary>
    void OnDynamicChannel(DynamicChannelMessage m)
    {
        switch (m)
        {
            case DynamicChannelMessage.Channels c:
                channelTabs = c.Tabs;
                if (LogPackets) GD.Print($"live: game extensions {DescribeExtensions(game?.Session)}");
                break;
            case DynamicChannelMessage.ClassTable t: classTable = t.Values; break;
            default: return;
        }
        GD.Print($"live: dynamic channel {m.GetType().Name} ({channelTabs.Length} channels)");
        ChannelsChanged?.Invoke();
        if (m is DynamicChannelMessage.Channels) RequestChannelLoad();
    }

    /// <summary>
    /// WorldService::FUN_141bc80c0 @0x141bc80c0 (worldservice_1.cpp:4936): the change request. See <see cref="Ms2.Ui.ChannelChange"/>.
    /// MyPC::SendFunctionCube (@0x1415293b0, mypc.cpp:2839-2856) sends both the guide's saved steps and, when in
    /// StateUseFurniture (0x29), FunctionCube mode 5 with the furniture key.
    /// </summary>
    public bool RequestChannel(int channel)
    {
        if (game == null || Migrating) return false;   // Migrating has no client counterpart: there the old socket is gone, as is the sender's connection
        var s = new Ms2.Ui.ChannelChangeState
        {
            HasPlayer = Me.User != null && selfObject >= 0,
            Current = CurrentChannel,
            NoServerChannel = serverChannel == 0,
            ServiceTypeSet = (entry?.Field?.FieldType ?? 0) != 0,
            EmoteActive = selfEmotion == 1,
            Dead = Me.Dead,
        };
        return Ms2.Ui.ChannelChange.Request(channel, s, id => ChannelNoticeSink?.Invoke(id, -1), SendChannelFunctionCube, Send,
            AskToKeepField);
    }

    /// <summary>MyPC::SendFunctionCube (@0x1415293b0, mypc.cpp:2835-2856): the guide states, then FunctionCube mode 5 with the
    /// key whenever the own state is 0x29; the exit after it sends no second mode 5.</summary>
    internal void SendChannelFunctionCube()
    {
        SendGuideStates();
        if (player != null && IsInstanceValid(player) && player.Furniture.BuildChannelLeavePacket() is { } pkt)
            Send(pkt);
    }
}
