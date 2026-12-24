using Ms2.Avm2;
using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

/// <summary>
/// What stands behind the main bar while the engine draws it: the clips the controller, the slots' followers (guide arrows, cues,
/// touch buttons) and the own buffs look for, at the places the player's movie file gives them.
/// </summary>
public sealed class NativeMainBarHost : NativePartHost
{
    const string Body = "playerinfo_dialog_body", InfoClip = "playerinfo_dialog_playerinfo";

    /// <summary>What the movie's root counts as for its place on the stage: measured, it is neither the drawn size nor another one in
    /// any state of the bar.</summary>
    public const int Width = 705, Height = 193;
    /// <summary>The buffs' clip, which the movie makes when it runs, so its file does not name a place: measured.</summary>
    const double BuffsX = 352.5;

    readonly IPartPlaces places;
    readonly PartPlace info, slots, leave;
    AsSprite buffsClip, infoClip;
    NativeMainBar bar;
    UiStage stage;
    bool listening;
    NativeSlot dragged;
    AsSprite dragSprite;

    /// <summary>The clip the slots and all around them are in, null before the load. Hiding it hides them all.</summary>
    public AsSprite Slots { get; private set; }
    /// <summary>What is drawn in it, from the lowest: the pad's pictures under the slots, the slots, and the pad's over them. The
    /// buttons (<see cref="NativeBarControls"/>) are between the last two.</summary>
    public AsSprite PadUnder { get; private set; }
    public AsSprite Row { get; private set; }
    public AsSprite PadOver { get; private set; }

    /// <summary>A slot is being dragged with a clip under the mouse, which shows its picture; and that clip is gone again.</summary>
    public Action<AsSprite, NativeSlot> DragStarted;
    public Action<AsSprite> DragEnded;

    NativeMainBarHost(MainPlayerInfoController controller, IPartPlaces places, PartPlace info, PartPlace slots, PartPlace leave)
        : base(controller, 1920, 1080)
        => (this.places, this.info, this.slots, this.leave) = (places, info, slots, leave);

    /// <summary>Null when the player's file lacks a part: the movie draws the bar then.</summary>
    public static NativeMainBarHost Of(MainPlayerInfoController controller, IPartPlaces places)
    {
        if (places.At(Body, "m_playerInfo", 0) is not { } info || places.At(Body, "m_slot", 0) is not { } slots
            || places.At(InfoClip, "m_ridee", NativeMainInfo.MountLast) is not { } mount
            || places.At(InfoClip + "/m_ridee", "m_rideOff", 0) is not { } leave
            || !NativeBarControls.In(places) || NativeBarSlots.Of(places, new NativeSlotRow(NativeBarSlots.Count)) == null) return null;
        return new NativeMainBarHost(controller, places, info, slots, mount.Then(leave));
    }

    /// <summary>The bar of a load. The clips lie as the movie's do: the buffs lowest, the slots over the middle.</summary>
    internal NativeMainBar Make(MainPlayerInfoController controller, bool asPad)
    {
        EndDrag(false);
        foreach (var old in new[] { buffsClip, infoClip, Slots }) old?.Parent?.removeChild(old);
        var host = controller.Host;
        buffsClip = Clip(Entity);
        buffsClip.x = BuffsX;
        infoClip = Clip(Entity);
        (infoClip.x, infoClip.y) = (info.X, info.Y);
        // the touch layout finds the hexagon by its name and puts it by the box its pictures fill in the movie
        infoClip.InstanceName = "m_playerInfo";
        var box = Clip(infoClip);
        box.HitTestDisabled = true;                                             // only its size is asked for: a click beside the hexagon goes to the field
        Box(box, InfoWidth, InfoHeight);
        Slots = Clip(Entity);
        (Slots.x, Slots.y) = (slots.X, slots.Y);
        host.Set(Entity, "m_effectManager", buffsClip);
        host.Set(Entity, "m_playerInfo", infoClip);
        host.Set(Entity, "m_slot", Slots);

        PadUnder = Pictures();
        Row = Pictures();
        // the slots' own clips say where they are and whether they are seen; the mouse is the bar's business
        var hold = Clip(Slots);
        hold.mouseEnabled = hold.mouseChildren = false;
        var row = new NativeSlotRow(NativeBarSlots.Count, _ =>
        {
            var place = Clip(hold);
            Box(place, NativeSlot.Size, NativeSlot.Size);
            return place;
        });
        var parts = NativeBarSlots.Of(places, row);
        var controls = NativeBarControls.Of(controller, Slots, places, parts);
        PadOver = Pictures();
        bar = new NativeMainBar(new NativeMainInfo(controller, infoClip, leave), parts, controls);
        controls.DragStart = StartDrag;
        parts.Placed += ShowPad;
        parts.Begin(asPad);
        Listen();
        return bar;
    }

