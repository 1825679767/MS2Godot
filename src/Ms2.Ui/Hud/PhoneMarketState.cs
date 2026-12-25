namespace Ms2.Ui.Hud;

/// <summary>The market's state for the phone window: what changed goes to its areas.</summary>
public sealed class PhoneMarketState : BlackMarketWindowState
{
    public Action<MarketDirty> Changed = static _ => { };
    public Action RowsMoved = static () => { }, ListMoved = static () => { }, PageMoved = static () => { };
    public Func<bool> Stepped = static () => false;

    public override (double Width, double Height) CentredSize => default;
    public override bool CoversStage => true;
    // the number is asked for by a tap, and the keyboard does not come by itself
    protected override bool AsksPriceAtOnce => false;
    protected override bool NamesNeedTheField => false;

    protected override void Mark(MarketDirty what) => Changed(what);
    protected override void RowsChanged() => RowsMoved();
    protected override void ListChanged() => ListMoved();
    protected override void PageChanged() => PageMoved();
    public override bool StepBack() => Stepped();
}
