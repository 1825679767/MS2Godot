using System;
using System.Collections.Generic;

namespace Ms2.Ui.Hud;

/// <summary>
/// The offer windows (UIAdPushLimitedDialog 0x4f35) of the pushed limited bundles, one per bundle that is not minimized: each
/// AdPushEntityLimitedBundle holds its own window in m_dlg (AdPushEntityLimitedBundle::vfunc_1 @0x140e42d40,
/// unnamed/unit_140e3efd0_uiadpushdialog.cpp:942-1002, new at :983). A minimized bundle closes its own window only (m_dlg's
/// vfunc_68, m_dlg = 0), and so does one that goes (vfunc_3 @0x140e43430; UIAdPushDialog::CloseAll @0x140e41cc0). Windows of
/// one push are laid out side by side (<see cref="AdPushLimitedDialogController.Layout"/>'s stagger).
/// </summary>
public sealed class AdPushLimitedWindows
{
    readonly Dictionary<AdPushEntityLimitedBundle, (AdPushLimitedDialogController Window, Action Unload)> open = new();

    /// <summary>Makes and shows a bundle's window; null while none can be shown. Unload drops its movie and may be called after
    /// the movie has gone.</summary>
    public Func<AdPushEntityLimitedBundle, (AdPushLimitedDialogController Window, Action Unload)?> Create;

    /// <summary>The windows on screen.</summary>
    public int Count => open.Count;

    /// <summary>The window of <paramref name="bundle"/>, null while it has none.</summary>
    public AdPushLimitedDialogController Of(AdPushEntityLimitedBundle bundle) =>
        bundle != null && open.TryGetValue(bundle, out var w) ? w.Window : null;

    /// <summary>Follows the bundles of <paramref name="push"/>: activated, minimized or maximized, removed.</summary>
    public void Follow(AdPushDialogController push)
    {
        push.BundleActivated += bundle =>
        {
            bundle.MinimizedChanged += OnMinimizedChanged;
            if (!bundle.Minimized) Open(bundle);
        };
        push.BundleRemoved += bundle =>
        {
            bundle.MinimizedChanged -= OnMinimizedChanged;
            Close(bundle);
        };
    }

    void OnMinimizedChanged(AdPushEntityLimitedBundle bundle, bool minimized)
    {
        if (bundle == null || bundle.Removed) return;
        if (minimized) Close(bundle);
        else Open(bundle);
    }

    /// <summary>Opens the bundle's window, in place of its earlier one; the other bundles' windows stay.</summary>
    public void Open(AdPushEntityLimitedBundle bundle)
    {
        if (bundle == null) return;
        Close(bundle);
        if (Create?.Invoke(bundle) is { } w) open[bundle] = w;
    }

    /// <summary>Closes the bundle's window at once.</summary>
    public void Close(AdPushEntityLimitedBundle bundle)
    {
        if (bundle == null || !open.Remove(bundle, out var w)) return;
        if (!w.Window.IsClosed) w.Window.Close();
        w.Unload?.Invoke();
    }

    /// <summary>A window that closed by itself (the field unload closes every dialog) is not held any more.</summary>
    public void Forget(AdPushEntityLimitedBundle bundle, AdPushLimitedDialogController window)
    {
        if (Of(bundle) == window) open.Remove(bundle);
    }

    /// <summary>Closes every window.</summary>
    public void CloseAll()
    {
        foreach (var bundle in new List<AdPushEntityLimitedBundle>(open.Keys)) Close(bundle);
    }
}
