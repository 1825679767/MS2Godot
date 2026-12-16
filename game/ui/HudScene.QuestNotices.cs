using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The quest packet's texts (<see cref="QuestNotices"/>): the story quest's completion banner on the massive event
/// pane, the progress lines of the main player info, the expired notice and the error boxes.
/// </summary>
public partial class HudScene
{
    QuestNotices questNotices;

    /// <summary>The quest packet's notices for this HUD; null when the client's quest data does not load.</summary>
    QuestNotices QuestNoticesFor(Ms2Godot.Net.LiveSession session)
    {
        var book = session.Quests;
        Ms2.Quest.QuestTable table;
        try { table = World.NpcTalk.ClientQuests(assets.Packs); }
        catch (Exception) { return null; }
        if (table == null) return null;
        bool live = Ms2Godot.Net.LiveSession.LiveCheck;
        Ms2Godot.Net.LiveQuestState countState = null;     // the count suffix of a progress line reads the character's records
        var n = new QuestNotices(table, book, () => countState ??= new Ms2Godot.Net.LiveQuestState(book, table, session.GameSession,
            session.CharacterId, hudModel.Player.Level, session.FieldId, _ => null)
        {
            LevelSource = () => session.Me.User?.Level ?? hudModel.Player.Level,
            JobSource = () => session.Me.User?.JobCode,
            StampSource = session.HasStamp,
        })
        {
            Banner = (type, text, ms) =>
            {
                MassiveEventPane();
                massiveEvent?.SetPanel(type, text, ms);
                if (live) GD.Print($"live: quest banner {type} {ms} {text}");
            },
            AppendMessage = (text, category) =>
            {
                playerInfo?.AppendMessage(text, category);
                if (live) GD.Print($"live: quest progress {category} {text}");
            },
            HasPlayerInfo = () => playerInfo != null,
            Line = (text, kind) => ChatLog.AddSystemLine(text, kind),
            ShowNotice = (text, kind, log) =>
            {
                SystemNoticeText(text, kind, log);
                if (live) GD.Print($"live: quest notice {kind} {text}");
            },
            MessageBox = text =>
            {
                MessageBoxQueue.ShowMessageBox(text, 0, null, "");
                if (live) GD.Print($"live: quest message box {text}");
            },
            CommonById = id => hudModel.Tables.Common(id),
            EndTalk = session.EndTalkMode0,   // ShowQuestErrorMessage ends with SendNpcTalkMode0
            AdditionalRate = session.QuestRewards.Rate,
            AdditionalItemRate = session.QuestRewards.ItemRate,
            HasLocalPlayer = () => session.Me.User != null,
            HasRewardNotify = () => true,
            PlayerLevel = () => session.Me.User?.Level ?? hudModel.Player.Level,
            GuildNpcLevel = () => session.Guilds.NpcLevel(6),
            JobGroup = () => session.Me.User?.JobCode ?? 0,
            ItemFitsJob = (itemId, job) => hudModel.Tables.Items.Get(itemId) is { } item && item.IsJobRecommended(job),
            PcBang = () => (session.Me.User?.PcBangGrade ?? 0) > 0,
            HotTimeTotal = all => session.HotTimes.Total(0x31, all),
            SaIgnoreLevel = () => hudModel.Tables.QuestRewardSaIgnoreLevel,
            QuestProgressEnabled = () => hudModel.IsFeatureEnabled(0x6e),
            SubScene = () => MovieLayerHost.Layers.InTalk ? SubSceneId.Talk : SubSceneId.Field,
            ChapterBookEnabled = () => hudModel.IsFeatureEnabled(100),
            ChapterBooks = hudModel.Tables.ChapterBooks,
            OpenChapterBook = ShowChapterBook,
            ShowExpToast = (exp, bonus) => EnsureRewardNotify().ShowExp(exp, bonus),
            ShowMoneyToast = (money, bonus) => EnsureRewardNotify().ShowMoney(money, bonus),
            ShowItemToast = (itemId, grade) => EnsureRewardNotify().ShowItemReward(itemId, grade),
            ShowIconToast = (icon, text, effect) => EnsureRewardNotify().ShowIconNotice(icon, text, effect),
            FieldMissionReward = round => (fieldMissionTable ??= WindowTables.Missions(assets.Packs)).GetReward(round),
            ShowSkillPointToast = (points, subJob) => EnsureRewardNotify().ShowSkillPoint(points, subJob),
            ShowStatPointToast = points => EnsureRewardNotify().ShowStatPoint(points),
            StampOf = questId =>
            {
                if (session.StampEvent() is not { } e) return null;
                int flag = Ms2.Ui.StampEvents.GetStampFlag(e, questId);
                return flag == -1 ? null : (flag != 0, e.Tag);
            },
            ShowStampToast = (msg, special, tag) => EnsureRewardNotify().ShowStamp(msg, special, tag),
        };
        return n;
    }
}
