using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>The quest journal used with the pad. Giving a quest up is always asked: the original asks only for one with a time limit.</summary>
public sealed partial class QuestWindowHost
{
    static QuestHit HitOf(in PadPart p) => new((QuestSpot)p.Kind, p.Index);

    protected override bool HasPadPlaces => true;
    protected override void PadPlaces(PadParts into) => Window.PadPlaces(into);
    protected override (int Kind, int Index) PadFirst => Window.SettingsOpen ? ((int)QuestSpot.SettingBox, 0)
        : Window.RowCount > 0 ? ((int)QuestSpot.Row, Window.Selected >= Window.List.First && Window.Selected < Window.List.First + QuestWindow.ShownRows ? Window.Selected : Window.List.First)
        : ((int)QuestSpot.Tab, Window.Tab);
    protected override object PadPage => Window.SettingsOpen ? settingsPage : null;
    static readonly object settingsPage = new();
    protected override long PadThing(in PadPart p) => (QuestSpot)p.Kind switch
    {
        QuestSpot.Row => Window.Row(p.Index).Id,
        QuestSpot.Link => Window.Id,
        QuestSpot.Action => (long)Window.Id << 32 | (uint)Window.Actions[p.Index].Name.GetHashCode(),
        _ => 0,
    };
    protected override int PadPlaceOf(int kind, long thing) => (QuestSpot)kind == QuestSpot.Row ? Window.RowOf((int)thing) : -1;
    protected override void PadLight(in PadPart p) => Window.Light(HitOf(p), p.MiddleX, p.MiddleY);

    protected override string PadWord(in PadPart p) => (QuestSpot)p.Kind switch
    {
        QuestSpot.Row => Window.Row(p.Index).Renderer is QuestWindowState.QuestRow or QuestWindowState.ChapterRow ? PadOwn("choose") : null,
        QuestSpot.Goal or QuestSpot.Reward or QuestSpot.Detail => null,
        QuestSpot.Search => PadOwn("type"),
        QuestSpot.Close => PadOwn("close"),
        _ => base.PadWord(p),
    };

    protected override void PadPress(in PadPart p, PadMenu menu)
    {
        var on = HitOf(p);
        if (on.Part == QuestSpot.Action && Window.Actions[on.Index] is { Name: "giveup" } giveUp && !controller.GiveUpAsks((int)Window.Id))
        {
            uint quest = Window.Id;
            string label = Localize(giveUp.Label);
            menu.Ask($"{label}: {controller.QuestName((int)quest)}", Common("s_word_no", "no"), label, () => { if (Window.Id == quest) Window.PadClick(on); });
        }
        else Window.PadClick(on);
    }

    protected override bool PadHasLines(in PadPart p) => (QuestSpot)p.Kind == QuestSpot.Row && QuestWindowState.CanCheck(Window.Row(p.Index));

    protected override void PadLines(in PadPart p, PadMenu menu)
    {
        if (!PadHasLines(p)) return;
        uint quest = Window.Row(p.Index).Id;
        menu.Title = controller.QuestName((int)quest);
        menu.Add(PadOwn(Window.Row(p.Index).Regist == 0 ? "track" : "untrack"), () => { if (Window.RowOf((int)quest) is >= 0 and var row) Window.PickCheck(row); });
    }

    protected override bool PadCancel()
    {
        if (!Window.SettingsOpen) return Window.EndSearch();
        Window.ToggleSettings();
        return true;
    }

    protected override bool PadScroll(in PadPart p, int rows) => Window.ScrollBy(HitOf(p), rows);
    protected override bool PadHasTabs => !Window.SettingsOpen;
    protected override bool PadHasCategories => !Window.SettingsOpen;
    protected override bool PadTab(int by) { if (Window.SettingsOpen) return false; Window.StepTab(by); return true; }
    protected override bool PadCategory(int by) { if (Window.SettingsOpen) return false; Window.StepSubTab(by); return true; }
}
