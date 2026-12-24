using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2Godot.Ui;

/// <summary>
/// The enchant transform window UIItemEnchantTransformDialog (0x4e6e) as <see cref="ItemEnchantTransformDialogController"/>,
/// told of the server's empty TransferEnchant (vfunc_79 on 0x104). The inventory's onClickItemEnchantTransform
/// (uiinventorydialog.cpp:889) begins the talk script EnchantTransformScriptID (10) of npc 0xa7dabf without the npc, then opens
/// it; the NPC talk's open-dialog action opens it too. Live only.
/// </summary>
public partial class HudScene
{
    ItemEnchantTransformDialogController enchantTransform;   // from open until the close
    MovieDialog enchantTransformMovie;                       // the movie, from open until the next open or the unwatch
    Action unwatchEnchantTransform;

    /// <summary>CClientConstants EnchantTransformScriptID (constantsblocks: "EnchantTransformScriptID", 10) and the npc.</summary>
    const int EnchantTransformScriptId = 10, EnchantTransformNpc = 0xa7dabf;

    bool EnchantTransformOpen => enchantTransform != null && !enchantTransform.IsClosed;

    /// <summary>UIService hands every packet to the open dialogs (vfunc_79); the window takes 0x104.</summary>
    void WatchEnchantTransform()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        void On() { if (EnchantTransformOpen) enchantTransform.OnTransformResult(); }
        live.TransferEnchantReceived += On;
        unwatchEnchantTransform = () =>
        {
            live.TransferEnchantReceived -= On;
            if (EnchantTransformOpen) enchantTransform.Close();
            enchantTransform = null;
            UnloadEnchantTransform();
        };
    }

    void UnloadEnchantTransform()
    {
        if (enchantTransformMovie == null) return;
        enchantTransformMovie.Host.Unload();
        enchantTransformMovie.QueueFree();
        enchantTransformMovie = null;
    }

    void OpenEnchantTransform()
    {
        if (EnchantTransformOpen) return;
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) { GD.Print("enchant transform: needs the live session"); return; }
        UnloadEnchantTransform();
        var table = hudModel.Tables.Items;
        var c = new ItemEnchantTransformDialogController
        {
            FirstItem = TakeItemToChange(),
            Send = live.SendTransferEnchant,
            Shutdown = () => live.ContentShutdown.IsShutdown(ItemEnchantTransformDialogController.ShutdownContent),   // uiitemenchanttransformdialog.cpp:337
            GearItems = () => BagItemsOf(live, 0, table),
            Now = () => live.GameSession?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            Money = () => hudModel.HasLocalPlayer ? hudModel.Player.Mesos : 0,
            LowerCutGlobalY = () => World.NpcTalk.Current?.LowerCutGlobalY ?? -1,
            IllustGlobalX = () => World.NpcTalk.Current?.IllustGlobalX ?? -1,
        };
        c.NoticeText += SystemNoticeText;
        enchantTransform = c;
        BindBoxAnswers();
        enchantTransformMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        GD.Print($"enchant transform: load={enchantTransformMovie.Loaded} targets={c.Targets.Count}");
        uiRoot.AddChild(enchantTransformMovie);
    }

    /// <summary>onClickItemEnchantTransform (uiinventorydialog.cpp:889-907) past the battle-stance notice: the talk script begins
    /// without the npc and the window opens; with no script nothing opens.</summary>
    void InventoryEnchantTransform()
    {
        if (GivesItem(enchantTransform, uid => enchantTransform.Pick(uid))) return;
        long item = ChangeItem;
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live?.BeginScriptTalk?.Invoke(EnchantTransformNpc, EnchantTransformScriptId) == true) OpenChange(ItemEnchantTransformDialogController.Name, "", item);
        else GD.Print("inventory: onclickitemenchanttransform has no talk script");
    }

    // ---- the scripted live run's hooks ----------------------------------------------------------------------------------

    /// <summary>The window is open with its movie loaded.</summary>
    public bool EnchantTransformOpenScripted() => EnchantTransformOpen && enchantTransformMovie?.Loaded == true;

    /// <summary>The inventory's button as the player clicks it.</summary>
    public void EnchantTransformInventoryScripted() => InventoryEnchantTransform();

    /// <summary>A movie command as the movie raises it (OnSelectTargetItem index, OnSubmitTransform, OnSubmitRetry).</summary>
    public bool EnchantTransformCallScripted(params object[] call)
    {
        if (!EnchantTransformOpenScripted()) return false;
        enchantTransformMovie.Player.External?.Invoke(enchantTransformMovie.Host.Id, call);
        return true;
    }

    /// <summary>The window's state for the run's log: open, the list's count, the state, the picked uid, the submit label.</summary>
    public (bool Open, int Targets, int State, long Selected, string Submit) EnchantTransformStateScripted() =>
        EnchantTransformOpen ? (true, enchantTransform.Targets.Count, enchantTransform.State, enchantTransform.Selected?.Uid ?? 0, enchantTransform.SubmitLabel) : default;

    /// <summary>The window closed as its close button closes it.</summary>
    public void EnchantTransformCloseScripted() { if (EnchantTransformOpen) enchantTransform.Close(); }
}
