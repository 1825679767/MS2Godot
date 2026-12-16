using System;
using System.Linq;
using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The maid windows: UIMaidDialog (0x4e9d), which the talk's OpenMaidDialog action opens on the talked-to npc's maid
/// (TalkDialogQueue; CloseMaidDialog closes it), and UIMaidRecipeListDialog (0x4ecb), which the shop's recipe button opens
/// (uishopdialog.cpp:1123-1146). The maid managers' UserMaid modes 3 and 4 update the open maid dialog
/// (maidmanager.cpp:139-144, :165-170).
/// </summary>
public partial class HudScene
{
    const string MaidDialogTypeName = "MaidDialog";

    MaidDialogController maidDialog;
    MovieDialog maidDialogMovie;
    MaidRecipeListDialogController maidRecipe;
    MovieDialog maidRecipeMovie;
    int pendingMaidNpc;
    long pendingMaidUid;
    Action unbindMaid;

    bool MaidDialogOpen => maidDialogMovie != null && maidDialog?.IsClosed == false;
    bool MaidRecipeOpen => maidRecipeMovie != null && maidRecipe?.IsClosed == false;

    void BindMaid(Net.LiveSession live)
    {
        UnbindMaid();
        var book = live.Maids;
        Action onStatus = () => { if (MaidDialogOpen) maidDialog.UpdateStatus(); };
        Action<int> onProperty = objectId => { if (MaidDialogOpen) maidDialog.UpdateProperty(); };
        book.StatusChanged += onStatus;
        book.PropertyChanged += onProperty;
        unbindMaid = () =>
        {
            book.StatusChanged -= onStatus;
            book.PropertyChanged -= onProperty;
        };
    }

    void UnbindMaid()
    {
        unbindMaid?.Invoke();
        unbindMaid = null;
    }

    /// <summary>UIMaidDialog::SetMaid (the talk's npc object id and its maid uid): kept for the open, and given to an open dialog.</summary>
    void SetMaidDialogNpc(int npcObjectId, long maidUid)
    {
        pendingMaidNpc = npcObjectId;
        pendingMaidUid = maidUid;
        if (MaidDialogOpen) maidDialog.SetMaid(npcObjectId, maidUid);
    }

    /// <summary>The talk's OpenMaidDialog: GetDialog(0x4e9d) with the kept npc and maid, then the open.</summary>
    void OpenMaidDialog()
    {
        var live = Net.LiveSession.Instance;
        if (live == null) return;
        if (MaidDialogOpen) { maidDialog.SetMaid(pendingMaidNpc, pendingMaidUid); return; }
        if (GuideRefusesOpen(MaidDialogTypeName)) return;
        FreeMovie(ref maidDialogMovie);
        var t = hudModel.Tables;
        var c = maidDialog = new MaidDialogController
        {
            HasPlayer = () => hudModel.HasLocalPlayer,
            FindNpc = id => live.TalkNpcs.FirstOrDefault(x => x.ObjectId == id) is { } n ? new MaidNpc(n.Row, n.MaidUid) : null,
            Book = () => live.Maids,
            ServerTime = MasteryNow,
            ReplaceValueWords = s => t.ReservedWords.ReplaceValueWords(s, hudModel.HasLocalPlayer ? hudModel.Player.Name : null),
            Checker = () => homeNameChecker ??= WindowTables.Checker(assets.Packs, assets.Language),
            Send = live.SendTalk,
            TalkWindow = () => World.NpcTalk.Current is { } talk ? (talk.LowerCutGlobalY, talk.IllustGlobalX) : null,
        };
        c.SetMaid(pendingMaidNpc, pendingMaidUid);
        var m = maidDialogMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (maidDialogMovie == m) maidDialogMovie = null;
        };
        uiRoot.AddChild(m);
        MaidDialogOpens++;
    }

    /// <summary>The maid dialogs opened this session (a live run checks the talk's open; the talk's end closes it again).</summary>
    internal int MaidDialogOpens { get; private set; }

    /// <summary>The talk's CloseMaidDialog: the open maid dialog closes.</summary>
    void CloseMaidDialog()
    {
        if (MaidDialogOpen) maidDialog.Close();
    }

    /// <summary>UIShopDialog onClickRecipe (uishopdialog.cpp:1134-1142): SetBook(maid id, x, y), then FUN_1412db6c0 on an open
    /// list, else the open.</summary>
    void OpenMaidRecipeList(int maidId, float x, float y)
    {
        if (MaidRecipeOpen) { maidRecipe.SetBook(maidId, x, y); maidRecipe.Refresh(); return; }
        if (GuideRefusesOpen("MaidRecipeListDialog")) return;
        FreeMovie(ref maidRecipeMovie);
        var t = hudModel.Tables;
        var c = maidRecipe = new MaidRecipeListDialogController { Common = id => t.Common(id) ?? "" };
        c.SetBook(maidId, x, y);
        var m = maidRecipeMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (maidRecipeMovie == m) maidRecipeMovie = null;
        };
        uiRoot.AddChild(m);
    }

    /// <summary>UIMaidDialog::vfunc_13's Tab (DIK 0x0f): the movie's onTabKey moves the text focus.</summary>
    bool MaidKeys(InputEventKey k)
    {
        if (!MaidDialogOpen || !ViewShown(maidDialogMovie) || k.Keycode != Key.Tab) return false;
        return maidDialog.TabKey();
    }
}
