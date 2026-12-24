using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The login dialog's saved id (uilogindialog, from each data set): OnLoadComplete hands initData the id GameOption stored, with the
/// save id box on when there is one (uilogindialog.cpp:263-279), and OnSaveID stores the box's state into GameOption (:340-348).
/// </summary>
[DataFixture]
public class LoginSavedIdTests
{
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }

    static MovieSource Source()
    {
        if (src == null)
        {
            src = TestData.Movies(new PackSet(DataSets.Dir()));
        }
        return src;
    }

    static (LoginDialogController, Player) Open(string savedId, List<bool> saveIdStates, LoginDialogController.Input? kept = null)
    {
        var c = new LoginDialogController { SavedId = savedId, Kept = kept };
        c.SaveIdChanged += saveIdStates.Add;
        var (rt, p) = Source().Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k.TrimStart('$');
        var h = new UiHost(p, c, new UiModel(null));
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        return (c, p);
    }

    [Test, GameData]
    public void AStoredIdFillsTheIdFieldAndTurnsTheSaveBoxOn()
    {
        var states = new List<bool>();
        var (c, _) = Open("someaccount", states);
        Assert.That(c.Id, Is.EqualTo("someaccount"), "initData's id");
        Assert.That(c.SaveId, Is.True);
        // the movie's initData also answers with OnSaveID when it sets the box, so the state arrives more than once
        Assert.That(states, Is.Not.Empty.And.All.True, "the flag stored into GameOption at load");
    }

    [Test, GameData]
    public void NoStoredIdLeavesTheFieldEmptyAndTheSaveBoxOff()
    {
        var states = new List<bool>();
        var (c, _) = Open("", states);
        Assert.That(c.Id, Is.EqualTo(""));
        Assert.That(c.SaveId, Is.False);
        Assert.That(states, Is.EqualTo(new[] { false }));
    }

    [Test, GameData]
    public void TheSaveBoxStoresItsStateEachTimeItChanges()
    {
        var states = new List<bool>();
        var (c, _) = Open("", states);
        Assert.That(c.OnCallback("OnSaveID", new object[] { true }), Is.True);
        Assert.That(c.OnCallback("OnSaveID", new object[] { false }), Is.True);
        Assert.That(c.SaveId, Is.False);
        Assert.That(states, Is.EqualTo(new[] { false, true, false }));
    }

    /// <summary>Ours: a language switch builds the login screen again; what was typed comes back in place of the stored id.</summary>
    [Test, GameData]
    public void WhatWasTypedIsKeptOverARebuildOfTheScene()
    {
        var typed = new LoginDialogController.Input("typedid", "typedword", false);
        var (c, _) = Open("someaccount", new List<bool>(), typed);
        Assert.That(c.Id, Is.EqualTo("typedid"));
        Assert.That(c.Password, Is.EqualTo("typedword"));
        Assert.That(c.SaveId, Is.False, "the save box as it was left, not on because an id is stored");
        Assert.That(c.Typed(), Is.EqualTo(typed), "the next rebuild keeps the same");
        Assert.That(c.Kept, Is.Null, "used once");
        Assert.That(typed.ToString(), Does.Not.Contain("typed"), "neither the id nor the password in a log line");
    }

    /// <summary>Ours: a second language switch can come before the movie of the first rebuild has loaded: what is carried stays, and
    /// with nothing carried there is nothing typed (not an empty id, which would replace the stored one).</summary>
    [Test]
    public void BeforeTheMovieIsUpWhatWasCarriedIsStillTheTypedInput()
    {
        var typed = new LoginDialogController.Input("typedid", "typedword", true);
        Assert.That(new LoginDialogController { SavedId = "someaccount", Kept = typed }.Typed(), Is.EqualTo(typed));
        Assert.That(new LoginDialogController { SavedId = "someaccount" }.Typed(), Is.Null);
    }

    /// <summary>Ours: a language switch waits while a login is on its way.</summary>
    [Test, GameData]
    public void ConnectingLastsFromTheLoginButtonToTheFailure()
    {
        var (c, _) = Open("someaccount", new List<bool>());
        Assert.That(c.Connecting, Is.False);
        c.OnCallback("OnConnect", Array.Empty<object>());
        Assert.That(c.Connecting, Is.True);
        c.ShowConnectFailure();
        Assert.That(c.Connecting, Is.False);
    }

    [Test, GameData]
    public void NothingIsStoredWhileTheDialogIdles()
    {
        var states = new List<bool>();
        var (_, p) = Open("someaccount", states);
        int n = states.Count;
        for (int i = 0; i < 120; i++) p.Tick();
        Assert.That(states.Count, Is.EqualTo(n), "the state is stored at load and on OnSaveID only, not per frame");
    }

    /// <summary>The locale account box asks only when the player takes the check off (uilogindialog.cpp:355-387): the dialog's load and its
    /// idle frames ask nothing, so a login on a server that knows no such account is never held up. Its answer checks the box again
    /// without a second question, also when the dialog has gone meanwhile.</summary>
    [Test, GameData]
    public void TheLocaleAccountBoxAsksOnlyWhenItsCheckIsTakenOff()
    {
        int asked = 0;
        var c = new LoginDialogController { SavedId = "someaccount" };
        c.LocaleNameRequired += () => asked++;
        var (rt, p) = Source().Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, c, new UiModel(null));
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 60; i++) p.Tick();
        Assert.That(asked, Is.Zero, "the load and the idle frames ask nothing");
        Assert.That(c.OnCallback("OnChkLocaleName", new object[] { true }), Is.True);
        Assert.That(asked, Is.Zero);
        Assert.That(c.OnCallback("OnChkLocaleName", new object[] { false }), Is.True);
        Assert.That(asked, Is.EqualTo(1));
        c.SelectLocaleName();
        for (int i = 0; i < 10; i++) p.Tick();
        Assert.That(asked, Is.EqualTo(1), "the answer asks no second time");
        c.Close();
        Assert.DoesNotThrow(c.SelectLocaleName);
    }
}
