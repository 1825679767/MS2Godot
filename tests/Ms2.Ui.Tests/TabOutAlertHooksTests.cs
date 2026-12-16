using System.Collections.Generic;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public class TabOutAlertHooksTests
{
    [Test]
    public void TradeBookRaisesTradeRequestedOnlyWhenPromptOpens()
    {
        var book = new TradeBook
        {
            Common = id => $"#{id:x}",
            ShowBox = _ => { },
            BoxShown = () => false,
        };
        var prompts = new List<string>();
        book.TradeRequested += prompts.Add;

        // Refused by community option -> no prompt, no alert
        book.RefuseTrade = () => true;
        book.OnTrade(new TradeMessage(0) { Name = "TraderA", Id = 10 });
        Assert.That(prompts, Is.Empty);

        // Another box already up -> busy, no prompt, no alert
        book.RefuseTrade = () => false;
        book.BoxShown = () => true;
        book.OnTrade(new TradeMessage(0) { Name = "TraderB", Id = 11 });
        Assert.That(prompts, Is.Empty);

        // Prompt shown -> raises TradeRequested
        book.BoxShown = () => false;
        book.OnTrade(new TradeMessage(0) { Name = "TraderC", Id = 12 });
        Assert.That(prompts, Is.EqualTo(new[] { "TraderC" }));
    }

    [Test]
    public void PartyVoteUiRaisesReadyCheckOnlyWhenUnvotedReadyStarts()
    {
        int alerts = 0;
        var ui = new PartyVoteUi
        {
            SelfCharacterId = 100,
            ShowBox = _ => { },
            ReadyCheckShown = () => alerts++,
        };
        var book = new PartyBook();

        // Kick vote does not trigger ready-check alert
        var kick = PartyVote.Create(PartyVote.KickUser);
        kick.Id = 1; kick.Owner = 200;
        ui.OnStarted(book, kick);
        Assert.That(alerts, Is.Zero);

        // Ready vote where self already voted does not trigger alert
        var voted = PartyVote.Create(PartyVote.Ready);
        voted.Id = 2; voted.Owner = 100;
        voted.Yes.Add(100);
        ui.OnStarted(book, voted);
        Assert.That(alerts, Is.Zero);

        // Ready vote where self has not voted triggers alert
        var ready = PartyVote.Create(PartyVote.Ready);
        ready.Id = 3; ready.Owner = 200;
        ui.OnStarted(book, ready);
        Assert.That(alerts, Is.EqualTo(1));
    }

    [Test]
    public void PartyNoticesRaisesDungeonReadyCheckOnMatchConfirmAndNonLeaderRoomCreate()
    {
        var alerts = new List<string>();
        var notices = new PartyNotices
        {
            SelfCharacterId = 100,
            ShowBox = _ => { },
            DungeonName = id => $"Dungeon{id}",
            DungeonReadyCheckShown = alerts.Add,
        };
        var book = new PartyBook();

        notices.OnApplied(book, new PartyDungeonMatchConfirm(1));
        Assert.That(alerts, Is.EqualTo(new[] { "" }));

        // Non-leader gets dungeon room create box -> alert
        notices.OnApplied(book, new PartyDungeonRoomCreate(42));
        Assert.That(alerts, Is.EqualTo(new[] { "", "Dungeon42" }));
    }
}
