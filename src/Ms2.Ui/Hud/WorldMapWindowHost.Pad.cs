using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>The world map used with the pad: confirm chooses a field, its list has what the field's marks are pressed for. The rides have
/// the original's own questions.</summary>
public sealed partial class WorldMapWindowHost
{
    static WorldMapHit HitOf(in PadPart p) => new((WorldMapSpot)p.Kind, p.Index);

    protected override bool HasPadPlaces => true;
    protected override void PadPlaces(PadParts into) => Window.PadPlaces(into);
    protected override (int Kind, int Index) PadFirst => Window.SettingsOpen ? ((int)WorldMapSpot.Filter, 0) : ((int)WorldMapSpot.Map, Window.PadOwnField());

    // another world has other fields under the same numbers
    protected override object PadPage
    {
        get
        {
            if (page == null || pageOf != (Window.World, Window.SettingsOpen)) (page, pageOf) = (new(), (Window.World, Window.SettingsOpen));
            return page;
        }
    }
    object page;
    (int World, bool Settings) pageOf;

    protected override long PadThing(in PadPart p) =>
        (WorldMapSpot)p.Kind == WorldMapSpot.Row && Window.Rows[p.Index] is var row ? (long)row.Field << 32 | row.ButtonId : 0;
    protected override void PadLight(in PadPart p) => Window.Light(HitOf(p), p.MiddleX, p.MiddleY);
    protected override (double X, double Y, double Width, double Height) PadMark(in PadPart p) =>
        Window.FieldOf(HitOf(p)) is { } f ? Window.PadGround(f) : base.PadMark(p);

    protected override string PadWord(in PadPart p) => (WorldMapSpot)p.Kind switch
    {
        WorldMapSpot.Map or WorldMapSpot.Row => PadOwn("choose"),
        WorldMapSpot.RewardSlot => null,
        WorldMapSpot.Search => PadOwn("type"),
        WorldMapSpot.Close => PadOwn("close"),
        _ => Window.Enabled(HitOf(p)) ? base.PadWord(p) : null,
    };

    protected override void PadPress(in PadPart p, PadMenu menu) => Window.PadClick(HitOf(p));

    protected override bool PadHasLines(in PadPart p) => (WorldMapSpot)p.Kind switch
    {
        WorldMapSpot.Map => Window.FieldOf(HitOf(p)) is { } f && (TakesTaxi(f) || f.Has(MapMark.AirTaxi) || f.Has(MapMark.Portal) || BossOpens(f)),
        WorldMapSpot.Row => Window.Rows[p.Index].Button != null,
        _ => false,
    };

    static bool TakesTaxi(MapField f) => f.Has(MapMark.Taxi) && WorldMapState.TakesTaxi(f);
    // a boss without a page of its own is only a sign on the map
    bool BossOpens(MapField f) => f.Has(MapMark.Boss) && controller.BossOpens(f.Field);

    /// <summary>The taxi's name: the coloured title its tooltip begins with, without the sentence about the click on its sign.</summary>
    string AirTaxiName => TitleOf(Localize(WorldMapTips.AirTaxi));
    internal static string TitleOf(string tip) => tip.IndexOf("</font>", StringComparison.OrdinalIgnoreCase) is > 0 and var end ? tip[..end] : tip;

    protected override void PadLines(in PadPart p, PadMenu menu)
    {
        var on = HitOf(p);
        if (on.Part == WorldMapSpot.Row)
        {
            var row = Window.Rows[p.Index];
            menu.Title = row.Text;
            if (row.Button != null) menu.Add(row.Button == WorldMapState.AirTaxiButton ? AirTaxiName : base.PadWord(p), () =>
            {
                if (on.Index < Window.Rows.Count && Window.Rows[on.Index] == row) Window.PickRowButton(on.Index);
            });
            return;
        }
        if (Window.FieldOf(on) is not { } f) return;
        menu.Title = f.Name;
        if (TakesTaxi(f)) menu.Add(f.TaxiTitle, () => Window.AskTaxi(f));
        if (f.Has(MapMark.AirTaxi)) menu.Add(AirTaxiName, () => Window.AskAirTaxi(f));
        if (f.Has(MapMark.Portal)) menu.Add(PadOwn("portal"), () => Window.AskPortal(f));
        if (BossOpens(f)) menu.Add(PadOwn("boss"), () => Window.AskBoss(f));
    }

    protected override bool PadCancel()
    {
        if (!Window.SettingsOpen) return false;
        Window.ShowSettings(false);
        return true;
    }

    protected override bool PadScroll(in PadPart p, int rows) => Window.ScrollBy(HitOf(p), p.MiddleX, p.MiddleY, rows);
    protected override bool PadHasTabs => Window.Islands > 1 && !Window.SettingsOpen;
    protected override bool PadHasCategories => Window.ModesShown && !Window.SettingsOpen;
    protected override bool PadTab(int by) { if (!PadHasTabs) return false; Window.StepIsland(by); return true; }
    protected override bool PadCategory(int by) { if (!PadHasCategories) return false; Window.StepMode(by); return true; }
}
