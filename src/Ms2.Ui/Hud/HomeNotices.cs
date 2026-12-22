using System.Globalization;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// The home packets that end in a box, a notice or a chat line: HomeInvite (CSceneStateGame::OnHomeInvite @0x14173a990,
/// scenestategame.cpp:6591-6672) with its box answer FUN_141740280 (:8985), PlayerHost (FUN_14173b5a0, :5086) and the
/// notice kinds of HomeAction (OnHomeAction @0x141738b40, :8321). One instance per session.
/// </summary>
public sealed class HomeNotices
{
    /// <summary>The kinds FUN_1412751b0 is given here.</summary>
    public const int EtcKind = 0x11, SystemKind = TalkKind.SystemNotice;

    /// <summary>GetStringCommon(id).</summary>
    public Func<int, string> Common = MessageBoxData.Common;
    /// <summary>The text to draw for a player's name in a line, notice or box (streamer mode's label, <see cref="UiModel.ShownName"/>).
    /// The book, its answers and the dialogs' refreshes keep the name.</summary>
    public Func<string, string> ShownName = name => name;
    /// <summary>GetStringCommonByKey(key).</summary>
    public Func<string, string> CommonByKey = MessageBoxData.CommonByKey;
    /// <summary>CStringTable::FUN_141811980(1, id): the item name ("" for none).</summary>
    public Func<int, string> ItemName = _ => "";
    /// <summary>CStringTable::FUN_141811980(3, id): the map name ("" for none).</summary>
    public Func<int, string> MapName = _ => "";
    /// <summary>StringIdInterface::FUN_141024e60: a string-id text.</summary>
    public Func<StringIdText, string> StringIdText = t => t.Text ?? "";
    /// <summary>ShowSystemNotice(text, type, 1).</summary>
    public Action<string, int> Notice = (_, _) => { };
    /// <summary>FUN_1412751b0(text, kind): a chat line.</summary>
    public Action<string, int> ChatLine = (_, _) => { };
    /// <summary>The game option's disableHomeRequest (CGameOption settings +9).</summary>
    public Func<bool> RefuseInvite = () => false;
    /// <summary>BlindManager::IsBlocked(0, name).</summary>
    public Func<string, bool> IsBlindBlocked = _ => false;
    /// <summary>CBuddyManager: a blocked buddy by name (FUN_140ae5240) or by character id (FUN_140ae51b0).</summary>
    public Func<string, long, bool> IsBlockedBuddy = (_, _) => false;
    /// <summary>FUN_1418fd6c0(account id): MyPC::SendRequestMoveFieldMode2(0, 0, 0, id, "") to the home.</summary>
    public Action<long> VisitHome = _ => { };
    public Action<IOutPacket> Send = _ => { };
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;

    string F(int id, params object[] args) => ClientFormat.Format(Common(id) ?? "", args);
    string K(string key, params object[] args) => ClientFormat.Format(CommonByKey(key) ?? "", args);

    /// <summary>OnHomeInvite's body; returns the invitation box a mode 2 opened, else null.</summary>
    public MessageBoxData Apply(HomeInvitePacket packet)
    {
        switch (packet)
        {
            case HomeInvitePacket.Request q:
                // OnHomeInviteRequest (:6610-6632).
                if (RefuseInvite()) { Send(new HomeInviteAnswer(q.Name, HomeInviteAnswer.Refused)); return null; }
                long id = q.AccountId;
                string name = q.Name ?? "";
                var box = MessageBoxQueue.CreateWithCallback(F(0x87f, ShownName(name)), 1, (button, data) => Answer(button, data, id, name));
                box.SetTimer(0x14, 1, Common(0x2b8) ?? "");   // 20 s and the countdown line
                box.NoInputBlock = true;                       // FUN_141a02460(1)
                box.Modaless = true;
                box.EnterAllowed = false;                      // FUN_141a024a0(0)
                box.Append(id);
                box.AddStringArg(name);
                ShowBox(box);
                return box;
            case HomeInvitePacket.Result r:
                // OnHomeInviteResult (:6637-6668).
                var (text, withName) = HomeInvitePacket.ResultNotice(r.Code);
                if (text != 0) Notice(withName ? F(text, ShownName(r.Name ?? "")) : Common(text) ?? "", 1);
                return null;
        }
        return null;
    }

