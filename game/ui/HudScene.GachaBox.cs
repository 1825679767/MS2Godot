using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2Godot.Ui;

/// <summary>
/// UIItemGachaBoxDialog (0x4f8b, <see cref="ItemGachaBoxDialogController"/>), the capsule machine OpenGachaBox opens
/// (@0x140d25e10: GetItemUseDialog(0x4f8b), open: nothing; else SetBoxItemId and open). Live only. The server's ItemScript
/// mode 5 goes to it while it is open (its vfunc_79). Its sounds play by handle (<see cref="FieldAudio.PlayUiHandle"/>): the
/// rolling sound's event loops, so it plays until the idle state's restart or the unload stops it.
/// The shop link box's yes opens dialog 0x4ec1, the Merat market (@0x140c42fd0, uiitemgachaboxdialog.cpp:483: OpenDialog).
/// </summary>
public partial class HudScene
{
    ItemGachaBoxDialogController gachaBox;
    MovieDialog gachaBoxMovie;
    Action<ItemScriptBoxResult> gachaAnswer;

    bool GachaBoxOpen => gachaBox != null && !gachaBox.IsClosed;

    /// <summary>OpenGachaBox's open: the dialog with the box item's id (SetBoxItemId), loaded.</summary>
    void OpenGachaBoxDialog(Item item)
    {
        if (GachaBoxOpen) return;
        var live = Ms2Godot.Net.LiveSession.Instance;
        CloseGachaBoxMovie();
        var c = new ItemGachaBoxDialogController
        {
            FindItemById = id => id == item.ItemId && BagItem(item.Uid) is { } same ? same : BagFirstById(id),
            HaveCount = BagCountOf,
            RequestUse = (box, mode) => inventory?.FunctionUse(box, mode) ?? false,
            Self = () => inventory?.Wearer?.Invoke() is { } me ? (me.JobGroup, me.Gender) : null,
            Send = request => live?.SendShop(request),
            PlaySound = key => FieldAudio.Instance?.PlayUiHandle(key) ?? 0,   // the rolling sound's handle, stopped by state and unload
            StopSound = handle => FieldAudio.Instance?.StopUi(handle),
            ShowBox = box => MessageBoxQueue.Show(box),
            OpenDialog = id =>
            {
                if (id == ItemGachaBoxDialogController.ShopLinkDialogId) OpenMeratMarket();
                else GD.Print($"gacha box: dialog 0x{id:x} is not in this HUD");
            },
            ActionKeyDown = ActionKeyDown,
            IsPreviewHudOn = () => itemPreviewHudOn,
            PreviewItem = item => OpenItemPreview(item, 0),
        };
        c.NoticeText += SystemNoticeText;
        c.Unloaded += CloseGachaBoxMovie;
        c.SetBoxItemId(hudModel, item.ItemId);
        gachaBox = c;
        Action<ItemScriptBoxResult> answer = r => c.OnResult(r);
        gachaAnswer = answer;
        if (live != null) live.ItemScriptBoxResulted += answer;
        gachaBoxMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        GD.Print($"gacha box: item {item.ItemId} load={gachaBoxMovie.Loaded}");
        uiRoot.AddChild(gachaBoxMovie);
    }

    void CloseGachaBoxMovie()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live != null && gachaAnswer != null) live.ItemScriptBoxResulted -= gachaAnswer;
        gachaAnswer = null;
        if (gachaBoxMovie == null) return;
        gachaBox?.Unload();
        var m = gachaBoxMovie;
        gachaBoxMovie = null;
        m.Host.Unload();
        m.QueueFree();
    }
}
