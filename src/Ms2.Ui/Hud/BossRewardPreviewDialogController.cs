using System.Globalization;
using Ms2.Formats.World;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIBossRewardPreviewDialog (client/ms2/uibossrewardpreviewdialog.cpp, UI id 0x4efb, type name "BossRewardPreviewDialog", movie
/// uibossrewardpreviewdialog): a field boss's reward items. The world map's boss icon (OnBoss, type 1) and the minimap's boss npc
/// (UIMinimapEntityProxy::vfunc_3) open it behind feature 0x1a: RequestCloseDialog(0x4efb), then OpenDialog when
/// <see cref="SetNpcId"/> takes the npc. It shows the npc's portrait and title, hides the exp and meso lines, and binds a bag of
/// <see cref="SlotCount"/> slots to the boss's preview items the player may get (CRewardPreviewTable::GetBoss, GetValid).
/// </summary>
public sealed class BossRewardPreviewDialogController : UiController
{
    public override string Movie => "uibossrewardpreviewdialog";
    protected override string EntityMethod => "alignment";
    /// <summary>GetTypeName (@0x140f256b0).</summary>
    public override string TypeName => Name;
    public const string Name = "BossRewardPreviewDialog";
    public const int UiId = 0x4efb;
    /// <summary>The bag's slot count (FUN_140f250b0(m_strBag, 0x12, npc)).</summary>
    public const int SlotCount = 0x12;
    /// <summary>The slots' icon type (Slot::vfunc_8: ASSlot(2).FUN_1409c3860(item, player, 0x401)) and tooltip flags
    /// (ASTooltip(player, 0x800, 2)).</summary>
    public const int IconType = 0x401, Flags = 0x800;
    /// <summary>m_strBag: the type name (the ctor @0x140f255e0).</summary>
    public const string Bag = Name;

    /// <summary>The npc table (FindNpcData).</summary>
    public NpcTable Npcs;
    /// <summary>CRewardPreviewTable, for <see cref="SetNpcId"/> before the movie is loaded; null: the model's.</summary>
    public RewardPreviewTable Previews;

    RewardPreviewTable PreviewTable => Previews ?? Host?.Model?.Tables.RewardPreviews ?? RewardPreviewTable.Empty;

    /// <summary>m_nNpcId.</summary>
    public int NpcId { get; private set; }
    readonly List<string> slots = new();
    readonly List<Item> items = new();
    object title, exp, meso, mesoIcon;      // m_spTitle, m_spExp, m_spMeso, m_spMesoIcon

    /// <summary>The bag's items (SlotBag m_items): the valid preview items whose item could be made, in the data's order.</summary>
    public IReadOnlyList<Item> Items => items;
    public IReadOnlyList<string> Slots => slots;

    /// <summary>
    /// SetNpcId (@0x140f25ad0): false unless the npc has data of class 4 or 6 and a boss preview row; else the npc is kept.
    /// </summary>
    public bool SetNpcId(int npc)
    {
        if (Npcs?.Find(npc) is not { Class: 4 or 6 }) return false;
        if (PreviewTable.GetBoss(npc) == null) return false;
        NpcId = npc;
        return true;
    }

    /// <summary>
    /// OnLoadComplete (@0x140f257a0): m_title; the root's iconPath to the npc's portrait; m_rewardPreview's m_exp, m_meso and
    /// m_mesoIcon; then the refresh (FUN_140f25bf0).
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        title = Host.Child("m_title");
        var npc = Npcs?.Find(NpcId);
        if (npc != null) Host.Set(Host.Entity, "iconPath", npc.Portrait ?? "");
        if (Host.Child("m_rewardPreview") is { } preview)
        {
            exp = Host.Child("m_exp", preview);
            meso = Host.Child("m_meso", preview);
            mesoIcon = Host.Child("m_mesoIcon", preview);
        }
        Refresh();
    }

    /// <summary>
    /// FUN_140f25bf0 (@0x140f25bf0), for an npc of class 4 or 6: the title s_worldmap_search_map_title over the name with its title and
    /// the level ("??" with hide_hpbar_level); with a preview row the exp, meso and meso icon hidden, the bag remade and the root's
    /// rewardId set to the type name (the movie's RewardPreview binds its children to "&lt;rewardId&gt;.&lt;n&gt;").
    /// </summary>
    void Refresh()
    {
        if (Npcs?.Find(NpcId) is not { Class: 4 or 6 } n) return;
        if (title != null)
        {
            string key = Model.Tables.Common("s_worldmap_search_map_title") ?? "";
            string name = Model.Tables.NpcNameWithTitle(NpcId) ?? "";       // FUN_1401aa6a0
            Host.Set(title, "text", n.HideHpBarLevel ? ClientFormat.Format(key, name, "??") : ClientFormat.Format(key, name, (ushort)n.Level));   // SetTextW
        }
        if (PreviewTable.GetBoss(NpcId) is not { } preview) return;
        if (exp != null) Host.SetVisible(exp, false);
        if (meso != null)
        {
            Host.SetVisible(meso, false);
            if (mesoIcon != null) Host.SetVisible(mesoIcon, false);
        }
        if (Host.Entity == null) return;
        ClearBag();
        FillBag(preview);
        Host.Set(Host.Entity, "rewardId", Name);
    }

    /// <summary>
    /// FUN_140f250b0 (the bag of <see cref="SlotCount"/> slots, "&lt;bag&gt;.&lt;i&gt;" by DragSlotBag::vfunc_15) over SlotBag's
    /// FUN_140f25400: with a local player, each GetValid entry whose item FUN_14052b130(id, grade, 0) makes; a slot past the items
    /// is empty (vfunc_16).
    /// </summary>
    void FillBag(IReadOnlyList<RewardPreviewItem> preview)
    {
        if (Model.HasLocalPlayer)
            foreach (var e in RewardPreviewTable.GetValid(preview, Model.Player.JobGroup, Model.Player.Level))
                if (Item.Create(Model.Tables.Items, e.ItemId, e.Rank) is { } item) items.Add(item);
        for (int i = 0; i < SlotCount; i++)
        {
            string name = string.Create(CultureInfo.InvariantCulture, $"{Bag}.{i}");
            Model.ItemSlots[name] = new ItemInfoSlot(name, i < items.Count ? items[i] : null, i, IconType, Flags);
            slots.Add(name);
        }
    }

    /// <summary>FUN_140f25170: the bag's slots unregistered.</summary>
    void ClearBag()
    {
        foreach (var n in slots) Model?.UnregisterItemSlot(n);
        slots.Clear();
        items.Clear();
    }

    public override IEnumerable<string> GetBagSlotBindings(string bag) => bag == Bag ? slots : Array.Empty<string>();

    /// <summary>vfunc_67 (@0x140f25700): the npc and the bound members cleared, the bag removed, then UIDialog's close.</summary>
    public override void Close()
    {
        NpcId = 0;
        title = exp = meso = mesoIcon = null;
        ClearBag();
        base.Close();
    }
}
