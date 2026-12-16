using System;
using System.Collections.Generic;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Fail-before contract tests for P14 error hints and non-silent dungeon errors using only pre-existing signatures
/// so reverting DisconnectNotice.cs and DungeonRoomErrorNotice.cs to origin/main compiles and fails directly.
/// </summary>
public class DisconnectHintsFailBeforeTests
{
    static string FakeCommon(int id) => id switch
    {
        0x20f => "Disconnected ({0})",
        0xd38 => "Connection reset",
        _ => "",
    };

    static bool HasHangul(string s)
    {
        if (s == null) return false;
        foreach (char c in s)
            if ((c >= '\uAC00' && c <= '\uD7A3') || (c >= '\u1100' && c <= '\u11FF') || (c >= '\u3130' && c <= '\u318F'))
                return true;
        return false;
    }

    [TestCase(10054, "reset")]
    [TestCase(10060, "timed out")]
    [TestCase(10061, "refused")]
    [TestCase(11001, "resolved")]
    [TestCase(12345, "connection")]
    public void FormatDisconnectAppendsReadableEnglishHintWhileKeepingCode(int code, string expectedWord)
    {
        string text = DisconnectNotice.FormatDisconnect(code, FakeCommon);
        Assert.That(text, Does.Contain(code.ToString()), "must preserve numeric code");
        Assert.That(text, Does.Contain("\n"), "must append a plain-English hint line");
        Assert.That(text.ToLowerInvariant(), Does.Contain(expectedWord));
        Assert.That(HasHangul(text), Is.False, "hints must be English only");
    }

    [Test]
    public void FormatSessionEndedAppendsReadableHint()
    {
        string text = DisconnectNotice.FormatSessionEnded(FakeCommon);
        Assert.That(text, Does.Contain("0"));
        Assert.That(text, Does.Contain("\n"));
        Assert.That(text.ToLowerInvariant(), Does.Contain("login"));
        Assert.That(HasHangul(text), Is.False);
    }

    [TestCase(0)]
    [TestCase(0x22)]
    [TestCase(99)]
    [TestCase(-1)]
    public void UnlistedDungeonRoomErrorIsNotSilent(int code)
    {
        var n = DungeonRoomErrorNotice.Of(code, 0, _ => "", _ => null);
        Assert.That(n.Kind, Is.EqualTo(RoomErrorKind.SystemNotice));
        Assert.That(n.Text, Is.EqualTo($"Cannot enter dungeon (error {code})."));
        Assert.That(HasHangul(n.Text), Is.False);
    }
}

/// <summary>
/// Full P14 coverage: ErrorHints (socket, connect, field-move, login refusal) and DisconnectNotice two-button
/// "Return to Login" / "Exit Game" box on the real uimessagebox.gfx movie (KMS restore and GMS2 data).
/// </summary>
[DataFixture]
public class ErrorHintsTests
{
    static bool HasHangul(string s)
    {
        if (s == null) return false;
        foreach (char c in s)
            if ((c >= '\uAC00' && c <= '\uD7A3') || (c >= '\u1100' && c <= '\u11FF') || (c >= '\u3130' && c <= '\u318F'))
                return true;
        return false;
    }

    [Test]
    public void SocketAndConnectHintsCoverCommonWinsockCodesWithoutHangul()
    {
        int[] codes = { 0, 7, 10051, 10052, 10053, 10054, 10060, 10061, 10064, 10065, 11001, 11002, 55555 };
        foreach (int code in codes)
        {
            string hint = ErrorHints.SocketHint(code);
            Assert.That(hint, Is.Not.Null.And.Not.Empty, $"code {code}");
            Assert.That(HasHangul(hint), Is.False, $"code {code}");

            string conn = FrontEndConnection.ConnectFailedWithHint(code, id => id == 0x20e ? "Cannot connect ({0})" : "");
            Assert.That(conn, Does.Contain(code.ToString()).And.Contain(hint));

            string disc = FrontEndConnection.DisconnectedWithHint(code, id => id == 0x20f ? "Disconnected ({0})" : "");
            Assert.That(disc, Does.Contain(code.ToString()).And.Contain(hint));
        }

        // Empty base string still yields a readable fallback with code.
        string emptyBase = ErrorHints.AppendSocketHint("", 10060);
        Assert.That(emptyBase, Does.Contain("10060").And.Contain("timed out"));

        string giveUp = DisconnectNotice.FormatGiveUp(id => id == 0x20f ? "Disconnected ({0})" : "");
        Assert.That(giveUp, Does.Contain("7").And.Contain("reconnect"));
    }

