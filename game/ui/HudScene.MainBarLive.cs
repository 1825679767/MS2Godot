#if MS2_TESTHOOKS
using System.Linq;
using Godot;

namespace Ms2Godot.Ui;

/// <summary>What the live main bar step (LiveSession.MainBarRuns) reads and changes: the form of the bar and where its slots and buttons are.</summary>
public partial class HudScene
{
    internal bool MainBarNativeScripted => playerInfo?.PartHost != null;

    /// <summary>The option "Original windows" changed, as the options window does it.</summary>
    internal void OriginalWindowsScripted(bool on)
    {
        Settings.OriginalInventory = on;
        TooltipLayer.OriginalWindowsChanged();
        ShowNativeParts();
    }

    /// <summary>The window points of the bar drawn without its movie: the middle of each quick slot, then of the skill row's button,
    /// the common row's button, the previous and the next page's. Null while the movie draws the bar.</summary>
    internal Vector2[] MainBarPointsScripted()
    {
        if (!MainBarNativeScripted || playerInfo.Native is not { } bar) return null;
        var c = bar.Controls;
        var on = playerInfoMovie.View.GetGlobalTransformWithCanvas();
        return bar.Slots.Row.Slots.Cast<object>().Concat([c.Skills, c.Common, c.Previous, c.Next]).Select(o =>
        {
            var r = c.PlaceOf(o);
            var (x, y) = c.Root.LocalToGlobal(r.X + r.W / 2, r.Y + r.H / 2);
            return on * new Vector2((float)x, (float)y);
        }).ToArray();
    }

    internal Ms2.Net.Packets.QuickSlotEntry QuickSlotEntryScripted(int slot) => playerInfo?.ShownEntry(slot) ?? default;

    internal int QuickSlotPageScripted => hudModel.ServerKeys?.CurrentPage ?? 0;
}
#endif
