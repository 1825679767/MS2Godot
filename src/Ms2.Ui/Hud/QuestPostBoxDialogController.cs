using Ms2.Avm2;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// The quest postbox, UIQuestPostBoxDialog (client/ms2/uiquestpostboxdialog.cpp, UI id 0x4f56, a UIDialog and a
/// UIQuestEventListener), for its movie uiquestpostboxdialog (QuestPostBoxDialog), toggled by the game menu's quest button
/// (OnQuest, <see cref="GameMenuController.UpdateQuestMenu"/> shows it). It lists the postbox quests the character may take
/// (CQuestManager::FUN_1416d0920) and starts a picked one's talk 100 without an npc (FUN_140e7f920).
/// </summary>
public sealed class QuestPostBoxDialogController : UiController
{
    public const int UiId = 0x4f56;
    public override string Movie => "uiquestpostboxdialog";
    protected override bool TweenEnabled => true;   // UIQuestPostBoxDialog ctor: SetTweenEnabled(1) (uiquestpostboxdialog.cpp:56)
    protected override string EntityMethod => "alignment";
    /// <summary>GetTypeName.</summary>
    public override string TypeName => "QuestPostBoxDialog";

    /// <summary>CQuestManager::FUN_1416d0920 (<see cref="Ms2.Quest.QuestRules.PostboxQuests"/>).</summary>
    public Func<IReadOnlyList<int>> PostboxQuests = Array.Empty<int>;
    /// <summary>FUN_14074bc90: the quest's type (11 without data).</summary>
    public Func<int, int> QuestType = _ => 11;
    /// <summary>GetQuestTitle(quest, false).</summary>
    public Func<int, string> QuestTitle = _ => "";
    /// <summary>GetQuestLevel.</summary>
    public Func<int, int> QuestLevel = _ => 0;
    /// <summary>GetQuestData(quest)->m_33 (usePostbox), for the started quest event.</summary>
    public Func<int, bool> UsesPostbox = _ => false;
    /// <summary>FUN_140e7f920 (@0x140e7f920): the picked quest; the talk side finds its talk 100 (FindQuestTalk) and starts
    /// it through UITalkManager::BeginTalkWithoutNpc(script, the quest's start npc (m_2e8), 4, 0).</summary>
    public event Action<int> PostSelected;

    /// <summary>The ctor (@0x140e7f2e0) clears m_80: the dialog's settings file is neither read nor written (UIDialog's
    /// vfunc_4 / vfunc_5 return at once, uidialog.cpp:263, :281).</summary>
    public override void SaveTransform() { }
    public override void LoadTransform() { }

    /// <summary>OnLoadComplete (@0x140e7f4e0): UIDialog's, RefreshQuestList, then the quest event listener added (the host
    /// sends <see cref="OnQuestStarted"/> while the dialog is up).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        RefreshQuestList();
        listening = true;
    }

    /// <summary>Added to the quest event dispatcher (OnLoadComplete) and not removed yet (vfunc_67).</summary>
    bool listening;

    /// <summary>vfunc_67 (@0x140e7f480): UIDialog's close, then the quest event listener removed.</summary>
    public override void Close()
    {
        base.Close();
        listening = false;
    }

    /// <summary>The rows RefreshQuestList pushed last, for the scripted run and the tests.</summary>
    public IReadOnlyList<int> Listed => listed;
    readonly List<int> listed = new();

    /// <summary>
    /// RefreshQuestList (@0x140e7f660): m_list's provider emptied (FUN_1422dd1d0), the postbox quests sorted by the CRT's
    /// qsort with CompareQuestKind (epic, then event, then the rest; the comparison never answers 0, so the order among one
    /// kind is the qsort's), and one row each: label (the quest title), level (common 0x459 s_quest_standard_level with the
    /// quest level), id and icon (FUN_140e7fb90); then vfunc_24(true), invalidate and validateNow.
    /// </summary>
    public void RefreshQuestList()
    {
        listed.Clear();
        if (Host?.Entity == null || Host.Child("m_list") is not AsObject list) return;
        if (Host.Get(list, "dataProvider") is AsObject dp) Host.Invoke(dp, "cleanUp");
        listed.AddRange(Sorted(PostboxQuests(), QuestType));
        string levelText = Model.Tables.Common(0x459);
        foreach (int q in listed)
            if (Host.Get(list, "dataProvider") is AsObject p)
                Host.Invoke(p, "push", Host.Obj(("label", QuestTitle(q)), ("level", ClientFormat.Format(levelText, (ushort)QuestLevel(q))),
                                                 ("id", (uint)q), ("icon", Icon(QuestType(q)))));
        Host.Invoke(list, "invalidate");
        Host.Invoke(list, "validateNow");
    }

    /// <summary>The list in RefreshQuestList's order: CompareQuestKind (FUN_140e7fc40 of each, a &lt; b ? -1 : 1) through
    /// the CRT's qsort.</summary>
    public static List<int> Sorted(IReadOnlyList<int> quests, Func<int, int> type)
    {
        var l = new List<int>(quests);
        CrtQsort.Sort(l, (a, b) => Kind(type(a)) < Kind(type(b)) ? -1 : 1);
        return l;
    }

    /// <summary>FUN_140e7fc40 (@0x140e7fc40): type 0 (epic) 1, type 2 (event) 2, any other 3.</summary>
    static int Kind(int type) => type switch { 0 => 1, 2 => 2, _ => 3 };

    /// <summary>FUN_140e7fb90 (@0x140e7fb90): the row's icon frame, "epic" for type 0, "event" for type 2, else "world".</summary>
    public static string Icon(int type) => type switch { 0 => "epic", 2 => "event", _ => "world" };

    /// <summary>vfunc_28 (@0x140e7f540), after UIDialog's: onSelectPost(id) runs FUN_140e7f920 with the row's quest.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (!string.Equals(name, "onSelectPost", StringComparison.OrdinalIgnoreCase)) return false;
        if (args.Length > 0) PostSelected?.Invoke((int)Rt.ToUint32(args[0]));
        return true;
    }

    /// <summary>vfunc_o178_1 (@0x140e7fa40), a started quest (listener slot 1): a postbox quest (m_33) closes the dialog
    /// (vfunc_67).</summary>
    public void OnQuestStarted(int questId)
    {
        if (!listening) return;
        if (!UsesPostbox(questId)) return;
        Close();
    }
}
