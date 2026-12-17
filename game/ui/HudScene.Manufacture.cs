using System;
using System.Linq;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The maid manufacture windows: UIManufactureDialog (0x4ec0, uimanufacturedialog), which the talk's OpenManufactureDialog
/// action opens on the talked-to maid (TalkDialogQueue; CloseManufactureDialog closes it), and UIManufactureStatus (0x4ec9,
/// uimanufacturestatus), the key row 400019 window. CManufactureManager::OnPacket (manufacturemanager.cpp) gives the open dialog
/// its results (mode 4 the craft, 6-9 the receive, 10 the cancel) and the reward page; the user maid mode 3 gives it the title
/// and, on a level rise, the recipe list (maidmanager.cpp:145-153); the record modes refill the open status window
/// (FUN_1412dc3c0).
/// </summary>
public partial class HudScene
{
    const string ManufactureDialogTypeName = "ManufactureDialog";

    ManufactureDialogController manufactureDialog;
    MovieDialog manufactureDialogMovie;
    ManufactureStatusController manufactureStatus;
    MovieDialog manufactureStatusMovie;
    int pendingManufactureNpc;
    long pendingManufactureId;
    Action unbindManufacture;

    bool ManufactureDialogOpen => manufactureDialogMovie != null && manufactureDialog?.IsClosed == false;
    bool ManufactureStatusOpen => manufactureStatusMovie != null && manufactureStatus?.IsClosed == false;

    void BindManufacture(Net.LiveSession live)
    {
        UnbindManufacture();
        var book = live.Maids;
        Action<bool> onMaid = rose => { if (ManufactureDialogOpen) manufactureDialog.OnMaidUpdated(rose); };
        Action onChanged = () => { if (ManufactureStatusOpen) manufactureStatus.Refresh(); };
        Action<MaidCraftItemPacket> onPacket = OnManufacturePacket;
        book.MaidUpdated += onMaid;
        book.ManufactureChanged += onChanged;
        live.MaidCraftItemReceived += onPacket;
        unbindManufacture = () =>
        {
            book.MaidUpdated -= onMaid;
            book.ManufactureChanged -= onChanged;
            live.MaidCraftItemReceived -= onPacket;
        };
    }

    void UnbindManufacture()
    {
        unbindManufacture?.Invoke();
        unbindManufacture = null;
    }

    /// <summary>CManufactureManager::OnPacket's result and reward modes: each goes to the open manufacture dialog only.</summary>
    void OnManufacturePacket(MaidCraftItemPacket packet)
    {
        if (!ManufactureDialogOpen) return;
        switch (packet)
        {
            case MaidCraftItemPacket.Result { Mode: 4 } r: manufactureDialog.OnCraftResult(r.Code); break;
            case MaidCraftItemPacket.Result { Mode: >= 6 and <= 9 } r: manufactureDialog.OnReceiveResult(r.Code); break;
            case MaidCraftItemPacket.Result { Mode: 10 } r: manufactureDialog.OnCancelResult(r.Code); break;
            case MaidCraftItemPacket.Reward w:
                manufactureDialog.ShowReward(w.ItemId, w.Rarity, w.Amount, w.Exp, w.Bonus, w.Jackpot != 0, w.Merat != 0);
                break;
        }
    }

    /// <summary>UIManufactureDialog::SetNpcAndManufactureId (the talk's npc object id and the maid uid): kept for the open, and
    /// given to an open dialog.</summary>
    void SetManufactureNpc(int npcObjectId, long manufactureId)
    {
        pendingManufactureNpc = npcObjectId;
        pendingManufactureId = manufactureId;
        if (ManufactureDialogOpen) manufactureDialog.SetNpcAndManufactureId(npcObjectId, manufactureId);
    }

