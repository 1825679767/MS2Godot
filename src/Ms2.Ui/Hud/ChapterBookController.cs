using Ms2.Formats.World;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// The chapter book page, UIChapterBook (client/ms2/uichapterbook.cpp, UI id 0x4f37, type name "ChapterBook", movie
/// uichapterbook), a UIHeadUpDisplay in layer 0x23. A story quest that is a chapter's prologue (CStoryQuest::DecodeStart,
/// stringtable.cpp:174-185) or the epilogue of a chapter whose prologue is rewarded (CStoryQuest::Complete :204-240) blocks the
/// reward notify's toasts and opens it with the chapter book's id (FUN_140e0a850 / FUN_140e0a890). The prologue page shows the
/// chapter's name for 5000 ms; the epilogue page the name, the closing text and the chapter's rewards. The movie's onHide ends
/// it: the epilogue's rewards go to the reward notify and the chat, then the toasts are let through again.
/// </summary>
public class ChapterBookController : UiController
{
    public override string Movie => "uichapterbook";
    protected override string EntityMethod => "alignment";
    protected override bool IsDialog => false;
    public override int LoadLayer => CommonDepth.GuideEvent;    // m_2c = 0x23 (uichapterbook.cpp:56)
    public override string TypeName => "ChapterBook";

    /// <summary>vfunc_48.</summary>
    public const int UiId = 0x4f37;

    /// <summary>The page's hold on the key input layers: vfunc_2 (show, @0x140e0a7d0) is FUN_141901470(0, 0x4f37), the move and attack
    /// channels, and vfunc_3 (hide, @0x140e0a800) gives them back (FUN_141901470(1, 0x4f37)). While it is up the own pc holds state
    /// flag 0x20: no move, jump, cast or pickup key and a shut move gate, and the action keys are off.</summary>
    readonly KeyLayerHold keys = new(KeyLayerHold.MoveAndAttack, UiId);
    protected override KeyLayerHold KeyHold => keys;

    /// <summary>FUN_140e0a850 / FUN_140e0a890 call vfunc_2: the page takes the layers as it opens.</summary>
    public void Show() => keys.Take();

    /// <summary>vfunc_3: the layers given back. The host calls it too when the page leaves without its onHide (the movie replaced
    /// or unloaded), so no route leaves the own pc held.</summary>
    public void Hide() => keys.Give();

    /// <summary>The page holds the key layers.</summary>
    public bool KeysHeld => keys.Held;

    /// <summary>The page's time on screen the client passes to setPrologue.</summary>
    public const int PrologueMilliseconds = 5000;
    /// <summary>The chat line kind of the reward lines (FUN_1412751b0(text, 0x14)).</summary>
    public const int RewardLine = 0x14;

    /// <summary>m_nPrologue / m_nEpilogue: the chapter book id the page opens with (FUN_140e0a850 / FUN_140e0a890).</summary>
    public int Prologue, Epilogue;

    /// <summary>FindRewardNotify(0x4e5d); null when the reward notify is not loaded.</summary>
    public Func<RewardNotifyController> RewardNotify = () => null;
    /// <summary>FUN_1412751b0(text, kind): a line of the chat log.</summary>
    public Action<string, int> Line = (_, _) => { };
    /// <summary>vfunc_3: the host hides the movie.</summary>
    public event Action Hidden;

    /// <summary>
    /// OnLoadComplete @0x140e09b90: UIObject's, then with a prologue and its row setPrologue(the chapter's name, 5000); else
    /// with an epilogue and its row setEpilogue {id, chapter: the name, epilogue: the closing text with the value words
    /// replaced, reward0 and reward1: {icon, name[, count]}}. An item reward without item data is skipped (its slot is not sent).
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Host?.Entity == null) return;
        var tables = Model.Tables;
        if (Prologue != 0)
        {
            if (tables.ChapterBooks.Get(Prologue) != null)
                Host.Invoke(Host.Entity, "setPrologue", tables.ChapterBookName(Prologue), PrologueMilliseconds);
        }
        else if (Epilogue != 0 && tables.ChapterBooks.Get(Epilogue) is { } book)
        {
            string text = tables.ReservedWords.ReplaceValueWords(tables.ChapterBookDesc(Epilogue), Model.ShownSelfName);
            var fields = new List<(string, object)>
            {
                ("id", book.Id), ("chapter", tables.ChapterBookName(Epilogue)), ("epilogue", text),
            };
            for (int i = 0; i < book.Rewards.Count; i++)
            {
                if (RewardObject(book.Rewards[i]) is { } o) fields.Add(("reward" + i, o));
            }
            Host.Invoke(Host.Entity, "setEpilogue", Host.Obj(fields.ToArray()));
        }
    }

    object RewardObject(ChapterBookTable.Reward r)
    {
        var tables = Model.Tables;
        switch (r.Type)
        {
            case 1:
                if (tables.Items.Get(r.ItemId) is not { } item) return null;
                return Host.Obj(("icon", item.IconPath), ("name", tables.ItemName(r.ItemId)), ("count", (uint)r.Count));
            case 3:
                // CommonResource::GetPath(kind): kind 2 is the second icon
                return Host.Obj(("icon", tables.CommonResource(r.Kind == 2 ? "skill_point2_icon_path" : "skill_point_icon_path")),
                    ("name", ClientFormat.Format(tables.Common(r.Kind == 2 ? "s_achieve_reward_skill_point_sub_1" : "s_chapterbook_skill_point"), r.Value)));
            case 2:
                return Host.Obj(("icon", tables.CommonResource("stat_point_icon_path")),
                    ("name", ClientFormat.Format(tables.Common("s_chapterbook_stat_point"), r.Value)));
            default: return null;
        }
    }

    /// <summary>
    /// vfunc_28 @0x140e0a3d0: onHide. The row of the epilogue's book (none after a prologue) hands each reward to the reward notify
    /// when it is loaded: skill points (the toast and the chat line s_reward_notify_skill_point, "_sub_1" for kind 2), stat points
    /// (the toast and s_reward_notify_stat_point) and an item (its toast); both ids are reset, the page hides (vfunc_3) and the
    /// reward notify's toasts are let through.
    /// </summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (base.OnCallback(name, args)) return true;
        if (!string.Equals(name, "onHide", StringComparison.OrdinalIgnoreCase)) return false;
        var tables = Model.Tables;
        var notify = RewardNotify();
        if (tables.ChapterBooks.Get(Epilogue) is { } book && notify != null)
        {
            foreach (var r in book.Rewards)
            {
                switch (r.Type)
                {
                    case 3:
                        notify.ShowSkillPoint(r.Value, r.Kind);
                        Line(ClientFormat.Format(tables.Common(r.Kind == 2 ? "s_reward_notify_skill_point_sub_1" : "s_reward_notify_skill_point"), r.Value), RewardLine);
                        break;
                    case 2:
                        notify.ShowStatPoint(r.Value);
                        Line(ClientFormat.Format(tables.Common("s_reward_notify_stat_point"), r.Value), RewardLine);
                        break;
                    case 1:
                        notify.ShowItemReward(r.ItemId, r.Rank);
                        break;
                }
            }
        }
        Prologue = 0; Epilogue = 0;
        Hide();      // vfunc_3 (@0x140e0a800): the chapters forgotten, FUN_141901470(1, 0x4f37)
        Hidden?.Invoke();
        if (RewardNotify() is { } unblock) unblock.Block = false;    // UnblockToasts @0x141abf210
        return true;
    }
}
