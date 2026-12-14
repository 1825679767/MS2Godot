using Ms2.Formats.World;
using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>
/// NpcTalk mode 10 (UITalkManager::OnTalkPacket, uitalkcinematic.cpp:1046-1076): the packet carries a whole CTalkScript. Sub 1 is the
/// npc's chat balloon; every other sub makes it the talk's own script (m_nFlags 0x10, m_nPage 0, m_nSpecialNpc = the script's npc id).
/// </summary>
public static class SpecialNpcTalk
{
    /// <summary>What the talk does with a mode 10 packet.</summary>
    public enum Action
    {
        /// <summary>Nothing: sub 1 with no content (:1052-1053), the page's npc is not on the field and no talk is open, or a
        /// script with no page (ShowCurrentPage finds none and returns: no send, no close, the open talk stays).</summary>
        None,
        /// <summary>Sub 1: the first content's line in the npc's chat balloon (:1054-1062).</summary>
        Balloon,
        /// <summary>FUN_141b200d0 (:1479-1500): the talk starts on the packet's script (the npc must be on the field).</summary>
        Start,
        /// <summary>ShowCurrentPage (:1075): the talk is open, its page 0 is the packet's.</summary>
        ShowPage,
    }

    /// <summary>The branch of :1051-1075. <paramref name="npcOnField"/>: FindNpcById(nNpcId) found the npc.</summary>
    public static Action Decide(short sub, int contents, bool talking, bool npcOnField)
    {
        if (sub == 1) return contents == 0 || !npcOnField ? Action.None : Action.Balloon;
        if (talking) return contents == 0 ? Action.None : Action.ShowPage;
        if (contents == 0) return Action.None;
        return npcOnField ? Action.Start : Action.None;
    }

    /// <summary>The npc the talk's sounds play at (CNpc::PlayStartSound, PlayEndSound, ShowPage's PlayVoiceAt at GetTalkNpc): the
    /// talk's own npc, else the npc a mode 10 packet named (FUN_141b200d0 sets m_nNpcId although the talk is one without an npc:
    /// its window shows the script's npc, FUN_141b213c0). Null: the voice plays at the local player.</summary>
    public static T SoundNpc<T>(T talking, T packetNpc) where T : class => talking ?? packetNpc;

    /// <summary>The packet's CTalkScript as the client's own script type, so the window runs it as any talk: a kind-0 content is a
    /// cinematic page (its choices go to the pages their goto lists), a kind-1 content is a balloon line shown as a page.</summary>
    public static NpcScriptTable.Script ToScript(NpcTalkMessage.NpcTalkScript p)
    {
        var s = new NpcScriptTable.Script { Kind = "script", RandomPick = p.RandomPick, PopupState = p.PopupState, PopupProp = p.PopupProp };
        foreach (var c in p.Contents)
        {
            var ct = new NpcScriptTable.Content { Text = c.Text, VoiceId = c.Voice, Illust = c.Illust, ButtonSet = c.ButtonSet };
            foreach (var (text, go, _) in c.Choices) ct.Distractors.Add((text, Ids(go)));
            s.Contents.Add(ct);
        }
        return s;
    }

    static int[] Ids(string list)
    {
        var ids = new List<int>();
        foreach (var part in (list ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (int.TryParse(part, out int id)) ids.Add(id);
        return ids.ToArray();
    }
}
