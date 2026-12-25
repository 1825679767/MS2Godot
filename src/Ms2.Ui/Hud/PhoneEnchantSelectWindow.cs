using Ms2.Avm2;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>The choice between the two enchants as its controller sees it when it is drawn without its movie.</summary>
public interface IEnchantSelectWindow
{
    AsObject Open(UiHost host);
    bool CoversStage { get; }
}

/// <summary>
/// The choice between the two enchants laid out for fingers: a panel in the middle of the darkened screen, half of it for each, with the
/// original's words. A tap beside the panel, its X and Back close it.
/// </summary>
public sealed class PhoneEnchantSelectWindow : PhoneWindow, IEnchantSelectWindow
{
    /// <summary>The width the layout needs at the reference height, between the safe edges.</summary>
    public const int LayoutWidth = PhoneUpgradeWindow.LayoutWidth;
    const string Form = "choice";

    /// <summary>The client's text for a key.</summary>
    public Func<string, string> Translate = static key => key;
    public Func<UiHost, AsObject> Opening;
    /// <summary>One of the two is chosen: 1 for more luck, 2 for a sure gauge.</summary>
    public Action<int> Picked;
    /// <summary>Whether the second one carries the original's mark of what is recommended.</summary>
    public Func<bool> Recommends = static () => false;

    protected override bool Framed => false;
    protected override void Build(PhoneArea area) { }

    public PhoneEnchantSelectWindow(PhoneKit kit) : base(kit) { }

    AsObject IEnchantSelectWindow.Open(UiHost host) => Opening(host);
    bool IEnchantSelectWindow.CoversStage => true;

    public void Start() => OpenPopup(Form, new PhoneRect(0, 0, M.Screen.Width, M.Screen.Height), Lay);
    public void Closed() { left = true; Rest(); }

    bool left;
    protected override void PopupClosed() { if (!left) CloseAsked?.Invoke(); }

    string T(string key) => PhoneMarkup.Text(Translate(key));

    void Lay()
    {
        int g = M.Gap, free = M.SafeBottom - M.SafeTop - 2 * g;
        int wide = Math.Min(M.S(2000), M.SafeRight - M.SafeLeft - 2 * g), half = (wide - 3 * g) / 2, room = half - 2 * g;
        int head = M.Foot, button = Math.Max(M.Foot, M.Hit(9)), words = M.S(90), mark = Recommends() ? M.S(60) : 0;
        int around = 2 * g + head + g + mark + words + g + g + button;
        // the words take as much height as they need; where the screen has less, they are written smaller
        int size = M.Text(42);
        List<PhoneRun[]>[] says;
        int text;
        while (true)
        {
            says = [Kit.Wrap([new PhoneRun(T("$s_enchant_select_type1_desc"), PhoneKit.White)], size, room), Kit.Wrap([new PhoneRun(T("$s_enchant_select_type2_desc"), PhoneKit.White)], size, room)];
            text = Math.Max(says[0].Count, says[1].Count) * PhoneKit.LinePitch(size);
            if (around + text <= free || size <= M.Least) break;
            size--;
        }
        int high = Math.Min(free, around + text);
        var inside = PopupPanel(M.SafeLeft + (M.SafeRight - M.SafeLeft - wide) / 2, M.SafeTop + g + (free - high) / 2, wide, high);
        int middle = inside.X + inside.W / 2, top = inside.Y;
        Popup.Parts.Add(Kit.Text("title", T("$s_enchant_select_title"), M.Big, PhoneKit.Gold, middle, top + head / 2, PhoneAlign.Middle, inside.W - 2 * (head + g)));
        Popup.Parts.Add(Kit.Button("close", new PhoneRect(inside.Right - head, top, head, head), null, ClosePopup, icon: "close", iconHeight: M.S(56)));
        top += head + g;
        Popup.Parts.Add(Kit.Divider(inside.X, top - g / 2, inside.W));
        for (int i = 0; i < 2; i++)
        {
            int kind = i + 1, x = i == 0 ? inside.X : inside.Right - half, centre = x + half / 2, at = top;
            if (mark > 0)
            {
                if (kind == 2) Popup.Parts.Add(Kit.Text("recommended", T("$s_enchant_select_type2_recommend"), M.Small, Recommended, centre, at + mark / 2, PhoneAlign.Middle, room));
                at += mark;
            }
            Popup.Parts.Add(Kit.Text("name " + kind, T($"$s_enchant_select_type{kind}_title"), M.Big, PhoneKit.White, centre, at + words / 2, PhoneAlign.Middle, room));
            at += words + g;
            int pitch = PhoneKit.LinePitch(size);
            for (int l = 0; l < says[i].Count; l++, at += pitch) Popup.Parts.Add(Kit.Text($"words {kind} {l}", string.Concat(says[i][l].Select(r => r.Text)), size, PhoneKit.White, centre, at + pitch / 2, PhoneAlign.Middle));
            Popup.Parts.Add(Kit.Button("choose " + kind, new PhoneRect(x, inside.Bottom - button, half, button), T("$s_enchant_select_enchant_button"), () => Picked?.Invoke(kind), PhoneLook.Yellow, size: M.Big, row: "choices"));
        }
    }

    const uint Recommended = 0xffd83a;
}
