using System;
using System.Collections.Generic;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Contract tests for P14 error hints and non-silent dungeon errors:
/// client socket reason strings stay exact; English hints append only when the client has no specific string
/// (unmapped socket codes, session ended, reconnect give-up, connect-failed fallback, and unlisted dungeon errors).
/// </summary>
public class DisconnectHintsFailBeforeTests
{
    static string FakeCommon(int id) => id switch
    {
        0x20e => "Cannot connect ({0})",
        0x20f => "Disconnected ({0})",
        0xd37 => "Socket closed",
        0xd38 => "Connection reset",
        0xd3d => "Connection refused",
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

    [Test]
    public void FormatDisconnectAndWithHintPreserveExactClientSocketStrings()
    {
        // Retail-exact FormatDisconnect and FormatSessionEnded never append extra lines.
        Assert.That(DisconnectNotice.FormatDisconnect(10053, FakeCommon), Is.EqualTo("Disconnected (Socket closed : 10053)"));
        Assert.That(DisconnectNotice.FormatDisconnect(10054, FakeCommon), Is.EqualTo("Disconnected (Connection reset : 10054)"));
        Assert.That(DisconnectNotice.FormatSessionEnded(FakeCommon), Is.EqualTo("Disconnected (0)"));
        Assert.That(DisconnectNotice.FormatGiveUp(FakeCommon), Is.EqualTo("Disconnected (7)"));

        // WithHint preserves exact client strings when ReasonStringId(code) resolves to a non-empty client string.
        Assert.That(DisconnectNotice.FormatDisconnectWithHint(10053, FakeCommon), Is.EqualTo("Disconnected (Socket closed : 10053)"));
        Assert.That(DisconnectNotice.FormatDisconnectWithHint(10054, FakeCommon), Is.EqualTo("Disconnected (Connection reset : 10054)"));
        Assert.That(FrontEndConnection.DisconnectedWithHint(10054, FakeCommon), Is.EqualTo("Disconnected (Connection reset : 10054)"));
    }

    [TestCase(12345, "connection")]
    [TestCase(99999, "connection")]
    public void UnmappedDisconnectCodeAppendsReadableEnglishHint(int code, string expectedWord)
    {
        string text = DisconnectNotice.FormatDisconnectWithHint(code, FakeCommon);
        Assert.That(text, Does.Contain(code.ToString()), "must preserve numeric code");
        Assert.That(text, Does.Contain("\n"), "must append a plain-English hint line");
        Assert.That(text.ToLowerInvariant(), Does.Contain(expectedWord));
        Assert.That(HasHangul(text), Is.False, "hints must be English only");

        string front = FrontEndConnection.DisconnectedWithHint(code, FakeCommon);
        Assert.That(front, Is.EqualTo(text));
    }

    [Test]
    public void MappedCodeWithoutClientStringFallsBackToEnglishHint()
    {
        // 10060 maps to 0xd3c, which FakeCommon leaves empty -> fallback to English hint.
        string text = DisconnectNotice.FormatDisconnectWithHint(10060, FakeCommon);
        Assert.That(text, Does.Contain("10060"));
        Assert.That(text, Does.Contain("\n"));
        Assert.That(text.ToLowerInvariant(), Does.Contain("timed out"));
        Assert.That(HasHangul(text), Is.False);
    }

    [Test]
    public void SessionEndedAndGiveUpWithHintAppendReadableEnglishHints()
    {
        string ended = DisconnectNotice.FormatSessionEndedWithHint(FakeCommon);
        Assert.That(ended, Does.Contain("0").And.Contain("\n"));
        Assert.That(ended.ToLowerInvariant(), Does.Contain("login"));
        Assert.That(HasHangul(ended), Is.False);

        string giveUp = DisconnectNotice.FormatGiveUpWithHint(FakeCommon);
        Assert.That(giveUp, Does.Contain("7").And.Contain("\n"));
        Assert.That(giveUp.ToLowerInvariant(), Does.Contain("reconnect"));
        Assert.That(HasHangul(giveUp), Is.False);
    }

    [Test]
    public void ConnectFailedWithHintPrefersClientReasonAndFallsBackWhenUnmapped()
    {
        // Mapped code with client string -> prefers client's own reason string (no invented English duplicate).
        string mapped = FrontEndConnection.ConnectFailedWithHint(10061, FakeCommon);
        Assert.That(mapped, Is.EqualTo("Cannot connect (10061)\nConnection refused"));

        // Mapped code missing from string table -> falls back to English hint.
        string missing = FrontEndConnection.ConnectFailedWithHint(10060, FakeCommon);
        Assert.That(missing, Does.Contain("10060").And.Contain("timed out"));
        Assert.That(HasHangul(missing), Is.False);

        // Unmapped code -> falls back to English hint while keeping numeric code visible.
        string unmapped = FrontEndConnection.ConnectFailedWithHint(55555, FakeCommon);
        Assert.That(unmapped, Does.Contain("55555").And.Contain("\n"));
        Assert.That(HasHangul(unmapped), Is.False);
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
/// "To Login" / "Exit Game" box on the real uimessagebox.gfx movie (KMS restore and GMS2 data).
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

            // With no client reason strings, both ConnectFailedWithHint and DisconnectedWithHint fall back to ErrorHints.
            string conn = FrontEndConnection.ConnectFailedWithHint(code, id => id == 0x20e ? "Cannot connect ({0})" : "");
            Assert.That(conn, Does.Contain(code.ToString()).And.Contain(hint));

            string disc = FrontEndConnection.DisconnectedWithHint(code, id => id == 0x20f ? "Disconnected ({0})" : "");
            Assert.That(disc, Does.Contain(code.ToString()).And.Contain(hint));
        }

        // Empty base string still yields a readable fallback with code.
        string emptyBase = ErrorHints.AppendSocketHint("", 10060);
        Assert.That(emptyBase, Does.Contain("10060").And.Contain("timed out"));

        string giveUp = DisconnectNotice.FormatGiveUpWithHint(id => id == 0x20f ? "Disconnected ({0})" : "");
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
        string exact10054 = DisconnectNotice.FormatDisconnect(10054, model.Tables.Common);
        string withHint10054 = DisconnectNotice.FormatDisconnectWithHint(10054, model.Tables.Common);
        Assert.That(withHint10054, Is.EqualTo(exact10054), "mapped socket 10054 keeps exact client string on real data");

        string connect10061 = FrontEndConnection.ConnectFailedWithHint(10061, model.Tables.Common);
        string reason10061 = model.Tables.Common(FrontEndConnection.ReasonId(10061));
        Assert.That(connect10061, Does.Contain("10061").And.Contain(reason10061), "ConnectFailedWithHint uses client reason on real data");

        string unmapped = DisconnectNotice.FormatDisconnectWithHint(99999, model.Tables.Common);
        Assert.That(unmapped, Does.Contain("99999").And.Contain("\n"), "unmapped code appends English hint");

        var box = DisconnectNotice.BuildDisconnectBox(
            withHint10054,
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
