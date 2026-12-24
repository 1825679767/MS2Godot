using System;
using System.Collections.Generic;
using Ms2.Avm2;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>
/// The bar of the group chats' windows drawn by the engine, on the stage of the dialogs (<see cref="NativeWindowHost"/>). What it
/// reports reaches its <see cref="GroupMessengerBrowserController"/> under the names of the movie's callbacks.
/// </summary>
public sealed class GroupChatBarHost : NativeWindowHost, IGroupBarView
{
    public readonly GroupChatBar Bar;

    readonly GroupMessengerBrowserController controller;

    public GroupChatBarHost(GroupMessengerBrowserController controller) : this(controller, new GroupChatBar()) { }

    GroupChatBarHost(GroupMessengerBrowserController controller, GroupChatBar bar)
        : base(controller.Movie, bar, ChatWindowHost.StageWidth, ChatWindowHost.StageHeight)
    {
        this.controller = controller;
        Bar = bar;
        Bar.Report = (name, args) => Send(name, args);
        Bar.Hovered = OnHover;
        Bar.WindowDrag = StartWindowDrag;
        Bar.WindowDrop = StopWindowDrag;
        Bar.Resized = Resize;
        Bar.Translate = Localize;
        controller.Native = this;
    }

    AsObject IGroupBarView.Open(UiHost host) => Build(host);

    void IGroupBarView.ShowWindows(IReadOnlyList<GroupBarWindow> windows) => Bar.Show(windows);

    public override void Release()
    {
        if (controller.Native == this) controller.Native = null;
    }

    protected override (double Width, double Height, double BarWidth, double BarHeight) Sizes =>
        (Bar.Width, GroupChatBar.Height, Bar.Width, GroupChatBar.GripHeight);

    protected override bool BarAt(double x, double y) => Bar.HitTest(x, y).Part == GroupBarPart.Grip;

    protected override WindowLook? Finds(double x, double y) =>
        new(Bar.HitTest(x, y).Part is GroupBarPart.Window or GroupBarPart.New ? FingerHit.Target : FingerHit.None, FingerSpot.Plain);

    void OnHover(GroupBarHit from, GroupBarHit to)
    {
        if (!NextTooltip(from == to, 0) || to.Part != GroupBarPart.New) return;
        var r = GroupChatBar.ButtonRect(Bar.Windows.Count);
        TextTooltip(Localize("$s_groupmessenger_start_groupchat"), r.X, r.Y, r.W, r.H, 1);
    }
}
