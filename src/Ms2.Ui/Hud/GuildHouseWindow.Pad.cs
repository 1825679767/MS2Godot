using Ms2.Ui.Pad;

namespace Ms2.Ui.Hud;

/// <summary>The house window's places for the pad's focus.</summary>
public sealed partial class GuildHouseWindow
{
    internal void PadPlaces(PadParts into)
    {
        void Part(GuildHousePart part, int i, in ChatRect at) => into.Add(part, i, at.X, at.Y, at.W, at.H);
        into.Begin();
        Part(GuildHousePart.Close, 0, Close);
        into.Begin();
        for (int i = 0; i < Model.Levels; i++) Part(GuildHousePart.Level, i, LevelBox(i));
        into.Begin();
        for (int i = 0; i < Model.Themes.Count; i++) Part(GuildHousePart.Theme, i, ThemeBox(i));
        if (Model.House?.Offer == null) return;
        into.Begin();
        Part(GuildHousePart.Buy, 0, Buy);
    }

    /// <summary>The house the button is for, and its price.</summary>
    internal long PadHouse => Model.House is { } h ? HashCode.Combine(h.Image, h.Offer) | 1L << 32 : 0;

    internal void Light(GuildHouseHit on) => Look(on, default);
    internal void PadClick(GuildHouseHit on) { if (Takes(on.Part)) Click(on); }

    internal bool ScrollBy(int rows)
    {
        int first = Scroll.First;
        Scroll.MoveTo(first + rows);
        return Scroll.First != first;
    }
}

/// <summary>Choosing the guild's house with the pad: the shoulders go through the levels, and buying asks the original's question.</summary>
public sealed partial class GuildHouseWindowHost
{
    static GuildHouseHit HitOf(in PadPart p) => new((GuildHousePart)p.Kind, p.Index);

    protected override bool HasPadPlaces => true;
    protected override void PadPlaces(PadParts into) => Window.PadPlaces(into);
    protected override (int Kind, int Index) PadFirst => ((int)GuildHousePart.Theme, Math.Max(0, Window.Model.Theme));
    protected override long PadThing(in PadPart p) => (GuildHousePart)p.Kind == GuildHousePart.Buy ? Window.PadHouse : 0;
    protected override void PadLight(in PadPart p) => Window.Light(HitOf(p));

    protected override string PadWord(in PadPart p) => (GuildHousePart)p.Kind switch
    {
        GuildHousePart.Close => PadOwn("close"),
        GuildHousePart.Buy when !Window.Model.CanBuy => null,
        GuildHousePart.Buy => base.PadWord(p),
        _ => PadOwn("choose"),
    };

    protected override void PadPress(in PadPart p, PadMenu menu) => Window.PadClick(HitOf(p));
    protected override string PadItemSlot(in PadPart p) => null;
    protected override bool PadScroll(in PadPart p, int rows) => Window.ScrollBy(rows);
    protected override bool PadHasTabs => Window.Model.Levels > 1;
    protected override bool PadTab(int by)
    {
        int levels = Window.Model.Levels;
        if (levels < 2) return false;
        Window.Model.PickLevel(((Window.Model.Level + by) % levels + levels) % levels);
        return true;
    }
}
