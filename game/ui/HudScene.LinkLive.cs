using System;
using System.Linq;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The scripted live run's text link hooks (MS2_LIVE_COMBAT_STEP=link): the quest log's story field, a real mouse click on
/// the link chars in it, and the state the click's handler leaves. The link text is the movie's own html (the bold words
/// of a quest description), so the click goes through Player's TextEvent.LINK dispatch and UiController's base
/// UIObject::vfunc_45 handler, as in the game.
/// </summary>
public partial class HudScene
{
    /// <summary>The character's quest records whose description has the kind's bold-word link ("worldmap" or "quest"),
    /// as space-separated quest ids; null without an open quest log.</summary>
    public string QuestLinkCandidatesScripted(string kind)
    {
        if (questLogSide?.Log is not { } log) return null;
        var ids = new System.Collections.Generic.List<string>();
        foreach (var r in log.State.Records)
            if (log.Table.QuestDesc(r.Id).Contains("event:" + kind + ",", StringComparison.Ordinal)) ids.Add(r.Id.ToString());
        return string.Join(" ", ids);
    }

    /// <summary>The quest table's quests whose description has the kind's bold-word link, as space-separated quest ids (the
    /// ones a live run can start with the admin quest command to get a record); empty when the table has none.</summary>
    public string QuestLinkTableCandidatesScripted(string kind, int max = 8)
    {
        var table = questTable ?? QuestLogSource()?.Table;
        if (table == null) return "";
        var ids = new System.Collections.Generic.List<string>();
        foreach (int chapter in table.ChapterIds)
            foreach (uint id in table.QuestIdsByChapter(chapter))
            {
                if (!table.QuestDesc((int)id).Contains("event:" + kind + ",", StringComparison.Ordinal)) continue;
                ids.Add(id.ToString());
                if (ids.Count >= max) return string.Join(" ", ids);
            }
        return string.Join(" ", ids);
    }

    /// <summary>Opens the quest log when shut, focuses the quest as its record's tab and sub-tab ask (FocusQuest) and shows
    /// its detail (SelectQuest); whether the log is open afterwards. A guide event that holds the dialog shut for the
    /// tutorial is ignored for this harness open (a player past the tutorial has no such event).</summary>
    public bool QuestStoryScripted(int questId)
    {
        if (questLog == null || questLogSide == null || questLogSide.IsClosed)
        {
            OpenQuestLog();
            if (questLogSide is not { IsClosed: false }) OpenQuestLogIgnoringGuide();
        }
        if (questLogSide is not { IsClosed: false } || questLogSide.Log == null) return false;
        questLogSide.FocusQuest(questId);
        questLogSide.SelectQuest(questId);
        return true;
    }

    /// <summary>Scripted runs: the check box of the quest's journal row set on or off in the open movie, as a click on it does
    /// (the CLIK selected setter raises select, QuestListRenderer.onRegister asks CanAdd and sends the tracking). The log is
    /// opened and focused on the quest first; the box state afterwards, null when the row is not listed.</summary>
    public bool? QuestBoxScripted(int questId, bool on)
    {
        if (!QuestStoryScripted(questId)) return null;
        if (questLogSide.Native is QuestWindow win)
        {
            int row = win.RowOf(questId);
            if (row < 0) return null;
            if (QuestWindowState.Checked(win.Row(row)) != on)
            {
                if (row < win.List.First || row >= win.List.First + QuestWindow.ShownRows) win.List.MoveTo(row);
                NativeQuestClick(QuestWindow.ListX + QuestWindow.CheckX + 10, QuestWindow.ListY + (row - win.List.First + 0.5) * QuestWindow.RowHeight);
                row = win.RowOf(questId);
            }
            return row < 0 ? null : QuestWindowState.Checked(win.Row(row));
        }
        if (questLogSide.Native is QuestWindowState journal)
        {
            int row = journal.RowOf(questId);
            if (row >= 0 && QuestWindowState.Checked(journal.Row(row)) != on) journal.PickCheck(row);
            row = journal.RowOf(questId);
            return row < 0 ? null : QuestWindowState.Checked(journal.Row(row));
        }
        var host = questLog.Host;
        AsContainer found = null;
        void Walk(AsContainer node)
        {
            foreach (var k in node.Children.OfType<AsContainer>())
            {
                if (found != null) return;
                if (k.Children.OfType<AsDisplayObject>().Any(c => c.InstanceName == "m_checkBox")
                    && host.Get(k, "data") is { } d && (int)Rt.ToNumber(host.Get(d, "id")) == questId) { found = k; return; }
                Walk(k);
            }
        }
        Walk((AsContainer)host.Player.Root);
        if (found == null) return null;
        host.Set(host.Child("m_checkBox", found), "selected", on);
        for (int i = 0; i < 3; i++) host.Player.Tick();
        return Rt.ToBoolean(host.Get(host.Child("m_checkBox", found), "selected"));
    }