    void ShowPad() => PadUnder.visible = PadOver.visible = bar.Slots.PadShown;

    AsSprite Pictures()
    {
        var clip = Clip(Slots);
        clip.mouseEnabled = clip.mouseChildren = false;
        return clip;
    }

    // ---- dragging a slot

    public override void Join(UiStage on)
    {
        stage = on;
        on.SetNativeSlots(Player, BindingAt);
    }

    string BindingAt(double x, double y)
    {
        if (bar == null || !Slots.EffectivelyVisible) return null;
        var (lx, ly) = Slots.GlobalToLocal(x, y);
        return bar.Controls.BindingAt(lx, ly);
    }

    void Listen()
    {
        if (listening) return;
        listening = true;
        On("mouseMove", () => bar.Controls.Moved());
        On("mouseUp", () =>
        {
            bar.Controls.Released();
            EndDrag(true);
        });

        void On(string type, Action then) => Player.Call(Player.Stage, "addEventListener", new object[]
            { type, new AsPlainFunction(Player.RT, new NativeMethod(type, (_, _) => { then(); return Rt.Undef; })) });
    }

    bool StartDrag(NativeSlot slot)
    {
        if (stage == null || dragged != null) return false;
        dragSprite = Clip(Entity);
        (dragSprite.x, dragSprite.y) = Entity.GlobalToLocal(Player.MouseX, Player.MouseY);
        dragSprite.mouseEnabled = false;
        dragged = slot;
        bar.Controls.BeginDrag();
        slot.SetDragged(true);
        dragSprite.startDrag();
        stage.StartNativeDrag(Player, dragSprite, bar.Controls.BindingOf(slot));
        DragStarted?.Invoke(dragSprite, slot);
        return true;
    }

    void EndDrag(bool drop)
    {
        if (dragged == null) return;
        var (slot, sprite) = (dragged, dragSprite);
        (dragged, dragSprite) = (null, null);
        sprite.stopDrag();
        sprite.Parent?.removeChild(sprite);
        slot.SetDragged(false);
        bar.Controls.EndDrag();                                                 // before the drop: what it tells the slots brings the tooltip
        DragEnded?.Invoke(sprite);
        if (drop) stage.EndNativeDrag(Player, sprite); else stage.CancelNativeDrag(Player);
    }

    public override void Reset()
    {
        EndDrag(false);
        bar?.Controls.LetGo();
    }

    public override void Release()
    {
        Reset();
        base.Release();
    }

    /// <summary>What the hexagon, its glow and its texts fill.</summary>
    const int InfoWidth = 600, InfoHeight = 200;

    static void Box(AsSprite of, double w, double h)
    {
        var g = of.graphics;
        g.beginFill(0, 0);
        g.drawRect(0, 0, w, h);
        g.endFill();
    }

    AsSprite Clip(AsContainer into)
    {
        var clip = (AsSprite)Player.RT.GetClass("flash.display.Sprite").Construct();
        into.addChild(clip);
        return clip;
    }
}
