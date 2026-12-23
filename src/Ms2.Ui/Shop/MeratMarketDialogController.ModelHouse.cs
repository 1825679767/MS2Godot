using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;

namespace Ms2.Ui.Shop;

/// <summary>
/// The blueprint products of the merat market (uimeratmarketdialog.cpp): FillProductRow (@0x1412ef330, :1620-1643) gives a
/// non-music UGC product with a blueprint (CUgcMarketProduct FUN_140896350) the row functions <c>funcClickCalculate</c>
/// (OnProductMessage -> FUN_140ec0b50, uimeratmarketcommon.cpp:1119) and <c>funcClickModelhouse</c> (OnProductMessageHouse
/// @0x141302ba0, :4206); OnLoadComplete (:634-641) hooks the preview's <c>m_charView.m_modelHouse</c> button to OnModelHouse
/// (@0x141302db0, :4227) when the blueprint market (feature 0xec) is on. ShowModelHouse (@0x141302e50, :4235) asks to move to
/// the model house, and OnAskMoveToModelHouse (@0x1413065c0, :4738) moves there (MyPC::SendRequestMoveFieldMode6) and leaves
/// the product's search in the blueprint market (UIBlueprintMarketDialog::SetSavedQuery).
/// </summary>
public sealed partial class MeratMarketDialogController
{
    /// <summary>CubeMapInformationService FUN_1410c3650: the plot mode of the field (2 = the model house).</summary>
    public Func<int> PlotMode = () => 0;
    /// <summary>MyPC::SendRequestMoveFieldMode6 (mypc.cpp:4964, @0x141529fb0) after its feature 0xe9 test: the lock of
    /// (0, 0, 0, 0) (FUN_141529ae0), then RequestMoveField u8 6.</summary>
    public Action MoveToModelHouse = () => { };
    /// <summary>UIBlueprintMarketDialog::SetSavedQuery(ugc uid, name) when that dialog exists.</summary>
    public Action<long, string> SaveBlueprintQuery = (_, _) => { };
    /// <summary>Observer of a sent calculate (FUN_140ec0b50 sends RequestCube 0x42 first).</summary>
    public Action<MeratProduct> Calculate = _ => { };

    Func<object[], object> rowCalculate, rowModelHouse;

    /// <summary>CUgcMarketProduct FUN_140896350 (ugcdef.cpp:2203): the product's item is a blueprint (item type 0x16). Every design
    /// product carries the blueprint block on the wire, so the block alone does not tell.</summary>
    bool HasBlueprint(MeratProduct p) =>
        p is { Kind: 1, Ugc.Blueprint: not null } && Model?.Tables.Items.Get(p.Ugc.ItemId) is { IsUgcType: true };

    /// <summary>FillProductRow (:1620-1643): the calculate and model house functions of a non-music UGC product with a blueprint.</summary>
    void ApplyBlueprintFunctions(MeratProduct p, Dictionary<string, object> row)
    {
        if (row == null || !HasBlueprint(p) || MeratHeldProducts.IsMusicType(p.Ugc)) return;
        rowCalculate ??= args => { Host?.RT.Guard("merat calculate", () => OnProductMessage(args)); return null; };
        rowModelHouse ??= args => { Host?.RT.Guard("merat model house", () => OnProductMessageHouse(args)); return null; };
        row["funcClickCalculate"] = rowCalculate;
        row["funcClickModelhouse"] = rowModelHouse;
    }

    MeratProduct RowProduct(object[] args)
    {
        if (args == null || args.Length == 0 || Rt.IsNullish(args[0])) return null;
        return Held.FindProduct(ExtractOid(args[0]), CurrentSearchId(), IsCurrentShopTab());
    }

    /// <summary>OnProductMessage: the row's product -> FUN_140ec0b50.</summary>
    void OnProductMessage(object[] args)
    {
        if (Host?.Entity == null || RowProduct(args) is not { } p) return;
        CalculateBlueprint(p);
    }

    /// <summary>SendRequestCubeMode66 (@0x140ee86f0, uiugccubebilldialog.cpp:311-320), the session's
    /// <see cref="Hud.CubeBill.RequestBlueprintBill"/>: an open bill closes and the pending cost goes before the ask. Unset
    /// (no session bill), only the ask is sent.</summary>
    public Action<long> RequestBlueprintBill;

