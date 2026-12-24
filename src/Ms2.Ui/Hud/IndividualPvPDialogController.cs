using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Items;
using Ms2.Ui.Skills;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIIndividualPvPDialog (client/ms2/uiindividualpvpdialog.cpp, UI id 0x4ed1, type name "IndividualPvPDialog", movie
/// uiindividualpvpdialog): the individual arena picker. The arena buttons m_arena1..3 carry the arena names (the individual arena
/// strings, StringManager category 4) and the wait-time labels; the picked arena shows its name, detail, banner and the two reward
/// items; the register (Pvp 9), unregister (Pvp 10) and join (Pvp 0x0b) buttons follow the PvP manager's state. Arena 2 is disabled
/// ("under renovation"). The client has no opener of 0x4ed1: the id is registered (uiservice.cpp:2521) and only
/// looked up, never toggled or opened, by CSceneStateGame::RefreshIndividualPvPDialog (@0x1417398d0, scenestategame.cpp:4967) and Pvp
/// mode 12 (:5057), which act only on an already open dialog; the game menu's "individualbattle" entry (gameeventmanagercli.cpp:603-607)
/// and the hotkey 400020 (keytable.cpp:815) open the rank duel lobby 0x4f04. The dialog opens here from tests and the live pvpmode step. The buttons are bound handlers; the class has no vfunc_28 (vftable
/// slot 28 is UIDialog::vfunc_28 @0x141925a50). The movie links scaleform.ms2.utils.IncludeFiles, so its library classes AvatarController
/// (OnAvatar*), MarketBasketItemRenderer (onClickBuyBasketItem, onClickRemoveBasketItem) and AutoCompleteTextInput (OnSelected) list those
/// calls, but the movie places no avatar view, basket or text input, and the client would drop the calls anyway; they are not taken here.
/// </summary>
public sealed class IndividualPvPDialogController : UiController
{
    public IndividualPvPDialogController(PvpManager pvp) => Pvp = pvp ?? new PvpManager(new PvpRankingList());

    public override string Movie => "uiindividualpvpdialog";
    /// <summary>IndividualPvPDialog's own method (scaleform.ms2.controls.dialog.PvP.IndividualPvPDialog).</summary>
    protected override string EntityMethod => "setRewardItem";
    public override string TypeName => Name;                 // GetTypeName (@0x1412ca080)
    public const string Name = "IndividualPvPDialog";
    public const int UiId = 0x4ed1;

    /// <summary>m_strBannerDir (the ctor @0x1412c9e70).</summary>
    public const string BannerDir = "./Data/Resource/Image/Map/DungeonBanner/";
    /// <summary>The register refusals (FUN_1412cb4e0): registered or matched already, the arena penalty buff, under the level.</summary>
    public const int RegisteredBox = 0x428, PenaltyBuffBox = 0x429, LevelBox = 0x42a;
    /// <summary>The buff FUN_1412cb4e0 asks the own PC's buff list for (AdditionalCliList::FUN_140970020(0x5f5e107, 0, 0, 1)).</summary>
    public const int PenaltyBuffId = 100000007;
    /// <summary>CFeatureManager::FUN_14036dc20 (featuremanager.cpp:968-971): the individual arena's minimum level.</summary>
    public const int MinLevel = 50;
    /// <summary>The wait-time labels (UpdateWaitTimeLabels): no wait, "{0} minutes", more than 10 minutes.</summary>
    public const int NoWaitLabel = 0x425, MinutesLabel = 0x426, LongWaitLabel = 0x427;
    /// <summary>The arena 2 button's label2 (OnLoadComplete :186, "under renovation"): the client's Korean literal.</summary>
    public const string RenovationLabel = "\uac1c\ud3b8 \uc911\uc785\ub2c8\ub2e4.";

    /// <summary>CPVPManager (the singleton the dialog reads State and Selection from).</summary>
    public PvpManager Pvp { get; }

    /// <summary>GetStringCommon(id).</summary>
    public Func<int, string> Common = _ => "";
    /// <summary>FUN_140710590: the packet sent.</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>ShowMessageBox's box.</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>WorldService::GetLocalPlayer != null.</summary>
    public Func<bool> HasOwnPc;
    /// <summary>The own PC's buff list holds <see cref="PenaltyBuffId"/> (FUN_140970020(0x5f5e107, 0, 0, 1)).</summary>
    public Func<bool> HasPenaltyBuff = () => false;
    /// <summary>The own PC's level (vfunc_78, compared as u16).</summary>
    public Func<int> OwnLevel;
    /// <summary>SendCancelRequest's inputs: the own PC's dead flag (null without a PC) and the current field id (null without one).</summary>
    public Func<bool?> OwnDead = () => null;
    public Func<int?> FieldId = () => null;

    object register, unregister, join, nameText, detailText;   // m_spRegister, m_spUnregister, m_spJoin, m_spName, m_spDetail
    readonly SortedDictionary<int, object> arenas = new();     // m_arenas: arena number to m_arena<n>
    readonly SortedSet<string> icons = new(StringComparer.Ordinal);   // m_icons: the reward slots made

    /// <summary>m_nLastPage (1 in the ctor; Convenience/lastPage of the settings).</summary>
    public int LastPage { get; private set; } = 1;
    ImportedIndex importedPage;     // ours: the page of a file replaced while the dialog is up
    /// <summary>m_nSelected: the arena shown (0 before the first SelectArena).</summary>
    public int Selected { get; private set; }
    /// <summary>The arena buttons found (m_arenas' keys).</summary>
    public IReadOnlyCollection<int> ArenaButtons => arenas.Keys;
    /// <summary>The reward slots the dialog made (m_icons).</summary>
    public IReadOnlyCollection<string> RewardSlots => icons;
    /// <summary>The last setBanner and setRewardItem arguments (the movie keeps no readable copy).</summary>
    public string BannerPath { get; private set; }
    public (string Reward1, string Reward2) RewardBindings { get; private set; }

    IndividualArenaTable Arenas => Model?.Tables.IndividualArenas;
    string ArenaText(int id) => Model?.Tables.IndividualArenaTexts is { } t && t.TryGetValue(id, out var s) ? s : "";

    /// <summary>
    /// OnLoadComplete @0x1412ca0f0 (:137-187): the close button; the register click (FUN_1412cb4e0), the unregister click (SendPVPMode10),
    /// the join click (SendCancelRequest); each m_arena&lt;i&gt; (i 1..3) found clicks OnClickArena(i). Each button's label is its
    /// arena's name and label2 common 0x425 (a button without its arena row ends the load there). Last page 2 counts as 1; a last page
    /// of 3 is picked, else the first button; the wait labels; arena 2 disabled with the renovation label.
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        register = Host.Child("m_registPVP");
        unregister = Host.Child("m_unregistPVP");
        join = Host.Child("m_joinPVP");
        nameText = Host.Child("m_arenaName");
        detailText = Host.Child("m_arenaDetail");
        if (Host.Child("m_closeButton") is { } close) Host.Invoke(close, "addEventListener", "buttonClick", Handler("arena close", Close), false, 0, false);
        if (register != null) Host.Invoke(register, "addEventListener", "buttonClick", Handler("arena register", OnRegister), false, 0, false);
        if (unregister != null) Host.Invoke(unregister, "addEventListener", "buttonClick", Handler("arena unregister", OnUnregister), false, 0, false);
        if (join != null) Host.Invoke(join, "addEventListener", "buttonClick", Handler("arena join", OnJoin), false, 0, false);
        arenas.Clear();
        for (int i = 1; i < 4; i++)
        {
            if (Host.Child("m_arena" + i) is not { } button) continue;
            arenas[i] = button;
            int arena = i;
            Host.Invoke(button, "addEventListener", "buttonClick", Handler("arena pick", () => OnClickArena(arena)), false, 0, false);
        }
        foreach (var (i, button) in arenas)
        {
            if (Arenas?.Get(i) is not { } row) return;
            Host.Set(button, "label", ArenaText(row.NameId));
            Host.Set(button, "label2", Common(NoWaitLabel));
        }
        if (arenas.Count == 0) return;
        if (LastPage == 2) LastPage = 1;
        int first = LastPage < 4 && 1 < LastPage && arenas.ContainsKey(LastPage) ? LastPage : arenas.Keys.First();
        Host.Set(arenas[first], "selected", true);
        SelectArena(first);
        UpdateWaitTimeLabels();
        if (arenas.TryGetValue(2, out var renovated))
        {
            Host.Set(renovated, "enabled", false);
            Host.Set(renovated, "label2", RenovationLabel);
        }
    }

    Func<object[], object> Handler(string name, Action a) => _ => { Host.RT.Guard(name, a); return null; };

    /// <summary>vfunc_26 @0x1412cab00: the buttons dropped and the reward slots released (ReleaseRewardIcons @0x1412cbe90).</summary>
    public override void Close()
    {
        register = unregister = join = nameText = detailText = null;
        arenas.Clear();
        foreach (var key in icons) Model?.UnregisterItemSlot(key);  // DestroyItemInfoSlot, uiindividualpvpdialog.cpp:425
        icons.Clear();
        base.Close();
    }

    /// <summary>vfunc_54 @0x1412cabf0: Convenience/lastPage.</summary>
    protected override void LoadSettings(DialogSettings s)
    {
        importedPage.Clear();
        int page = LastPage;
        s.Get("Convenience", "lastPage", ref page);
        LastPage = page;
    }

    /// <summary>vfunc_53 @0x1412cac50: the shown arena kept as Convenience/lastPage.</summary>
    protected override void SaveSettings(DialogSettings s)
    {
        LastPage = importedPage.Save(LastPage, Selected);
        s.Set("Convenience", "lastPage", LastPage);
    }

    public override void ReloadAfterImport()
    {
        base.ReloadAfterImport();
        importedPage.Hold(Selected);
    }

    /// <summary>FUN_1412cacc0 @0x1412cacc0 (:222-244): every button hidden; another arena than the manager's selection shows register;
    /// the selected one shows register (state 0), unregister (1) or join (2); then the arena effect (UpdateArenaEffect(false)).</summary>
    public void UpdateButtons()
    {
        if (Host?.Entity == null) return;
        int state = Pvp.State, arena = Pvp.Selection;
        HideButtons();
        if (arena != Selected) Show(register);
        else if (state == 0) Show(register);
        else if (state == 1) Show(unregister);
        else if (state == 2) Show(join);
        UpdateArenaEffect(false);
    }

    void Show(object button) { if (button != null) Host.SetVisible(button, true); }

    /// <summary>HideButtons @0x1412cbf20.</summary>
    void HideButtons()
    {
        foreach (var b in new[] { join, register, unregister }) if (b != null) Host.SetVisible(b, false);
    }

    /// <summary>CSceneStateGame::RefreshIndividualPvPDialog (@0x1417398d0, scenestategame.cpp:4965): the buttons and the played effect,
    /// after Pvp 9, 10 and 11.</summary>
    public void Refresh()
    {
        UpdateButtons();
        PlayArenaEffect();
    }

    /// <summary>
    /// SelectArena @0x1412cae10 (:246-269): not arena 2 and only with its row: the arena shown, its name and detail (HTML), the
    /// buttons, setBanner(the banner folder, the row's banner) and setRewardItem({reward1: {binding}, reward2: {binding}}).
    /// </summary>
    public void SelectArena(int arena)
    {
        if (Host?.Entity == null) return;
        if (arena == 2) return;
        if (Arenas?.Get(arena) is not { } row) return;
        Selected = arena;
        if (nameText != null) Host.Set(nameText, "text", ArenaText(row.NameId));
        if (detailText != null) Host.Set(detailText, "htmlText", ArenaText(row.DetailId));
        UpdateButtons();
        BannerPath = row.BannerPath ?? "";
        Host.Invoke(Host.Entity, "setBanner", BannerDir, BannerPath);
        RewardBindings = (BindRewardIcon(row.RewardItemId1), BindRewardIcon(row.RewardItemId2));
        Host.Invoke(Host.Entity, "setRewardItem", Host.Obj(
            ("reward1", Host.Obj(("binding", RewardBindings.Reward1))),
            ("reward2", Host.Obj(("binding", RewardBindings.Reward2)))));
    }

    /// <summary>BindRewardIcon @0x1412cbc20: the slot "IndividualPvPDialog_&lt;id&gt;", made once (CreateItemInfoSlot(key, item, 0, 0x401,
    /// 0) with the item at rarity 1); "" for an item the table lacks.</summary>
    string BindRewardIcon(uint itemId)
    {
        string key = TypeName + "_" + itemId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (icons.Contains(key)) return key;
        if (Model == null || Item.CreatePlain(Model.Tables.Items, (int)itemId, 1) is not { } item) return "";
        Model.ItemSlots[key] = new ItemInfoSlot(key, item, 0, 0x401, 0);
        icons.Add(key);
        return key;
    }

    /// <summary>PlayArenaEffect @0x1412cb220.</summary>
    public void PlayArenaEffect() => UpdateArenaEffect(true);

    /// <summary>UpdateArenaEffect @0x1412cb8d0 (:367-400): nothing for a selection of 4 or more; every button's m_effect stops at "hide";
    /// while registered (state 1) the selection's button effect plays "play" (gotoAndPlay) or stops at "show".</summary>
    void UpdateArenaEffect(bool play)
    {
        if (Host?.Entity == null) return;
        int state = Pvp.State, arena = Pvp.Selection;
        if (arena >= 4) return;
        foreach (var button in arenas.Values)
            if (Host.Child("m_effect", button) is { } effect) Host.Invoke(effect, "gotoAndStop", "hide");
        if (state != 1) return;
        if (!arenas.TryGetValue(arena, out var b) || b == null) return;
        if (Host.Child("m_effect", b) is { } e) Host.Invoke(e, play ? "gotoAndPlay" : "gotoAndStop", play ? "play" : "show");
    }

    /// <summary>UpdateWaitTimeLabels @0x1412cb240 (:277-299): each game rule wait time of a button's arena other than 2 as its label2.</summary>
    public void UpdateWaitTimeLabels()
    {
        if (Host?.Entity == null) return;
        foreach (var (arena, label) in Pvp.Labels(arenas.ContainsKey))
        {
            string text = label.StringId == MinutesLabel ? ClientFormat.Format(Common(MinutesLabel), label.Minutes) : Common(label.StringId);
            Host.Set(arenas[arena], "label2", text);
        }
    }

    /// <summary>OnClickArena @0x1412cb7e0: only the clicked button selected, then SelectArena.</summary>
    public void OnClickArena(int arena)
    {
        foreach (var (i, button) in arenas) Host.Set(button, "selected", i == arena);
        SelectArena(arena);
    }

    /// <summary>
    /// FUN_1412cb4e0 @0x1412cb4e0 (:308-337), the register click: registered or matched already: the box of common 0x428; no own PC:
    /// nothing; the penalty buff: 0x429; a level (u16) under the minimum: 0x42a; arena 2: nothing; else Pvp 9 with the shown arena.
    /// </summary>
    public void OnRegister()
    {
        if (Pvp.State != 0) { Box(RegisteredBox); return; }
        if (!(HasOwnPc?.Invoke() ?? Model?.HasLocalPlayer ?? false)) return;
        if (HasPenaltyBuff()) { Box(PenaltyBuffBox); return; }
        int level = OwnLevel?.Invoke() ?? Model?.Player.Level ?? 0;
        if ((ushort)level < (ushort)MinLevel) { Box(LevelBox); return; }
        if (Selected == 2) return;
        Send(new PvpArenaRegisterRequest(Selected));
    }

    /// <summary>SendPVPMode10 @0x1412cb770, the unregister click: only while registered (state 1), Pvp 10.</summary>
    public void OnUnregister()
    {
        if (Pvp.State != 1) return;
        Send(new PvpRequest(10));
    }

    /// <summary>SendCancelRequest @0x1412cb4b0, the join click: CPVPManager::SendCancelRequest.</summary>
    public void OnJoin() => Pvp.SendCancelRequest(OwnDead(), FieldId(), Arenas, Box, Send);

    /// <summary>ShowMessageBox(GetStringCommon(id), 0, 0, L"").</summary>
    void Box(int id) => ShowBox(MessageBoxQueue.Create(0, Common(id), null, ""));
}
