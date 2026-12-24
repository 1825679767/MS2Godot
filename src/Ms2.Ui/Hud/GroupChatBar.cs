using System;
using System.Collections.Generic;
using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>A group chat in the bar: the lines the player has not read, the name shown, and whether its window is out of sight.
/// A class: a list of a struct of ours is compiled in every field load.</summary>
public sealed record GroupBarWindow(uint Unread, string Name, bool Minimized);

/// <summary>What draws the bar of the group chats' windows for <see cref="GroupMessengerBrowserController"/>.</summary>
public interface IGroupBarView
{
    AsObject Open(UiHost host);
    void ShowWindows(IReadOnlyList<GroupBarWindow> windows);
}

public enum GroupBarPart { None, Ground, Grip, Window, New }

public readonly record struct GroupBarHit(GroupBarPart Part, int Index = 0) : IEquatable<GroupBarHit>
{
    // the made ones box the enum
    public bool Equals(GroupBarHit o) => Part == o.Part && Index == o.Index;
    public override int GetHashCode() => (int)Part * 31 + Index;
}

/// <summary>
/// The bar of the group chats' windows (movie "uigroupmessengerbrowser"): a button for each window, which shows or minimizes
/// it, and one that makes a new chat. The strip above the buttons moves the bar; ground and grip are seen while the mouse is
/// over the bar.
/// </summary>
public sealed class GroupChatBar : IDrawnWindow
{
    public const double Height = 94, ButtonStep = 120, ButtonX = 6, ButtonY = 25, ButtonWidth = 120, ButtonHeight = 62, GripHeight = 30;
    const double Ends = 11;

    /// <summary>A press on the bar: its callback's name and arguments.</summary>
    public Action<string, object[]> Report;
    public Action<GroupBarHit, GroupBarHit> Hovered;
    public Action WindowDrag, WindowDrop;
    /// <summary>The bar is wider or narrower: the hit area follows.</summary>
    public Action Resized;
    /// <summary>A string table key's text.</summary>
    public Func<string, string> Translate;
    public Action Changed { get; set; }
    public bool Dirty { get; private set; } = true;

    readonly List<GroupBarWindow> windows = new();
    bool barTaken;

    public IReadOnlyList<GroupBarWindow> Windows => windows;
    public GroupBarHit Hover { get; private set; }
    public GroupBarHit Pressed { get; private set; }
    /// <summary>Ground and grip are drawn.</summary>
    public bool Lit => Hover.Part != GroupBarPart.None || barTaken;
    public double Width => WidthWith(windows.Count);
    public static double WidthWith(int windows) => Ends + ButtonStep * (windows + 1);
    public string NewLabel => Translate?.Invoke("$s_groupmessenger_addbutton") ?? "";

    public ChatRect Panel => new(0, 0, Width, Height);
    public ChatRect GripRect => new(0, 0, Width, GripHeight);
    /// <summary>The button of a window; the one after the last window makes a new chat.</summary>
    public static ChatRect ButtonRect(int index) => new(ButtonX + ButtonStep * index, ButtonY, ButtonWidth, ButtonHeight);

    public void MarkAll() { Dirty = true; Changed?.Invoke(); }

    /// <summary>Whether to draw again, once.</summary>
    public bool TakeDirty()
    {
        bool was = Dirty;
        Dirty = false;
        return was;
    }

    public void Show(IReadOnlyList<GroupBarWindow> shown)
    {
        int before = windows.Count;
        windows.Clear();
        windows.AddRange(shown);
        if (before != windows.Count)
        {
            // the button under the mouse is another one now
            (Hover, Pressed) = (default, default);
            Resized?.Invoke();
        }
        MarkAll();
    }

    public GroupBarHit HitTest(double x, double y)
    {
        if (!Panel.Has(x, y)) return default;
        for (int i = 0; i <= windows.Count; i++)
            if (ButtonRect(i).Has(x, y)) return i == windows.Count ? new(GroupBarPart.New) : new(GroupBarPart.Window, i);
        return new(GripRect.Has(x, y) ? GroupBarPart.Grip : GroupBarPart.Ground);
    }

    /// <summary>A button's look: 0 up, 1 over, 2 down.</summary>
    public int StateOf(GroupBarHit button) => Hover != button ? 0 : Pressed == Hover ? 2 : 1;

    public bool Pressing => Pressed.Part != GroupBarPart.None || barTaken;
    public bool Counting => false;
    public void Advance(double dt) { }
    public void Wake() => Changed?.Invoke();

    void SetHover(GroupBarHit h)
    {
        if (h == Hover) return;
        var old = Hover;
        Hover = h;
        MarkAll();
        Hovered?.Invoke(old, h);
    }

    void EndPress()
    {
        if (barTaken) { barTaken = false; WindowDrop?.Invoke(); }
        else if (Pressed.Part == GroupBarPart.None) return;
        Pressed = default;
        MarkAll();
    }

    public void MouseMove(double x, double y) { if (!barTaken) SetHover(HitTest(x, y)); }
    public void MouseGone() { SetHover(default); EndPress(); }
    public void PressedOutside() => EndPress();

    public void MouseDown(double x, double y)
    {
        MouseMove(x, y);
        Pressed = Hover;
        if (Hover.Part == GroupBarPart.Grip) { barTaken = true; WindowDrag?.Invoke(); }
        MarkAll();
    }

    public void MouseUp(double x, double y, bool shift = false)
    {
        var from = Pressed;
        EndPress();
        MouseMove(x, y);
        if (from.Part == GroupBarPart.None || Hover != from) return;
        if (from.Part == GroupBarPart.New) Report?.Invoke("OnCreateDefaultGroupMessenger", []);
        else if (from.Part == GroupBarPart.Window) Report?.Invoke("OnToggleDialog", [windows[from.Index].Name]);
    }

    public void RightDown(double x, double y) => MouseMove(x, y);
    public void RightUp(double x, double y) => MouseMove(x, y);
    public bool Wheel(double x, double y, int notches) => false;

    static readonly PressSounds PartSounds = PressSounds.Of(
        (GroupBarPart.None, "no part"), (GroupBarPart.Ground, "the bar's picture"), (GroupBarPart.Grip, "the title bar"));
    public PressSounds Sounds => PartSounds;
    public string PressSound(double x, double y) => PartSounds[(int)HitTest(x, y).Part];
}
