using Ms2.Formats.World;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// The npcs' idle monologue balloons: CNpc::UpdateMonologue (@0x141099370, npcactorandvibrate.cpp:2049), run from each
/// npc's frame (CNpc::vfunc_53, :2374), CNpc::ResetMonologueTimer (@0x141099580) and UITalkManager::ShowNpcMonologue
/// (@0x141b20790, uitalkcinematic.cpp:1578), which shows the picked &lt;monologue&gt; in the npc's chat balloon through
/// PCBase::ShowChatBalloon (@0x14166fff0, pcbase.cpp:1664).
/// <para>
/// Per npc two counters: m_nDE0, the ms since the last show or stop, and m_nDE4, a random head start (both 0 from the CNpc
/// constructor, :497, then drawn by the setup from the npc's row, <see cref="Spawn"/>). An npc with no quest mark (quest state 4) and a balloon not kept for a chat: while the balloon is
/// active, MonologueShowTime ms stop it; else, once m_nDE0 + m_nDE4 reaches MonologueInterval + MonologueRandom, the talk
/// manager shows a monologue. Either way the timer resets. The three constants are MS2Ticks: seconds in constants.xml,
/// held in ms (ParseTick, stringconversionhelpers.cpp:63).
/// </para>
/// <para>
/// An affinity npc (a maid: CNpc::vfunc_128, m_nE48 above 0, with a CNpc::GetMaid record) asks ShowNpcMonologue for kind 7
/// when its maid is not expired and kind 8 when it is (<see cref="KindOf"/>); every other npc asks for kind 9.
/// </para>
/// </summary>
public sealed class NpcMonologue
{
    /// <summary>One npc's monologue state (CNpc m_nDE0 / m_nDE4).</summary>
    public sealed class Npc
    {
        public int ObjectId;
        public int NpcId;
        /// <summary>The npc's chat balloon actor (its CNpc::vfunc_85 entity is asked for each frame).</summary>
        public ChatBalloonController.Actor Balloon;
        public int Elapsed;          // m_nDE0
        public int HeadStart;        // m_nDE4
    }

    readonly ChatBalloonController balloons;
    readonly NpcScriptTable scripts;

    /// <summary>MonologueInterval, MonologueRandom and MonologueShowTime, in ms.</summary>
    public uint IntervalMs = 15000, RandomMs = 10000, ShowTimeMs = 5000;
    /// <summary>GFxSceneService FUN_1422b9ea0: a sub scene (a talk or cut scene) is up, no monologue runs.</summary>
    public Func<bool> InSubScene = () => false;
    /// <summary>The npc's quest state (m_questState.m_state); 4 is no mark.</summary>
    public Func<Npc, int> QuestState = _ => 4;
    /// <summary>UITalkManager m_nNpcId: the object id of the npc in talk, 0 when none (GetTalking).</summary>
    public Func<int> TalkingObjectId = () => 0;
    /// <summary>The content text as shown: its object words (ReplaceObjectWords, run at load by CScriptContent::vfunc_2), then ReplaceValueWords.</summary>
    public Func<string, string> Resolve = t => t;
    /// <summary>CEffectService::PlayVoiceAt(voice, the npc's position).</summary>
    public Action<Npc, string> PlayVoice = (_, _) => { };
    /// <summary>
    /// FUN_140767ff0 and GetRandomRange: the client's s_random (an Unk_Random seeded by GetTickCountMs2() + rand(),
    /// questmasktable.cpp:381).
    /// </summary>
    public Func<uint> Rand;

    /// <summary>
    /// The kind ShowNpcMonologue asks of the npc's scripts (uitalkcinematic.cpp:1585-1593): 9, or 7/8 for a maid npc
    /// (<see cref="KindOf"/>).
    /// </summary>
    public Func<Npc, int> Kind = _ => 9;

    /// <summary>
    /// FUN_1416fb400 for a maid npc's line (vfunc_128 true): the maid's reserved words in the text. FUN_1410943b0 only; the
    /// monologue's own ShowNpcMonologue shows the text as written.
    /// </summary>
    public Func<Npc, string, string> MaidWords = (_, t) => t;

    /// <summary>
    /// ShowNpcMonologue's kind (uitalkcinematic.cpp:1585-1593): an npc with a maid uid (vfunc_128: m_nE48 above 0) whose
    /// CNpc::GetMaid record exists is an affinity npc, 8 when CMaid::IsExpired (the expiry is before the server time) else 7;
    /// every other npc 9. <paramref name="maid"/> is null for no record.
    /// </summary>
    public static int KindOf(long maidUid, Ms2.Net.Packets.MaidRecord maid, long serverTime) =>
        maidUid > 0 && maid != null ? (maid.IsExpired(serverTime) ? 8 : 7) : 9;

