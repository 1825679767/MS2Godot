using System;
using System.Collections.Generic;
using System.Linq;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;
using static Ms2.Ui.Tests.StreamerRig;

namespace Ms2.Ui.Tests;

/// <summary>The mode is switched while a window is open: what it already drew is drawn again, names to labels and back.</summary>
[DataFixture]
[NonParallelizable]
public class StreamerModeSwitchTests
{
    /// <summary>An open window drawn with the mode off, switched on, and switched off again. Off: it draws <paramref name="names"/>. On: none
    /// of them. Off again: the same texts as at first.</summary>
    static void SwitchOpen(string what, UiController c, UiHost h, Action<bool> mode, Func<List<string>> drawn, params string[] names)
    {
        var off = drawn();
        mode(true);
        c.OnStreamerModeChanged();
        Tick(h);
        var on = drawn();
        mode(false);
        c.OnStreamerModeChanged();
        Tick(h);
        var again = drawn();
        Assert.Multiple(() =>
        {
            foreach (string n in names) Assert.That(off, Has.Some.Contains(n), $"{what}: the mode off draws {n}");
            Assert.That(on.Where(Real), Is.Empty, what + ": a real name still drawn after the switch");
            Assert.That(on, Has.Count.EqualTo(off.Count), what + ": the same texts in both modes");
            Assert.That(again, Is.EqualTo(off), what + ": switched back");
        });
    }

    static UiModel Switched(out Action<bool> set)
    {
        bool on = false;
        var m = Model(false);
        m.StreamerMode = () => on;
        set = v => on = v;
        return m;
    }

    /// <summary>A system mail's own-name word is filled as the mail is read, so the mails already in the book are resolved again.</summary>
    [Test]
    public void ALoadedSystemMailFollowsTheOwnName()
    {
        string own = Own;
        var texts = MailTexts.Empty();
        texts.ReplaceObjectAndValueWords = t => t.Replace("$MyPCName$", own);
        var book = new MailBook(texts);
        var mail = new MailInfo { Kind = 101, Id = 5, Sender = "Guide", Title = "News", Content = "Dear $MyPCName$!", ExpireTime = 100_000 };
        var player = new MailInfo { Kind = 1, Id = 6, Sender = First, Title = "Hi", Content = "Hello", ExpireTime = 100_000 };
        book.Apply(new MailMessage.Listed(new[] { mail, player }), false, 0);
        Assert.That(mail.Content, Is.EqualTo($"Dear {Own}!"));
        own = "Label";
        book.ResolveAgain();
        Assert.That((mail.Sender, mail.Title, mail.Content), Is.EqualTo(("Guide", "News", "Dear Label!")));
        own = Own;
        book.ResolveAgain();
        Assert.That(mail.Content, Is.EqualTo($"Dear {Own}!"));
        Assert.That((player.Sender, player.Title, player.Content), Is.EqualTo((First, "Hi", "Hello")), "a player's mail is not changed");
    }

    [Test, GameData]
    public void AnOpenMailList()
    {
        var model = Switched(out var mode);
        var b = new MailBook(MailTexts.Empty());
        MailInfo Mail(long id, string sender) => new() { Kind = 1, Id = id, Sender = sender, Title = "title" + id, SentTime = id, ExpireTime = 100_000, Meso = new MailRange { Begin = 0 } };
        b.Apply(new MailMessage.Listed(new[] { Mail(10, First), Mail(11, Second) }), false, 0);
        b.Texts.CommonByKey = model.Tables.Common;
        var c = new MailListController(b) { ServerTime = () => 1000, Send = _ => { }, ShowBox = _ => { } };
        var h = Load(c, model);
        b.Apply(new MailMessage.EndList(), true, 0);
        c.Process();
        h.Set(h.Child("m_tab"), "selectedIndex", 1);   // the players' mails
        c.RefreshMailList();
        c.OnCallback("onSelectMail", new object[] { "10" });
        Tick(h);
        SwitchOpen("mail list", c, h, mode, () => Fields(h, h.Get(h.Child("m_list"), "dataProvider"), "sender"), First, Second);
    }
}
