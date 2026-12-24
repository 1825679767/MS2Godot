using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2Godot.Ui;

/// <summary>
/// The pet windows: UIPetSystemDialog (0x4f38, <see cref="PetSystemDialogController"/>), toggled by the game menu's pet entry and
/// the pet key (action 400035), and UIOtherPetSystemDialog (0x4f41, <see cref="OtherPetSystemDialogController"/>), opened by
/// ResponsePet 0x10 (OnOtherPetInfo's ShowPet). The pet manager's window events (FUN_140e74640) go to the open own window.
/// Live only.
/// </summary>
public partial class HudScene
{
    PetSystemDialogController petSystem;
    MovieDialog petSystemMovie;
    OtherPetSystemDialogController otherPet;
    MovieDialog otherPetMovie;
    Action<int> petWindowAnswer;
    Action petLackMeratAsk;
    Action<int, EquipItem> otherPetAnswer;
    Ms2.Formats.Text.BanTextChecker petNameChecker;

    bool PetSystemOpen => petSystem != null && !petSystem.IsClosed;
    bool OtherPetOpen => otherPet != null && !otherPet.IsClosed;

    /// <summary>The session's pet manager events, bound with the HUD (BindTalkDialogs' place): the own window's page events and
    /// the other player's pet.</summary>
    void BindPetWindows(Ms2Godot.Net.LiveSession live)
    {
        UnbindPetWindows(live);
        petWindowAnswer = ev => { if (PetSystemOpen) petSystem.NotifyPage(ev); };
        otherPetAnswer = (owner, e) => ShowOtherPet(live, owner, e);
        live.Pets.WindowEvent += petWindowAnswer;
        live.Pets.OtherPetShown += otherPetAnswer;
        petLackMeratAsk = () => SmartPushNotices.ShowLackMeratAsk();
        live.PetLackMeratAsk = petLackMeratAsk;
    }

    void UnbindPetWindows(Ms2Godot.Net.LiveSession live)
    {
        if (live == null) return;
        if (petWindowAnswer != null) live.Pets.WindowEvent -= petWindowAnswer;
        if (otherPetAnswer != null) live.Pets.OtherPetShown -= otherPetAnswer;
        if (petLackMeratAsk != null && live.PetLackMeratAsk == petLackMeratAsk) live.PetLackMeratAsk = null;
        petLackMeratAsk = null;
        petWindowAnswer = null;
        otherPetAnswer = null;
    }

    /// <summary>CUIService::ToggleDialog(0x4f38): open when closed, else vfunc_67.</summary>
    void TogglePetSystem()
    {
        if (PetSystemOpen) petSystem.Close();
        else OpenPetSystem();
    }

    void OpenPetSystem() => OpenPetSystem(0);