    /// <summary>
    /// FUN_141740280 (:8985-9001): yes moves to the inviter's home and answers 1; else a timer button or the timer's expiry
    /// answers 6 and any other answer 2. Always handled.
    /// </summary>
    public bool Answer(int button, MessageBoxData data, long accountId, string name)
    {
        if (button == 0)
        {
            VisitHome(accountId);
            Send(new HomeInviteAnswer(name, HomeInviteAnswer.Accept));
        }
        else if (data != null && (data.Timer.Button != 0 || data.IsTimerExpired)) Send(new HomeInviteAnswer(name, HomeInviteAnswer.TimedOut));
        else Send(new HomeInviteAnswer(name, HomeInviteAnswer.Decline));
        return true;
    }

    /// <summary>FUN_14173b5a0 (:5086-5150): each mode's chat lines of kind 0x11.</summary>
    public void Apply(PlayerHostPacket packet)
    {
        switch (packet)
        {
            case PlayerHostPacket.EnvelopeOpened o:
            {
                ChatLine(K("s_special_item_hongbao_create", ShownName(o.Name ?? ""), ItemName(o.ItemId), ItemName(o.RewardId), o.Count), EtcKind);
                string link = "'event:itemSelect,HongBao," + o.EnvelopeId.ToString(CultureInfo.InvariantCulture) + "'";
                string href = MessengerBrowser.LinkMarkup(link, "#ff8c37", ItemName(o.ItemId));
                // "speical" is the client's spelling of the key.
                ChatLine(K("s_speical_item_hongbao_announce", ShownName(o.Name ?? ""), href, o.Total, ItemName(o.RewardId)), EtcKind);
                break;
            }
            case PlayerHostPacket.EnvelopeShare s:
                ChatLine(s.Got
                    ? K("s_special_item_hongbao_getitem", ShownName(s.Name ?? ""), ItemName(s.ItemId), ShownName(s.Owner ?? ""), ItemName(s.RewardId), s.Count)
                    : CommonByKey("s_special_item_hongbao_cantget") ?? "", EtcKind);
                break;
            case PlayerHostPacket.MassiveOpen m:
                ChatLine(K("s_msg_item_open_massive_open_message", ShownName(m.Name ?? ""), MapName(m.MapId)), EtcKind);
                break;
            case PlayerHostPacket.ExtraReward e:
                if (e.Start > e.End) break;
                ChatLine(K(e.Clear ? "s_msg_item_open_massive_extra_reward_clear" : "s_msg_item_open_massive_extra_reward_start",
                    e.Start, e.End - e.Start), EtcKind);
                break;
        }
    }

    /// <summary>OnHomeAction's notice kinds (:8326-8392); the UGC map event kinds are not handled here.</summary>
    public void Apply(HomeActionPacket packet)
    {
        switch (packet)
        {
            case HomeActionPacket.Notice n:
                Notice(StringIdText(n.Text), 3);
                break;
            case HomeActionPacket.FormattedLine f:
                // FUN_141739220 (:4882-4899): FormatStringId(id, s1, s2, s3, n, s0).
                ChatLine(F(f.StringId, f.Arg1 ?? "", f.Arg2 ?? "", f.Arg3 ?? "", f.Value, f.Arg0 ?? ""), SystemKind);
                break;
            case HomeActionPacket.ChatLine c:
                // Kind 11: dropped for a blind-blocked name or a blocked buddy; FUN_14028ee20(4, text) adds no time stamp.
                if (IsBlindBlocked(c.Name ?? "")) break;
                if (IsBlockedBuddy(c.Name ?? "", c.CharacterId)) break;
                ChatLine(StringIdText(c.Text), SystemKind);
                break;
        }
    }
}
