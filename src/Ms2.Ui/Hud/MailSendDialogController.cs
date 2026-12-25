using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Ui.Hud;

/// <summary>
/// The mail send window, UIMailSendDialog (client/ms2/uimaillistdialog.cpp:1353-1679, UI id 0x4e4a, type name "MailSendDialog",
/// movie uimailsenddialog): the receiver (an auto-complete input over the buddies and the guild members), the title, the
/// content, and the send. OnSend refuses an empty title (notice 0x247), an empty content (0x248), a title over 100 or a content
/// over 2000 characters (0x244) and a title or content the ban checker refuses (its message), else it sends
/// <see cref="MailSendRequest"/>. The reply data (SetReplyMail, SetReplyData) fills the three fields.
/// <para>The send draft of CUserMail (five keeps, the meso, the fee) has no part in it: OnLoadComplete's ResetSendDraft(0) and
/// UpdateSendFee (usermail.cpp:280, :379) only clear the draft and compute a fee nobody reads (CLua::CalcSendMailFee @0x140676020,
/// luautil.cpp:775, stored in the draft). The exe has no caller of
/// SetSendKeepItem, SetSendKeepAttachment, SetSendMoney, GetSendFee or CreateSendMail, and the send (FUN_1401fc2a0) writes
/// only the receiver, title and content.</para>
/// <para>The block check (CBlockManager::FindBlockedAction(0xb)) is the mail list's onSendMail, see MailListController.
/// The title and the content go through CBanTextChecker::FilterReservedWords (the URL ban words, GetTitleText / GetContentText
/// @0x1419ed4e0 / @0x1419ed6b0) in <see cref="FilterText"/>, which the HUD wires to the checker. FUN_1419ed010 (the m_buddys menu) has no child in this movie.</para>
/// </summary>
public sealed class MailSendDialogController : UiController
{
    public override string Movie => "uimailsenddialog";
    protected override string EntityMethod => "selectRecvName";
    public override string TypeName => "MailSendDialog";
    public override bool KeysWhileTextFocused => true;   // FUN_1422dc3b0(1) in the ctor (uimaillistdialog.cpp:1358)
    /// <summary>UIMailSendDialog's ctor (@0x1419ec180, uimaillistdialog.cpp:1356) has no SetTweenEnabled: m_c4 stays 0, so CloseDialog
    /// unloads at once (FUN_141924330, uidialog.cpp:393) and a following OpenDialog loads it again.</summary>
    protected override bool TweenEnabled => false;

    public const int UiId = 0x4e4a;

    /// <summary>UIDialog m_164 = 1: registers in s_openDialogs.</summary>

    public override int ListedType => UiId;
    /// <summary>The notices: an empty title, an empty content, the limits (s_mail_error_sendmail), the content limit input.</summary>
    public const int EmptyTitleNotice = 0x247, EmptyContentNotice = 0x248, LimitNotice = 0x244, LimitInputNotice = 0x256;
    /// <summary>OnSend's limits.</summary>
    public const int TitleMax = MailSendRequest.TitleMax, ContentMax = MailSendRequest.ContentMax;
    /// <summary>The key codes vfunc_13 forwards: Enter 0x1c, Tab 0xf.</summary>
    public const int EnterKey = 0x1c, TabKey = 0xf;

    /// <summary>FUN_140710590: the send.</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>ShowSystemNotice / FUN_141275260: the notice text.</summary>
    public event Action<string> NoticeText;
    /// <summary>CheckMailTitleText: the refusal message of a title, null when it passes.</summary>
    public Func<string, string> CheckTitle = _ => null;
    /// <summary>CheckContentText: the refusal message of a content, null when it passes.</summary>
    public Func<string, string> CheckContent = _ => null;
    /// <summary>CBanTextChecker::FilterReservedWords: the text as the send reads it (GetTitleText, GetContentText); the HUD wires the checker's.</summary>
    public Func<string, string> FilterText = s => s;
    /// <summary>FUN_1419ed7f0: the names the receiver completes (the buddies, then the guild members but the player).</summary>
    public Func<IEnumerable<string>> Names = () => Array.Empty<string>();
    /// <summary>The dialog closed.</summary>
    public event Action Closed;