    public NpcMonologue(ChatBalloonController balloons, NpcScriptTable scripts)
    {
        this.balloons = balloons; this.scripts = scripts;
        var shared = new QuestRandom(unchecked((int)Environment.TickCount64 + Random.Shared.Next(0x8000)));
        Rand = shared.Next;
    }

    /// <summary>
    /// The npc's monologue state as CNpc::vfunc_124 (@0x141090d60, npcactorandvibrate.cpp:2115) leaves it: the setup from the
    /// npc's row ends with ResetMonologueTimer, so each npc starts with its own head start and the npcs added on one frame (a
    /// field load) do not all show their first monologue together.
    /// </summary>
    public Npc Spawn(int objectId, int npcId, ChatBalloonController.Actor balloon)
    {
        var n = new Npc { ObjectId = objectId, NpcId = npcId, Balloon = balloon };
        ResetTimer(n);
        return n;
    }

    /// <summary>CNpc::UpdateMonologue(fTime), <paramref name="seconds"/> the frame time.</summary>
    public void Update(Npc n, float seconds)
    {
        if (InSubScene()) return;
        if (QuestState(n) != 4) return;
        var balloon = balloons.NpcBalloon(n.Balloon);
        if (balloon == null || balloon.Kept) return;
        int ms = (int)(seconds * 1000.0f);         // FUN_14028d260
        if (balloon.Active)
        {
            n.Elapsed += ms;
            if ((uint)n.Elapsed >= ShowTimeMs)
            {
                balloons.Stop(balloon);              // vfunc_3
                ResetTimer(n);
            }
        }
        else
        {
            n.Elapsed += ms;
            if ((uint)(n.Elapsed + n.HeadStart) >= IntervalMs + RandomMs)
            {
                Show(n);
                ResetTimer(n);
            }
        }
    }

    /// <summary>
    /// CNpc::ResetMonologueTimer: m_nDE0 0; with a MonologueRandom, m_nDE4 = an Unk_Random seeded by the object id times
    /// GetRandomRange(MonologueRandom, 0), its first draw mod MonologueRandom.
    /// </summary>
    public void ResetTimer(Npc n)
    {
        n.Elapsed = 0;
        if (RandomMs == 0) return;
        int range = (int)(Rand() % RandomMs);       // GetRandomRange(n, 0): Range(n, 0)
        var r = new QuestRandom(unchecked(n.ObjectId * range));
        n.HeadStart = (int)(r.Next() % RandomMs);
    }

    /// <summary>
    /// UITalkManager::ShowNpcMonologue(npc, friendly): not for the npc in talk; the kind-9 pick (FUN_140856fa0) of the
    /// npc's monologues, its first content shown in the balloon (PCBase::ShowChatBalloon: ReplaceValueWords, SetText,
    /// vfunc_2), and its voice played at the npc when there is no talk.
    /// </summary>
    public void Show(Npc n)
    {
        int talking = TalkingObjectId();
        if (talking == n.ObjectId) return;
        var script = scripts?.PickMonologue(n.NpcId, Kind(n), Rand);
        if (script == null || script.Contents.Count == 0) return;
        var content = script.Contents[0];
        ShowChatBalloon(n, content.Text);
        if (talking == 0 && !string.IsNullOrEmpty(content.VoiceId)) PlayVoice(n, content.VoiceId);
    }

    /// <summary>
    /// FUN_1410943b0 (@0x1410943b0, npcactorandvibrate.cpp:1392-1410), the line a state shows (StateRegen's popup state 2):
    /// the <paramref name="kind"/> pick (FUN_140856fa0) of the npc's monologues; its first content's text, when not empty, in
    /// the balloon (ShowChatBalloon, a maid npc's text through <see cref="MaidWords"/> first) and its voice at the npc
    /// (PlayVoiceAt, whatever the talk); then the monologue timer resets, picked or not.
    /// </summary>
    public void Line(Npc n, int kind)
    {
        var script = scripts?.PickMonologue(n.NpcId, kind, Rand);
        if (script != null && script.Contents.Count > 0)
        {
            var content = script.Contents[0];
            if (!string.IsNullOrEmpty(content.Text)) ShowChatBalloon(n, MaidWords(n, content.Text));
            if (!string.IsNullOrEmpty(content.VoiceId)) PlayVoice(n, content.VoiceId);
        }
        ResetTimer(n);
    }

    /// <summary>PCBase::ShowChatBalloon: vfunc_94(0) (empty for an npc), the value words, then the balloon's text and start.</summary>
    public void ShowChatBalloon(Npc n, string text)
    {
        text = Resolve(text ?? "");
        var balloon = balloons.NpcBalloon(n.Balloon);
        if (balloon == null) return;
        ChatBalloonController.SetText(balloon, text);
        balloons.Start(balloon);
    }
}
