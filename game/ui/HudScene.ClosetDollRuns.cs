#if MS2_TESTHOOKS
using System.Linq;

namespace Ms2Godot.Ui;

/// <summary>The live run's reads of the closet and of the fitting doll's window (LiveSession.ClosetDollRuns.cs).</summary>
public partial class HudScene
{
    internal bool ClosetIsOpen => ClosetOpen;
    internal void ClosetCloseScripted() { if (ClosetOpen) ToggleCloset(); }

    /// <summary>The session's closet tabs for the live run's log: each tab's index, name, shortcut id and the key bound to it.</summary>
    internal string ClosetTabsScripted() => Ms2Godot.Net.LiveSession.Instance is not { } live ? "none"
        : string.Join(" ", live.ClosetTabs.All.Select(t =>
            $"[{t.Index} '{t.Name}' id 0x{t.KeyId:x} key {(t.KeyId == 0 ? 0 : hudModel.Keys?.FindKeyByActionAndPriority(t.KeyId, 0) ?? 0)} slots {t.Slots.Count}]"));

    internal bool FittingDollIsOpen => FittingDollOpen;
    internal void FittingDollCloseScripted() { if (FittingDollOpen) fittingDoll.Close(); }

    /// <summary>The movie's transform button on the open window (OnTransform); false when it is not open.</summary>
    internal bool FittingDollTransformScripted() => FittingDollOpen && fittingDoll.OnCallback("OnTransform", System.Array.Empty<object>());
}
#endif