    /// <summary>FUN_140ec0b50 (@0x140ec0b50, uimeratmarketcommon.cpp:1119): a UGC product without a blueprint gets the type 0
    /// box of s_meratmarket_error_ugc_calculate_invalid_blueprint_item (FUN_140d73ff0); else RequestCube 0x42 of the blueprint.</summary>
    public void CalculateBlueprint(MeratProduct p)
    {
        if (p is not { Kind: 1 }) return;
        if (p.Ugc?.Blueprint is not { Uid: > 0 } bp)
        {
            ShowData(MessageBoxQueue.Create(0, CommonKey("s_meratmarket_error_ugc_calculate_invalid_blueprint_item"), null, ""));
            return;
        }
        if (RequestBlueprintBill != null) RequestBlueprintBill(bp.Uid);
        else Send(new BlueprintBillAskRequest(bp.Uid));
        Calculate?.Invoke(p);
    }

    /// <summary>OnProductMessageHouse (@0x141302ba0): the row's product, when it has a blueprint -> ShowModelHouse.</summary>
    void OnProductMessageHouse(object[] args)
    {
        if (Host?.Entity == null || RowProduct(args) is not { } p || !HasBlueprint(p)) return;
        ShowModelHouse(p);
    }

    /// <summary>OnModelHouse (@0x141302db0): the previewed product (m_spProduct), when it has a blueprint -> ShowModelHouse.</summary>
    public void OnModelHouse()
    {
        if (!HasBlueprint(SelectedProduct)) return;
        ShowModelHouse(SelectedProduct);
    }

    /// <summary>ShowModelHouse (@0x141302e50): in the model house already (plot mode 2) the notice
    /// s_meratmarket_already_in_modelhouse (FUN_1412752d0(key, 1)); else the type 1 box of s_meratmarket_ask_move_to_modelhouse
    /// (FUN_140d74090) with the product's key as its string argument.</summary>
    void ShowModelHouse(MeratProduct p)
    {
        if (PlotMode() == 2)
        {
            Notice(CommonKey("s_meratmarket_already_in_modelhouse"));
            return;
        }
        if (p == null) return;
        var box = MessageBoxQueue.CreateWithCallback(CommonKey("s_meratmarket_ask_move_to_modelhouse"), 1, OnAskMoveToModelHouse);
        box.Args.Add(MeratMarketRows.Key(p.Key));
        ShowData(box);
    }

    /// <summary>OnAskMoveToModelHouse (@0x1413065c0): on the first button the product of the box's key (the previewed one
    /// without a key) moves to the model house when it has a blueprint, and the blueprint market keeps its search
    /// (SetSavedQuery(m_ugc.m_n20, GetName())). Always closes.</summary>
    bool OnAskMoveToModelHouse(int button, MessageBoxData box)
    {
        if (button != 0) return true;
        string oid = box.Args.Count > 0 ? box.Args[0] : "";
        var p = SelectedProduct;
        if (!string.IsNullOrEmpty(oid)) p = Held.FindProduct(MeratMarketRows.ParseKey(oid), CurrentSearchId(), IsCurrentShopTab());
        if (!HasBlueprint(p)) return true;
        if (Feature(0xe9)) MoveToModelHouse();   // SendRequestMoveFieldMode6: feature 0xe9 first
        SaveBlueprintQuery(p.Ugc.Uid, MeratMarketRows.PlainProductName(p, Model));
        return true;
    }

    /// <summary>OnLoadComplete (:634-641): with feature 0xec the preview's model house button calls OnModelHouse.</summary>
    void HookModelHouseButton()
    {
        if (!Feature(0xec) || Host.Child("m_charView") is not { } view || Rt.IsNullish(view)) return;
        var button = Host.Get(view, "m_modelHouse");
        if (Rt.IsNullish(button)) return;
        Host.Invoke(button, "addEventListener", "buttonClick",
            (Func<object[], object>)(_ => { Host.RT.Guard("merat model house button", OnModelHouse); return null; }), false, 0, false);
    }
}
