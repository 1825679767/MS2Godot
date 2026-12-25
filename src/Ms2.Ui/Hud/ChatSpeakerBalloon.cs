using Ms2.Formats.Options;

namespace Ms2.Ui.Hud;

/// <summary>
/// A chat line over its speaker's head: UIMessengerBrowser::ShowChatBalloon (@0x141a26f10, uimessenger.cpp:3743), called by
/// the UserChat handler (vfunc_84, :2940; <see cref="MessengerBrowser.ChatBalloon"/>) after the item links are coloured, and
/// PCBase::ShowChatBalloon (@0x14166fff0, pcbase.cpp:1664) on the speaker.
/// <para>
/// No local player, or no PC of the line's name (WorldService::FUN_141bd1420, worldservice_1.cpp:6198: the first of the PC
/// map m_118, the own PC among them, whose GetName is the name), shows nothing (0). The own line while the talk manager
/// is in a talk (GetTalking) is taken (1) and not shown. Else the status option of the type (FUN_14125c820,
/// gameoptionstruct.cpp:1489, <see cref="TypeShows"/>) decides: on, a party (7) line gets the common string 0xaa7
/// (s_messenger_party_chatballoon_prefix) before it, a guild (8) one 0xaa8 (s_messenger_guild_chatballoon_prefix), and the
/// balloon shows when the speaker is the local player or nearer than ChatBalloonDistance (the speaker's m_unk_bc,
/// FUN_140f4a450); 1 either way. Off: 0.
/// </para>
/// <para>
/// PCBase::ShowChatBalloon's first call, vfunc_94(0), is empty for another PC; for the local player
/// (MyPC::vfunc_94 @0x141523010, mypc.cpp:2908) it runs the current state's vfunc_21(0), which in the idle state
/// (StateIdle::vfunc_21 @0x1417ce5b0) starts the leave timer (ChatBalloonDuration) and moves to idle sub-state 6
/// (TalkIdle), wired through <see cref="SpeakerTurn"/> to <c>Player.OnChatSpeak</c> (<see cref="OwnIdleSub.Speak"/>).
/// </para>
/// </summary>
public sealed class ChatSpeakerBalloon
{
    readonly ChatBalloonController balloons;

    /// <summary>WorldService::GetLocalPlayer: the own PC's balloon actor, null when there is none.</summary>
    public Func<ChatBalloonController.Actor> LocalPlayer = () => null;
    /// <summary>WorldService::FUN_141bd1420: the first PC of that name (the own one included), null when none.</summary>
    public Func<string, ChatBalloonController.Actor> FindPc = _ => null;
    /// <summary>A PC of that name is in the field and its body is still being read (ours; the client has every PC of the
    /// field at hand): its line waits for the body (<see cref="ShowWaiting"/>).</summary>
    public Func<string, bool> Awaited = _ => false;
    readonly List<(string Name, string Text, int Type)> waiting = new();
    /// <summary>UITalkManager::GetTalking: a talk is up.</summary>
    public Func<bool> Talking = () => false;
    /// <summary>CGameOption::GetStatus.</summary>
    public Func<GameOption.Status> Status = () => null;
    /// <summary>GetStringCommon(id).</summary>
    public Func<int, string> Common = _ => "";
    /// <summary>CReservedWordTable::ReplaceValueWords.</summary>
    public Func<string, string> ReplaceValueWords = t => t;
    /// <summary>The speaker's vfunc_94(0): the local player's state vfunc_21(0) (<c>Player.OnChatSpeak</c>).</summary>
    public Action<ChatBalloonController.Actor> SpeakerTurn;
    /// <summary>The ChatBalloonDistance constant.</summary>
    public float Distance = 2000;
    /// <summary>Streamer mode: suppresses guild chat balloons.</summary>
    public Func<bool> StreamerMode;

    public ChatSpeakerBalloon(ChatBalloonController balloons) => this.balloons = balloons;

    /// <summary>The common string ids of the party and guild prefixes.</summary>
    public const int PartyPrefix = 0xaa7, GuildPrefix = 0xaa8;

    /// <summary>FUN_14125c820: the status option of a chat type's balloon; 0 normal, 7 party, 8 and 0x17 guild, else off.</summary>
    public static bool TypeShows(GameOption.Status s, int type) => type switch
    {
        0 => s.DisplayNormalChatBalloon,
        7 => s.DisplayPartyChatBalloon,
        8 or 0x17 => s.DisplayGuildChatBalloon,
        _ => false,
    };

    /// <summary>UIMessengerBrowser::ShowChatBalloon(name, text, type): 1 when taken, 0 when not.</summary>
    public int Show(string name, string text, int type)
    {
        if (Ms2.Formats.Options.StreamerMode.SuppressChatBalloon(type, StreamerMode?.Invoke() == true)) return 0;
        var me = LocalPlayer();
        if (me == null) return 0;
        var speaker = FindPc(name ?? "");
        if (speaker == null)
        {
            if (!Awaited(name ?? "")) return 0;
            waiting.RemoveAll(w => w.Name == name);      // the balloon shows the speaker's last line only
            waiting.Add((name ?? "", text, type));
            return 1;
        }
        if (speaker == me && Talking()) return 1;
        var status = Status();
        bool show = status != null && TypeShows(status, type);
        string balloon = "";
        if (type == 7 && show) balloon = Common(PartyPrefix) ?? "";
        else if (type == 8 && show) balloon = Common(GuildPrefix) ?? "";
        balloon += text ?? "";
        float distance = speaker.Distance;
        if (!show) return 0;
        if (speaker == me || distance < Distance) ShowChatBalloon(speaker, balloon);
        return 1;
    }

    /// <summary>Each frame: the lines of speakers who have their body now are shown, those of speakers who left are dropped.</summary>
    public void ShowWaiting()
    {
        if (waiting.Count == 0) return;
        LocalPlayer();      // reads the field's PCs again: a speaker dressed since the last read is found, not taken for gone
        for (int i = 0; i < waiting.Count; i++)
        {
            var w = waiting[i];
            bool here = FindPc(w.Name) != null;
            if (!here && Awaited(w.Name)) continue;
            waiting.RemoveAt(i--);
            if (here) Show(w.Name, w.Text, w.Type);
        }
    }

    /// <summary>PCBase::ShowChatBalloon: vfunc_94(0), the value words, then the PC balloon's text and start (vfunc_2).</summary>
    public void ShowChatBalloon(ChatBalloonController.Actor speaker, string text)
    {
        SpeakerTurn?.Invoke(speaker);
        text = ReplaceValueWords(text ?? "");
        var e = balloons.PcBalloon(speaker);
        if (e == null) return;
        ChatBalloonController.SetText(e, text);
        balloons.Start(e);
    }
}
