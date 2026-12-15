using System.Linq;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>The scripted live run's view of the beauty shop (MS2_LIVE_COMBAT_STEP beautyshop:): what is open and the dialog's own callbacks, as the movie raises them.</summary>
public partial class HudScene
{
    public bool BeautyShopScripted => beautyFlow.IsOpen;
    public bool BeautyBillScripted => BillOpen;

    /// <summary>One line: page, item count, whether the page is built, the fee line and the item ids listed.</summary>
    public string BeautyShopLine()
    {
        if (beautyFlow.Current is not { } c) return "closed";
        return $"open kind {c.ShopKind} page {c.Page} loaded {c.Loaded} items {c.Items.Count} [{string.Join(",", c.Items.Take(8).Select(i => i.ItemId))}] bill {BillOpen} inputOff {c.InputOff}";
    }

    public int BeautyShopItemId(int index) => beautyFlow.Current is { } c && index >= 0 && index < c.Items.Count ? c.Items[index].ItemId : 0;

    /// <summary>A callback the movie raises (onchangeitem, onclicksave, onclickclose); false when no shop is open or the shop refused it.</summary>
    public bool BeautyShopCallback(string name, params object[] args) => beautyFlow.Current is { } c && c.OnCallback(name, args);

    /// <summary>A size slider of the edit item's controller set to the min, mid or max of its range (ItemCustomizeModel.RangeAt), raised as the
    /// movie's onchangesize (index, shown value); the line names the range, the value sent and the worn edit item's part scales after.</summary>
    public string BeautyShopSize(int index, string at)
    {
        if (beautyFlow.Current is not { } c || c.Customize is not { EditItemId: not 0 } cu || c.Model?.Tables is not { } t) return "no edit item";
        var part = t.ItemModels.CustomizeFor(t.Items.Get(cu.EditItemId));
        var r = part.RangeAt(index);
        float lo = System.Math.Min(r.Min, r.Max), hi = System.Math.Max(r.Min, r.Max);
        float v = at == "min" ? lo : at == "max" ? hi : (lo + hi) / 2;
        bool ok = c.OnCallback("onchangesize", new object[] { index, (double)v });
        var app = (cu as BeautyCustomize)?.WornEditItem()?.Appearance;
        string scales = app is { Length: >= 14 } ? $"{app[0]:0.###}/{app[7]:0.###}" : "none";
        return $"item {cu.EditItemId} sliders {part.SliderCount} slider {index} range {r.Min:0.###}..{r.Max:0.###} reverse {r.Reverse} shown {v:0.###} callback {ok} part scales {scales}";
    }

    /// <summary>The open bill's OnSubmit (result, check box) as the movie raises it: result 0 buys, any other answers the bill without a purchase; false when no bill is open.</summary>
    public bool BeautyBillSubmit(int result) => BillOpen && billDialog.OnCallback("OnSubmit", new object[] { result, false });

    /// <summary>The camera edit dialog (0x4ef2) as the live run sees it: open, m_bEnable, the drag, the last turn and the own player's facing.</summary>
    public string CameraEditLine() => cameraEdit == null ? "none"
        : $"open {!cameraEdit.IsClosed} enable {cameraEdit.Enable} dragging {cameraEdit.Dragging} lastTurn {cameraEdit.LastTurn:0.#} facing {OwnPlayer()?.FacingRotZ:0.#}";

    public bool CameraEditOpenScripted => cameraEdit?.IsClosed == false;
    public float? OwnFacingScripted => OwnPlayer()?.FacingRotZ;
}