    /// <summary>Scripted runs: whether the main HUD quest tracker holds an entity for the quest (null: tracker not loaded).</summary>
    public bool? QuestInTrackerScripted(int questId) => questGuideSide?.TrackerHasQuest(questId);

    /// <summary>Scripted runs: closes the quest log when open.</summary>
    public void QuestLogCloseScripted() { if (questLog != null && questLogSide is { IsClosed: false }) questLogSide.Close(); }

    /// <summary>The quest log opened with the guide's dialog limits out of the way (the tutorial event 10020000 holds
    /// QuestDialog shut for a new character); whether it is open.</summary>
    public bool OpenQuestLogIgnoringGuide()
    {
        var saved = Ms2.Ui.Guide.GuideManager.Current;
        Ms2.Ui.Guide.GuideManager.Current = null;
        try { OpenQuestLog(); }
        finally { Ms2.Ui.Guide.GuideManager.Current = saved; }
        return questLogSide is { IsClosed: false };
    }

    /// <summary>Whether the character has a record of the quest (a started or rewarded quest), so the log can show its
    /// description without the admin start and its cinematic.</summary>
    public bool QuestHasRecordScripted(int id)
    {
        if (questLogSide?.Log == null) OpenQuestLogIgnoringGuide();
        return questLogSide?.Log?.State.Get(id) != null;
    }

    /// <summary>Whether the cut scene cinematic pane (UICutSceneCinematic, the Cinematic packet's dialogue) is up, for the
    /// step's shot.</summary>
    public bool CinematicShownScripted() => cinematicPane != null;

    /// <summary>Whether the quest log window is open, for the step's log line.</summary>
    public bool QuestLogOpenScripted() => questLog != null && questLogSide is { IsClosed: false };

    void NativeQuestClick(double x, double y)
    {
        var (px, py) = QuestPoint(questLog, x, y);
        questLog.Player.Click(px, py);
        questLog.Step(3);
    }

    /// <summary>The native journal's story links whose text (after "event:") starts with <paramref name="prefix"/>.</summary>
    System.Collections.Generic.List<(string Text, Godot.Vector2 At)> NativeStoryLinks(string prefix)
    {
        const string scheme = "event:";
        var links = questLog.View.Native is Native.PhoneQuestCanvas phone ? PhoneQuestWindow.Links(phone.Window.Quests.Story).Select(l => (Url: l.Address, At: Godot.Vector2.Zero)) : ((Native.QuestCanvas)questLog.View.Native).StoryLinks().Select(l => (l.Url, l.At));
        return links.Where(l => l.Url.StartsWith(scheme + prefix, StringComparison.OrdinalIgnoreCase)).Select(l => (l.Url[scheme.Length..], l.At)).ToList();
    }

    static AsTextField StoryField(AsDisplayObject o)
    {
        if (o is AsTextField t && t.InstanceName == "story" && t.Parent?.InstanceName == "m_container") return t;
        if (o is AsContainer c) foreach (var k in c.Children) if (StoryField(k) is { } r) return r;
        return null;
    }

    /// <summary>The <paramref name="which"/>th event link of the story whose text starts with <paramref name="prefix"/>:
    /// its char index and text; -1 when the story has none.</summary>
    static int FindStoryLink(AsTextField field, string prefix, int which, out string text)
    {
        text = null;
        double Shift()
        {
            if (field.FirstShownLine <= 0 || field.Text.Length == 0) return 0;
            var a = field.getCharBoundaries(0);
            var b = field.getCharBoundaries(field.FirstShownChar);
            return a != null && b != null ? b.y - a.y : 0;
        }
        int seen = 0;
        string previous = null;
        for (int i = 0; i < field.Text.Length; i++)
        {
            var b = field.getCharBoundaries(i);
            if (b == null) continue;
            if (field.EventLinkAt(b.x + b.width / 2, b.y + b.height / 2 - Shift()) is not { } link || !link.StartsWith(prefix, StringComparison.Ordinal)) { previous = null; continue; }
            if (link == previous) continue;                    // the run's later chars
            previous = link;
            if (seen++ == which) { text = link; return i; }
        }
        return -1;
    }

    /// <summary>The <paramref name="which"/>th link of the story text whose event text starts with
    /// <paramref name="prefix"/>, without clicking; the link text (after "event:") or null.</summary>
    public string QuestStoryLinkTextScripted(string prefix, int which = 0)
    {
        if (questLog?.Host == null || questLogSide is not { IsClosed: false }) return null;
        if (questLogSide.Native != null) return NativeStoryLinks(prefix).ElementAtOrDefault(which).Text;
        var field = StoryField(questLog.Player.Root);
        if (field == null) return null;
        FindStoryLink(field, prefix, which, out string text);
        return text;
    }

