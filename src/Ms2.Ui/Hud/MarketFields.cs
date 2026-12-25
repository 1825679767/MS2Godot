using Ms2.Avm2;
using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

/// <summary>The market's lines of text entry, for every layout of the window: they bring what is typed to
/// <see cref="BlackMarketWindowState"/> and show what it lets stand.</summary>
public sealed class MarketFields
{
    readonly BlackMarketWindowState state;
    readonly NativeTextField[] fields = new NativeTextField[BlackMarketWindowState.Fields];
    /// <summary>Puts what an input method is composing in a field into its text.</summary>
    public Action<NativeTextField> FinishComposition = static _ => { };

    public MarketFields(BlackMarketWindowState state)
    {
        this.state = state;
        state.Write = (f, text) => fields[(int)f]?.SetText(text);
        state.FinishTyping = () => { foreach (var f in fields) if (f is { Composing: true }) FinishComposition(f); };
        state.Focus = (f, all) =>
        {
            if (f == MarketField.None) { foreach (var one in fields) one?.Focus(false); return; }
            if (fields[(int)f] is not { } field) return;
            field.Focus(true);
            field.Select(all ? 0 : field.Text.Length, field.Text.Length);
        };
    }

    public NativeTextField this[MarketField f] => fields[(int)f];

    public void Make(Player player, AsContainer parent)
    {
        for (var f = MarketField.Name; f < MarketField.None; f++)
        {
            var which = f;
            bool digits = BlackMarketWindowState.OnlyDigits(f);
            var field = fields[(int)f] = new NativeTextField(player, parent, "m_" + Names[(int)f], MostSigns(f), f == MarketField.Name ? null : f is >= MarketField.Least0 and <= MarketField.Least2 ? "0-9." : "0-9,");
            field.Field.KeyboardDigits = digits;
            if (f >= MarketField.Price) field.Align = 1;
            field.SetText(state.Text(f));
            field.Changed += () => Typed(which);
            field.FocusChanged += on => state.FocusChanged(which, on);
        }
    }

    // a lookup, not the enum's own names: those are read by reflection
    static readonly string[] Names = { "inputName", "minLevel", "maxLevel", "minOption0", "minOption1", "minOption2", "enchantMin", "enchantMax", "socketMin", "socketMax", "inputPrice", "inputCount", "buyMerat" };

    static int MostSigns(MarketField f) => f switch
    {
        MarketField.Name => 50, MarketField.Price or MarketField.MesoPrice => 20, MarketField.Amount => 7, >= MarketField.Least0 and <= MarketField.Least2 => 8, _ => 3,
    };

    void Typed(MarketField which)
    {
        var f = fields[(int)which];
        string typed = f.Text;
        int behind = 0;
        for (int i = f.Field.caretIndex; i < typed.Length; i++) if (typed[i] != ',') behind++;
        string text = state.Typed(which, typed);
        if (text == typed) return;
        f.SetText(text);
        // the caret keeps the digits that were behind it; the commas between them move
        int caret = text.Length;
        for (; behind > 0 && caret > 0; caret--) if (text[caret - 1] != ',') behind--;
        f.Select(caret, caret);
    }

    public void Press(MarketField f, double x, bool shift) => fields[(int)f]?.Press(x, shift, unchecked((uint)Environment.TickCount64));
    public void Drag(MarketField f, double x) => fields[(int)f]?.Drag(x);
    public void LetGo() { foreach (var f in fields) f?.Release(); }
}
