using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// CUserCommandCli's RegisterChat functions (usercommandcli.cpp:770-781, bodies :1973-2097): what each sends or opens through
/// <see cref="UserCommands.Hooks"/>, its guards and its result.
/// </summary>
public class ChatCommandFunctionTests
{
    sealed class Probe
    {
        public readonly List<IOutPacket> Sent = new();
        public readonly List<string> Chat = new(), Notices = new(), Sounds = new(), Pages = new(), Invites = new(), Unported = new();
        public int LeaveBoxes;
        public readonly UserCommands.Hooks Hooks;

        public Probe(bool player = true)
        {
            Hooks = new UserCommands.Hooks
            {
                Send = Sent.Add,
                SendChat = Chat.Add,
                SystemNotice = Notices.Add,
                PlaySound = Sounds.Add,
                Navigate = Pages.Add,
                GuildInvite = Invites.Add,
                ConfirmLeaveGuild = () => LeaveBoxes++,
                HasPlayer = () => player,
                Unported = (n, _) => { Unported.Add(n); return 1; },
            };
        }
    }

    static readonly UserCommands Commands = new() { Common = key => "common:" + key };

    [Test]
    public void PartyInviteSendsOneNameWithTheSoundUnlessNoPlayerOrHideAndSeek()
    {
        var p = new Probe();
        Assert.That(Commands.Execute("/PartyInvite Bob", p.Hooks), Is.EqualTo(1));
        Assert.That(Commands.Execute("/PartyInvite", p.Hooks), Is.EqualTo(1), "no argument: nothing");
        Assert.That(Commands.Execute("/PartyInvite Bob Ann", p.Hooks), Is.EqualTo(1), "two arguments: nothing");
        Assert.That(p.Sent, Is.EqualTo(new IOutPacket[] { new PartyInviteRequest("Bob") }));
        Assert.That(p.Sounds, Is.EqualTo(new[] { "PC_InviteSuccess" }));

        var hidden = new Probe();
        hidden.Hooks.HideAndSeekSide = () => 2;
        Assert.That(Commands.Execute("/PartyInvite Bob", hidden.Hooks), Is.EqualTo(1));
        var none = new Probe(player: false);
        Assert.That(Commands.Execute("/PartyInvite Bob", none.Hooks), Is.EqualTo(1));
        Assert.That(hidden.Sent.Concat(none.Sent), Is.Empty);
        Assert.That(p.Unported.Concat(hidden.Unported).Concat(none.Unported), Is.Empty);
    }

    [Test]
    public void PartyLeaveAndReadyCheck()
    {
        var p = new Probe();
        Assert.That(Commands.Execute("/PartyLeave", p.Hooks), Is.EqualTo(1));
        Assert.That(Commands.Execute("/PartyVoteReady", p.Hooks), Is.EqualTo(1));
        p.Hooks.IsPartyLeader = () => true;
        Assert.That(Commands.Execute("/PartyVoteReady", p.Hooks), Is.EqualTo(1));
        Assert.That(p.Sent, Is.EqualTo(new IOutPacket[] { new PartyLeaveRequest(), new PartyReadyCheckRequest() }));
        Assert.That(p.Notices, Is.EqualTo(new[] { "common:s_party_err_can_use_only_chief" }), "not the leader: the notice only");

        var hidden = new Probe();
        hidden.Hooks.HideAndSeekSide = () => 1;
        Commands.Execute("/PartyLeave", hidden.Hooks);
        Assert.That(hidden.Sent, Is.Empty);
    }

    [Test]
    public void HomeInviteGuildAndSuperWorldChat()
    {
        var p = new Probe();
        Assert.That(Commands.Execute("/HomeInvite Bob", p.Hooks), Is.EqualTo(1));
        Assert.That(Commands.Execute("/HomeInvite", p.Hooks), Is.EqualTo(1));
        Assert.That(Commands.Execute("/SuperWorldChat 20300001", p.Hooks), Is.EqualTo(1));
        Assert.That(Commands.Execute("/SuperWorldChat x", p.Hooks), Is.EqualTo(1));
        Assert.That(Commands.Execute("/SuperWorldChat", p.Hooks), Is.EqualTo(1));
        Assert.That(p.Sent, Is.EqualTo(new IOutPacket[]
        {
            new HomeInviteRequest("Bob"), SuperWorldChatRequest.Select(20300001), SuperWorldChatRequest.Select(0), SuperWorldChatRequest.Clear(),
        }));
        Assert.That(Commands.Execute("/GuildInvite Ann Bob", p.Hooks), Is.EqualTo(1));
        Assert.That(Commands.Execute("/GuildInvite", p.Hooks), Is.EqualTo(1));
        Assert.That(p.Invites, Is.EqualTo(new[] { "Ann", "" }), "argument 0, or \"\"");
        Assert.That(Commands.Execute("/GuildLeave", p.Hooks), Is.EqualTo(1));
        Assert.That(p.LeaveBoxes, Is.EqualTo(1));
        Assert.That(p.Unported, Is.Empty);
    }