    /// <summary>A real left click on the <paramref name="which"/>th link of the quest log's story text whose event text starts with
    /// <paramref name="prefix"/>; the clicked link text (after "event:"), or null when the story has no such link. The point
    /// is the middle of the link run's first char, as the view drew it.</summary>
    public string QuestStoryLinkScripted(string prefix, int which = 0)
    {
        if (questLog?.Host == null || questLogSide is not { IsClosed: false }) return null;
        if (questLogSide.Native is QuestWindow win)
        {
            var (link, at) = NativeStoryLinks(prefix).ElementAtOrDefault(which);
            if (link == null) return null;
            if (at.Y < win.Content.First || at.Y > win.Content.First + win.View) win.Content.MoveTo((int)(at.Y - win.View / 2));
            NativeQuestClick(QuestWindow.ContentX + at.X, QuestWindow.ContentY + at.Y - win.Content.First);
            return link;
        }
        if (questLogSide.Native is QuestWindowState journal)
        {
            var (link, _) = NativeStoryLinks(prefix).ElementAtOrDefault(which);
            if (link != null) journal.LinkAsked?.Invoke("event:" + link);
            return link;
        }
        var field = StoryField(questLog.Player.Root);
        if (field == null) return null;
        int target = FindStoryLink(field, prefix, which, out string text);
        if (target < 0) return null;
        // a link below the field's shown lines: scroll its line into view (the click must be on the drawn chars)
        int line = field.getLineIndexOfChar(target);
        int shown = Math.Max(1, field.numLines - field.maxScrollV + 1);
        if (line >= 0 && (line < field.scrollV - 1 || line > field.scrollV - 1 + shown - 1))
            field.scrollV = Math.Clamp(line - shown / 2 + 1, 1, field.maxScrollV);
        double shift = 0;
        if (field.FirstShownLine > 0 && field.Text.Length > 0 && field.getCharBoundaries(0) is { } a &&
            field.getCharBoundaries(field.FirstShownChar) is { } b) shift = b.y - a.y;
        var box = field.getCharBoundaries(target);
        if (box == null) return null;
        var (gx, gy) = field.LocalToGlobal(box.x + box.width / 2, box.y + box.height / 2 - shift);
        questLog.Player.Click(gx, gy);
        return text;
    }

    /// <summary>The story text's distinct event links whose text starts with <paramref name="prefix"/>, in drawing order,
    /// space-separated; "" when the story has none.</summary>
    public string QuestStoryLinksScripted(string prefix)
    {
        if (questLog?.Host == null || questLogSide is not { IsClosed: false }) return "";
        if (questLogSide.Native != null) return string.Join(" ", NativeStoryLinks(prefix).Select(l => l.Text).Distinct());
        var field = StoryField(questLog.Player.Root);
        if (field == null) return "";
        // the point is the field's local, drawn one (Player.LinkClick's): the char boxes are of the whole text
        double shift = 0;
        if (field.FirstShownLine > 0 && field.Text.Length > 0 && field.getCharBoundaries(0) is { } a &&
            field.getCharBoundaries(field.FirstShownChar) is { } b) shift = b.y - a.y;
        var links = new System.Collections.Generic.List<string>();
        string previous = null;
        for (int i = 0; i < field.Text.Length; i++)
        {
            var r = field.getCharBoundaries(i);
            if (r == null) continue;
            if (field.EventLinkAt(r.x + r.width / 2, r.y + r.height / 2 - shift) is not { } text || !text.StartsWith(prefix, StringComparison.Ordinal)) { previous = null; continue; }
            if (text == previous) continue;
            previous = text;
            if (!links.Contains(text)) links.Add(text);
        }
        return string.Join(" ", links);
    }

    /// <summary>UIObject::vfunc_45 "quest"'s HasAvailable for the live state, for the step's log line.</summary>
    public bool QuestLinkAvailableScripted(int questId) => LinkQuestAvailable(questId);

    /// <summary>
    /// Harness: finishes every running guide event (CGuideManager::FinishById), so the tutorial's dialog limits release
    /// the quest log; the finished ids and the guide's state after, for the log.
    /// </summary>
    public string GuideFinishRunningScripted()
    {
        if (Ms2.Ui.Guide.GuideManager.Current is not { } g) return "no guide";
        var ids = g.Entities.Where(e => e.State != 0).Select(e => e.Id).ToList();
        foreach (int id in ids) g.FinishById(id);
        return $"finished [{string.Join(" ", ids)}]; {g.DescribeState()}";
    }

    /// <summary>m_188 of the open quest log: the quest the last FocusQuest took (the "quest" link's effect), 0 for none.</summary>
    public int QuestLogFocusScripted() => questLogSide?.Log?.Focus ?? 0;

    public bool WorldMapOpenScripted() => WorldMapOpen;

    /// <summary>The world map's selected field after its queued tiles were built (m_1c4); 0 without the map.</summary>
    public int WorldMapFieldScripted()
    {
        if (worldMapSide == null) return 0;
        worldMapSide.Process();
        return (int)worldMapSide.SelectedField;
    }

    public void CloseWorldMapScripted()
    {
        if (WorldMapOpen) worldMapSide.Close();
    }
}
