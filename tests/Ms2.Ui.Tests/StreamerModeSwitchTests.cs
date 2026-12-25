using System;
using System.Collections.Generic;
using System.Linq;
using Ms2.Avm2;
using Ms2.Formats.Options;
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
    internal static void SwitchOpen(string what, UiController c, UiHost h, Action<bool> mode, Func<List<string>> drawn, params string[] names) =>
        SwitchOpen(what, c, h, mode, drawn, 10, names);

    /// <summary><inheritdoc cref="SwitchOpen(string, UiController, UiHost, Action{bool}, Func{List{string}}, string[])"/> <paramref name="ticks"/>: how long the movie turns to the new texts.</summary>
    internal static void SwitchOpen(string what, UiController c, UiHost h, Action<bool> mode, Func<List<string>> drawn, int ticks, string[] names)
    {
        var off = drawn();
        mode(true);
        c.OnStreamerModeChanged();
        Tick(h, ticks);
        var on = drawn();
        mode(false);
        c.OnStreamerModeChanged();
        Tick(h, ticks);
        var again = drawn();
        Assert.Multiple(() =>
        {
            foreach (string n in names) Assert.That(off, Has.Some.Contains(n), $"{what}: the mode off draws {n}");
            Assert.That(on.Where(Real), Is.Empty, what + ": a real name still drawn after the switch");
            Assert.That(on, Has.Count.EqualTo(off.Count), what + ": the same texts in both modes");
            Assert.That(again, Is.EqualTo(off), what + ": switched back");
        });
    }

    internal static UiModel Switched(out Action<bool> set)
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

    /// <summary>A mail being written when the mode is switched, either way: the window follows, the text typed stays, and the mail goes to the
    /// player and quotes the player. The user's own "Player 1" above the quote stays as typed.</summary>
    [Test, GameData]
    public void AMailBeingWritten([Values] bool on)
    {
        var model = Switched(out var mode);
        mode(on);
        model.StreamerNames.Label(Second, false, true);
        string label = StreamerMode.LobbyCharacterName(First, 1, true);
        var c = new MailSendDialogController { FormatId = (id, a) => id == 0x805 ? "Re: " + a[0] : "<br>-----<br>From: " + a[0] + "<br>" + a[3], Names = () => new[] { First } };
        MailSendRequest sent = null;
        c.Send = p => { sent = (MailSendRequest)p; c.OnMailError(2); };   // refused at once: the next one may go
        c.SetReplyMail(new MailInfo { Kind = 1, Id = 5, Sender = First, Title = "Hi", Content = "How are you", SentTime = 77 });
        var h = Load(c, model);
        string typed = label + " & " + label + "2 <b>\n";
        h.Set(h.Child("m_content"), "text", typed + h.Invoke("getContent"));
        Tick(h, 5);
        for (int i = 0; i < 3; i++)
        {
            bool now = on ^ i % 2 == 1;
            mode(now);
            if (i > 0) c.OnStreamerModeChanged();
            Tick(h, 5);
            string content = Convert.ToString(h.Invoke("getContent")), receiver = Convert.ToString(h.Get(h.Child("m_receiver"), "text"));
            c.OnSend();
            Assert.Multiple(() =>
            {
                Assert.That(receiver, Is.EqualTo(now ? label : First), "receiver drawn, step " + i);
                Assert.That(content, Does.Contain("From: " + (now ? label : First)).And.Contain("How are you"), "quote drawn, step " + i);
                Assert.That(content, Does.StartWith(label + " & " + label + "2 <b>"), "typed text, step " + i);
                Assert.That((sent.Receiver, sent.Content.Contains("From: " + First), sent.Content.StartsWith(label + " & " + label + "2 <b>")), Is.EqualTo((First, true, true)), "sent, step " + i);
            });
        }
        // switched while writing, and sent before the window was told
        mode(!on);
        c.OnSend();
        Assert.That((sent.Receiver, sent.Content.Contains("From: " + First)), Is.EqualTo((First, true)));
        // a name the user types stays: a player may be called as the own label
        mode(true);
        model.StreamerNames.Label(Own, true, true);
        h.Set(h.Child("m_receiver"), "text", StreamerMode.NeutralSelfLabel);
        c.OnStreamerModeChanged();
        c.OnSend();
        Assert.That(sent.Receiver, Is.EqualTo(StreamerMode.NeutralSelfLabel));
        mode(false);
    }

    /// <summary>The home window's address line ends with the home's name, which is the owner's name until they change it.</summary>
    [Test, GameData]
    public void TheAddressOfAnOpenHomeWindow()
    {
        var model = Switched(out var mode);
        var env = new HomeInfoDialogTests.Env { AddressText = "Somewhere 3 " + First, OwnAccount = 100 };
        var c = new HomeInfoDialogController(env) { Str = k => k, Common = id => "c" + id, ShowBox = _ => { } };
        var h = Load(c, model);
        string Address() => Rt.ToString(h.Get(h.Child("m_address", h.Child("m_homeInfoPanel")), "text"));
        Assert.That(Address(), Does.Contain(First));
        mode(true);
        c.OnStreamerModeChanged();
        Assert.That(Address(), Is.Empty);
        c.UpdateAddressText();
        Assert.That(Address(), Is.Empty, "a new address while the mode is on");
        mode(false);
        c.OnStreamerModeChanged();
        Assert.That(Address(), Does.Contain(First));
    }

    /// <summary>The banner's reserved hours keep their caption ("reserved", "pending") when only the name in it changes: by a switch, and by
    /// the next day's page with another player at the same hour. The switch slides no page, so no old name is seen going out.</summary>
    [Test, GameData]
    public void TheHoursOfAnOpenBannerWindow()
    {
        var model = Switched(out var mode);
        long now = new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        var mgr = new UgcManager(new UgcBannerDialogTests.EmptyFiles(), model.Tables)
        {
            HasLocalPlayer = () => true, InField = () => true, PlayerName = () => Own, Box = (_, _, _) => { }, ToggleDialog = _ => { }, ServerTime = () => now,
        };
        var ad = model.Tables.FieldBanners.All.First(b => b.Ad == 1);
        int today = UgcReserveDate.FromUnixSeconds(now, 0).Date;
        // the same hours each day, in turn by the one and the other
        mgr.ApplyBannerPacket(new UgcReserveBannerList(ad.Id, Enumerable.Range(0, 4).SelectMany(d => Enumerable.Range(0, 24).Where(hour => hour % 3 < 2)
            .Select(hour => new UgcReserveBannerEntry(UgcReserveDate.PackKey(today + d, hour), (hour + d) % 2 == 0 ? First : Second, (byte)(hour % 3)))).ToArray()));
        Assert.That(mgr.OpenBannerUpload(ad.Id, ad.Field, playerLevel: 50), Is.True);
        var c = new UgcBannerDialogController(mgr);
        const string caption = "s_ugc_banner_lb_slot_icon";
        var h = Load(c, model, ticks: 30, translate: k => k.StartsWith("$" + caption) ? k[1..] + " {0}" : k.TrimStart('$'));
        object list = h.Get(h.Get(h.Entity, "m_reserveList"), "m_list");
        List<string> Captions(string page) => Texts(h.Get(list, page)).Where(t => t.StartsWith(caption + "_reserved") || t.StartsWith(caption + "_pending")).ToList();
        void NextDay()
        {
            h.Invoke(h.Get(h.Entity, "m_btnDateNext"), "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.MouseEvent"), new object[] { "click" }));
            Tick(h, 60);
        }
        string Page() => Rt.ToBoolean(h.GetSlot(h.Entity, "m_next")) ? "m_right" : "m_left";

        double at = Rt.ToNumber(h.Get(h.Get(list, Page()), "x"));
        SwitchOpen("the banner's hours", c, h, mode, () => Captions(Page()), First, Second);
        Assert.That(Rt.ToNumber(h.Get(h.Get(list, Page()), "x")), Is.EqualTo(at), "the page stays in place");
        int hours = Captions(Page()).Count;
        Assert.That(hours, Is.GreaterThan(4));
        NextDay();
        Assert.That(Captions("m_right"), Has.Count.EqualTo(Captions("m_left").Count).And.Count.GreaterThanOrEqualTo(hours), "both pages after the next day");
        mode(true);
        c.OnStreamerModeChanged();
        Tick(h);
        Assert.That(Captions(Page()).Where(Real), Is.Empty);
        mode(false);
    }
}
