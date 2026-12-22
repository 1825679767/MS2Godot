using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;

namespace Ms2.Ui;

/// <summary>
/// The survey dialog's data, UISurveyDialog (client/ms2/uisurveydialog.cpp, UI id 0x4f1a): the dialog the client keeps registered
/// takes HomeAction kind 5 packets whether open or not (HandlePacket @0x140eda1b0). Sub type 4 stores the survey (m_178 owner, m_180
/// id, m_188 flag, m_190 question, m_198 answers) and opens the window; the other sub types print chat lines of common strings
/// 0xc8d-0xc9a; sub type 6 (a result) also closes the window when it shows the same survey.
/// The voting window has no time limit of its own: UISurveyDialog (uisurveydialog.cpp:34-245) has no tick and no time field, and the
/// movie's SurveyDialog class keeps no timer (its only callbacks are OnVote and OnClose); the window stays until a vote, a close or a
/// sub type 6 result.
/// STILL-OPEN: FUN_141924740's exact meaning (the client closes the window with it before sub type 4 opens it again; here
/// "it is open").
/// </summary>
public sealed class SurveyState
{
    public const int UiId = 0x4f1a;
    /// <summary>FUN_1412751b0's kind 0x14 (the system notice line).</summary>
    public const int ChatKind = Ms2.Ui.Hud.TalkKind.SystemNotice;

    public long Owner, Id;
    /// <summary>m_188 == 1: the flag that picks the kind label 0xc8d over 0xc8e.</summary>
    public bool Named;
    public string Text = "";
    public readonly List<string> Answers = new();

    /// <summary>GetStringCommon(id).</summary>
    public Func<int, string> Common = _ => "";
    /// <summary>FUN_1412751b0(text, kind): a chat line.</summary>
    public Action<string, int> Chat = (_, _) => { };
    /// <summary>The name of a player as the screen shows it (streamer mode puts a label in its place).</summary>
    public Func<string, string> ShownName = name => name;
    /// <summary>The own character id (DAT_143ab2828).</summary>
    public Func<long> OwnCharacterId = () => 0;
    /// <summary>FUN_141924630: the window is open.</summary>
    public Func<bool> IsOpen = () => false;
    /// <summary>FUN_141924680: opens the window (it reads this state when its movie has loaded).</summary>
    public Action Open = () => { };
    /// <summary>vfunc_67: closes the window.</summary>
    public Action Close = () => { };
    /// <summary>The packet send (COutPacket, FUN_140710590).</summary>
    public Action<IOutPacket> Send = _ => { };

    /// <summary>"[" + kind + "] " + question, the movie's m_textSurvey (OnLoadComplete @0x140ed9cd0).</summary>
    public string Title => "[" + Kind(Named) + "] " + Text;

    string Kind(bool named) => Common(named ? 0xc8d : 0xc8e) ?? "";
    string Line(int id, params object[] args) => ClientFormat.Format(Common(id) ?? "", args);
    void Say(string text) => Chat(text, ChatKind);

    /// <summary>HandlePacket (@0x140eda1b0).</summary>
    public void OnPacket(SurveyMessage m)
    {
        switch (m)
        {
            case SurveyNone:
                Say(Common(0xc90));
                break;
            case SurveyListing l:                                  // FUN_140eda530
                Say(Line(0xc91, Kind(l.Named), l.Name));
                foreach (var a in l.Answers) Say("- " + a);
                Say(Common(0xc92));
                break;
            case SurveyStopped s:                                  // FUN_140eda3c0
                Say(Line(0xc93, Kind(s.Named), s.Name));
                Say(Common(0xc92));
                break;
            case SurveyChanged c:                                  // FUN_140eda790
                Say(Line(c.NamedB ? 0xc95 : 0xc96, Kind(c.NamedA), c.NameA, c.NameB));
                break;
            case SurveyStarted st:                                 // FUN_140eda980
                Owner = st.Owner; Id = st.Id; Named = st.Named; Text = st.Text;
                Answers.Clear(); Answers.AddRange(st.Answers);
                if (IsOpen()) Close();
                Open();
                if (Owner == OwnCharacterId()) Say(Line(0xc97, Kind(Named), Text));
                break;
            case SurveyAnswered a:                                 // FUN_140edacb0
                Say(Line(0xc98, ShownName(a.Name)));
                break;
            case SurveyResult r:                                   // FUN_140edad50
                Say(Line(0xc99, Kind(r.Named), r.Name));
                foreach (var row in r.Rows)
                {
                    bool noAnswer = row.Answer == null;
                    if (noAnswer && row.Votes == 0) continue;
                    string line = Line(0xc9a, noAnswer ? Common(0xc8f) ?? "" : row.Answer, row.Votes);
                    if (r.Named) foreach (var voter in row.Voters) line += " " + ShownName(voter);
                    Say(line);
                }
                if (IsOpen() && Id == r.Id) Close();
                break;
        }
    }

    /// <summary>SendVote (@0x140eda2b0): the answer index goes out and the window closes.</summary>
    public void Vote(int answer)
    {
        Send(new SurveyVote(Owner, Id, (byte)answer));
        Close();
    }
}
