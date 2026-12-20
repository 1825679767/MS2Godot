using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The attendance countdown popup, UIDTAttendPopup (client/ms2/uidtattendpopup.cpp, 0x140c032b0-0x140c047c0; UI id 0x4eba, movie
/// uidtattendpopup) over <see cref="DtAttendPopupState"/> (the entries, the tick and the request gate that outlive the movie).
/// m_item is the clip, m_item.m_time the "mm:ss" countdown and m_item.m_icon the item slot of the next day's gift; a click on m_item
/// opens the attendance dialog on the event (OnClick @0x140c046a0).
/// STILL-OPEN: no event row in either data set runs an attendance event with a popup limit, so only the unit tests and an injected
/// event cover it; the client's SwfLoadError throws (:49-51, a missing m_item, m_time or m_icon) are noted as missing members.
/// </summary>
public sealed class DtAttendPopupController : UiController
{
    public const int UiId = 0x4eba;

    public override string Movie => "uidtattendpopup";
    protected override string EntityMethod => "alignment";
    /// <summary>GetTypeName (@0x140c03850).</summary>
    public override string TypeName => "DTAttendPopup";
    /// <summary>The ctor's SetFlag(0, 1) (@0x140c032b0).</summary>
    public override bool AlwaysOn => true;
    /// <summary>No SetTweenEnabled in the ctor (@0x140c032b0): m_c4 stays 0, so UIDialog::OnLoadComplete (uidialog.cpp:701) never
    /// invokes startOpen and the align widget's place (table/alignwidget.xml, top right) is not tweened back to the movie's y.</summary>
    protected override bool TweenEnabled => false;

    readonly DtAttendPopupState state;
    object item, time, icon;                    // m_item, m_time, m_icon

    public DtAttendPopupController(DtAttendPopupState state)
    {
        this.state = state;
        state.IsOpen = () => Host?.Entity != null && !IsClosed;
        state.Close = Close;
        state.Refresh = Refresh;
        state.SetTime = SetTime;
        Unloaded += OnUnloaded;
    }

    public DtAttendPopupState State => state;

    /// <summary>vfunc_26 @0x140c03f70: the movie's members are dropped.</summary>
    void OnUnloaded() { item = null; time = null; icon = null; }

    /// <summary>
    /// OnLoadComplete @0x140c038d0 (:48): m_item, then m_time and m_icon below it, the click on m_item; with a current entry the icon and
    /// the countdown are set.
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        BindDragBar();   // BindDragBar("m_dragBar")
        item = Host.Child("m_item");
        if (item == null) { Host.RT.NoteMissing("dt attend popup: m_item"); return; }
        time = Host.Child("m_time", item);
        if (time == null) { Host.RT.NoteMissing("dt attend popup: m_time"); return; }
        icon = Host.Child("m_icon", item);
        if (icon == null) { Host.RT.NoteMissing("dt attend popup: m_icon"); return; }
        Func<object[], object> click = _ => { Host.RT.Guard("dt attend popup click", state.OnClick); return null; };
        Host.Invoke(item, "addEventListener", "click", click, false, 0, false);
        Refresh();
    }

    /// <summary>OnLoadComplete's last line: with a current entry UpdateIcon and SetTime(its remaining seconds).</summary>
    void Refresh()
    {
        if (state.Current is not { } e) return;
        UpdateIcon();
        SetTime(state.Remaining(e));
    }

    /// <summary>UpdateIcon @0x140c04290 (:81): the slot data of the next day's gift item.</summary>
    public void UpdateIcon()
    {
        if (item == null || icon == null) return;
        if (state.NextGift() is not { } gift) return;
        var data = new List<(string, object)>();
        if (!ItemSlot.BuildById(data, gift.ItemId, gift.Rank, (uint)gift.Count, Model, Model.ItemSlotSources))
        {
            if (gift.ItemId != 0) return;
            data.Add(("itemID", 0u));
        }
        Host.Invoke(icon, "setSlotData", Host.Obj(data.ToArray()));
    }

    /// <summary>SetTime @0x140c043b0 (:83): "{minutes:02}:{seconds:02}" in m_time.</summary>
    public void SetTime(uint sec)
    {
        if (time == null) return;
        Host.Set(time, "text", $"{sec / 60:00}:{sec % 60:00}");
    }

    /// <summary>The text of m_time (tests, the live log).</summary>
    public string TimeText => time == null ? null : Rt.ToString(Host.Get(time, "text"));
}
