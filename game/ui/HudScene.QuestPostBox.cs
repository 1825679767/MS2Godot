using Godot;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The quest postbox (UIQuestPostBoxDialog 0x4f56, <see cref="QuestPostBoxDialogController"/>), which the game menu's quest
/// button toggles once <see cref="GameMenuController.UpdateQuestMenu"/> shows it, and the postbox list both read
/// (CQuestManager::FUN_1416d0920 on the live quest book).
/// </summary>
public partial class HudScene
{
    QuestPostBoxDialogController questPostBox;
    MovieDialog questPostBoxMovie;

    bool QuestPostBoxOpen => questPostBoxMovie != null && questPostBox?.Host?.Entity != null;

    /// <summary>CQuestManager::FUN_1416d0920 (questmanager_2.cpp @0x1416d0920) on the live quest book: the postbox quests
    /// vfunc_1 lets the character take; none offline or before the character's level is known.</summary>
    IReadOnlyList<int> PostboxQuests()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live?.Me.User == null || live.FieldId == null) return System.Array.Empty<int>();
        try
        {
            var table = World.NpcTalk.ClientQuests(assets.Packs);
            return new QuestRules(table, live.QuestStartState(assets.Packs, table)).PostboxQuests();
        }
        catch (System.Exception e) { GD.PushWarning($"quest postbox: list skipped ({e.Message})"); return System.Array.Empty<int>(); }
    }

    /// <summary>FUN_14074bc90: the quest's type, 11 without data.</summary>
    int PostboxQuestType(int q)
    {
        try { return World.NpcTalk.ClientQuests(assets.Packs).Quest(q)?.Type ?? 11; }
        catch (System.Exception) { return 11; }
    }

    void ToggleQuestPostBox()
    {
        if (QuestPostBoxOpen) { questPostBox.Close(); return; }
        if (GuideRefusesOpen("QuestPostBoxDialog")) return;
        if (questPostBoxMovie != null) { questPostBoxMovie.Host.Unload(); questPostBoxMovie.QueueFree(); questPostBoxMovie = null; }
        var table = World.NpcTalk.ClientQuests(assets.Packs);
        var c = questPostBox = new QuestPostBoxDialogController
        {
            PostboxQuests = PostboxQuests,
            QuestType = PostboxQuestType,
            QuestTitle = q => table.QuestTitle(q, false),
            QuestLevel = q => table.Quest(q)?.Level ?? 0,
            UsesPostbox = q => table.Quest(q)?.UsePostbox == true,
        };
        // FUN_140e7f920: FindQuestTalk(quest, 100), then BeginTalkWithoutNpc(script, the start npc m_2e8, 4, 0)
        c.PostSelected += q =>
        {
            bool begun = World.NpcTalk.Current?.BeginTalkWithoutNpc(q, table.Quest(q)?.StartNpc ?? 0) == true;
            GD.Print($"quest postbox: quest {q} picked, talk {(begun ? "begun" : "not begun")}");
        };
        c.Unloaded += () => { questPostBoxMovie?.Host.Unload(); questPostBoxMovie?.QueueFree(); questPostBoxMovie = null; };
        var m = questPostBoxMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        uiRoot.AddChild(m);
        GD.Print($"quest postbox: open");
    }

    /// <summary>For the scripted run: whether the game menu's quest button and its effect show (setQuest's two values), null
    /// without the menu movie.</summary>
    public (bool Button, bool Effect)? QuestMenuButtonScripted()
    {
        var h = gameMenu?.Host;
        if (h?.Entity == null || h.Child("m_quest") is not { } quest) return null;
        var effect = h.Invoke(quest, "getChildByName", "effect");
        return (Ms2.Avm2.Rt.ToBoolean(h.Get(quest, "visible")), effect != null && Ms2.Avm2.Rt.ToBoolean(h.Get(effect, "visible")));
    }

    /// <summary>For the scripted run: the quest button's press (OnQuest, the menu's ToggleDialog of 0x4f56) with every other
    /// dialog shut; whether the postbox is open.</summary>
    public bool OpenQuestPostBoxScripted()
    {
        CloseAllDialogs();
        GameMenuToggle(QuestPostBoxDialogController.UiId);
        return questPostBoxMovie != null;
    }

    /// <summary>For the scripted run: the rows the open postbox listed, and the pick its onSelectPost sends.</summary>
    public IReadOnlyList<int> QuestPostBoxRows() => QuestPostBoxOpen ? questPostBox.Listed : null;
    public bool QuestPostBoxSelect(int q) => QuestPostBoxOpen && questPostBox.OnCallback("onSelectPost", new object[] { (uint)q });

    Action unwatchQuestPostBox;

    /// <summary>The quest events the postbox and the game menu's quest button take: the postbox's slot 1 (vfunc_o178_1, a
    /// started postbox quest closes it) and the menu's slot 5 (vfunc_o178_5, a quest removed: UpdateQuestMenu).
    /// UIQuestEventDispatcher::vfunc_1 (@0x141aa88e0) sends a started quest of type 3, 4, 5, 7 or 10 to slots 8 to 12.
    /// With them the menu's item event slots 21 and 22 (the own pc's put-off and a moved worn item: a postbox quest's equipment
    /// require), its 0x10b daily reset handler and its game event handler (the entries an event shows, the "QuestTag" event).</summary>
    void WatchQuestPostBox()
    {
        if (unwatchQuestPostBox != null || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        Action<int> onStarted = id =>
        {
            if (PostboxQuestType(id) is 3 or 4 or 5 or 7 or 10) return;
            if (QuestPostBoxOpen) questPostBox.OnQuestStarted(id);
        };
        Action<int> onRemoved = id => gameMenu?.OnQuestRemoved(id);
        Action<Ms2.Net.Packets.EquipItem> onPutOff = _ => gameMenu?.OnItemPutOff();
        Action<Ms2.Net.Packets.EquipItem> onMoved = _ => gameMenu?.OnWornItemMoved();
        Action onReset = () => gameMenu?.OnDailyReset();                       // the menu's 0x10b handler, FUN_14193b2f0
        Action<int, string, int> onGameEvent = (id, name, _) => gameMenu?.OnGameEventChanged(id, name);
        var me = live.Me;
        live.Quests.Started += onStarted;
        live.Quests.Removed += onRemoved;
        me.OwnItemPutOff += onPutOff;
        me.OwnWornItemMoved += onMoved;
        live.DailyReset += onReset;
        live.EventStates.Changed += onGameEvent;
        unwatchQuestPostBox = () =>
        {
            live.Quests.Started -= onStarted; live.Quests.Removed -= onRemoved; me.OwnItemPutOff -= onPutOff;
            me.OwnWornItemMoved -= onMoved; live.DailyReset -= onReset; live.EventStates.Changed -= onGameEvent;
        };
    }
}
