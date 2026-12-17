using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The collect item group event window, UICollectItemGroupEventDialog (0x4f81, movie uicollectitemgroupeventdialog) as
/// <see cref="CollectItemGroupEventDialogController"/> over the session's <see cref="CollectItemGroupBoard"/>. The game menu's entry 60
/// has no action, so CUIService::ToggleDialog(0x4f81) opens it. While it is open the bag's item events refresh it (OnLoadComplete @0x140be7130
/// registers the window with the item event hub, vfunc_26 @0x140be76c0 removes it).
/// </summary>
public partial class HudScene
{
    CollectItemGroupEventDialogController collectItemGroup;
    MovieDialog collectItemGroupMovie;
    Action unwatchCollectItemGroup;

    bool CollectItemGroupOpen => collectItemGroup != null && !collectItemGroup.IsClosed && collectItemGroupMovie != null;
    /// <summary>Scripted runs: whether the collect item group window is up.</summary>
    public bool CollectItemGroupOpenScripted => CollectItemGroupOpen;

    /// <summary>ToggleDialog(0x4f81): an open window closes, else it opens.</summary>
    void CollectItemGroupMenu()
    {
        if (CollectItemGroupOpen) { collectItemGroup.Close(); return; }
        OpenCollectItemGroup();
    }

    void OpenCollectItemGroup()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live || CollectItemGroupOpen) return;
        if (GuideRefusesOpen("CollectItemGroupEventDialog")) return;
        if (collectItemGroupMovie != null) { collectItemGroupMovie.Host.Unload(); collectItemGroupMovie.QueueFree(); collectItemGroupMovie = null; }
        var c = new CollectItemGroupEventDialogController(live.CollectItemGroupBoard);
        Action refresh = () => { if (!c.IsClosed) c.Refresh(); };                          // vfunc_2 / vfunc_3 / vfunc_4 / vfunc_30
        Action<long> onChanged = _ => refresh();
        Action<Ms2.Net.Packets.EquipItem> onAdded = _ => refresh();
        Action<Ms2.Net.Packets.EquipItem, bool> onRemoved = (_, _) => refresh();
        live.Items.Added += onAdded;
        live.Items.Removed += onRemoved;
        live.Items.Changed += onChanged;
        var me = live.Me;
        me.OwnGemPutOn += onAdded;                                                        // vfunc_30: the hub's vfunc_29
        unwatchCollectItemGroup = () =>
        {
            unwatchCollectItemGroup = null;
            live.Items.Added -= onAdded;
            live.Items.Removed -= onRemoved;
            live.Items.Changed -= onChanged;
            me.OwnGemPutOn -= onAdded;
            if (collectItemGroup == c && collectItemGroupMovie != null) c.CloseAtOnce();     // CloseClosableDialogs at the scene's leave
        };
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            unwatchCollectItemGroup?.Invoke();
            m.Host.Unload();
            m.QueueFree();
            if (collectItemGroupMovie == m) { collectItemGroupMovie = null; collectItemGroup = null; }
        };
        collectItemGroup = c; collectItemGroupMovie = m;
        GD.Print($"collect item group event: load={m.Loaded}");
        uiRoot.AddChild(m);
    }

    /// <summary>Scripted runs: the state of the window, for the log.</summary>
    public string CollectItemGroupText() =>
        $"collectitemgroup open={CollectItemGroupOpen} events={Ms2Godot.Net.LiveSession.Instance?.CollectItemGroups.Count} selected={collectItemGroup?.Selected}";
}