    /// <summary>The talk's OpenManufactureDialog (uitalkcinematic.cpp:1171-1180): GetDialog(0x4ec0) with the kept npc and
    /// maid, then the open.</summary>
    void OpenManufactureDialog()
    {
        var live = Net.LiveSession.Instance;
        if (live == null) return;
        if (ManufactureDialogOpen) { manufactureDialog.SetNpcAndManufactureId(pendingManufactureNpc, pendingManufactureId); return; }
        if (GuideRefusesOpen(ManufactureDialogTypeName)) return;
        FreeMovie(ref manufactureDialogMovie);
        var t = hudModel.Tables;
        var c = manufactureDialog = new ManufactureDialogController
        {
            HasPlayer = () => hudModel.HasLocalPlayer,
            FindNpc = id => live.TalkNpcs.FirstOrDefault(x => x.ObjectId == id) is { } n ? new MaidNpc(n.Row, n.MaidUid) : null,
            Book = () => live.Maids,
            ServerTime = MasteryNow,
            ReplaceValueWords = s => t.ReservedWords.ReplaceValueWords(s, hudModel.HasLocalPlayer ? hudModel.Player.Name : null),
            DebugMode = () => Ms2.Ui.InputKeyHandler.DebugMode,
            Send = live.SendTalk,
            Notice = id => SystemNoticeText(t.Common(id) ?? ""),
            Talk = () => World.NpcTalk.Current?.Cinematic,
            TalkWindow = () => World.NpcTalk.Current is { } talk ? (talk.LowerCutGlobalY, talk.IllustGlobalX) : null,
            PlaySystemSound = Ms2.Ui.UiSound.PlayName,
            AbilityRate = type => live.OwnAbilityRate(type),
            CountById = (id, rarity) => Ms2.Ui.Items.InventoryCount.ById(live.Items.All, t.Items, id, rarity, live.CharacterId, MasteryNow(), live.OwnItemUsePc()),
            CountByTag = (tag, rarity) => Ms2.Ui.Shop.ShopController.CountItemsByTag(live.Items.All, t.Items, tag, item => itemUse?.Error(item) ?? 11, rarity),
            HasMerat = cost => hudModel.HasLocalPlayer && Ms2.Ui.Shop.CurrencyWallet.Merat(hudModel.Player) >= cost,
            HasRedMerat = cost => hudModel.HasLocalPlayer && hudModel.Player.RedMerat >= cost,
            Workbench = live.Workbench,
        };
        c.SetNpcAndManufactureId(pendingManufactureNpc, pendingManufactureId);
        var m = manufactureDialogMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (manufactureDialogMovie == m) manufactureDialogMovie = null;
        };
        uiRoot.AddChild(m);
    }

    /// <summary>The talk's CloseManufactureDialog (:1182): the open manufacture dialog closes.</summary>
    void CloseManufactureDialog()
    {
        if (ManufactureDialogOpen) manufactureDialog.Close();
    }

    /// <summary>ToggleDialog(0x4ec9), the key row 400019: an open status window closes, a closed one opens.</summary>
    void ToggleManufactureStatus()
    {
        if (ManufactureStatusOpen) { manufactureStatus.Close(); return; }
        var live = Net.LiveSession.Instance;
        if (live == null) return;
        if (GuideRefusesOpen("ManufactureStatus")) return;
        FreeMovie(ref manufactureStatusMovie);
        var t = hudModel.Tables;
        var npcs = World.FieldContents.Npcs(assets.Packs);
        var c = manufactureStatus = new ManufactureStatusController
        {
            Book = () => live.Maids,
            ServerTime = MasteryNow,
            NpcPortrait = id => npcs.Find(id) is { } row ? row.Portrait ?? "" : "",
            NpcName = t.NpcName,
            OpenRecipeBook = (maidId, x, y) => OpenMaidRecipeList(maidId, (float)x, (float)y),
        };
        var m = manufactureStatusMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (manufactureStatusMovie == m) manufactureStatusMovie = null;
        };
        uiRoot.AddChild(m);
    }

    /// <summary>vfunc_72 of both windows: the dialog's progress line, the status window's gauges.</summary>
    void TickManufacture()
    {
        if (ManufactureDialogOpen) manufactureDialog.Tick();
        if (ManufactureStatusOpen) manufactureStatus.Tick();
    }
}