    /// <summary>The window drawn by the engine; null: the movie's.</summary>
    public IMailSendWindow Native { get; set; }

    public override AsObject FindEntity() => Native != null ? Native.Open(Host) : base.FindEntity();
    public override bool CoversStage => Native is { CoversStage: true };
    public override bool EscapeKey() => !IsClosed && Native?.StepBack() == true || base.EscapeKey();

    protected override bool AlignEntity(double stageW, double stageH)
    {
        if (Native == null) return base.AlignEntity(stageW, stageH);
        if (CoversStage) { SetPositionInt(0, 0); return true; }
        var (w, h) = Native.CentredSize;
        Host.Set(Host.Entity, "x", (stageW - w) / 2);
        Host.Set(Host.Entity, "y", (stageH - h) / 2);
        return true;
    }

    MailInfo reply;
    /// <summary>A reply mail is held (kept until the dialog closes).</summary>
    public bool HasReply => reply != null;
    bool closing;
    /// <summary>The player quoted on screen: their name, the text drawn for them (a label in streamer mode) and the words before it in the
    /// quote. Null without a player's mail.</summary>
    string quotedName, quotedText, quotedLead;


    /// <summary>The mail being answered (SetReplyMail): null is ignored, the dialog keeps the one it has.</summary>
    public void SetReplyMail(MailInfo mail)
    {
        if (mail == null) return;
        reply = mail;
    }

    /// <summary>The reply's date text (GetDateString).</summary>
    public Func<long, string> DateText = t => t.ToString();
    /// <summary>FormatStringId: StringFormat(GetStringCommon(id), args) for the reply ids 0x805 and 0x806.</summary>
    public Func<int, object[], string> FormatId = (_, _) => "";

