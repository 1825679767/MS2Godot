using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>The live run's title steps (the character window's title menu, the own name tag's name line) and another player's window.</summary>
public partial class HudScene
{
    /// <summary>The character window opened and its title menu's pick (the movie's OnTitleChange, UIMyInfoDialog::OnTitleChange
    /// @0x141a5a8d0); false when the window is not open.</summary>
    public bool TitleChangeScripted(int title)
    {
        if (!OpenMyInfoScripted()) return false;
        myInfo.OnCallback("OnTitleChange", new object[] { (double)title });    // the dialog's own callback: false (not raised), as the client's
        return true;
    }

    /// <summary>The own name tag's name line: the title prefix and the name (<see cref="OwnTagName"/>).</summary>
    public string OwnTagNameScripted() => OwnTagName();

    /// <summary>The title's name (FUN_141b720b0), "" for 0 or an unknown id.</summary>
    public string TitleNameScripted(int title) => title == 0 ? "" : hudModel?.Tables.TitleName(title) ?? "";

    /// <summary>The record of the open other player's window, null while it is closed.</summary>
    public Ms2.Net.Packets.PcInfo PcInfoScripted() => PcInfoOpen ? pcInfo.Info : null;

    /// <summary>The closed window left neither its movie nor its figure.</summary>
    public bool PcInfoGoneScripted => pcInfoMovie == null && pcInfoView == null;

    public void ClosePcInfoScripted() { if (PcInfoOpen) pcInfo.Close(); }

    /// <summary>What the other player's window shows and offers, on one line.</summary>
    public string PcInfoTextScripted()
    {
        if (!PcInfoOpen || pcInfo.Info is not { } r) return "closed";
        string text = $"{r.Name}, level {r.Level}, job {r.JobGroup}/{r.SubJob}, title {r.Title} of {r.Titles.Count}, gear score {r.GearScore}, trophies {r.Trophy}, "
            + $"guild '{r.GuildName}', motto '{r.Motto}', home '{r.HomeAddress}', worn {Ids(r.Equips)}, outfit {Ids(r.Outfit2)}, gems {Ids(r.Gems)}";
        if (pcInfo.Native is not CharacterWindow w) return text + "; the movie";
        var offered = Enum.GetValues<CharacterSpot>().Where(b => b is >= CharacterSpot.Close and < CharacterSpot.Title && w.Shown(b) && w.Enabled(b));
        return text + $"; native: '{w.Name}' title '{w.TitleText}' (list {(w.TitlesEnabled ? "on" : "off")}), {w.JobName} {w.Level}, scores {w.ItemLevel.Value}/{w.Attack.Value}/{w.Defense.Value}, "
            + $"plus {Enumerable.Range(0, CharacterWindow.PointRows).Count(i => w.Point(i).CanAdd)}, points left {w.PointsLeft?.ToString() ?? "-"}, buttons {string.Join(" ", offered)}, "
            + $"tab {w.SelectedTab} slots {Enumerable.Range(0, w.SlotCount).Count(i => !w.LookOf(i).Item.Empty)}/{w.SlotCount}, stats {w.Stats.Count}, figure {w.AvatarShown}";

        static string Ids(IReadOnlyList<Ms2.Net.Packets.EquipItem> items) => items == null ? "-" : string.Join(" ", items.Select(e => e.Id));
    }

    /// <summary>Every press the other player's window could send something for: the buttons but close, each slot, plus and title row.</summary>
    public void PcInfoPressAllScripted()
    {
        if (!PcInfoOpen || pcInfo.Native is not CharacterWindow w) return;
        for (var b = CharacterSpot.Close + 1; b < CharacterSpot.Title; b++) if (b != CharacterSpot.Detail) w.Press(b);
        for (int i = 0; i < w.SlotCount; i++) { w.TakeOff(i); w.Configure(i); }
        for (int i = 0; i < CharacterWindow.PointRows; i++) w.AddPoint(i);
        for (int i = 0; i < w.Titles.Count; i++) w.PickTitle(i);
    }
}
