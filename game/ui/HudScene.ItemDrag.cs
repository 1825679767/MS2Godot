using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The own avatar and the mouse for the drags of a worn part (<see cref="ItemPartDrag"/>) of the hat edit, beauty shop and dye
/// windows: the scene's mouse events and the field's own body as the drags' host (<see cref="AvatarDragHost"/>).
/// </summary>
public partial class HudScene
{
    /// <summary>The mouse of the drags; one for all three windows (one is open at a time).</summary>
    readonly ItemDragInput itemDragInput = new();

    /// <summary>One of the windows that drag a part is open.</summary>
    bool ItemDragWindowOpen => itemEditFlow.IsOpen || beautyFlow.IsOpen || itemColoringFlow.IsOpen;

    /// <summary>The mouse events of the scene's _Input for the drags; the event stays unhandled, as the client's controllers read
    /// the mouse themselves (NiInputMouse) beside every other reader.</summary>
    void ItemDragMouse(InputEvent e)
    {
        if (e is not InputEventMouse || !ItemDragWindowOpen) return;
        AvatarDragHost.Feed(itemDragInput, e);
    }

    /// <summary>The own avatar of the field.</summary>
    sealed class OwnAvatarDragHost : AvatarDragHost
    {
        readonly HudScene hud;
        System.WeakReference<Player> held;

        public OwnAvatarDragHost(HudScene hud, Ms2Godot.Net.LiveSession live)
        {
            this.hud = hud; Live = live;
            live.OwnLookChanged += Redressed; live.OwnLookReshaped += Redressed;
        }

        public Ms2Godot.Net.LiveSession Live { get; }

        /// <summary>The window closed: nothing listens any more.</summary>
        public override void Release() { base.Release(); Live.OwnLookChanged -= Redressed; Live.OwnLookReshaped -= Redressed; }

        protected override Viewport View => hud.GetViewport();
        protected override Node3D Visual => hud.OwnPlayer()?.Visual is { } v && IsInstanceValid(v) ? v : null;
        public override ItemDragInput Input => hud.itemDragInput;
        public override bool BoxUp => !MessageBoxQueue.IsIdle;
        public override bool CameraTurning => hud.cameraEdit is { IsClosed: false, Dragging: true };
        public override bool InFittingPose => hud.OwnPlayer() is { } p && IsInstanceValid(p) && p.WaitingSelect is { Active: true, Sub: WaitingSelectState.SubIdle };

        public override void HoldPose(bool hold)
        {
            // the body that was held is let go, whichever one is there now (a field change makes a new one)
            if (held != null && held.TryGetTarget(out var was) && IsInstanceValid(was)) was.SetAnimationPaused(false, Player.AnimationPause.PartDrag);
            held = null;
            if (!hold || hud.OwnPlayer() is not { } p || !IsInstanceValid(p)) return;
            p.SetAnimationPaused(true, Player.AnimationPause.PartDrag);
            held = new(p);
        }
    }

    /// <summary>The drags' host of one window's Customize.</summary>
    IItemDragHost CreateItemDragHost(Ms2Godot.Net.LiveSession live)
    {
        itemDragHost?.Release();
        return itemDragHost = new OwnAvatarDragHost(this, live);
    }

    OwnAvatarDragHost itemDragHost;

    /// <summary>The drags' speeds of the client's constants.</summary>
    ItemDragSpeeds ItemDragConstants() => AvatarDragHost.Speeds(assets.Packs);

    /// <summary>The last window that drags a part closed: its host lets go of the session, and no button stays held for the next.</summary>
    void ReleaseItemDrag()
    {
        itemDragInput.Release();
        if (itemDragHost is { } host) { host.Release(); host.Live.OwnEditPageLeft(); }
        itemDragHost = null;
    }
}
