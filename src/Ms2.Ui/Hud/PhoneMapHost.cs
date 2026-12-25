using Ms2.Avm2.Flash;
using Ms2.Ui.Phone;

namespace Ms2.Ui.Hud;

/// <summary>
/// The phone world map on the stage of the dialogs. What it reports reaches <see cref="WorldMapController"/> as the movie's callbacks do,
/// so its prices, its questions and its packets are the same ones as with a mouse. Its player holds the search's text field, which keeps
/// the runtime's editing and input method; the window draws the text while nobody types.
/// </summary>
public sealed class PhoneMapHost : PhoneWindowHost
{
    public readonly PhoneMapWindow Window;
    /// <summary>The search field.</summary>
    public AsTextField Search { get; private set; }
    readonly WorldMapController controller;

    public PhoneMapHost(WorldMapController controller, PhoneMapWindow window)
        : base(controller.Movie, window, WorldMapWindowHost.StageWidth, WorldMapWindowHost.StageHeight)
    {
        (this.controller, Window) = (controller, window);
        var map = window.Map;
        map.Opening = host =>
        {
            var e = Build(host);
            window.Start();
            return e;
        };
        map.Report = (name, args) => Send(name, args);
        map.Translate = Localize;
        map.CloseAsked = window.CloseAsked = () => Send("onClose");
        map.LocateAsked = () => controller.LocateMe();
        map.SearchTextSet = text => { if (Search != null && Search.text != text) { Search.text = text; Search.setSelection(text.Length, text.Length); } };
        map.SearchFocus = Focus;
        window.ItemTooltip = slot => controller.GetSlotTooltip(slot) as IReadOnlyDictionary<string, object>;
        window.BossTip = field => controller.BossIconTooltip(field) as IReadOnlyDictionary<string, object>;
        window.BossOpens = controller.BossOpens;
        controller.Native = (IWorldMapWindow)map;
    }

    readonly BagSlotLook slot = new();
    readonly List<(string, object)> members = new();

    /// <summary>What the slot of the exploration's reward shows, null without one.</summary>
    public BagSlotLook SlotLook(string binding)
    {
        if (string.IsNullOrEmpty(binding)) return null;
        slot.Read(controller.SlotMembers(binding, members) && BagSlotLook.Text(members, "iconPath") is { Length: > 0 } ? members : null);
        return slot;
    }

    void Focus(bool on)
    {
        if (on)
        {
            Window.OpenSearch(true);
            PlaceAgain();
            Search.visible = true;
        }
        Player.SetFocus(on ? Search : null, null);
    }

    protected override void Built(AsMovieClip e)
    {
        var f = Search = TextInput(e, "m_inputSearch", Window.SearchTextSize, WorldMapState.SearchMaxChars);
        f.visible = false;
        UiScrollPolicy.ZoomsWhere(e, () => { var (x, y) = At(); return Window.OnMap(x, y); });
        Listen(f, "change", _ => Window.Map.SearchChanged(f.text));
        Listen(f, "focusIn", _ => Window.Map.SearchFocusChanged(true));
        Listen(f, "focusOut", _ => { f.visible = false; Window.Map.SearchFocusChanged(false); });
    }

    protected override void Placed(double x, double y, double scale)
    {
        if (Search != null && !Window.SearchTextBox.Empty) PlaceField(Search, Window.SearchTextBox, Window.SearchTextSize);
    }

    public override void Release()
    {
        if (controller.Native == Window.Map) controller.Native = null;
        Window.Closed();
    }
}
