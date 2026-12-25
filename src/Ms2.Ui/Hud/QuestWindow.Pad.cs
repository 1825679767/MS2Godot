using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>The quest journal's places for the pad's focus. The detail pane's are those that show: its slots and the links in its texts;
/// one without any is a place itself, so its text can be scrolled.</summary>
public sealed partial class QuestWindow
{
    internal void PadPlaces(PadParts into)
    {
        into.Begin();
        if (SettingsOpen)
        {
            for (int i = 0; i < Settings; i++) into.Add(QuestSpot.SettingBox, i, BoxX, BoxY + i * BoxStep, BoxWidth, BoxHeight);
            into.Add(QuestSpot.SettingOk, 0, OkX, OkY, OkWidth, OkHeight);
            return;
        }
        for (var b = QuestSpot.Close; b <= QuestSpot.Settings; b++)
            if (b != QuestSpot.WebGuide || Guide) { var (x, y, w, h) = Box(b); into.Add(b, 0, x, y, w, h); }
        into.Begin();
        for (int i = 0; i < Tabs; i++) into.Add(QuestSpot.Tab, i, TabX + i * TabStep, TabY, TabWidth, TabHeight);
        into.Begin();
        for (int i = 0; i < SubTabs; i++) into.Add(QuestSpot.SubTab, i, SubX, SubY + i * SubStep, SubWidth, SubStep);
        into.Begin();
        into.Add(QuestSpot.Search, 0, SearchX, SearchY, SearchButtonX - SearchX, SearchHeight);
        into.Add(QuestSpot.SearchButton, 0, SearchButtonX, SearchButtonY, SearchButtonWidth, SearchButtonHeight);
        if (FilterEnabled) into.Add(QuestSpot.Filter, 0, FilterX, FilterY, FilterSize, FilterSize);
        into.Begin(List.First > 0, List.First < List.Last);
        for (int i = List.First; i < Math.Min(RowCount, List.First + ShownRows); i++)
            into.Add(QuestSpot.Row, i, ListX, ListY + (i - List.First) * RowHeight, RowWidth, RowHeight);
        if (Id == 0) return;
        Place();
        into.Begin(Content.First > 0, Content.First < Content.Last);
        int before = into.Count;
        for (int i = 0; i < goalPlaces.Count; i++)
            if (goalPlaces[i].Slot >= 0) PadSlot(into, new(QuestSpot.Goal, i));
        if (rewardsY >= 0) for (int i = 0; i < Rewards.Slots.Count; i++) PadSlot(into, new(QuestSpot.Reward, i));
        FindLinks();
        for (int i = 0; i < links.Count; i++)
        {
            var l = links[i];
            double y = ContentY + l.Top - Content.First;
            if (InView(y, l.Bottom - l.Top)) into.Add(QuestSpot.Link, i, ContentX + l.Left, y, l.Right - l.Left, l.Bottom - l.Top);
        }
        if (into.Count == before && Content.Last > 0) into.Add(QuestSpot.Detail, 0, ViewX, ViewY, ViewWidth, View);
        into.Begin();
        for (int i = 0; i < Actions.Count; i++) into.Add(QuestSpot.Action, i, ActionX(i), ActionY, ActionWidth, ActionHeight);
    }

    bool InView(double y, double height) => y + height / 2 is var middle && middle > ViewY && middle < ViewY + View;

    void PadSlot(PadParts into, QuestHit h)
    {
        var (x, y) = SlotPlace(h);
        if (InView(y, SlotSize)) into.Add(h.Part, h.Index, x, y, SlotSize, SlotSize);
    }

    // ---- the links of the story and the goals, found once for each content by asking the drawn texts

    readonly PadLinks links = new();

    void FindLinks()
    {
        if (links.Known) return;
        links.Clear();
        if (LinkAt == null) return;
        links.Find(LinkAt, -1, 0, 0, StoryWidth, storyHeight);
        var (left, top) = goalsY >= 0 ? GoalsCorner : default;
        for (int i = 0; i < goalPlaces.Count; i++) links.Find(LinkAt, i, left, top + goalPlaces[i].Y, GoalWidth, goalPlaces[i].Height);
        // texts not drawn yet have no links yet
        links.Known = !Dirty;
    }

    // ---- what the pad does on a place

    /// <summary>A part looks as under the mouse.</summary>
    internal void Light(QuestHit on, double x, double y)
    {
        (mouseX, mouseY) = (x, y);
        if (on.Part == QuestSpot.Link && (uint)on.Index < (uint)links.Count) on = new(QuestSpot.Link, links[on.Index].Text);
        SetHover(on);
        if (SearchFocused && on.Part != QuestSpot.Search) SearchFocus?.Invoke(false);
    }

    /// <summary>What letting go of the mouse on a part does.</summary>
    internal void PadClick(QuestHit on)
    {
        if (on.Part == QuestSpot.Search) SearchFocus?.Invoke(true);
        else Click(on, on.Part == QuestSpot.Link ? links.AddressOf(on.Index) : null);
    }

    internal void StepTab(int by) => PickTab((Tab + by + Tabs) % Tabs);
    internal void StepSubTab(int by) => PickSubTab((SubTab + by + SubTabs) % SubTabs);

    /// <summary>The rows of the list, or the detail pane where the focus is not in a list that scrolls.</summary>
    internal bool ScrollBy(QuestHit on, int rows)
    {
        if (SettingsOpen) return false;
        var bar = on.Part == QuestSpot.Row && List.Last > 0 || Id == 0 ? List : Content;
        int first = bar.First;
        bar.MoveTo(first + rows * (bar == List ? 1 : DetailStep));
        return bar.First != first;
    }
}