    void OpenPetSystem(int collectGroup)
    {
        if (PetSystemOpen)
        {
            if (collectGroup != 0) petSystem.OpenCollectTab(collectGroup);
            return;
        }
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) { GD.Print("pet window: needs the live session"); return; }
        ClosePetSystemMovie();
        var c = new PetSystemDialogController();
        BindPetController(c, live);
        // vfunc_85: Inventory.FindItemByUid(CPetManager's summoned uid)
        c.Pet = () => live.Pets.SummonUid is var uid and not 0 && live.Items.Get(uid) is { } e ? InventoryController.ToItem(e, hudModel.Tables.Items) : null;
        c.Info = () => live.Pets.Info;
        c.Unsummon = live.UnsummonPet;
        c.Summon = live.SummonPetFromWindow;
        c.OpenItemGetOption = () => OpenItemGetOption(0);
        c.OpenAutoItemUse = OpenItemAutoUse;
        c.AutoItemUseOpen = () => ItemAutoUseOpen;
        c.SlotWorld = QuickSlotWorld;
        c.AutoItemUseAdd = item => itemAutoUse?.AddFromPetInventory(item);
        c.ActionKeyDown = ActionKeyDown;
        c.IsPreviewHudOn = () => itemPreviewHudOn;
        c.PreviewItem = item => OpenItemPreview(item, 0);
        if (collectGroup != 0) c.OpenCollectTab(collectGroup);
        // UIPetSystemDialog::vfunc_65/vfunc_67/vfunc_3 (uipetsystemdialog.cpp:107, 114, 218): UIItemEventListener item removed.
        Action<EquipItem, bool> onItemRemoved = (e, _) =>
        {
            if (PetSystemOpen && petSystem == c && InventoryController.ToItem(e, hudModel.Tables.Items) is { } item)
                c.OnItemRemoved(item);
        };
        live.Items.Removed += onItemRemoved;
        c.Unloaded += () => { live.Items.Removed -= onItemRemoved; ClosePetSystemMovie(); };
        petSystem = c;
        petSystemMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        BindPetAvatar(c, petSystemMovie);
        GD.Print($"pet window: summoned {live.Pets.SummonUid} load={petSystemMovie.Loaded}");
        uiRoot.AddChild(petSystemMovie);
    }

    Dictionary<int, List<int>> PetMapFields() => Ms2.Quest.QuestMapGraph.SharedMeta(assets.Packs).PetFields;

    void BindPetController(PetSystemDialogController c, Ms2Godot.Net.LiveSession live)
    {
        // False for a send the server's client never had (MapleChannel drops it), so the remake tab does not wait for its answer.
        c.Send = p => { live.SendTalk(p); return p is not Ms2.Net.Wire.IProfileOutPacket pp || pp.SentOn(live.GameProfile); };
        c.Checker = petNameChecker ??= WindowTables.Checker(assets.Packs, assets.Language);
        c.CollectCount = live.Pets.GetCountByKey;
        c.PetFields = pet => PetMapFields().TryGetValue((int)pet, out var l) ? l.Select(f => (uint)f) : Enumerable.Empty<uint>();
        c.EventPetFields = live.BattlePetSpawns.GetFields;
        c.FieldOnWorldMap = field => WindowTables.WorldMap(assets.Packs, assets.Language).Search.ContainsKey(field);
        c.NpcKnown = id => World.FieldContents.Npcs(assets.Packs).Find((int)id) != null;   // FindNpcData(pet id)
        c.TabItems = BagCategory;
        c.FindItem = BagItem;
        c.TabSlotCount = tab => BagView?.Capacity(tab) ?? 0;
        c.SummonUid = () => live.Pets.SummonUid;
        c.FusionCount = () => live.Me?.User?.PetFusionCount ?? 0;
        c.ServerTime = () => live.ServerTime;
        c.Notice = SystemNotice;
        c.SystemSound = key => FieldAudio.Instance?.PlayUi(key);
        c.ChatCommand = text => live.SendChat(new UserChatRequest(0, text, "", 0));
        c.GmGrade = () => live.Me?.User?.GmGrade ?? 0;
        c.PetEvolved = uid =>
        {
            inventory?.RefreshItemSlot(uid);
            // PC::SetPetItem + CEquipment::FUN_1411e7660 for the summoned pet (tabcontentspetremakeoption.cpp:1210-1217,
            // tabcontentspetevolution.cpp:651-656): the new item replaces the own pet item, the worn pet term follows it
            if (live.Items.Get(uid) is { } updated) live.Me.ReplacePetItem(updated);
        };
        var table = hudModel.Tables.Items;
        c.CountByTag = (tag, rarity) => (int)Ms2.Ui.Shop.ShopController.CountItemsByTag(live.Items.All, table, tag, itemUse.Error, rarity);
        c.Meso = () => hudModel.HasLocalPlayer ? hudModel.Player.Mesos : 0;
        c.AbilityRate = type => live.OwnAbilityRate(type);
        c.ComposeSale = live.GameRuleSales.ApplyPetComposeSale;               // CGameRule::ApplyPetComposeSale
        c.ComposeSaleRate = () => live.GameRuleSales.PetComposeRate;          // CGameRule::GetPetComposeSaleRate
        c.SaleRate = live.GameRuleSales.RemakeRateOf;                         // CGameRule::FUN_140478cd0
        c.Store = item => StoreRemade(live, item);
        c.RemadeApplied = () => { RefreshOwnWorn(); myInfo?.MarkDirty((long)Time.GetTicksMsec()); };   // FUN_1411e7660 + MarkDirty (0x2711)
        c.ReplaceWords = SidePopupWords();
        c.NoticeText = SystemNoticeText;
        c.ChatLine = (text, kind) => ChatLog.AddSystemLine(text, kind);
        c.PetBag = () => live.Pets.Inventory;
        c.SurvivalRefused = SurvivalItemRefused;
        c.PlayingScoreUid = PlayingScoreUid;
        c.InventoryBag = () => BagView;
        c.ItemSoundByUid = uid => { if (BagItem(uid) is { } i) PlayItemSound(i.Data); };   // PlayItemSoundByUid
        c.ShiftHeld = () => Input.IsKeyPressed(Key.Shift);
        c.WornFor = item => inventory?.WornCompare(item);
        c.DaggerSwap = (item, worn) => inventory?.PlayDaggerSwap(item, worn);
        c.IsContentShutdown = id => live.ContentShutdown.IsShutdown(id);
        c.GameExit = () => ShowGameExitBox(hudModel.Tables.Common);
        c.GameOption = () => OpenGameOption(0);
        BindBoxAnswers();
    }

    /// <summary>HandleComposeBindPetButton's answer (uimessagebox.cpp:1689) on the open pet window's compose page.</summary>
    bool PetComposeBindPet(int button, long itemUid) =>
        hudModel.HasLocalPlayer
        && PetSystemDialogController.AnswerBindPet<PetComposePage>(PetSystemOpen ? petSystem : null, BagItem,
            button, itemUid, p => p.SendComposeRequest(true));

    /// <summary>HandleEvolutionBindPetButton's answer (uimessagebox.cpp:1720) on the open pet window's evolution page.</summary>
    bool PetEvolutionBindPet(int button, long itemUid) =>
        hudModel.HasLocalPlayer
        && PetSystemDialogController.AnswerBindPet<PetEvolutionPage>(PetSystemOpen ? petSystem : null, BagItem,
            button, itemUid, p => p.OnPetEnchant(true));

    /// <summary>HandleStudyBindPetButton's answer (uimessagebox.cpp:1778) to "remakeOptionBindPet" on the open pet window's remake
    /// option page.</summary>
    bool PetRemakeOptionBindPet(int button, long itemUid) =>
        hudModel.HasLocalPlayer
        && PetSystemDialogController.AnswerBindPet<PetRemakeOptionPage>(PetSystemOpen ? petSystem : null, BagItem,
            button, itemUid, p => p.OnPetRemakeOption(true));

    /// <summary>UIOtherPetSystemDialog::ShowPet(owner, pet): a closed window opens with the pet, an open one takes it.</summary>
    void ShowOtherPet(Ms2Godot.Net.LiveSession live, int owner, EquipItem e)
    {
        if (InventoryController.ToItem(e, hudModel.Tables.Items) is not { } pet) return;
        string name = live.PcNameOfObject(owner);
        if (OtherPetOpen) { otherPet.ShowPet(pet, name); return; }
        CloseOtherPetMovie();
        var c = new OtherPetSystemDialogController();
        BindPetController(c, live);
        c.ShowPet(pet, name);
        c.Unloaded += CloseOtherPetMovie;
        otherPet = c;
        otherPetMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        BindPetAvatar(c, otherPetMovie);
        GD.Print($"other pet window: owner {owner} item {pet.ItemId} load={otherPetMovie.Loaded}");
        uiRoot.AddChild(otherPetMovie);
    }

    /// <summary>
    /// The window's preview render target: the movie's "img://&lt;id&gt;:avatar/&lt;w&gt;/&lt;h&gt;" (the m_preview clip's and the
    /// collect page's loadRenderTarget) is the <see cref="PetAvatarView"/> of the page's <see cref="PetPreviewAvatar"/>, made at the
    /// first load of that avatar and freed when the page drops it (unloadRenderTarget) or the movie unloads.
    /// </summary>
    void BindPetAvatar(PetSystemDialogController c, MovieDialog m)
    {
        string avatar = "img://" + m.Host.Id + ":avatar/";
        PetAvatarView view = null;
        if (m.View is { } v) v.ImageLookup = url =>
            {
                if (!url.StartsWith(avatar, StringComparison.OrdinalIgnoreCase) || c.PreviewAvatar is not { } a) return null;
                if (view != null && view.Avatar != a) { view.QueueFree(); view = null; }
                if (view == null && AvatarView.SizeOf(url) is { } size
                    && (view = PetAvatarView.Create(assets.Packs, Settings.NifXml, hudModel.Tables, a, size)) != null) AddChild(view);
                if (c == petSystem) petPreviewView = view;
                return view?.Image;
            };
        c.PreviewDropped += a => { if (view != null && view.Avatar == a) { view.QueueFree(); view = null; } };
        c.Unloaded += () => { view?.QueueFree(); view = null; };
    }

    /// <summary>The own window's preview view, for the live check.</summary>
    PetAvatarView petPreviewView;

    /// <summary>The own window's preview: the npc model drawn, the camera distance and the turn's yaw in degrees; null without
    /// a live view.</summary>
    public (int Model, float Distance, float Yaw)? PetPreviewScripted() =>
        PetSystemOpen && petPreviewView is { } v && IsInstanceValid(v) && v.Avatar != null
            ? (v.ModelNpc, v.Distance, Mathf.RadToDeg(v.Turn.GetEuler().Y)) : null;

    /// <summary>One call of the own window's movie (the avatar's mouse calls, OnChangeTab) as the movie makes it.</summary>
    public bool PetSystemCallbackScripted(string name, params object[] args) => PetSystemOpen && petSystem.OnCallback(name, args);

    /// <summary>The "petCollectGroup" link's open of the collect tab at <paramref name="group"/>.</summary>
    public bool PetCollectScripted(int group)
    {
        if (!PetSystemOpen) return false;
        petSystem.OpenCollectTab(group);
        return true;
    }

    void ClosePetSystemMovie()
    {
        if (petSystemMovie == null) return;
        var m = petSystemMovie;
        petSystemMovie = null;
        m.Host.Unload();
        m.QueueFree();
    }

    void CloseOtherPetMovie()
    {
        if (otherPetMovie == null) return;
        var m = otherPetMovie;
        otherPetMovie = null;
        m.Host.Unload();
        m.QueueFree();
    }

    // ---- the scripted live run's hooks -----------------------------------------------------------------------------------

    /// <summary>The own window: open, the pet's uid, the name text and the option text; null when it is not open.</summary>
    public (long Pet, string Name, int SkillRows)? PetSystemScripted() =>
        PetSystemOpen ? (petSystem.PetItem?.Uid ?? 0, petSystem.Info?.Invoke()?.Name, petSystem.Page?.SkillRows.Count ?? 0) : null;

    public void PetSystemToggleScripted() => TogglePetSystem();

    /// <summary>The rename's yes on the confirm (SendRequestPet) with <paramref name="name"/>.</summary>
    public bool PetSystemRenameScripted(string name)
    {
        if (!PetSystemOpen) return false;
        var box = new MessageBoxData(1);
        box.AddStringArg(name);
        return petSystem.SendRename(0, box);
    }

    /// <summary>RequestPet 0x10 for <paramref name="owner"/>'s pet <paramref name="petUid"/>; false without the live session.</summary>
    public bool OtherPetRequestScripted(long owner, long petUid)
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return false;
        live.ViewOtherPet(owner, petUid);
        return true;
    }

    /// <summary>The other player's window: its pet item id and owner; null when it is not open.</summary>
    public (int Item, string Owner)? OtherPetScripted() => OtherPetOpen ? (otherPet.PetItem?.ItemId ?? 0, otherPet.Owner) : null;

    public void CloseOtherPetScripted() { if (OtherPetOpen) otherPet.Close(); }
}