    [Test]
    public void FieldMoveAndLoginRefusalHintsEnrichOnlyGenericNumericErrors()
    {
        // Known field move error keeps exact text (no redundant hint).
        string knownMove = FieldMoveError.TextWithHint(8, k => "[" + k + "]");
        Assert.That(knownMove, Is.EqualTo("[s_move_err_no_server]"));

        // Unknown/unlisted field move error appends readable hint + keeps numeric code.
        string unknownMove = FieldMoveError.TextWithHint(64, k => k == FieldMoveError.DefaultKey ? "Error ({0})" : "");
        Assert.That(unknownMove, Does.Contain("64").And.Contain("Map transfer failed"));
        Assert.That(HasHangul(unknownMove), Is.False);

        // Missing string table still yields non-empty hint.
        string missingTableMove = FieldMoveError.TextWithHint(64, _ => "");
        Assert.That(missingTableMove, Does.Contain("64").And.Contain("Map transfer failed"));

        // Login refusal: specific result (e.g. 1 = bad ID) unchanged; result 16 (bare error int) and unlisted result (99) get hints.
        var specific = LoginRefusalBox.EnrichHint(MessageBoxQueue.Create(0, "Bad ID", null, ""), 1, 0);
        Assert.That(specific.Msg, Is.EqualTo("Bad ID"));

        var numeric = LoginRefusalBox.EnrichHint(MessageBoxQueue.Create(0, "Error 42", null, ""), 16, 42);
        Assert.That(numeric.Msg, Does.Contain("42").And.Contain("Login failed"));
        Assert.That(HasHangul(numeric.Msg), Is.False);

        var unlisted = LoginRefusalBox.EnrichHint(MessageBoxQueue.Create(0, "Unknown", null, ""), 99, 7);
        Assert.That(unlisted.Msg, Does.Contain("99").And.Contain("7").And.Contain("Unexpected login error"));
        Assert.That(HasHangul(unlisted.Msg), Is.False);
    }

    [Test]
    [GameData]
    public void DisconnectBoxShowsReturnToLoginAndExitGameOnRealMovie()
    {
        var dir = DataSets.Dir();
        var packs = TestData.Packs(dir);
        string lang = packs.Exists("Xml", "string/kr/stringcommon.xml") ? "kr" : "en";
        var model = new UiModel(GameTables.Shared(packs, lang));
        var c = new MessageBoxController { PlaySound = _ => { } };
        var (rt, p) = TestData.Movies(packs).Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280;
        p.StageH = 720;
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, "load uimessagebox: " + string.Join("; ", rt.Errors));

        int returned = 0, exited = 0;
        var box = DisconnectNotice.BuildDisconnectBox(
            DisconnectNotice.FormatDisconnect(10054, model.Tables.Common),
            onReturnToLogin: () => returned++,
            onExitGame: () => exited++);

        Assert.That(box.Type, Is.EqualTo(1));
        Assert.That(box.Btn0, Is.EqualTo(DisconnectNotice.ReturnToLoginLabel));
        Assert.That(box.Btn1, Is.EqualTo(DisconnectNotice.ExitGameLabel));
        Assert.That(box.EnterAllowed, Is.True);
        Assert.That(box.NoEscape, Is.True);

        Assert.That(c.ShowMessage(box), Is.EqualTo(1));
        for (int i = 0; i < 3; i++) p.Tick();
        Assert.That(rt.Errors, Is.Empty);

        // Verify the real AS3 movie's button0 and button1 received the labels.
        var mbox = c.MovieBox() as AsDisplayObject;
        Assert.That(mbox, Is.Not.Null);
        Assert.That(Rt.ToString(host.Get(host.Child("m_button0", mbox), "label")), Is.EqualTo(DisconnectNotice.ReturnToLoginLabel));
        Assert.That(Rt.ToString(host.Get(host.Child("m_button1", mbox), "label")), Is.EqualTo(DisconnectNotice.ExitGameLabel));

        // Escape must NOT accidentally trigger Exit Game.
        c.ProcessKey("escape");
        p.Tick();
        Assert.That(exited, Is.EqualTo(0));
        Assert.That(returned, Is.EqualTo(0));
        Assert.That(c.IsIdle, Is.False);

        // Enter triggers Return to Login (button 0), never Exit Game.
        c.ProcessKey("enter");
        p.Tick();
        Assert.That(returned, Is.EqualTo(1));
        Assert.That(exited, Is.EqualTo(0));

        // Open again and click button 1 ("Exit Game") -> triggers Exit Game, never Return to Login.
        var box2 = DisconnectNotice.BuildDisconnectBox("Disconnected (10060)", () => returned++, () => exited++);
        Assert.That(c.ShowMessage(box2), Is.EqualTo(1));
        for (int i = 0; i < 3; i++) p.Tick();
        var btn1 = host.Child("m_button1", c.MovieBox() as AsDisplayObject) as AsDisplayObject;
        Assert.That(btn1, Is.Not.Null);
        var b = btn1.GetBounds(null);
        p.Click(b.X + b.W / 2, b.Y + b.H / 2);
        p.Tick();
        Assert.That(exited, Is.EqualTo(1));
        Assert.That(returned, Is.EqualTo(1));
    }
}
