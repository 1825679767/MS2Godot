using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>
/// The npc talk drawn by the engine, on the stage of the dialogs (<see cref="NativeWindowHost"/>). Its clip is placed and scaled as
/// the original window is, and takes the mouse where that does. What the window reports reaches
/// <see cref="TalkCinematicController"/> as the movie's callbacks do.
/// </summary>
public sealed class TalkWindowHost : NativeWindowHost
{
    public readonly TalkWindow Window;
    readonly TalkCinematicController controller;

    public TalkWindowHost(TalkCinematicController controller) : this(controller, new TalkWindow()) { }

    TalkWindowHost(TalkCinematicController controller, TalkWindow window) : base(controller.Movie, window, TalkWindow.Width, TalkWindow.Height)
    {
        this.controller = controller;
        Window = window;
        Window.Opening = Build;
        Window.Placed = Place;
        Window.Report = (name, args) => Send(name, args);
        Window.Clicked = at => controller.ChoiceClicked(at);
        Window.Translate = Localize;
        Window.Speed = () => controller.FrameSpeed;
        Window.ScrollSpeed = () => Host?.Model.EffectiveUiScrollSpeed ?? UiScrollOptions.DefaultStep;
        Window.Hovered = OnHover;
        controller.Native = Window;
    }

    public override void Release()
    {
        if (controller.Native == Window) controller.Native = null;
    }

    protected override (double Width, double Height, double BarWidth, double BarHeight) Sizes => (TalkWindow.PanelWidth, TalkWindow.PanelHeight, 0, 0);
    protected override (double X, double Y, double BarX, double BarY) Places => (TalkWindow.PanelX, TalkWindow.PanelY, 0, 0);
    /// <summary>The talk stays under the dialogs opened beside it: a press on it raises nothing.</summary>
    protected override bool RaisedByPress => false;

    /// <summary>The list is scrolled from anywhere on the window, as with the wheel. A double click on a choice picks it.</summary>
    protected override WindowLook? Finds(double x, double y)
    {
        var h = Window.HitTest(x, y);
        double row = Window.HasScroll && h.Part != TalkSpot.None ? TalkWindow.RowHeight : 0;
        return h.Part switch
        {
            TalkSpot.ScrollUp or TalkSpot.ScrollDown => new(Window.Enabled(h.Part) ? FingerHit.Target : FingerHit.None, FingerSpot.Handle),
            TalkSpot.ScrollThumb or TalkSpot.ScrollTrack => new(FingerHit.Target, FingerSpot.Handle),
            TalkSpot.None or TalkSpot.Panel => new(FingerHit.None, FingerSpot.Plain, row),
            _ => new(FingerHit.Target, FingerSpot.Plain, row, Double: h.Part == TalkSpot.Choice),
        };
    }

    protected override void Built(AsMovieClip entity)
    {
        var name = Box(entity, "m_npc", TalkWindow.NameWidth, TalkWindow.NameHeight);
        (name.x, name.y) = (TalkWindow.NameX, TalkWindow.NameY);
        foreach (var box in new[] { name, (AsSprite)entity.GetDynamic("m_panel") }) box.doubleClickEnabled = true;
        Listen(entity, "click", _ => Window.Click());
        Listen(entity, "doubleClick", _ => Window.DoubleClick());
    }

    void Place(double scale, double x, double y)
    {
        if (Entity == null) return;
        Entity.scaleX = Entity.scaleY = scale;
        (Entity.x, Entity.y) = (x, y);
    }

    readonly List<(string, object)> members = new();
    /// <summary>Reads how a reward item's slot looks; empty for an item that could not be made.</summary>
    public void ReadItem(int at, BagSlotLook look)
    {
        members.Clear();
        bool there = Host?.Model is { } model && Window.Reward?.Items[at] is { } name && model.ItemSlots.TryGetValue(name, out var slot)
            && slot.Members(members, model, model.ItemSlotSources);
        look.Read(there ? members : null);
    }

    /// <summary>What a part explains itself with: an item's tooltip as the controller fills it, null for nothing to say.</summary>
    public IDictionary<string, object> TooltipOf(TalkHit hit) =>
        hit.Part == TalkSpot.Item && Window.Reward?.Items[hit.Index] is { } slot && controller.GetSlotTooltip(slot) is { Count: > 0 } tip ? tip : null;

    void OnHover(TalkHit from, TalkHit to)
    {
        if (!NextTooltip(from == to, 0) || TooltipOf(to) is not { } tip) return;
        var (x, y) = Window.ItemPlace(to.Index);
        Tooltip(Host.ToAs(tip), x, y, TalkWindow.SlotSize, TalkWindow.SlotSize);
    }
}