    /// <summary>OnLoadComplete: UIDialog's, then SetReplyData (ResetSendDraft and UpdateSendFee change nothing shown, see the class).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        closing = waiting = false;
        SetReplyData();
    }

    /// <summary>SetReplyData (@0x1419ecbf0): setData with receiver, title and content of the reply mail; an empty object without one.</summary>
    public void SetReplyData()
    {
        if (Host?.Entity == null) return;
        quotedName = quotedText = quotedLead = null;
        if (reply is not { } m)
        {
            if (Native != null) Native.SetTexts("", "", ""); else Host.Invoke("setData", Host.Obj());
            return;
        }
        // the title and content fields take html: a player's quoted text is shown as typed, so its markup draws no link
        // (the receiver field takes plain text)
        Func<string, string> quote = MailListController.IsPlayerText(m.Kind) ? MessengerController.Escape : s => s;
        string shown = MailListController.IsPlayerText(m.Kind) ? ShownName(m.Sender) : m.Sender;
        string sender = quote(shown), title = quote(m.Title), content = quote(m.Content);
        if (MailListController.IsPlayerText(m.Kind) && !string.IsNullOrEmpty(m.Sender)) (quotedName, quotedText, quotedLead) = (m.Sender, shown, QuoteLead());
        string newTitle = FormatId(0x805, new object[] { title }), newContent = FormatId(0x806, new object[] { sender, DateText(m.SentTime), title, content });
        if (Native != null) { Native.SetTexts(shown, newTitle, newContent); return; }
        Host.Invoke("setData", Host.Obj(("receiver", shown), ("title", newTitle), ("content", newContent)));
    }

    /// <summary>What a window that takes the place of the open one needs: the texts with the colours of the quote, the field with the keys
    /// and what is chosen in it, and the letter that is on its way.</summary>
    public sealed record Draft(string Receiver, string Title, string Content)
    {
        internal uint?[] Colors;
        internal MailField Focused;
        internal int Anchor, Caret;
        internal bool Waiting;
        internal long SentAt;
    }

    /// <summary>What the open window holds. To be read before it goes.</summary>
    public Draft Typed
    {
        get
        {
            var d = new Draft(ReceiverText(), RawTitle(), Content()) { Waiting = waiting, SentAt = sentAt };
            if (Field(MailField.Content) is { HasColours: true } letter && letter.text == d.Content)
            {
                d.Colors = new uint?[d.Content.Length];
                for (int i = 0; i < d.Colors.Length; i++) d.Colors[i] = letter.ColorOf(i);
            }
            for (var f = MailField.Receiver; f <= MailField.Content; f++)
            {
                if (Field(f) is not { } field || Host.Player.Focus != field) continue;
                d.Caret = field.caretIndex;
                (d.Focused, d.Anchor) = (f, d.Caret == field.selectionBeginIndex ? field.selectionEndIndex : field.selectionBeginIndex);
            }
            return d;
        }
    }

    /// <summary>Puts it into a window that took the place of another one. A letter that is on its way stays the only one.</summary>
    public void TypeAgain(Draft was)
    {
        if (Host?.Entity == null) return;
        if (Native != null) Native.Refill(was.Receiver, was.Title, Html(was));
        else
        {
            if (Host.Child("m_receiver") is { } receiver) Host.Set(receiver, "text", was.Receiver);
            if (Host.Child("m_title") is { } title) Host.Set(title, "text", was.Title);
            if (Host.Child("m_content") is { } content) Host.Set(content, was.Colors == null ? "text" : "htmlText", was.Colors == null ? was.Content : Html(was));
        }
        var focused = Field(was.Focused);
        Host.Player.SetFocus(focused, null);
        focused?.setSelection(was.Anchor, was.Caret);
        (waiting, sentAt) = (was.Waiting, was.SentAt);
        Native?.SetWaiting(waiting);
    }

    AsTextField Field(MailField field)
    {
        if (field == MailField.None) return null;
        if (Native != null) return Native.Field(field);
        var child = Host.Child(field switch { MailField.Receiver => "m_receiver", MailField.Title => "m_title", _ => "m_content" });
        return child as AsTextField ?? (child == null ? null : Host.Get(child, "textField") as AsTextField);
    }

    /// <summary>The letter as html that names the colours only: the size of its letters is the window's.</summary>
    static string Html(Draft d)
    {
        var html = new System.Text.StringBuilder(d.Content.Length + 64);
        uint? color = null;
        for (int i = 0; i < d.Content.Length; i++)
        {
            var next = d.Colors?[i];
            if (next != color)
            {
                if (color != null) html.Append("</font>");
                if (next is { } c) html.Append("<font color=\"#").Append((c & 0xffffff).ToString("x6", System.Globalization.CultureInfo.InvariantCulture)).Append("\">");
                color = next;
            }
            switch (d.Content[i])
            {
                case '\r' when i + 1 < d.Content.Length && d.Content[i + 1] == '\n': break;
                case '\r' or '\n': html.Append("<br>"); break;
                case '&': html.Append("&amp;"); break;
                case '<': html.Append("&lt;"); break;
                case '>': html.Append("&gt;"); break;
                case var ch: html.Append(ch); break;
            }
        }
        if (color != null) html.Append("</font>");
        return html.ToString();
    }

    /// <summary>vfunc_65 on a dialog that is already up: the movie's setTopMostLayer.</summary>
    public void BringToFront() { if (Native != null) Native.ToFront(); else Host.Invoke("setTopMostLayer"); }

    /// <summary>vfunc_67: the dialog closes and the reply mail is dropped.</summary>
    public override void Close()
    {
        if (closing) return;
        closing = true;
        reply = null;
        base.Close();
        Closed?.Invoke();
    }

    /// <summary>FUN_1418fccc0 (uichatballoon.cpp:557), vfunc_74's test of a WM_CHAR: a printable character, Backspace and
    /// Escape rebuild the receiver's candidates.</summary>
    public static bool CharChangesText(int ch) => ch >= 0x20 || ch is 8 or 0x1b;

    /// <summary>A key was typed: true when the names are to be found again in the next frame. The window drawn by the engine finds them as
    /// the text changes, and Escape, which closes them there, opens none.</summary>
    public bool KeyTyped(int ch) => Native == null && CharChangesText(ch);

    /// <summary>vfunc_13: Enter forwards onEnterKey and Tab onTabKey; true when handled.</summary>
    public bool OnKeyCode(int code)
    {
        if (Host?.Entity == null) return false;
        switch (code)
        {
            case EnterKey: if (Native != null) Native.EnterKey(); else Host.Invoke("onEnterKey"); return true;
            case TabKey: if (Native != null) Native.TabKey(); else Host.Invoke("onTabKey"); return true;
        }
        return false;
    }

    /// <summary>vfunc_79: Mail (0x54) mode 0x14 with the error code 1 (no such receiver) or 0x19 (to oneself): the receiver is selected.</summary>
    public void OnMailError(int code)
    {
        if (!MailBook.RefusesTaking(code)) Answered();
        if (code is not (1 or 0x19) || Host?.Entity == null) return;
        if (Native != null) Native.SelectReceiver(); else Host.Invoke("selectRecvName");
    }

    public override bool OnCallback(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onsend": OnSend(); return true;
            case "onlimitinput": Notice(LimitInputNotice); return true;
        }
        return false;
    }

    void Notice(int id)
    {
        string t = Model?.Tables.Common(id);
        if (!string.IsNullOrEmpty(t)) NoticeText?.Invoke(t);
    }

    // ---- one letter at a time

    /// <summary>How long a letter that was sent waits for its answer.</summary>
    public const int AnswerMs = 5000;
    /// <summary>The clock.</summary>
    public Func<long> Milliseconds = () => Environment.TickCount64;
    bool waiting;
    long sentAt;

    /// <summary>A letter is on its way and not answered: a second press sends no second one. The window closes when it was taken, a
    /// refusal ends the wait.</summary>
    public bool Waits
    {
        get
        {
            if (waiting && Milliseconds() - sentAt >= AnswerMs) Answered();
            return waiting;
        }
    }

    void Answered()
    {
        if (!waiting) return;
        waiting = false;
        Native?.SetWaiting(false);
    }

    string Content() => (Native != null ? Native.Content : Convert.ToString(Host.Invoke("getContent"))) ?? "";

    string ReceiverText() => Native != null ? Native.Receiver ?? "" : Host.Child("m_receiver") is { } r ? Convert.ToString(Host.Get(r, "text")) ?? "" : "";

    string RawTitle()
    {
        if (Native != null) return Native.Title ?? "";
        return Host.Child("m_title") is { } t && Host.Get(t, "textField") is { } f ? Convert.ToString(Host.Get(f, "text")) ?? "" : "";
    }

    string TitleText() => FilterText(RawTitle());

    string ContentText() => FilterText(RealQuote(Content()));

    /// <summary>The quoted sender of a reply as the receiver gets it: where the quote on screen names a label, the mail sent names the
    /// player, whatever the mode is by now.</summary>
    string RealQuote(string content) => quotedName == null ? content : Requote(content, quotedName);

    /// <summary>The words of the quote's line before the sender's name, plain text; "" when the format has none.</summary>
    string QuoteLead()
    {
        const char mark = '\u0001';
        string s = FormatId(0x806, new object[] { mark.ToString(), "", "", "" }) ?? "";
        int at = s.IndexOf(mark);
        return at <= 0 ? "" : s[(s.LastIndexOfAny(LineEnds, at) + 1)..at];
    }
    static readonly char[] LineEnds = { '\n', '\r', '>', ';' };

    /// <summary>The content with the quoted sender's drawn text replaced. The user may have written the same words themselves, so the
    /// place after the quote's own words comes first; "Player 1" is not found in "Player 12".</summary>
    string Requote(string content, string text)
    {
        if (quotedText == text) return content;
        int at = Find(quotedLead + quotedText);
        if (at >= 0) at += quotedLead.Length;
        else if ((at = Find(quotedText)) < 0) return content;
        return string.Concat(content.AsSpan(0, at), text, content.AsSpan(at + quotedText.Length));

        int Find(string what)
        {
            for (int i = 0; (i = content.IndexOf(what, i, StringComparison.Ordinal)) >= 0; i++)
                if (i + what.Length == content.Length || !char.IsLetterOrDigit(content[i + what.Length])) return i;
            return -1;
        }
    }

    /// <summary>The receiver, when it is a player the window named (not a name the user is typing), and the quoted sender are written again
    /// for the mode; the rest the user wrote stays.</summary>
    public override void OnStreamerModeChanged()
    {
        if (Host?.Entity == null) return;
        string drawn = ReceiverText(), receiver = Host.Model.StreamerNames.RealTyped(drawn);
        if (receiver != drawn || receiver == quotedName || Names().Contains(receiver, StringComparer.Ordinal))
            if (ShownName(receiver) is { Length: > 0 } text && text != drawn)
            {
                if (Native != null) TypeAgain(Typed with { Receiver = text }); else Host.Set(Host.Child("m_receiver"), "text", text);
            }
        if (quotedName == null) return;
        string content = Content(), shown = ShownName(quotedName), again = Requote(content, shown);
        quotedText = shown;
        if (again == content) return;
        TypeAgain(Replaced(Typed, again));
    }

    /// <summary>The draft with a letter that differs in one place: the colours and the caret stay at their words.</summary>
    static Draft Replaced(Draft d, string content)
    {
        string was = d.Content;
        int same = 0, most = Math.Min(was.Length, content.Length), by = content.Length - was.Length;
        while (same < most && was[same] == content[same]) same++;
        int rest = 0;
        while (rest < most - same && was[^(rest + 1)] == content[^(rest + 1)]) rest++;
        uint?[] colors = null;
        if (d.Colors != null)
        {
            colors = new uint?[content.Length];
            for (int i = 0; i < colors.Length; i++) colors[i] = d.Colors[Math.Clamp(i < content.Length - rest ? Math.Min(i, same) : i - by, 0, was.Length - 1)];
        }
        int Moved(int at) => d.Focused != MailField.Content || at <= same ? at : at >= was.Length - rest ? at + by : same;
        return d with { Content = content, Colors = colors, Anchor = Moved(d.Anchor), Caret = Moved(d.Caret) };
    }

    /// <summary>OnSend (@0x1419ed1c0, uimaillistdialog.cpp:1583): the checks in the client's order, then the send. Returns the packet sent (null when refused).</summary>
    public MailSendRequest OnSend()
    {
        if (Host?.Entity == null || Waits) return null;
        string receiver = Host.Model.StreamerNames.RealTyped(ReceiverText()), title = TitleText(), content = ContentText();
        if (title.Length == 0) { Notice(EmptyTitleNotice); return null; }
        if (content.Length == 0) { Notice(EmptyContentNotice); return null; }
        if (title.Length > TitleMax || content.Length > ContentMax) { Notice(LimitNotice); return null; }
        string refused = CheckTitle(title) ?? CheckContent(content);
        if (refused != null) { NoticeText?.Invoke(refused); return null; }
        var p = new MailSendRequest(receiver, title, content);
        (waiting, sentAt) = (true, Milliseconds());
        Native?.SetWaiting(true);
        Send(p);
        return p;
    }

    bool ReceiverFocused(object input) => Rt.ToNumber(Host.Get(input, "focused")) > 0;

    /// <summary>vfunc_74 (a character typed, uimaillistdialog.cpp:1480): with the receiver focused, the names that contain its lower-cased text (trailing blanks trimmed) are the
    /// candidates ({label: name} in an ASDataProvider); an empty text gives an empty list.</summary>
    public void UpdateCandidates()
    {
        if (Host?.Entity == null) return;
        object input = null;
        if (Native != null) { if (!Native.ReceiverFocused) return; }
        else if ((input = Host.Child("m_receiver")) == null || !ReceiverFocused(input)) return;
        string typed = ReceiverText().TrimEnd().ToLowerInvariant();
        var found = new List<string>();
        if (typed.Length > 0)
            foreach (var n in Names())
            {
                string shown = ShownName(n);   // a label in streamer mode: found by the name or by the label, sent as the name
                if (n.ToLowerInvariant().Contains(typed, StringComparison.Ordinal)
                    || !ReferenceEquals(shown, n) && shown.ToLowerInvariant().Contains(typed, StringComparison.Ordinal))
                    found.Add(shown);
            }
        if (Native != null) { Native.SetCandidates(found); return; }
        var dp = Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());
        foreach (string name in found) Host.Invoke(dp, "push", Host.Obj(("label", name)));
        Host.Invoke(input, "setCandidates", dp);
    }
}