    [Test]
    public void SearchMaviewOpensTheSearchAddressOrReturnsZeroWithoutTheBrowser()
    {
        var p = new Probe();
        Assert.That(Commands.Execute("/SearchMaview red  slime", p.Hooks), Is.EqualTo(1));
        Assert.That(p.Pages, Is.EqualTo(new[] { "maview:/Main/Search?tk=red  slime" }), "the whole argument text");
        p.Hooks.Navigate = null;
        Assert.That(Commands.Execute("/SearchMaview x", p.Hooks), Is.EqualTo(0));
    }

    [Test]
    public void ChannelStepsWrapAtTheServersChannels()
    {
        Probe At(int current, int? count, bool noChannel = false)
        {
            var p = new Probe();
            p.Hooks.CurrentChannel = () => current;
            p.Hooks.ChannelCount = () => count;
            p.Hooks.NoServerChannel = () => noChannel;
            return p;
        }
        var a = At(3, 5);
        Assert.That(Commands.Execute("/MovePrevChannel", a.Hooks), Is.EqualTo(1));
        Assert.That(Commands.Execute("/MoveNextChannel", a.Hooks), Is.EqualTo(1));
        Assert.That(a.Chat, Is.EqualTo(new[] { "/MoveChannel 2", "/MoveChannel 4" }));

        var edge1 = At(1, 5);
        Commands.Execute("/MovePrevChannel", edge1.Hooks);
        var edge5 = At(5, 5);
        Commands.Execute("/MoveNextChannel", edge5.Hooks);
        Assert.That(edge1.Chat.Concat(edge5.Chat), Is.EqualTo(new[] { "/MoveChannel 5", "/MoveChannel 1" }));

        var noList = At(1, null);
        Assert.That(Commands.Execute("/MovePrevChannel", noList.Hooks), Is.EqualTo(0), "from channel 1 without the server list");
        Assert.That(Commands.Execute("/MoveNextChannel", noList.Hooks), Is.EqualTo(0), "next always needs the server list");
        var none = At(0, 5, noChannel: true);
        Assert.That(Commands.Execute("/MovePrevChannel", none.Hooks), Is.EqualTo(1));
        Assert.That(Commands.Execute("/MoveNextChannel", none.Hooks), Is.EqualTo(1));
        Assert.That(noList.Chat.Concat(none.Chat), Is.Empty);
    }
}

/// <summary>Every chat command of table/chatcommand.xml whose chat type is the client function (21) reaches a ported body.</summary>
[DataFixture]
public class ChatCommandTableTests
{
    static string Ui(PackSet packs) => packs.Exists("Xml", "string/kr/stringcommon.xml") ? "kr" : "en";

    [Test]
    [GameData]
    public void EveryFunctionAliasRunsAPortedBody()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var u = GameTables.Shared(packs, Ui(packs)).UserCommands;
        var functions = u.Aliases.Where(a => a.Value.ChatType == UserCommands.FunctionType).ToList();
        Assert.That(functions, Is.Not.Empty, "function aliases in table/chatcommand.xml");
        var unported = new List<string>();
        var hooks = new UserCommands.Hooks { Unported = (n, _) => { unported.Add(n); return 1; }, Send = _ => { }, Navigate = _ => { } };
        foreach (var (alias, _) in functions) u.Execute(alias + " Bob", hooks);
        var names = functions.Select(a => a.Value.Function).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.Ordinal).ToList();
        TestContext.Out.WriteLine($"{DataSets.Var}: {functions.Count} function aliases, {names.Count} functions: {string.Join(", ", names)}");
        Assert.That(unported, Is.Empty, "function aliases whose body is not ported");
    }
}
